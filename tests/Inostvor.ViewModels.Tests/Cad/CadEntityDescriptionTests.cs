using Inostvor.Cad;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// E2: tekst koordinata pokazivača i svojstava LINE/CIRCLE/ARC-a. Mjere su u jedinicama crteža (oznaka dolazi izvana), kutovi u stupnjevima,
/// zaokruženo na tri decimale. Jednaki početni i završni kut luka označeni su kao dogovor („puni krug"), a ne kao podatak iz datoteke.
/// </summary>
public sealed class CadEntityDescriptionTests
{
    [Theory]
    [InlineData(12.5, 7.25, "cm", "X 12.5  Y 7.25 cm")]
    [InlineData(-3.0, 0.0, "mm", "X -3  Y 0 mm")]
    [InlineData(1.23456, -0.0004, "jed.", "X 1.235  Y 0 jed.")] // tri decimale; „-0" se ne prikazuje
    [InlineData(100.0, 0.001, "in", "X 100  Y 0.001 in")]
    public void Koordinate_UJedinicamaCrteza_TriDecimaleBezNepotrebnihNula(double x, double y, string unit, string expected)
        => CadEntityDescription.Cursor(x, y, unit).ShouldBe(expected);

    [Fact]
    public void Duzina_PocetnaZavrsnaTockaIDuljina()
    {
        var line = new CadLine(1, "0", new CadPoint(0, 0), new CadPoint(3, 4));

        CadEntityDescription.Describe(line, "mm").ShouldBe("od (0, 0) do (3, 4) · duljina 5 mm");
    }

    [Fact]
    public void Duzina_NegativneKoordinateIDecimale_DuljinaPoPitagori()
    {
        var line = new CadLine(1, "0", new CadPoint(-1.5, 2), new CadPoint(2.5, -1)); // dx=4, dy=-3

        CadEntityDescription.Describe(line, "in").ShouldBe("od (-1.5, 2) do (2.5, -1) · duljina 5 in");
    }

    [Fact]
    public void Kruznica_SredisteIPolumjer()
    {
        var circle = new CadCircle(1, "0", new CadPoint(10, 20.125), 5.5);

        CadEntityDescription.Describe(circle, "cm").ShouldBe("središte (10, 20.125) · polumjer 5.5 cm");
    }

    [Fact]
    public void Luk_SredisteIPolumjerPocetniZavrsniKutIRaspon()
    {
        var arc = new CadArc(1, "0", new CadPoint(0, 0), 10, 30, 120);

        CadEntityDescription.Describe(arc, "mm").ShouldBe("središte (0, 0) · polumjer 10 mm · kut 30° → 120° · raspon 90°");
    }

    [Fact]
    public void Luk_PrekoNule_RasponSeRacunaCCW()
    {
        var arc = new CadArc(1, "0", new CadPoint(5, 5), 2, 270, 90);

        CadEntityDescription.Describe(arc, "mm").ShouldBe("središte (5, 5) · polumjer 2 mm · kut 270° → 90° · raspon 180°");
    }

    [Fact]
    public void Luk_JednakiKutovi_ModelGaTretiraKaoPuniKrug_AliJeToIzrijekomNaznaceno()
    {
        var arc = new CadArc(1, "0", new CadPoint(0, 0), 10, 90, 90);

        var text = CadEntityDescription.Describe(arc, "mm");

        text.ShouldContain("kut 90° → 90°");
        text.ShouldContain("raspon 360°");
        text.ShouldContain("jednaki kutovi: tretira se kao puni krug");
        CadEntityDescription.IsEqualAngles(arc).ShouldBeTrue();
    }

    [Fact]
    public void Luk_GotovoPuniAliNeJednakiKutovi_NemaNapomeneIRasponNijeAutomatski360()
    {
        var arc = new CadArc(1, "0", new CadPoint(0, 0), 10, 0, 359.5);

        var text = CadEntityDescription.Describe(arc, "mm");

        text.ShouldContain("raspon 359.5°");
        text.ShouldNotContain("puni krug");
        CadEntityDescription.IsEqualAngles(arc).ShouldBeFalse();
    }

    [Fact]
    public void Luk_NiNaJedanNacinNeIzmisljaPuniKrugZaRazlicitKutove()
    {
        var arc = new CadArc(1, "0", new CadPoint(0, 0), 10, 10, 20);

        CadEntityDescription.Describe(arc, "mm").ShouldContain("raspon 10°");
        CadEntityDescription.IsEqualAngles(arc).ShouldBeFalse();
    }

    [Fact]
    public void OstaliTipovi_ZasadBezSvojstava()
    {
        var polyline = new CadPolyline(1, "0", [new CadVertex(0, 0, 0), new CadVertex(10, 0, 0)], false);

        CadEntityDescription.Describe(polyline, "mm").ShouldBeEmpty();
    }

    [Theory]
    [InlineData("mm")]
    [InlineData("cm")]
    [InlineData("m")]
    [InlineData("in")]
    [InlineData("ft")]
    [InlineData("jed.")]
    public void OznakaJedinice_UvijekDolaziIzvana_BezPretvorbeBrojeva(string unit)
    {
        var line = new CadLine(1, "0", new CadPoint(0, 0), new CadPoint(30, 40));

        var text = CadEntityDescription.Describe(line, unit);

        text.ShouldEndWith("duljina 50 " + unit); // isti broj za svaku jedinicu: nema skaliranja
    }
}
