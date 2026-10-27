using Inostvor.Cad;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Gornja traka CAD-a, alati DIST i AREA (čiste funkcije): mjere su u jedinicama crteža bez pretvorbe; zaokruživa se samo pri prikazu;
/// površina samo za zatvorene obrise (kružnica, puna elipsa, zatvorena polilinija), ostalo se odbija s razlogom.
/// </summary>
public sealed class CadInquiryTests
{
    private static CadPolyline Poly(bool closed, params (double X, double Y, double Bulge)[] v)
        => new(1, "0", [.. v.Select(p => new CadVertex(p.X, p.Y, p.Bulge))], closed);

    // ---- DIST ----

    [Fact]
    public void Udaljenost_Pitagora()
        => CadInquiry.Distance(0, 0, 3, 4).ShouldBe(5.0);

    [Theory]
    [InlineData("mm")]
    [InlineData("cm")]
    [InlineData("jed.")]
    public void Udaljenost_Tekst_UJedinicamaCrteza_BezSkaliranja(string unit)
        => CadInquiry.DistanceText(0, 0, 3, 4, unit).ShouldBe("DIST: 5 " + unit + " (ΔX 3, ΔY 4)");

    // ---- AREA: podržani obrisi ----

    [Fact]
    public void Povrsina_Kruznica()
    {
        CadInquiry.TryArea(new CadCircle(1, "0", new CadPoint(0, 0), 10), out var area, out _).ShouldBeTrue();
        area.ShouldBe(Math.PI * 100.0, 1e-9);
    }

    [Fact]
    public void Povrsina_PunaElipsa()
    {
        var e = new CadEllipse(1, "0", new CadPoint(0, 0), new CadPoint(10, 0), 0.5, 0, 2 * Math.PI);

        CadInquiry.TryArea(e, out var area, out _).ShouldBeTrue();
        area.ShouldBe(Math.PI * 10 * 5, 1e-9);
    }

    [Fact]
    public void Povrsina_ElipticniLuk_JeOtvorenObris()
    {
        var e = new CadEllipse(1, "0", new CadPoint(0, 0), new CadPoint(10, 0), 0.5, 0, Math.PI);

        CadInquiry.TryArea(e, out _, out var reason).ShouldBeFalse();
        reason.ShouldContain("otvoren");
    }

    [Fact]
    public void Povrsina_ZatvorenaPolilinija_Kvadrat_CCW()
    {
        var p = Poly(true, (0, 0, 0), (10, 0, 0), (10, 10, 0), (0, 10, 0));

        CadInquiry.TryArea(p, out var area, out _).ShouldBeTrue();
        area.ShouldBe(100.0, 1e-9);
    }

    [Fact]
    public void Povrsina_ZatvorenaPolilinija_Kvadrat_CW_IstiPredznak()
    {
        var p = Poly(true, (0, 10, 0), (10, 10, 0), (10, 0, 0), (0, 0, 0));

        CadInquiry.TryArea(p, out var area, out _).ShouldBeTrue();
        area.ShouldBe(100.0, 1e-9);
    }

    [Fact]
    public void Povrsina_Polilinija_ZaobljenjeIzvan_DodajeSegment()
    {
        // CCW kvadrat; bulge +1 na donjem bridu = poluluk ispod (izvan): 100 + π·5²/2
        var p = Poly(true, (0, 0, 1), (10, 0, 0), (10, 10, 0), (0, 10, 0));

        CadInquiry.TryArea(p, out var area, out _).ShouldBeTrue();
        area.ShouldBe(100.0 + (Math.PI * 25.0 / 2.0), 1e-9);
    }

    [Fact]
    public void Povrsina_Polilinija_ZaobljenjeUnutra_OduzimaSegment()
    {
        var p = Poly(true, (0, 0, -1), (10, 0, 0), (10, 10, 0), (0, 10, 0));

        CadInquiry.TryArea(p, out var area, out _).ShouldBeTrue();
        area.ShouldBe(100.0 - (Math.PI * 25.0 / 2.0), 1e-9);
    }

    [Fact]
    public void Povrsina_Polilinija_CW_PozitivanBulgeJeUnutra()
    {
        // CW kvadrat; donji brid ide (10,0)→(0,0) s bulge +1 (CCW luk iznad brida = u kvadrat)
        var p = Poly(true, (0, 10, 0), (10, 10, 0), (10, 0, 1), (0, 0, 0));

        CadInquiry.TryArea(p, out var area, out _).ShouldBeTrue();
        area.ShouldBe(100.0 - (Math.PI * 25.0 / 2.0), 1e-9);
    }

    // ---- AREA: odbijeni slučajevi ----

    [Fact]
    public void Povrsina_OtvoreniObrisi_Odbijeni_SRazlogom()
    {
        CadInquiry.TryArea(new CadLine(1, "0", new CadPoint(0, 0), new CadPoint(1, 1)), out _, out var line).ShouldBeFalse();
        CadInquiry.TryArea(new CadArc(1, "0", new CadPoint(0, 0), 5, 0, 90), out _, out var arc).ShouldBeFalse();
        CadInquiry.TryArea(Poly(false, (0, 0, 0), (1, 0, 0), (1, 1, 0)), out _, out var open).ShouldBeFalse();

        line.ShouldContain("otvoreni obris");
        arc.ShouldContain("otvoreni obris");
        open.ShouldContain("otvorena");
    }

    [Fact]
    public void Povrsina_ZatvorenaPolilinijaSManjeOdTriVrha_Odbijena()
    {
        CadInquiry.TryArea(Poly(true, (0, 0, 0), (1, 0, 0)), out _, out var reason).ShouldBeFalse();
        reason.ShouldContain("manje od 3");
    }

    // ---- AREA: tekst ----

    [Fact]
    public void PovrsinaTekst_Kruznica_UJedinicamaCrtezaNaDrugu()
    {
        var c = new CadCircle(5, "0", new CadPoint(0, 0), 10);

        CadInquiry.AreaText(c, "cm").ShouldBe("AREA: 314.159 cm² (CIRCLE #5)");
    }

    [Fact]
    public void PovrsinaTekst_Odbijeno_PocinjeSNijeMoguce()
    {
        var l = new CadLine(3, "0", new CadPoint(0, 0), new CadPoint(1, 1));

        CadInquiry.AreaText(l, "mm").ShouldStartWith("AREA: nije moguće — ");
    }
}
