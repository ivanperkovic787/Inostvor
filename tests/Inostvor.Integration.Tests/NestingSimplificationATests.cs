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
using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>
/// A — konzervativno pojednostavljenje nesting obrisa (<c>docs/design/A-POJEDNOSTAVLJENJE-OBRISA.md</c> §5–§6):
/// t = 0,1 mm, prag &gt; 2000 tesseliranih vrhova NEROTIRANE vanjske konture, odluka jednom po dijelu.
///
/// <para>Ispod praga obris mora biti TOČKA PO TOČKA jednak prijepisu starog lanca (Orient → Tessellate → Inflate(S/2) →
/// Normalize). Iznad praga obris je nadskup starog, ključ nosi efektivni t, a skupi par (grunf) završava.</para>
/// </summary>
public sealed class NestingSimplificationATests
{
    private const double Razmak = 5.0;
    private const string Grunf = "grunf_hajduk_800x1000_greske_popravljeno_2.dxf";

    private static readonly NestingGeometryOptions Opcije = new()
    {
        SpacingBetweenPartsMm = Razmak,
        TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
    };

    private static readonly Lazy<IReadOnlyList<Contour>> GrunfKonture = new(() => Konture(Grunf));

    // ---- Ispod praga: postojeći put, točka po točka ------------------------------------------------------------

    [Theory]
    [InlineData("LUBANJA_VW_200x190.dxf", 0.0)]
    [InlineData("LUBANJA_VW_200x190.dxf", 90.0)]
    [InlineData("DXF/DXFPAR0101.dxf", 0.0)]
    [InlineData("DXF/DXFPAR0101.dxf", 90.0)]
    [InlineData("shape:ring", 0.0)]
    [InlineData("shape:ring", 90.0)]
    public void IspodPraga_ObrisJednakStaromLancu_TockaPoTocka(string izvor, double kut)
    {
        var konture = Konture(izvor);
        var obris = Servis().FromContours(Guid.NewGuid(), konture, kut, Opcije);

        obris.Status.ShouldBe(NestingOutlineStatus.Outline);
        obris.Polygon!.Key.SimplificationToleranceMm.ShouldBe(0.0);
        var stari = StariLanac(konture, kut);
        obris.Polygon.Outline.Count.ShouldBe(stari.Count);
        for (var i = 0; i < stari.Count; i++)
        {
            obris.Polygon.Outline[i].ShouldBe(stari[i], FormattableString.Invariant($"točka {i}"));
        }
    }

    // ---- Iznad praga: A režim -----------------------------------------------------------------------------------

    [Theory]
    [InlineData(0.0)]
    [InlineData(90.0)]
    public void Grunf_ARezim_KljucNosiT_NadskupStarogObrisa(double kut)
    {
        var obris = Servis().FromContours(Guid.NewGuid(), GrunfKonture.Value, kut, Opcije);

        obris.Status.ShouldBe(NestingOutlineStatus.Outline);
        obris.Polygon!.Key.SimplificationToleranceMm.ShouldBe(NestingGeometryOptions.DefaultSimplificationToleranceMm);
        var stari = StariLanac(GrunfKonture.Value, kut);
        obris.Polygon.Outline.Count.ShouldBeLessThan(stari.Count / 4, "A mora bitno smanjiti broj vrhova");

        var izvan = Math.Abs(MathUtil.SignedArea(stari)) - ClipperAdapter.IntersectionArea(stari, obris.Polygon.Outline);
        izvan.ShouldBeLessThanOrEqualTo(0.05, "A obris mora biti nadskup starog (površina starog izvan novog)");
    }

    /// <summary>Režim ovisi samo o NEROTIRANOJ konturi: na samoj granici praga oba kuta su u istom režimu.</summary>
    [Theory]
    [InlineData("shape:ring")]
    [InlineData("LUBANJA_VW_200x190.dxf")]
    public void Rezim_OdlucujeSeJednomPoDijelu_NeOvisiOKutu(string izvor)
    {
        var konture = Konture(izvor);
        var vrhova = Tesseliraj(konture.Single(c => c.Kind == ContourKind.Outer).Polyline, Opcije.TessellationToleranceMm).Count;
        var servis = Servis();

        foreach (var (prag, ocekivaniT) in new[] { (vrhova - 1, NestingGeometryOptions.DefaultSimplificationToleranceMm), (vrhova, 0.0) })
        {
            var opcije = Opcije with { SimplificationThresholdVertices = prag };
            foreach (var kut in new[] { 0.0, 90.0 })
            {
                servis.FromContours(Guid.NewGuid(), konture, kut, opcije).Polygon!.Key.SimplificationToleranceMm
                    .ShouldBe(ocekivaniT, FormattableString.Invariant($"prag {prag}, kut {kut}"));
            }
        }
    }

    // ---- Ključ i kompatibilnost ---------------------------------------------------------------------------------

    [Fact]
    public void Kljuc_ARezimRazlicitOdNeA_ZaIstuKonturu()
    {
        var konture = Konture("DXF/DXFPAR0101.dxf");
        var servis = Servis();

        var neA = servis.FromContours(Guid.NewGuid(), konture, 0.0, Opcije).Polygon!.Key;
        var a = servis.FromContours(Guid.NewGuid(), konture, 0.0, Opcije with { SimplificationThresholdVertices = 10 }).Polygon!.Key;

        neA.SimplificationToleranceMm.ShouldBe(0.0);
        a.SimplificationToleranceMm.ShouldBe(NestingGeometryOptions.DefaultSimplificationToleranceMm);
        a.ShouldNotBe(neA);
    }

    [Fact]
    public void EnsureCompatible_IzvorNaZahtjev_BacaNaDrugeOpcijePojednostavljenja()
    {
        var (producent, razrjesenje) = Razrijesi(Opcije);

        Should.NotThrow(() => producent.CreateProvider(razrjesenje, Opcije));
        Should.Throw<InvalidOperationException>(() => producent.CreateProvider(razrjesenje, Opcije with { SimplificationThresholdVertices = 100 }));
        Should.Throw<InvalidOperationException>(() => producent.CreateProvider(razrjesenje, Opcije with { SimplificationToleranceMm = 0.5 }));
    }

    [Fact]
    public void EnsureCompatible_PripremljeniSkup_BacaNaDrugeOpcijePojednostavljenja()
    {
        var (producent, razrjesenje) = Razrijesi(Opcije);
        var skup = producent.PreparePairs(razrjesenje, null, CancellationToken.None);

        Should.NotThrow(() => skup.EnsureCompatible(Opcije));
        Should.Throw<InvalidOperationException>(() => skup.EnsureCompatible(Opcije with { SimplificationThresholdVertices = 100 }));
        Should.Throw<InvalidOperationException>(() => skup.EnsureCompatible(Opcije with { SimplificationToleranceMm = 0.5 }));
    }

    // ---- Grunf više nije patološki ------------------------------------------------------------------------------

    /// <summary>V1/V2: izvorni par grunf × DXFPART5 nije završio u 300 s; s A (V2: ~3 s) mora završiti. Granica je velikodušna.</summary>
    [Fact]
    public void Grunf_NfpParKrozProdukcijskiPut_Zavrsava()
    {
        var servis = Servis();
        var pomicni = servis.FromContours(Guid.NewGuid(), GrunfKonture.Value, 0.0, Opcije).Polygon!;
        var nepomicni = servis.FromContours(Guid.NewGuid(), Konture("DXF/DXFPART5.dxf"), 0.0, Opcije).Polygon!;

        var sw = Stopwatch.StartNew();
        var nfp = new NestingCollisionService().GetForbiddenTranslations(nepomicni, pomicni);

        nfp.Outline.Count.ShouldBeGreaterThan(2);
        sw.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(60));
    }

    // ---- Pomoćno ------------------------------------------------------------------------------------------------

    private static (PreparedNfpSetBuilder Producent, NfpVariantResolution Razrjesenje) Razrijesi(NestingGeometryOptions opcije)
    {
        var producent = new PreparedNfpSetBuilder(Servis(), new NestingCollisionService());
        var razrjesenje = producent.ResolveVariants(
            new NfpPreparationInput
            {
                Parts = [new NfpPartContours { PartId = Guid.NewGuid(), Contours = Konture("shape:ring") }],
                RotationsDegrees = [0.0, 90.0],
                Options = opcije,
            },
            CancellationToken.None);
        razrjesenje.IsComplete.ShouldBeTrue();
        return (producent, razrjesenje);
    }

    /// <summary>PRIJEPIS starog lanca (prije A): Orient → Tessellate → Inflate(S/2) → Normalize.</summary>
    private static List<Point2> StariLanac(IReadOnlyList<Contour> konture, double kut)
    {
        var vanjska = konture.Single(c => c.Kind == ContourKind.Outer);
        var orijentirana = NestingGeometryService.Orient(vanjska, NestingGeometryService.NormalizeDegrees(kut));
        var tesselirano = Tesseliraj(orijentirana.Polyline, Opcije.TessellationToleranceMm);
        var prsteni = ClipperAdapter.InflateClosed(tesselirano, Razmak / 2.0);
        var prsten = prsteni.Count == 1 ? prsteni[0] : prsteni.MaxBy(r => Math.Abs(MathUtil.SignedArea(r)))!;
        return Normaliziraj(prsten);
    }

    private static List<Point2> Tesseliraj(Polyline2 polyline, double tolerancija)
    {
        var tocke = new List<Point2>(polyline.Count * 2);
        foreach (var segment in polyline)
        {
            if (segment is ArcSeg luk)
            {
                var t = Tessellation.TessellateArc(luk, tolerancija);
                for (var i = 0; i < t.Count - 1; i++)
                {
                    tocke.Add(t[i]);
                }
            }
            else
            {
                tocke.Add(segment.StartPoint);
            }
        }

        if (tocke.Count > 1 && tocke[0].AlmostEquals(tocke[^1], tolerancija))
        {
            tocke.RemoveAt(tocke.Count - 1);
        }

        return tocke;
    }

    private static List<Point2> Normaliziraj(List<Point2> prsten)
    {
        if (MathUtil.SignedArea(prsten) < 0.0)
        {
            prsten.Reverse();
        }

        var pocetak = 0;
        for (var i = 1; i < prsten.Count; i++)
        {
            if (prsten[i].X < prsten[pocetak].X || (prsten[i].X.Equals(prsten[pocetak].X) && prsten[i].Y < prsten[pocetak].Y))
            {
                pocetak = i;
            }
        }

        return [.. Enumerable.Range(0, prsten.Count).Select(i => prsten[(pocetak + i) % prsten.Count])];
    }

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
