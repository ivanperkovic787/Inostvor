using Inostvor.Cam.Fitting;
using Inostvor.Cam.Generation;
using Inostvor.Cam.Nesting;
using Inostvor.Cam.Offset;
using Inostvor.Cam.Review;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Geometry.Contours;
using Inostvor.Geometry.Rules;
using Inostvor.Geometry.Shapes;
using Inostvor.Geometry.Validation;
using Inostvor.Import.NetDxf;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>
/// N5.4 korak 2 — nesting obris iz VEĆ RAZRIJEŠENIH kontura, pod zadanim kutom.
///
/// <para>Zaključava: (1) bez drugog uvoza; (2) 0° ide postojećim putem bez
/// <c>PlacementTransform.Apply</c>, pa je <c>Resolve</c> bitovno isti kao prije; (3) ostali kutovi
/// idu kroz <c>PlacementTransform</c> — isti izvor istine kao gabaritni raspoređivač; (4) okvir
/// kontura je onaj iz <c>PartProcessor</c>-a, s nul-točkom.</para>
/// </summary>
public sealed class NestingFromContoursTests
{
    private static PartGeometryResolver BuildResolver() => new(
        new NetDxfImporter(),
        new ShapeTemplateCatalog(new IShapeTemplate[]
        {
            new RingTemplate(),
            new PlateWith4HolesTemplate(),
            new CircleTemplate(),
            new RectangleTemplate(),
        }));

    private static GeometryPipeline BuildPipeline() => new(
        new ContourBuilder(),
        new ContourClassifier(),
        new ToolpathValidator(
        [
            new OpenContourRule(),
            new JoinedGapsRule(),
            new SelfIntersectionRule(),
            new DuplicateGeometryRule(),
        ]));

    private static NestingGeometryService BuildService() => new(BuildResolver(), BuildPipeline());

    /// <summary>Konture istim putem kao u aplikaciji (resolver → cjevovod), izvan servisa.</summary>
    private static IReadOnlyList<Contour> ContoursOf(Part part)
    {
        var entities = BuildResolver().Resolve(part.Source, []);
        return BuildPipeline().Process(entities, ContourBuildSettings.Default).Contours;
    }

    private static Part Rectangle(double width, double height) => new()
    {
        Name = "Pravokutnik",
        Source = PartSource.FromShape("std.rectangle", new Dictionary<string, double>
        {
            ["width"] = width,
            ["height"] = height,
            ["corner"] = 0.0,
        }),
    };

    private static Part Ring(double outer, double inner) => new()
    {
        Name = "Prsten",
        Source = PartSource.FromShape("inostvor.shape.ring", new Dictionary<string, double>
        {
            ["outer"] = outer,
            ["inner"] = inner,
        }),
    };

    private static NestingGeometryOptions Options(double spacing = 4.0)
        => new() { SpacingBetweenPartsMm = spacing, TessellationToleranceMm = 0.05 };

    private static void BitovnoIsti(NestingPolygon a, NestingPolygon b)
    {
        a.Key.ShouldBe(b.Key);
        a.Outline.Count.ShouldBe(b.Outline.Count);
        for (var i = 0; i < a.Outline.Count; i++)
        {
            a.Outline[i].X.ShouldBe(b.Outline[i].X);   // bez tolerancije — bitovno
            a.Outline[i].Y.ShouldBe(b.Outline[i].Y);
        }
    }

    // ---- 0° — postojeći put, bez PlacementTransform ------------------------------------------------

    /// <summary>
    /// ZAKLJUČANO: 0° vraća ISTU instancu konture — <c>PlacementTransform.Apply</c> se ne poziva.
    /// Transformacija rekonstruira lukove iz start/end/središta, pa bi zadnji bitovi mogli odstupiti od
    /// današnjeg <c>Resolve</c>-a. Provjerava se i 360° (normalizira se na 0 prije orijentacije).
    /// </summary>
    [Fact]
    public void NulaStupnjeva_NeIdeKrozPlacementTransform()
    {
        var outer = ContoursOf(Ring(80.0, 40.0)).Single(c => c.Kind == ContourKind.Outer);

        NestingGeometryService.Orient(outer, 0.0).ShouldBeSameAs(outer);
        NestingGeometryService.Orient(outer, NestingGeometryService.NormalizeDegrees(360.0)).ShouldBeSameAs(outer);
        NestingGeometryService.Orient(outer, 90.0).ShouldNotBeSameAs(outer);
    }

    /// <summary>
    /// Konture izračunate IZVAN servisa, predane pod 0°, daju bitovno isti obris i ključ kao
    /// <c>Resolve</c>. Prsten — da i lukovi i rupa prođu isti put.
    /// </summary>
    [Fact]
    public void FromContoursNula_BitovnoJednakResolve()
    {
        var part = Ring(80.0, 40.0);
        var service = BuildService();

        var izResolve = service.Resolve(part, [], Options())!;
        var izKontura = service.FromContours(part.Id, ContoursOf(part), 0.0, Options()).Polygon!;

        BitovnoIsti(izKontura, izResolve);
        izKontura.PartId.ShouldBe(part.Id);
    }

    // ---- Bez drugog uvoza ---------------------------------------------------------------------------

    private sealed class ResolverKojiBaca : IPartGeometryResolver
    {
        public IReadOnlyList<ImportedEntity> Resolve(PartSource source, IReadOnlyList<ProjectDxfSource> dxfSources)
            => throw new InvalidOperationException("FromContours ne smije ponovno uvoziti geometriju.");
    }

    /// <summary>Servis čiji resolver BACA radi normalno kroz <c>FromContours</c> — dokaz da nema uvoza.</summary>
    [Fact]
    public void FromContours_NePozivaResolver()
    {
        var part = Rectangle(100.0, 60.0);
        var service = new NestingGeometryService(new ResolverKojiBaca(), BuildPipeline());

        service.FromContours(part.Id, ContoursOf(part), 0.0, Options()).Status.ShouldBe(NestingOutlineStatus.Outline);
        service.FromContours(part.Id, ContoursOf(part), 90.0, Options()).Status.ShouldBe(NestingOutlineStatus.Outline);
        Should.Throw<InvalidOperationException>(() => service.Resolve(part, [], Options()));   // kontrola
    }

    // ---- Rotacija ----------------------------------------------------------------------------------

    /// <summary>Pravokutnik 100×60 pod 90° → okvir 60×100 (+ razmak). Otisak isti, ključ se razlikuje samo po kutu.</summary>
    [Fact]
    public void Rotacija90_ZamjenjujeStraniceIZadrzavaOtisak()
    {
        var part = Rectangle(100.0, 60.0);
        var contours = ContoursOf(part);
        var service = BuildService();

        var nula = service.FromContours(part.Id, contours, 0.0, Options(spacing: 4.0)).Polygon!;
        var devedeset = service.FromContours(part.Id, contours, 90.0, Options(spacing: 4.0)).Polygon!;

        devedeset.Bounds.Width.ShouldBe(64.0, 0.05);
        devedeset.Bounds.Height.ShouldBe(104.0, 0.05);

        devedeset.Key.Geometry.ShouldBe(nula.Key.Geometry);
        devedeset.Key.RotationDegrees.ShouldBe(90.0);
        devedeset.Key.ShouldBe(nula.Key with { RotationDegrees = 90.0 });
    }

    /// <summary>360° ≡ 0° i −90° ≡ 270°: isti ključ I isti obris, jer se kut normalizira prije transformacije.</summary>
    [Theory]
    [InlineData(360.0, 0.0)]
    [InlineData(-90.0, 270.0)]
    [InlineData(450.0, 90.0)]
    public void EkvivalentniKutovi_DajuIstiKljucIObris(double zadani, double kanonski)
    {
        var part = Ring(80.0, 40.0);
        var contours = ContoursOf(part);
        var service = BuildService();

        var a = service.FromContours(part.Id, contours, zadani, Options()).Polygon!;
        var b = service.FromContours(part.Id, contours, kanonski, Options()).Polygon!;

        BitovnoIsti(a, b);
        a.Key.RotationDegrees.ShouldBe(kanonski);
    }

    /// <summary>Zakrenuti obris je normaliziran: CCW i počinje leksikografski najmanjom točkom.</summary>
    [Fact]
    public void ZakrenutiObris_JeNormaliziran()
    {
        var part = Rectangle(100.0, 60.0);
        var polygon = BuildService().FromContours(part.Id, ContoursOf(part), 37.0, Options()).Polygon!;

        var area = 0.0;
        for (var i = 0; i < polygon.Outline.Count; i++)
        {
            var p = polygon.Outline[i];
            var q = polygon.Outline[(i + 1) % polygon.Outline.Count];
            area += (p.X * q.Y) - (q.X * p.Y);
        }

        area.ShouldBeGreaterThan(0.0);

        var first = polygon.Outline[0];
        foreach (var p in polygon.Outline)
        {
            (p.X < first.X || (p.X.Equals(first.X) && p.Y < first.Y)).ShouldBeFalse();
        }
    }

    /// <summary>
    /// ISTI IZVOR ISTINE: okvir zakrenutog nesting obrisa = okvir koji gabaritni raspoređivač (N5.2)
    /// dobiva iz <c>PlacementOrientation.Bounds</c>, uvećan za pola razmaka sa svake strane.
    /// </summary>
    [Theory]
    [InlineData(0.0)]
    [InlineData(90.0)]
    [InlineData(37.0)]
    [InlineData(180.0)]
    public void OkvirObrisa_OdgovaraPlacementOrientation(double kut)
    {
        const double spacing = 4.0;
        var part = Ring(80.0, 40.0);
        var contours = ContoursOf(part);

        var polygon = BuildService().FromContours(part.Id, contours, kut, Options(spacing)).Polygon!;
        var placement = new Placement
        {
            PartId = part.Id,
            SheetId = Guid.Empty,
            Position = Point2.Origin,
            RotationDegrees = kut,
        };
        var ocekivano = PlacementOrientation.Bounds(placement, contours)!.Value;

        // Tetiva smije ući u luk do tolerancije tessellacije (0.05), plus µm zaokruživanje Clippera.
        const double tol = 0.06;
        polygon.Bounds.MinX.ShouldBe(ocekivano.MinX - (spacing / 2.0), tol);
        polygon.Bounds.MinY.ShouldBe(ocekivano.MinY - (spacing / 2.0), tol);
        polygon.Bounds.MaxX.ShouldBe(ocekivano.MaxX + (spacing / 2.0), tol);
        polygon.Bounds.MaxY.ShouldBe(ocekivano.MaxY + (spacing / 2.0), tol);
    }

    // ---- Null slučajevi ----------------------------------------------------------------------------

    /// <summary>N5.4 4.4a (I1): nula vanjskih kontura je <c>Unresolved</c> — nema tijela koje bi okvir predstavljao.</summary>
    [Fact]
    public void BezVanjskeKonture_JeUnresolved()
    {
        var part = Ring(80.0, 40.0);
        var samoRupe = ContoursOf(part).Where(c => c.Kind != ContourKind.Outer).ToList();
        samoRupe.ShouldNotBeEmpty();

        var rezultat = BuildService().FromContours(part.Id, samoRupe, 0.0, Options());

        rezultat.Status.ShouldBe(NestingOutlineStatus.Unresolved);
        rezultat.Polygon.ShouldBeNull();
    }

    /// <summary>
    /// SVJESNO PROMIJENJENO (N5.4 4.4a, odluka S7): dvije vanjske konture više NISU <c>null</c>, nego
    /// okvirna varijanta — N1: „ostaje na okviru, lošije, ali ispravno". Prije: očekivan <c>null</c>.
    /// </summary>
    [Fact]
    public void DvijeVanjskeKonture_DajuOkvir()
    {
        var part = Rectangle(100.0, 60.0);
        var outer = ContoursOf(part).Single(c => c.Kind == ContourKind.Outer);

        var rezultat = BuildService().FromContours(part.Id, [outer, outer], 90.0, Options());

        rezultat.Status.ShouldBe(NestingOutlineStatus.BoundingFrame);
        rezultat.Polygon.ShouldNotBeNull();
    }

    // ---- Okvir kontura: nul-točka ------------------------------------------------------------------

    private static PartProcessor BuildProcessor() => new(
        BuildResolver(),
        BuildPipeline(),
        new ToolpathGenerator(
            new KerfOffsetService(),
            new ArcFitter(),
            new OvercutService(),
            new CutOrderStrategyProvider([new DefaultCutOrderStrategy()])),
        [new KerfTopologyReviewer(new KerfOffsetService())],
        new LeadDiagnostics());

    /// <summary>
    /// DOKUMENTIRA NALAZ: <c>PartProcessor</c> primjenjuje nul-točku (ADR-021), <c>Resolve</c> ne.
    /// Obris iz <c>PartResult.Contours</c> je zato pomaknut za točno −offset u odnosu na
    /// <c>Resolve</c> — i to je okvir u kojem žive <c>Placement.Position</c> i canvas. Zato je
    /// <c>FromContours</c> nad <c>PartResult.Contours</c> jedini ispravan izvor za NFP.
    /// </summary>
    [Fact]
    public void NulTocka_PartProcessorKontureSuPomaknuteZaOffset()
    {
        var offset = new Point2(10.0, 5.0);
        var part = Rectangle(100.0, 60.0) with { OriginOffset = offset };
        var service = BuildService();

        var result = BuildProcessor().Process(part, []);
        var izProcesora = service.FromContours(part.Id, result.Contours, 0.0, Options()).Polygon!;
        var izResolve = service.Resolve(part, [], Options())!;

        izProcesora.Bounds.MinX.ShouldBe(izResolve.Bounds.MinX - offset.X, 1e-6);
        izProcesora.Bounds.MinY.ShouldBe(izResolve.Bounds.MinY - offset.Y, 1e-6);
        izProcesora.Bounds.Width.ShouldBe(izResolve.Bounds.Width, 1e-6);
        izProcesora.Bounds.Height.ShouldBe(izResolve.Bounds.Height, 1e-6);
    }
}
