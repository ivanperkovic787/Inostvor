using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests.RG;

/// <summary>RGD3 v3: ciljani testovi certifikata poligona (P1, P2, Fréchet δ⁺, granica površine).</summary>
public sealed class PolygonCertificateTests
{
    private static List<Point2> Square(double x0, double y0, double size)
        => [new(x0, y0), new(x0 + size, y0), new(x0 + size, y0 + size), new(x0, y0 + size)];

    [Fact]
    public void Pomaknuti_Kvadrat_DeltaJePomakIZaokruzenaPremaGore()
    {
        var r = PolygonCertificate.Certify(Square(0, 0, 10), Square(0.01, 0, 10));
        r.Provable.ShouldBeTrue(r.Reason);
        r.FrechetUpper.ShouldBeGreaterThanOrEqualTo(0.01);
        r.FrechetUpper.ShouldBeLessThanOrEqualTo(0.01 * (1 + 1e-9));
        r.AreaDifference.ShouldBe(0.0, 1e-12);
        r.AreaDifference.ShouldBeLessThanOrEqualTo(r.AreaBound);
    }

    [Fact]
    public void ObrnutaOrijentacija_IstiPoligon_DeltaNula()
    {
        var b = Square(0, 0, 10);
        b.Reverse();
        var r = PolygonCertificate.Certify(Square(0, 0, 10), b);
        r.Provable.ShouldBeTrue(r.Reason);
        r.FrechetUpper.ShouldBeLessThanOrEqualTo(1e-100);
    }

    [Fact]
    public void RazlicitaVelicina_GranicaPovrsineVrijedi()
    {
        var r = PolygonCertificate.Certify(Square(0, 0, 10), Square(-0.01, -0.01, 10.02));
        r.Provable.ShouldBeTrue(r.Reason);
        r.FrechetUpper.ShouldBeGreaterThanOrEqualTo(0.01 * Math.Sqrt(2));
        r.AreaDifference.ShouldBe(10.02 * 10.02 - 100, 1e-9);
        r.AreaDifference.ShouldBeLessThanOrEqualTo(r.AreaBound);
    }

    [Fact]
    public void Leptir_Samopresijecanje_Nedokazivo()
    {
        List<Point2> bowtie = [new(0, 0), new(10, 10), new(10, 0), new(0, 10)];
        var r = PolygonCertificate.Certify(bowtie, Square(0, 0, 10));
        r.Provable.ShouldBeFalse();
        r.Reason!.ShouldContain("P1");
    }

    [Fact]
    public void PonovljeniVrh_Nedokazivo()
    {
        List<Point2> dup = [new(0, 0), new(10, 0), new(10, 0), new(10, 10), new(0, 10)];
        PolygonCertificate.IsSimple(dup).ShouldBeFalse();
    }

    [Fact]
    public void DodirNesusjednihBridova_Nedokazivo()
    {
        // Vrh (5, 0) dodiruje donji brid u unutarnjoj točki — nije jednostavan.
        List<Point2> touch = [new(0, 0), new(10, 0), new(10, 10), new(5, 0.0), new(0, 10)];
        PolygonCertificate.IsSimple(touch).ShouldBeFalse();
    }

    [Fact]
    public void Orijentacija_EgzaktnaKadFiltarNeOdlucuje()
    {
        var tiny = Math.ScaleB(1.0, -52); // ispod granice filtra → egzaktni put
        PolygonCertificate.Orient(new Point2(0, 0), new Point2(1, 1), new Point2(2, 2)).ShouldBe(0);
        PolygonCertificate.Orient(new Point2(0, 0), new Point2(1, 1), new Point2(2, 2 + (2 * tiny))).ShouldBe(1);
        PolygonCertificate.Orient(new Point2(0, 0), new Point2(1, 1 + tiny), new Point2(2, 2)).ShouldBe(-1);
    }
}
