using System.Diagnostics;
using Inostvor.Cam.Nesting;
using Inostvor.Cam.Offset;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Geometry.Contours;
using Inostvor.Geometry.Rules;
using Inostvor.Geometry.Shapes;
using Inostvor.Geometry.Validation;
using Inostvor.Import.NetDxf;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>
/// C — prekid UNUTAR izračuna NFP para (<c>docs/design/C-PREKID-NFP-PARA.md</c>): token se provjerava po retku, prije
/// svake unije retka i prije svakog spajanja u stablu; prekinut par se ne vraća djelomično i ne kešira; istodobni prekid
/// više paralelnih parova je JEDAN <see cref="OperationCanceledException"/>, ne greška.
/// </summary>
[Collection(NfpGlobalFlagDefinition.Name)]
public sealed class NfpPrekidParaCTests
{
    private const double Razmak = 5.0;

    private static readonly NestingGeometryOptions Opcije = new()
    {
        SpacingBetweenPartsMm = Razmak,
        TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
    };

    // ---- ClipperAdapter -----------------------------------------------------------------------------------------

    /// <summary>Token koji se ne otkaže ne mijenja rezultat: isti prsteni, isti redoslijed, iste točke.</summary>
    [Fact]
    public void MinkowskiDiffBlocks_SNeotkazanimTokenom_IstiRezultat()
    {
        var a = Obris("shape:ring");
        var b = Obris("DXF/DXFPAR0101.dxf");
        using var cts = new CancellationTokenSource();

        var bez = ClipperAdapter.MinkowskiDiffBlocks(a.Outline, b.Outline);
        var s = ClipperAdapter.MinkowskiDiffBlocks(a.Outline, b.Outline, cts.Token);

        s.Count.ShouldBe(bez.Count);
        for (var i = 0; i < bez.Count; i++)
        {
            s[i].ShouldBe(bez[i], FormattableString.Invariant($"prsten {i}"));
        }
    }

    [Fact]
    public void MinkowskiDiffBlocks_VecOtkazanToken_Baca()
    {
        var a = Obris("shape:ring");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Should.Throw<OperationCanceledException>(() => ClipperAdapter.MinkowskiDiffBlocks(a.Outline, a.Outline, cts.Token));
    }

    // ---- NestingCollisionService --------------------------------------------------------------------------------

    [Fact]
    public void KolizijskiServis_VecOtkazanToken_BacaINistaNeKesira()
    {
        var servis = new NestingCollisionService();
        var a = Obris("shape:ring");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Should.Throw<OperationCanceledException>(() => servis.GetForbiddenTranslations(a, a, cts.Token));
        servis.CachedPairs.ShouldBe(0);
    }

    /// <summary>
    /// Najskuplji slučaj: izvorni grunf (A isključen, 22 778 vrhova) × DXFPART5 — par traje &gt; 300 s (V2), a prekid
    /// nakon 1 s mora biti opažen dugo prije kraja para, dakle TIJEKOM izračuna; keš ostaje prazan. Granica je
    /// velikodušna; stvarni odziv mjeri C0 „poslije".
    /// </summary>
    [Fact]
    public async Task KolizijskiServis_IzvorniGrunf_PrekidTijekomIzracunaPara()
    {
        // Ovaj test mjeri prekid UNUTAR Clipperova izračuna (blok-unija); konvolucija je zadana, pa se Clipper bira izričito.
        NfpShadow.ConvolutionOverride = false;
        try
        {
            var bezA = Opcije with { SimplificationToleranceMm = 0.0 };
            var grunf = Obris("grunf_hajduk_800x1000_greske_popravljeno_2.dxf", bezA);
            var part5 = Obris("DXF/DXFPART5.dxf", bezA);
            grunf.Outline.Count.ShouldBeGreaterThan(20_000, "preduvjet: izvorni (nepojednostavljeni) obris");
            var servis = new NestingCollisionService();
            using var cts = new CancellationTokenSource();

            var zadatak = Task.Run(() => servis.GetForbiddenTranslations(part5, grunf, cts.Token), CancellationToken.None);
            (await Task.WhenAny(zadatak, Task.Delay(TimeSpan.FromSeconds(1)))).ShouldNotBe(zadatak, "preduvjet: par traje dulje od 1 s");
            servis.CacheMisses.ShouldBe(1, "izračun je počeo");

            var sw = Stopwatch.StartNew();
            cts.Cancel();
            var stigao = await Task.WhenAny(zadatak, Task.Delay(TimeSpan.FromSeconds(60))) == zadatak;

            stigao.ShouldBeTrue("prekid mora biti opažen tijekom izračuna para (bez C par traje > 300 s)");
            zadatak.IsCanceled.ShouldBe(false);
            zadatak.Exception!.InnerException.ShouldBeAssignableTo<OperationCanceledException>();
            servis.CachedPairs.ShouldBe(0, "prekinut par se ne kešira");
            sw.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(60));
        }
        finally
        {
            NfpShadow.ConvolutionOverride = null;
        }
    }

    // ---- LazyNfpProvider ----------------------------------------------------------------------------------------

    /// <summary>
    /// Više paralelnih parova prekinuto istodobno: izvor baca JEDAN <see cref="OperationCanceledException"/> (ne
    /// <see cref="AggregateException"/>) i ne upisuje nijedan par.
    /// </summary>
    [Fact]
    public async Task LijeniIzvor_ViseParalelnihParovaPrekinuto_JedanPrekidBezUpisa()
    {
        var dijelovi = Enumerable.Range(0, 4).Select(_ => (Id: Guid.NewGuid(), Konture: Konture("shape:ring"))).ToList();
        var razrjesenje = new PreparedNfpSetBuilder(Servis(), new NestingCollisionService()).ResolveVariants(
            new NfpPreparationInput
            {
                Parts = [.. dijelovi.Select(d => new NfpPartContours { PartId = d.Id, Contours = d.Konture })],
                RotationsDegrees = [0.0],
                Options = Opcije,
            },
            CancellationToken.None);
        var kolizija = new CekajPrekid();
        var izvor = new LazyNfpProvider(razrjesenje, kolizija, paralelno: true);
        var nepomicni = dijelovi.Skip(1).Select(d => new NfpVariantKey(d.Id, 0.0)).ToList();
        using var cts = new CancellationTokenSource();

        var zadatak = Task.Run(() => izvor.GetForbiddenTranslations(nepomicni, new NfpVariantKey(dijelovi[0].Id, 0.0), cts.Token), CancellationToken.None);
        var sw = Stopwatch.StartNew();
        while (kolizija.Zapoceto < 2 && sw.Elapsed < TimeSpan.FromSeconds(10))
        {
            await Task.Delay(10);
        }

        kolizija.Zapoceto.ShouldBeGreaterThanOrEqualTo(2, "preduvjet: barem dva para paralelno u tijeku");
        cts.Cancel();

        (await Task.WhenAny(zadatak, Task.Delay(TimeSpan.FromSeconds(30)))).ShouldBe(zadatak, "izvor mora završiti nakon prekida");
        zadatak.IsFaulted.ShouldBeTrue();
        zadatak.Exception!.InnerExceptions.Count.ShouldBe(1);
        zadatak.Exception.InnerException.ShouldBeAssignableTo<OperationCanceledException>("jedan prekid, ne AggregateException");
        izvor.DistinctPairs.ShouldBe(0, "prekinuti korak ne upisuje nijedan par");
    }

    /// <summary>Testni kolizijski servis: par „računa" dok se ne otkaže, pa baci <see cref="OperationCanceledException"/>.</summary>
    private sealed class CekajPrekid : INestingCollisionService
    {
        private int _zapoceto;

        public int Zapoceto => Volatile.Read(ref _zapoceto);

        public NfpRegion GetForbiddenTranslations(NestingPolygon stationary, NestingPolygon moving)
            => throw new InvalidOperationException("Test očekuje poziv s tokenom.");

        public NfpRegion GetForbiddenTranslations(NestingPolygon stationary, NestingPolygon moving, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _zapoceto);
            cancellationToken.WaitHandle.WaitOne(TimeSpan.FromSeconds(30));
            cancellationToken.ThrowIfCancellationRequested();
            throw new InvalidOperationException("Prekid nije stigao.");
        }
    }

    // ---- Pomoćno ------------------------------------------------------------------------------------------------

    private static NestingPolygon Obris(string izvor, NestingGeometryOptions? opcije = null)
        => Servis().FromContours(Guid.NewGuid(), Konture(izvor), 0.0, opcije ?? Opcije).Polygon!;

    private static NestingGeometryService Servis() => new(Resolver(), Pipeline());

    private static IReadOnlyList<Contour> Konture(string izvor)
    {
        if (izvor == "shape:ring")
        {
            var prsten = new Part
            {
                Name = "Prsten",
                Source = PartSource.FromShape("inostvor.shape.ring", new Dictionary<string, double> { ["outer"] = 100.0, ["inner"] = 60.0 }),
            };
            return Pipeline().Process(Resolver().Resolve(prsten.Source, []), ContourBuildSettings.Default).Contours;
        }

        var source = ProjectDxfSource.Create(Path.GetFileName(izvor), IntegrationChain.ByVendor(izvor));
        var part = new Part { Name = Path.GetFileNameWithoutExtension(izvor), Source = PartSource.FromDxf(source.Id) };
        return Pipeline().Process(Resolver().Resolve(part.Source, [source]), ContourBuildSettings.Default).Contours;
    }

    private static PartGeometryResolver Resolver() => new(
        new NetDxfImporter(),
        new ShapeTemplateCatalog(new IShapeTemplate[] { new RingTemplate(), new CircleTemplate(), new RectangleTemplate() }));

    private static GeometryPipeline Pipeline() => new(
        new ContourBuilder(),
        new ContourClassifier(),
        new ToolpathValidator(
        [
            new OpenContourRule(),
            new JoinedGapsRule(),
            new SelfIntersectionRule(),
            new DuplicateGeometryRule(),
        ]));
}
