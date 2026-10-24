using System.Diagnostics;
using Inostvor.Cad;
using Inostvor.Cad.Dxf;
using Inostvor.Core.Model.Geometry;
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering.Scene;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;
using Xunit.Abstractions;

namespace Inostvor.ViewModels.Tests;

/// <summary>Izrez 6a: SPLINE u sceni (jedna kontura po entitetu), obavijesti i mjerenje ucitavanja/izgradnje scene.</summary>
public sealed class CadSplineSceneTests(ITestOutputHelper output)
{
    private static CadSpline Spline(IReadOnlyList<CadPoint> approx, bool closed = false)
        => new(0, "0", 1, [0.0, 0, 1, 1], [approx[0], approx[^1]], null, closed, approx, 0.005);

    private static string TestData(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Inostvor.sln")))
            {
                return Path.Combine(dir.FullName, "tests", "TestData", Path.Combine(parts));
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Korijen repozitorija (Inostvor.sln) nije pronadjen.");
    }

    [Fact]
    public void Spline_PostajeTocnoJednaKontura_SIdomEntiteta_Neklasificirana()
    {
        var doc = new CadDocument();
        var s = doc.Add(Spline([new CadPoint(0, 0), new CadPoint(5, 5), new CadPoint(10, 0)]));

        var result = CadSceneBuilder.Build(doc);

        result.DrawnEntities.ShouldBe(1);
        result.SkippedDegenerate.ShouldBe(0);
        var contour = result.Scene.Contours.Single();
        contour.Id.ShouldBe(s.Id);
        contour.Kind.ShouldBe(ContourKind.Unclassified);
        contour.Polyline.Count.ShouldBe(2);
    }

    [Fact]
    public void Spline_ZatvorenSBeznacajnoRazmaknutimKrajevima_DobivaSegmentZatvaranja()
    {
        var doc = new CadDocument();
        doc.Add(Spline([new CadPoint(0, 0), new CadPoint(10, 0), new CadPoint(10, 10), new CadPoint(0, 10)], closed: true));

        var contour = CadSceneBuilder.Build(doc).Scene.Contours.Single();

        contour.Polyline.Count.ShouldBe(4);
        contour.Polyline[^1].EndPoint.ShouldBe(new Point2(0, 0));
    }

    [Fact]
    public void Spline_SkrivenSloj_NijeUSceni_ADegeneriranSePreskace()
    {
        var doc = new CadDocument();
        doc.AddLayer(new CadLayer("HIDDEN", Visible: false));
        doc.Add(new CadSpline(0, "HIDDEN", 1, [0.0, 0, 1, 1], [new CadPoint(0, 0), new CadPoint(1, 0)], null, false,
            [new CadPoint(0, 0), new CadPoint(1, 0)], 0.005));
        doc.Add(Spline([new CadPoint(3, 3), new CadPoint(3, 3)])); // sve tocke u istom mjestu: degeneriran

        var result = CadSceneBuilder.Build(doc);

        result.Scene.Contours.ShouldBeEmpty();
        result.SkippedDegenerate.ShouldBe(1);
    }

    [Fact]
    public void Obavijest_NepodrzaniSpline_NavodiTipBrojIRazlog_ADegeneriraniSuZasebno()
    {
        var doc = new CadDocument();
        doc.Add(new CadLine(0, "0", new CadPoint(5, 5), new CadPoint(5, 5))); // degeneriran
        doc.RegisterUnsupported(new UnsupportedEntity("SPLINE", "0", "A", "SPLINE nepodržan: periodički (kod 70 bit 2)"));
        doc.RegisterUnsupported(new UnsupportedEntity("SPLINE", "0", "B", "SPLINE nepodržan: periodički (kod 70 bit 2)"));
        doc.RegisterUnsupported(new UnsupportedEntity("SPLINE", "0", "C", "SPLINE nepodržan: više od 4096 tetiva"));

        var notice = CadViewerViewModel.BuildUnsupportedNotice(doc);

        notice.ShouldStartWith("NIJE prikazano");
        notice.ShouldContain("SPLINE × 3");
        notice.ShouldContain("periodički (kod 70 bit 2) (×2)");
        notice.ShouldContain("4096");
        notice.ShouldNotContain("degenerir"); // degenerirani se prijavljuju zasebnim upozorenjem, ne ovdje
    }

    [Fact]
    public void Klik_NaSpline_GaOdabire()
    {
        var doc = new CadDocument();
        var s = doc.Add(Spline([new CadPoint(0, 0), new CadPoint(100, 0)]));

        var picked = CadHitTester.Pick(doc, new CadPoint(50, 0.2), 1.0);

        picked.ShouldNotBeNull();
        picked.Id.ShouldBe(s.Id);
    }

    [Theory]
    [InlineData("S1_Closed.dxf")]
    [InlineData("S2_rational.dxf")]
    [InlineData("S3_periodic_deg2.dxf")]
    public void PeriodicniSpline_Prikaz_Klik_IOkvir_RadeKaoZaOstaleEntitete(string file)
    {
        var read = CadDxfReader.Read(TestData("ByVendor", "dwg dopuna", file));
        read.Success.ShouldBeTrue(read.Error);
        var doc = read.Document!;
        var s = doc.Entities.OfType<CadSpline>().Single(x => x.Periodic);

        var built = CadSceneBuilder.Build(doc);
        built.Scene.Contours.Select(c => c.Id).ShouldContain(s.Id);
        built.SkippedDegenerate.ShouldBe(0);

        var vertex = s.Approximation[s.Approximation.Count / 2];
        CadHitTester.Pick(doc, vertex, 0.5).ShouldNotBeNull().Id.ShouldBe(s.Id);

        var b = s.Bounds;
        var window = new CadBounds(b.MinX - 1, b.MinY - 1, b.MaxX + 1, b.MaxY + 1);
        CadHitTester.PickWindow(doc, window, crossing: false).Select(e => e.Id).ShouldContain(s.Id);
        CadHitTester.PickWindow(doc, window, crossing: true).Select(e => e.Id).ShouldContain(s.Id);
    }

    // ------------------------------------------------------------------ mjerenje (bez pragova)

    [Theory]
    [InlineData("ByVendor", "sub_93x51.dxf")]
    [InlineData("ByVendor", "grunf_boljenesto_700x850.dxf")]
    public void Mjerenje_UcitavanjeIIzgradnjaScene_BezPragova(string category, string file)
    {
        var path = TestData(category, file);

        var sw = Stopwatch.StartNew();
        var read = CadDxfReader.Read(path);
        var readMs = sw.ElapsedMilliseconds;
        read.Success.ShouldBeTrue(read.Error);
        var doc = read.Document!;

        sw.Restart();
        var built = CadSceneBuilder.Build(doc);
        var sceneMs = sw.ElapsedMilliseconds;
        sw.Restart();
        var second = CadSceneBuilder.Build(doc); // ponovna izgradnja kao pri promjeni odabira
        var rebuildMs = sw.ElapsedMilliseconds;

        var splines = doc.Entities.OfType<CadSpline>().Count();
        output.WriteLine($"{file}: čitanje {readMs} ms; scena {sceneMs} ms; ponovna scena {rebuildMs} ms; " +
                         $"entiteta {doc.Entities.Count} (SPLINE {splines}); kontura {built.Scene.Contours.Count}; " +
                         $"preskočeno degeneriranih {built.SkippedDegenerate}; nepodržano {doc.Unsupported.Count}");

        second.Scene.Contours.Count.ShouldBe(built.Scene.Contours.Count);
        (built.Scene.Contours.Count + built.SkippedDegenerate).ShouldBe(doc.Entities.Count);
    }
}
