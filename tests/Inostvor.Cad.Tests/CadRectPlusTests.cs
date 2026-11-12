using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>RECT+: pravokutnik s obradom kutova, osima i rotacijom oko točke umetanja.</summary>
public sealed class CadRectPlusTests
{
    private const double Tol = 1e-9;

    private static CadRectPlusResult Build(CadPoint at, CadRectPlusSettings s)
        => CadRectPlus.Build("0", "AXIS", at, s).ShouldNotBeNull();

    private static (double MinX, double MinY, double MaxX, double MaxY) Box(CadPolyline p)
        => (p.Vertices.Min(v => v.X), p.Vertices.Min(v => v.Y), p.Vertices.Max(v => v.X), p.Vertices.Max(v => v.Y));

    [Fact]
    public void Bez_obrade_je_cetiri_vrha_sa_sredistem_u_tocki_umetanja()
    {
        var r = Build(new CadPoint(10, 20), new CadRectPlusSettings(100, 50));

        r.Contour.Vertices.Count.ShouldBe(4);
        r.Contour.Closed.ShouldBeTrue();
        var b = Box(r.Contour);
        b.MinX.ShouldBe(-40, Tol);
        b.MaxX.ShouldBe(60, Tol);
        b.MinY.ShouldBe(-5, Tol);
        b.MaxY.ShouldBe(45, Tol);
        r.Axes.ShouldBeEmpty();
    }

    [Fact]
    public void Hvatiste_donji_lijevi_kut_postavlja_taj_kut_na_tocku_umetanja()
    {
        var r = Build(new CadPoint(10, 20), new CadRectPlusSettings(100, 50, Anchor: CadRectAnchor.BottomLeft));

        var b = Box(r.Contour);
        b.MinX.ShouldBe(10, Tol);
        b.MinY.ShouldBe(20, Tol);
        b.MaxX.ShouldBe(110, Tol);
        b.MaxY.ShouldBe(70, Tol);
    }

    [Theory]
    [InlineData(CadRectAnchor.TopRight, -100, -50, 0, 0)]
    [InlineData(CadRectAnchor.Top, -50, -50, 50, 0)]
    [InlineData(CadRectAnchor.Right, -100, -25, 0, 25)]
    public void Hvatiste_postavlja_odabranu_tocku_na_ishodiste(CadRectAnchor anchor, double minX, double minY, double maxX, double maxY)
    {
        var r = Build(new CadPoint(0, 0), new CadRectPlusSettings(100, 50, Anchor: anchor));

        var b = Box(r.Contour);
        b.MinX.ShouldBe(minX, Tol);
        b.MinY.ShouldBe(minY, Tol);
        b.MaxX.ShouldBe(maxX, Tol);
        b.MaxY.ShouldBe(maxY, Tol);
    }

    [Fact]
    public void Rotacija_90_stupnjeva_oko_hvatista_zakrece_pravokutnik_oko_tocke_umetanja()
    {
        var r = Build(new CadPoint(0, 0), new CadRectPlusSettings(100, 50, RotationDegrees: 90, Anchor: CadRectAnchor.BottomLeft));

        // Donji lijevi kut ostaje u ishodištu; širina (100) ide uz +Y, visina (50) uz −X.
        var b = Box(r.Contour);
        b.MinX.ShouldBe(-50, Tol);
        b.MaxX.ShouldBe(0, Tol);
        b.MinY.ShouldBe(0, Tol);
        b.MaxY.ShouldBe(100, Tol);
    }

    [Fact]
    public void Zaobljenje_daje_osam_vrhova_s_lukovima()
    {
        var r = Build(new CadPoint(0, 0), new CadRectPlusSettings(100, 50, CadRectCornerMode.Fillet, Fillet: 5));

        r.Contour.Vertices.Count.ShouldBe(8);
        r.Contour.Vertices.Count(v => Math.Abs(v.Bulge) > 1e-6).ShouldBe(4);
    }

    [Fact]
    public void Ukosenje_A_i_B_daje_osam_vrhova_bez_lukova()
    {
        var r = Build(new CadPoint(0, 0), new CadRectPlusSettings(100, 50, CadRectCornerMode.Chamfer, ChamferA: 10, ChamferB: 5));

        r.Contour.Vertices.Count.ShouldBe(8);
        r.Contour.Vertices.ShouldAllBe(v => Math.Abs(v.Bulge) < 1e-12);
        // Prvi vrh: donji rub, A udesno od donjeg lijevog kuta (−50, −25).
        r.Contour.Vertices[0].X.ShouldBe(-40, Tol);
        r.Contour.Vertices[0].Y.ShouldBe(-25, Tol);
    }

    [Fact]
    public void Prevelika_obrada_kutova_ili_nevaljane_dimenzije_vracaju_null()
    {
        CadRectPlus.Build("0", "AXIS", new CadPoint(0, 0), new CadRectPlusSettings(100, 50, CadRectCornerMode.Fillet, Fillet: 30)).ShouldBeNull();
        CadRectPlus.Build("0", "AXIS", new CadPoint(0, 0), new CadRectPlusSettings(100, 50, CadRectCornerMode.Chamfer, ChamferA: 60, ChamferB: 5)).ShouldBeNull();
        CadRectPlus.Build("0", "AXIS", new CadPoint(0, 0), new CadRectPlusSettings(100, 50, CadRectCornerMode.Chamfer, ChamferA: 0, ChamferB: 5)).ShouldBeNull();
        CadRectPlus.Build("0", "AXIS", new CadPoint(0, 0), new CadRectPlusSettings(0, 50)).ShouldBeNull();
        CadRectPlus.Build("0", "AXIS", new CadPoint(0, 0), new CadRectPlusSettings(100, 50, Overshoot: -1)).ShouldBeNull();
    }

    [Fact]
    public void Osi_prolaze_kroz_srediste_s_produzetkom_i_idu_na_sloj_osi()
    {
        var r = Build(new CadPoint(0, 0), new CadRectPlusSettings(100, 50, HorizontalAxis: true, VerticalAxis: true, Overshoot: 5));

        // Svaka os = dva kraka iz težišta (da je križić u težištu uvijek jednak).
        r.Axes.Count.ShouldBe(4);
        r.Axes.ShouldAllBe(a => a.Layer == "AXIS");
        r.Axes.ShouldAllBe(a => Math.Abs(a.Start.X) < Tol && Math.Abs(a.Start.Y) < Tol);
        r.Axes[0].End.X.ShouldBe(55, Tol);
        r.Axes[1].End.X.ShouldBe(-55, Tol);
        r.Axes[2].End.Y.ShouldBe(30, Tol);
        r.Axes[3].End.Y.ShouldBe(-30, Tol);
    }

    [Fact]
    public void Produzetak_u_postocima_je_relativan_prema_kracoj_dimenziji()
    {
        // 10 % od kraće dimenzije (50) = 5: krakovi sežu do 50 + 5 i 25 + 5.
        var r = Build(new CadPoint(0, 0), new CadRectPlusSettings(100, 50, HorizontalAxis: true, VerticalAxis: true, Overshoot: 10, OvershootIsPercent: true));

        r.Axes[0].End.X.ShouldBe(55, Tol);
        r.Axes[2].End.Y.ShouldBe(30, Tol);
    }

    [Fact]
    public void Samo_trazena_os_nastaje()
    {
        Build(new CadPoint(0, 0), new CadRectPlusSettings(100, 50, HorizontalAxis: true)).Axes.Count.ShouldBe(2);
        Build(new CadPoint(0, 0), new CadRectPlusSettings(100, 50, VerticalAxis: true)).Axes.Count.ShouldBe(2);
    }

    [Fact]
    public void Osi_se_zakrecu_s_pravokutnikom_oko_hvatista()
    {
        var r = Build(new CadPoint(0, 0), new CadRectPlusSettings(100, 50, HorizontalAxis: true, RotationDegrees: 90, Anchor: CadRectAnchor.BottomLeft));

        // Središte je (−25, 50); vodoravna os postaje okomita (x = −25).
        r.Axes.Count.ShouldBe(2);
        r.Axes.ShouldAllBe(a => Math.Abs(a.Start.X + 25) < Tol && Math.Abs(a.Start.Y - 50) < Tol && Math.Abs(a.End.X + 25) < Tol);
        r.Axes[0].End.Y.ShouldBe(100, Tol);
        r.Axes[1].End.Y.ShouldBe(0, Tol);
    }

    [Fact]
    public void Kut_ukosenja_i_duljina_B_su_medusobno_konzistentni()
    {
        CadRectPlus.ChamferAngleDegrees(1, 1).ShouldBe(45, 1e-9);
        CadRectPlus.ChamferBFromAngle(2, 45).ShouldNotBeNull().ShouldBe(2, 1e-9);
        CadRectPlus.ChamferBFromAngle(2, 90).ShouldBeNull();
        CadRectPlus.ChamferBFromAngle(0, 45).ShouldBeNull();
    }
}
