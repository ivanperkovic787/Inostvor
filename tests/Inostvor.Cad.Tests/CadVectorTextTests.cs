using Inostvor.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Vector Text: ravna linija, okvir i tekst na krivulji, s lažnim izvorom obrisa (znak A = kvadrat 0.6 × 1, pomak 0.8).</summary>
public sealed class CadVectorTextTests
{
    private const double Tol = 1e-6;

    private sealed class FakeSource : ICadGlyphSource
    {
        public IReadOnlyList<string> Families { get; } = ["Fake"];

        public CadGlyphOutline? GetOutline(string family, char ch)
        {
            if (ch == 'A')
            {
                IReadOnlyList<CadPoint> square = [new(0, 0), new(0.6, 0), new(0.6, 1), new(0, 1), new(0, 0)];
                return new CadGlyphOutline([square], 0.8);
            }

            return ch == ' ' ? new CadGlyphOutline([], 0.4) : null;
        }
    }

    private static readonly FakeSource Source = new();
    private static readonly CadVectorTextStyle Style = new("Fake", 10);

    private static (double MinX, double MaxX, double MinY, double MaxY) Box(IEnumerable<IReadOnlyList<CadPoint>> contours)
    {
        var all = contours.SelectMany(c => c).ToList();
        return (all.Min(p => p.X), all.Max(p => p.X), all.Min(p => p.Y), all.Max(p => p.Y));
    }

    private static CadCurvePath Path(CadEntity entity)
    {
        CadCurvePath.TryCreate(entity, out var path).ShouldBeTrue();
        return path!;
    }

    [Fact]
    public void Ravna_linija_lijevo_poravnanje_daje_zatvorenu_konturu_na_sidru()
    {
        var r = CadVectorText.Straight(Source, "A", Style, new CadPoint(10, 20), CadTextAlignment.Left, 0);

        r.Success.ShouldBeTrue();
        var contour = r.Contours.ShouldHaveSingleItem();
        contour[0].ShouldBe(contour[^1]);
        var b = Box(r.Contours);
        b.MinX.ShouldBe(10, Tol);
        b.MaxX.ShouldBe(16, Tol);
        b.MinY.ShouldBe(20, Tol);
        b.MaxY.ShouldBe(30, Tol);
    }

    [Fact]
    public void Ravna_linija_sredina_i_desno_pomicu_tekst_za_ukupnu_sirinu()
    {
        Box(CadVectorText.Straight(Source, "AA", Style, default, CadTextAlignment.Middle, 0).Contours).MinX.ShouldBe(-8, Tol);
        Box(CadVectorText.Straight(Source, "AA", Style, default, CadTextAlignment.Right, 0).Contours).MinX.ShouldBe(-16, Tol);
    }

    [Fact]
    public void Ravna_linija_rotacija_90_stupnjeva()
    {
        var b = Box(CadVectorText.Straight(Source, "A", Style, new CadPoint(5, 5), CadTextAlignment.Left, 90).Contours);

        b.MinX.ShouldBe(-5, Tol);
        b.MaxX.ShouldBe(5, Tol);
        b.MinY.ShouldBe(5, Tol);
        b.MaxY.ShouldBe(11, Tol);
    }

    [Fact]
    public void Razmak_znakova_se_mnozi_s_pomakom()
    {
        var r = CadVectorText.Straight(Source, "AA", Style with { SpacingFactor = 2 }, default, CadTextAlignment.Left, 0);

        Box([r.Contours[1]]).MinX.ShouldBe(16, Tol);
    }

    [Fact]
    public void Razmak_kao_znak_pomice_a_ne_crta()
    {
        var r = CadVectorText.Straight(Source, "A A", Style, default, CadTextAlignment.Left, 0);

        r.Contours.Count.ShouldBe(2);
        Box([r.Contours[1]]).MinX.ShouldBe(12, Tol); // 8 + 4
    }

    [Fact]
    public void Nedostajuci_znak_prazan_tekst_i_neispravan_stil_su_odbijeni()
    {
        CadVectorText.Straight(Source, "AZ", Style, default, CadTextAlignment.Left, 0).Failure!.ShouldContain("Z");
        CadVectorText.Straight(Source, "", Style, default, CadTextAlignment.Left, 0).Success.ShouldBeFalse();
        CadVectorText.Straight(Source, "A", Style with { Height = 0 }, default, CadTextAlignment.Left, 0).Success.ShouldBeFalse();
        CadVectorText.Straight(Source, "A", Style with { Family = "" }, default, CadTextAlignment.Left, 0).Success.ShouldBeFalse();
    }

    [Fact]
    public void Okvir_uniformno_stane_i_poravnava()
    {
        var r = CadVectorText.InBox(Source, "A", Style, new CadPoint(100, 200), 100, 10, CadTextAlignment.Middle, stretch: false);

        r.Success.ShouldBeTrue();
        var b = Box(r.Contours);
        (b.MaxX - b.MinX).ShouldBe(6, Tol);
        b.MinX.ShouldBe(147, Tol); // 100 + (100 - 6) / 2
        b.MinY.ShouldBe(200, Tol);
        b.MaxY.ShouldBe(210, Tol);
    }

    [Fact]
    public void Okvir_stretch_ispunjava_sirinu_i_visinu()
    {
        var b = Box(CadVectorText.InBox(Source, "A", Style, new CadPoint(0, 0), 100, 10, CadTextAlignment.Left, stretch: true).Contours);

        b.MinX.ShouldBe(0, Tol);
        b.MaxX.ShouldBe(100, Tol);
        b.MaxY.ShouldBe(10, Tol);
    }

    [Fact]
    public void Okvir_nevaljane_dimenzije_su_odbijene()
    {
        CadVectorText.InBox(Source, "A", Style, default, 0, 10, CadTextAlignment.Left, false).Success.ShouldBeFalse();
        CadVectorText.InBox(Source, " ", Style, default, 10, 10, CadTextAlignment.Left, false).Success.ShouldBeFalse();
    }

    [Fact]
    public void Na_krivulji_iznad_dužine_znakovi_stoje_na_pravcu()
    {
        var path = Path(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(100, 0)));

        var r = CadVectorText.OnCurve(Source, "AA", Style, path, CadTextPlacement.Above, CadTextAlignment.Left, 2, otherSide: false, alignToCurve: true);

        r.Success.ShouldBeTrue();
        var first = Box([r.Contours[0]]);
        first.MinX.ShouldBe(0, Tol);
        first.MaxX.ShouldBe(6, Tol);
        first.MinY.ShouldBe(2, Tol);
        first.MaxY.ShouldBe(12, Tol);
        Box([r.Contours[1]]).MinX.ShouldBe(8, Tol);
    }

    [Fact]
    public void Na_krivulji_ispod_i_na_krivulji_mijenjaju_visinu()
    {
        var path = Path(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(100, 0)));

        var below = Box(CadVectorText.OnCurve(Source, "A", Style, path, CadTextPlacement.Below, CadTextAlignment.Left, 2, false, true).Contours);
        var on = Box(CadVectorText.OnCurve(Source, "A", Style, path, CadTextPlacement.On, CadTextAlignment.Left, 0, false, true).Contours);

        below.MinY.ShouldBe(-12, Tol);
        below.MaxY.ShouldBe(-2, Tol);
        on.MinY.ShouldBe(-5, Tol);
        on.MaxY.ShouldBe(5, Tol);
    }

    [Fact]
    public void Na_krivulji_druga_strana_okrece_tekst()
    {
        var path = Path(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(100, 0)));

        var b = Box(CadVectorText.OnCurve(Source, "A", Style, path, CadTextPlacement.Above, CadTextAlignment.Left, 0, otherSide: true, alignToCurve: true).Contours);

        b.MinX.ShouldBe(94, Tol);
        b.MaxX.ShouldBe(100, Tol);
        b.MinY.ShouldBe(-10, Tol);
        b.MaxY.ShouldBe(0, Tol);
    }

    [Fact]
    public void Na_krivulji_predugacak_tekst_je_odbijen()
    {
        var path = Path(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(10, 0)));

        var r = CadVectorText.OnCurve(Source, "AA", Style, path, CadTextPlacement.Above, CadTextAlignment.Left, 0, false, true);

        r.Success.ShouldBeFalse();
        r.Failure!.ShouldContain("dulji");
    }

    [Fact]
    public void Na_kruznici_ispod_krivulje_tekst_je_izvan_kruga()
    {
        var path = Path(new CadCircle(0, "0", new CadPoint(0, 0), 50));

        var r = CadVectorText.OnCurve(Source, "A", Style, path, CadTextPlacement.Below, CadTextAlignment.Middle, 0, false, true);

        r.Success.ShouldBeTrue();
        r.Contours.SelectMany(c => c).All(p =>
        {
            var radius = Math.Sqrt((p.X * p.X) + (p.Y * p.Y));
            return radius is > 49.9 and < 60.2;
        }).ShouldBeTrue();
    }

    [Fact]
    public void Na_kruznici_uspravno_ne_rotira_znakove()
    {
        var path = Path(new CadCircle(0, "0", new CadPoint(0, 0), 50));

        var b = Box(CadVectorText.OnCurve(Source, "A", Style, path, CadTextPlacement.Below, CadTextAlignment.Middle, 0, false, alignToCurve: false).Contours);

        (b.MaxX - b.MinX).ShouldBe(6, Tol);
        (b.MaxY - b.MinY).ShouldBe(10, Tol);
    }
}
