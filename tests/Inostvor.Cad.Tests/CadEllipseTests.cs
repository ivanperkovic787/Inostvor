using Inostvor.Cad.Dxf;
using netDxf;
using netDxf.Entities;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>ELLIPSE kao prava elipsa u modelu (odluka D9): geometrija, DXF round-trip, stvarni crtež (LUBANJA, 8 elipsi).</summary>
public sealed class CadEllipseTests : IDisposable
{
    private const double Eps = 1e-9;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-cad-e-" + Guid.NewGuid().ToString("N"));

    public CadEllipseTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        Directory.Delete(_dir, recursive: true);
    }

    private string P(string name) => Path.Combine(_dir, name);

    private static CadEllipse Full(double cx, double cy, double ax, double ay, double ratio)
        => new(1, "0", new CadPoint(cx, cy), new CadPoint(ax, ay), ratio, 0, 2 * Math.PI);

    // ---- geometrija ----

    [Fact]
    public void Puna_PoravnataElipsa_Okvir_IUdaljenost()
    {
        var e = Full(1, 2, 10, 0, 0.5); // a = 10, b = 5
        e.MajorRadius.ShouldBe(10, Eps);
        e.MinorRadius.ShouldBe(5, Eps);
        e.IsFull.ShouldBeTrue();
        var b = e.Bounds;
        b.MinX.ShouldBe(-9, Eps);
        b.MaxX.ShouldBe(11, Eps);
        b.MinY.ShouldBe(-3, Eps);
        b.MaxY.ShouldBe(7, Eps);
        e.DistanceTo(new CadPoint(11, 2)).ShouldBe(0, 1e-6);
        e.DistanceTo(new CadPoint(1, 7)).ShouldBe(0, 1e-6);
        e.DistanceTo(new CadPoint(13, 2)).ShouldBe(2, 1e-6);
        e.DistanceTo(new CadPoint(1, 2)).ShouldBe(5, 1e-6); // središte: najbliža točka je kraj male osi
    }

    [Fact]
    public void Zakrenuta_90_Stupnjeva_ZamjenjujeOsi()
    {
        var e = Full(0, 0, 0, 10, 0.5);
        e.RotationDegrees.ShouldBe(90, Eps);
        e.Bounds.MaxX.ShouldBe(5, Eps);
        e.Bounds.MaxY.ShouldBe(10, Eps);
        e.Bounds.MinX.ShouldBe(-5, Eps);
        e.Bounds.MinY.ShouldBe(-10, Eps);
    }

    [Fact]
    public void Zakrenuta_45_Stupnjeva_OkvirJeKorijenIzZbrojaKvadrata()
    {
        var a = 10 / Math.Sqrt(2);
        var e = Full(0, 0, a, a, 0.5); // a = 10, b = 5, kut 45°
        var half = Math.Sqrt((100 * 0.5) + (25 * 0.5));
        e.Bounds.MaxX.ShouldBe(half, 1e-9);
        e.Bounds.MaxY.ShouldBe(half, 1e-9);
        e.Bounds.MinX.ShouldBe(-half, 1e-9);
        e.Bounds.MinY.ShouldBe(-half, 1e-9);
    }

    [Fact]
    public void Luk_PrviKvadrant_Okvir()
    {
        var e = new CadEllipse(1, "0", new CadPoint(0, 0), new CadPoint(10, 0), 0.5, 0, Math.PI / 2);
        e.IsFull.ShouldBeFalse();
        e.SweepRadians.ShouldBe(Math.PI / 2, Eps);
        var b = e.Bounds;
        b.MinX.ShouldBe(0, Eps);
        b.MinY.ShouldBe(0, Eps);
        b.MaxX.ShouldBe(10, Eps);
        b.MaxY.ShouldBe(5, Eps);
    }

    [Fact]
    public void Luk_PreKoNule_DesnaPolovica()
    {
        var e = new CadEllipse(1, "0", new CadPoint(0, 0), new CadPoint(10, 0), 0.5, 3 * Math.PI / 2, 5 * Math.PI / 2);
        var b = e.Bounds;
        b.MinX.ShouldBe(0, 1e-9);
        b.MaxX.ShouldBe(10, Eps);
        b.MinY.ShouldBe(-5, Eps);
        b.MaxY.ShouldBe(5, Eps);
        e.DistanceTo(new CadPoint(-4, 0)).ShouldBeGreaterThan(3.9); // lijeva strana nije dio luka
    }

    [Fact]
    public void OmjerJedan_PonasaSeKaoKruzniLuk()
    {
        var e = new CadEllipse(1, "0", new CadPoint(0, 0), new CadPoint(5, 0), 1.0, 0, Math.PI / 2);
        e.DistanceTo(new CadPoint(10, 0)).ShouldBe(5, 1e-6);
        e.DistanceTo(new CadPoint(0, 8)).ShouldBe(3, 1e-6);
    }

    [Fact]
    public void Odabir_NalaziElipsu_ZaTocuNaNjoj()
    {
        var doc = new CadDocument();
        var e = doc.Add(Full(0, 0, 10, 0, 0.5));
        CadHitTester.Pick(doc, new CadPoint(10, 0.2), 0.5)!.Id.ShouldBe(e.Id);
        CadHitTester.Pick(doc, new CadPoint(0, 0), 0.5).ShouldBeNull();
    }

    // ---- DXF ----

    private static void ShouldMatch(CadEllipse expected, CadEllipse actual, double eps)
    {
        actual.Center.X.ShouldBe(expected.Center.X, eps);
        actual.Center.Y.ShouldBe(expected.Center.Y, eps);
        actual.MajorRadius.ShouldBe(expected.MajorRadius, eps);
        actual.MinorRadius.ShouldBe(expected.MinorRadius, eps);
        actual.IsFull.ShouldBe(expected.IsFull);
        var s0 = expected.PointAt(expected.StartParameter);
        var s1 = actual.PointAt(actual.StartParameter);
        s1.X.ShouldBe(s0.X, eps);
        s1.Y.ShouldBe(s0.Y, eps);
        var e0 = expected.PointAt(expected.StartParameter + expected.SweepRadians);
        var e1 = actual.PointAt(actual.StartParameter + actual.SweepRadians);
        e1.X.ShouldBe(e0.X, eps);
        e1.Y.ShouldBe(e0.Y, eps);
        actual.Bounds.MinX.ShouldBe(expected.Bounds.MinX, eps);
        actual.Bounds.MaxX.ShouldBe(expected.Bounds.MaxX, eps);
        actual.Bounds.MinY.ShouldBe(expected.Bounds.MinY, eps);
        actual.Bounds.MaxY.ShouldBe(expected.Bounds.MaxY, eps);
    }

    [Fact]
    public void RoundTrip_Puna_Zakrenuta_ILuk_OstajuPraveElipse()
    {
        var doc = new CadDocument();
        var full = (CadEllipse)doc.Add(Full(3.5, -2.25, 12.5, 7.5, 0.4)); // zakrenuta ~31°
        var arc = (CadEllipse)doc.Add(new CadEllipse(0, "0", new CadPoint(-10, 4), new CadPoint(8, 3), 0.6, 0.7, 2.9));
        var wrap = (CadEllipse)doc.Add(new CadEllipse(0, "0", new CadPoint(0, 0), new CadPoint(10, 0), 0.5, 4.5, 4.5 + 3.0));

        CadDxfWriter.Write(doc, P("elipse.dxf")).Success.ShouldBeTrue();
        var back = CadDxfReader.Read(P("elipse.dxf")).Document!;

        back.HasUnsupported.ShouldBeFalse();
        back.Warnings.ShouldBeEmpty();
        var ellipses = back.Entities.OfType<CadEllipse>().ToList();
        ellipses.Count.ShouldBe(3);
        // redoslijed zapisa: isti kao dodavanja
        ShouldMatch(full, ellipses[0], 1e-9);
        ShouldMatch(arc, ellipses[1], 1e-9);
        ShouldMatch(wrap, ellipses[2], 1e-9);
    }

    [Fact]
    public void Elipsa_SNormalomMinusZ_JeNepodrzana()
    {
        var src = new DxfDocument();
        src.Entities.Add(new Ellipse(new Vector2(0, 0), 10, 6) { Normal = new Vector3(0, 0, -1) });
        src.Save(P("n.dxf"));
        var doc = CadDxfReader.Read(P("n.dxf")).Document!;
        doc.Entities.OfType<CadEllipse>().ShouldBeEmpty();
        doc.UnsupportedSummary().ShouldContain(new UnsupportedTypeCount("ELLIPSE", 1));
        doc.Warnings.ShouldBeEmpty();
    }

    [Fact]
    public void Lubanja_8Elipsi_SuModeliraneIVracajuSeIstima()
    {
        var path = FindLubanja();
        var doc = CadDxfReader.Read(path).Document!;
        var ellipses = doc.Entities.OfType<CadEllipse>().OrderBy(e => e.Center.X).ThenBy(e => e.Center.Y).ToList();
        ellipses.Count.ShouldBe(8);
        doc.UnsupportedSummary().ShouldNotContain(s => s.TypeName == "ELLIPSE");
        doc.UnsupportedSummary().ShouldContain(new UnsupportedTypeCount("REGION", 14)); // REGION ostaje nepodržan (D11)
        doc.Warnings.ShouldBeEmpty();

        CadDxfWriter.Write(doc, P("lub.dxf"), acknowledgeUnsupported: true).Success.ShouldBeTrue();
        var back = CadDxfReader.Read(P("lub.dxf")).Document!;
        var after = back.Entities.OfType<CadEllipse>().OrderBy(e => e.Center.X).ThenBy(e => e.Center.Y).ToList();
        after.Count.ShouldBe(8);
        for (var i = 0; i < 8; i++)
        {
            ShouldMatch(ellipses[i], after[i], 1e-6);
        }
    }

    private static string FindLubanja()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Inostvor.sln")))
            {
                return Path.Combine(dir.FullName, "tests", "TestData", "ByVendor", "LUBANJA_sub_200x190.dxf");
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Korijen repozitorija (Inostvor.sln) nije pronađen iznad " + AppContext.BaseDirectory);
    }
}
