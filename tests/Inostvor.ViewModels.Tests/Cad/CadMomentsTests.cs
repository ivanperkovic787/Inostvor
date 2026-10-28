using Inostvor.Cad;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>MASSPROP: težište i momenti tromosti zatvorenih likova (granični integrali, Greenov teorem).</summary>
public sealed class CadMomentsTests
{
    private const double Tol = 1e-6;

    private static MassProps Props(Mom m)
    {
        MassProps.TryFrom(m, out var p).ShouldBeTrue();
        return p;
    }

    private static CadPolyline Rect(bool clockwise)
    {
        var vertices = new List<CadVertex> { new(0, 0, 0), new(10, 0, 0), new(10, 20, 0), new(0, 20, 0) };
        if (clockwise)
        {
            vertices.Reverse();
        }

        return new CadPolyline(1, "0", vertices, true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // obilazak u smjeru kazaljke daje iste vrijednosti (površina po apsolutnom iznosu)
    public void Pravokutnik_10x20(bool clockwise)
    {
        CadMoments.TryOf(Rect(clockwise), out var m, out _).ShouldBeTrue();
        var p = Props(m);

        p.Area.ShouldBe(200.0, Tol);
        p.Perimeter.ShouldBe(60.0, Tol);
        p.Cx.ShouldBe(5.0, Tol);
        p.Cy.ShouldBe(10.0, Tol);
        p.IxxO.ShouldBe(10.0 * 8000.0 / 3.0, 1e-5);
        p.IyyO.ShouldBe(20.0 * 1000.0 / 3.0, 1e-5);
        p.IxyO.ShouldBe(10000.0, 1e-5);
        p.IxxC.ShouldBe(10.0 * 8000.0 / 12.0, 1e-5);
        p.IyyC.ShouldBe(20.0 * 1000.0 / 12.0, 1e-5);
        p.IxyC.ShouldBe(0.0, 1e-5);
        p.I1.ShouldBe(p.IxxC, 1e-5);
        p.I2.ShouldBe(p.IyyC, 1e-5);
    }

    [Fact]
    public void Kruznica_PiRNaCetvrtiPoDva()
    {
        CadMoments.TryOf(new CadCircle(1, "0", new CadPoint(100, 50), 10), out var m, out _).ShouldBeTrue();
        var p = Props(m);

        p.Area.ShouldBe(Math.PI * 100.0, Tol);
        p.Perimeter.ShouldBe(2.0 * Math.PI * 10.0, Tol);
        p.Cx.ShouldBe(100.0, Tol);
        p.Cy.ShouldBe(50.0, Tol);
        p.IxxC.ShouldBe(Math.PI * 10000.0 / 4.0, 1e-4);
        p.IyyC.ShouldBe(Math.PI * 10000.0 / 4.0, 1e-4);
        p.RxC.ShouldBe(5.0, 1e-6);
    }

    [Fact]
    public void Polukrug_IzLukaIDuzine_TezisteIMoment()
    {
        // Gornji polukrug polumjera 10 s ravnim rubom na osi X: Cy = 4r / 3π, Ix (oko ishodišta) = π r⁴ / 8.
        CadEntity[] chain = [new CadArc(1, "0", new CadPoint(0, 0), 10, 0, 180), new CadLine(2, "0", new CadPoint(10, 0), new CadPoint(-10, 0))];

        CadInquiry.TryChainArea(chain, out _, out var m, out _).ShouldBeTrue();
        var p = Props(m);

        p.Area.ShouldBe(Math.PI * 50.0, Tol);
        p.Cx.ShouldBe(0.0, Tol);
        p.Cy.ShouldBe(4.0 * 10.0 / (3.0 * Math.PI), Tol);
        p.IxxO.ShouldBe(Math.PI * 10000.0 / 8.0, 1e-4);
    }

    [Fact]
    public void ZatvorenaPolilinijaSLukom_PovrsinaJePravokutnikPlusPolukrug()
    {
        // Pravokutnik 20×10 s polukružnim ispupčenjem (bulge 1) na donjem rubu, izvan lika.
        var poly = new CadPolyline(1, "0", [new CadVertex(0, 0, 1), new CadVertex(20, 0, 0), new CadVertex(20, 10, 0), new CadVertex(0, 10, 0)], true);

        CadMoments.TryOf(poly, out var m, out _).ShouldBeTrue();

        Props(m).Area.ShouldBe(200.0 + (Math.PI * 50.0), 1e-5);
        CadInquiry.TryArea(poly, out var shoelace, out _).ShouldBeTrue();
        Props(m).Area.ShouldBe(shoelace, 1e-5); // isti rezultat kao postojeći izračun površine
    }

    [Fact]
    public void Cijev_100x80_MomentOtporaPresjeka()
    {
        // Cijev vanjskog promjera 100 i unutarnjeg 80 (kružnice) — Wx = Wy = π (D⁴ − d⁴) / (32 D).
        CadCircle outer = new(1, "0", new CadPoint(0, 0), 50);
        CadCircle inner = new(2, "0", new CadPoint(0, 0), 40);
        CadMoments.TryOf(outer, out var mo, out _).ShouldBeTrue();
        CadMoments.TryOf(inner, out var mi, out _).ShouldBeTrue();

        CadMoments.TrySection([(mo, outer.Bounds), (mi, inner.Bounds)], out var section, out var box, out var holes, out _).ShouldBeTrue();
        MassProps.TryFrom(section, box, out var p).ShouldBeTrue();

        holes.ShouldBe(1);
        p.Area.ShouldBe(Math.PI * (2500.0 - 1600.0), 1e-6);
        var w = Math.PI * (Math.Pow(100.0, 4) - Math.Pow(80.0, 4)) / (32.0 * 100.0);
        p.Wx.ShouldBe(w, 1e-3);
        p.Wy.ShouldBe(w, 1e-3);
    }

    [Fact]
    public void Presjek_RupaIzvanVanjske_JeGreska()
    {
        CadCircle big = new(1, "0", new CadPoint(0, 0), 50);
        CadCircle away = new(2, "0", new CadPoint(200, 0), 5);
        CadMoments.TryOf(big, out var mb, out _).ShouldBeTrue();
        CadMoments.TryOf(away, out var ma, out _).ShouldBeTrue();

        CadMoments.TrySection([(mb, big.Bounds), (ma, away.Bounds)], out _, out _, out _, out var reason).ShouldBeFalse();

        reason.ShouldContain("nije unutar vanjske");
    }

    [Fact]
    public void PravokutnikBezRupe_WxJeBhNaKvadratPoSest()
    {
        CadMoments.TryOf(Rect(false), out var m, out _).ShouldBeTrue();
        var box = new CadBounds(0, 0, 10, 20);

        MassProps.TryFrom(m, box, out var p).ShouldBeTrue();

        p.Wx.ShouldBe(10.0 * 400.0 / 6.0, 1e-5); // b·h²/6
        p.Wy.ShouldBe(20.0 * 100.0 / 6.0, 1e-5); // h·b²/6
    }
}
