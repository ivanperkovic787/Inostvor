using Inostvor.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>SNAP rešetka i POLAR ograničenje (čista matematika) te jednakost postavki za Undo/Redo.</summary>
public sealed class CadDrawingAidsTests
{
    private const double Tol = 1e-9;

    [Theory]
    [InlineData(12, 13, 10, 15)]
    [InlineData(2.4, 2.6, 0, 5)]
    [InlineData(-12, -13, -10, -15)]
    public void SnapToGrid_zaokruzuje_na_cvor_rasterskog_razmaka_5(double x, double y, double ex, double ey)
    {
        var p = CadDrawingAids.SnapToGrid(new CadPoint(x, y), 0, 0, 5, 5, 0);

        p.X.ShouldBe(ex, Tol);
        p.Y.ShouldBe(ey, Tol);
    }

    [Fact]
    public void SnapToGrid_koristi_bazu_i_razlicit_razmak_po_osima()
    {
        var p = CadDrawingAids.SnapToGrid(new CadPoint(17, 31), 3, 1, 4, 8, 0);

        p.X.ShouldBe(19, Tol); // 3 + 4*4
        p.Y.ShouldBe(33, Tol); // 1 + 8*4
    }

    [Fact]
    public void SnapToGrid_rotirana_resetka_za_45_stupnjeva()
    {
        var p = CadDrawingAids.SnapToGrid(new CadPoint(7.1, 7.0), 0, 0, 10, 10, 45);

        // Čvor rotirane rešetke: 10*cos45 = 7.0711 na obje osi.
        p.X.ShouldBe(10 * Math.Cos(Math.PI / 4), 1e-9);
        p.Y.ShouldBe(10 * Math.Sin(Math.PI / 4), 1e-9);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    public void SnapToGrid_neispravan_razmak_ne_mijenja_tocku(double spacing)
    {
        var p = new CadPoint(1.234, 5.678);

        CadDrawingAids.SnapToGrid(p, 0, 0, spacing, 10, 0).ShouldBe(p);
    }

    [Fact]
    public void Polar_90_stupnjeva_projicira_blizu_osi()
    {
        var r = CadDrawingAids.ConstrainPolar(new CadPoint(0, 0), new CadPoint(100, 3), 90, [], 0, out var angle);

        r.ShouldNotBeNull();
        r.Value.X.ShouldBe(100, 0.1);
        r.Value.Y.ShouldBe(0, Tol);
        angle.ShouldBe(0, Tol);
    }

    [Fact]
    public void Polar_izvan_tolerancije_ne_hvata()
    {
        CadDrawingAids.ConstrainPolar(new CadPoint(0, 0), new CadPoint(100, 20), 90, [], 0, out var angle).ShouldBeNull();
        double.IsNaN(angle).ShouldBeTrue();
    }

    [Fact]
    public void Polar_dodatni_kut_hvata_i_kad_prirast_ne_pogadja()
    {
        var r = CadDrawingAids.ConstrainPolar(new CadPoint(0, 0), new CadPoint(100, 57), 90, [30.0], 0, out var angle);

        r.ShouldNotBeNull();
        angle.ShouldBe(30, Tol);
        Math.Atan2(r.Value.Y, r.Value.X).ShouldBe(30 * Math.PI / 180, 1e-9);
    }

    [Fact]
    public void Polar_snap_udaljenost_zaokruzuje_na_visekratnik()
    {
        var r = CadDrawingAids.ConstrainPolar(new CadPoint(10, 10), new CadPoint(10, 47), 90, [], 10, out var angle);

        r.ShouldNotBeNull();
        angle.ShouldBe(90, Tol);
        r.Value.X.ShouldBe(10, Tol);
        r.Value.Y.ShouldBe(50, Tol); // udaljenost 37 -> 40
    }

    [Fact]
    public void Polar_prolazi_kroz_nulu_stupnjeva_kad_je_pokazivac_malo_ispod_osi()
    {
        var r = CadDrawingAids.ConstrainPolar(new CadPoint(0, 0), new CadPoint(100, -2), 45, [], 0, out var angle);

        r.ShouldNotBeNull();
        angle.ShouldBe(0, Tol);
        r.Value.Y.ShouldBe(0, Tol);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(181)]
    [InlineData(double.NaN)]
    public void Polar_neispravan_prirast_ne_hvata(double increment)
    {
        CadDrawingAids.ConstrainPolar(new CadPoint(0, 0), new CadPoint(100, 0), increment, [], 0, out _).ShouldBeNull();
    }

    [Fact]
    public void Polar_pokazivac_na_polazistu_ne_hvata()
    {
        CadDrawingAids.ConstrainPolar(new CadPoint(5, 5), new CadPoint(5, 5), 90, [], 0, out _).ShouldBeNull();
    }

    [Fact]
    public void Normalize_vraca_kut_u_0_360()
    {
        CadDrawingAids.Normalize(-90).ShouldBe(270, Tol);
        CadDrawingAids.Normalize(450).ShouldBe(90, Tol);
        CadDrawingAids.Normalize(360).ShouldBe(0, Tol);
    }

    [Fact]
    public void ViewSettings_jednakost_uzima_u_obzir_dodatne_kutove_i_razmake()
    {
        List<double> two = [30.0, 45.0];
        List<double> twoAgain = [30.0, 45.0];
        List<double> one = [30.0];
        var a = new CadViewSettings(true, true, false, false, false, CadSnapKinds.Endpoint, PolarAdditionalAngles: two);
        var same = new CadViewSettings(true, true, false, false, false, CadSnapKinds.Endpoint, PolarAdditionalAngles: twoAgain);

        a.ShouldBe(same);
        a.GetHashCode().ShouldBe(same.GetHashCode());
        (a with { PolarAdditionalAngles = one }).ShouldNotBe(a);
        (a with { SnapX = 5 }).ShouldNotBe(a);
        (a with { Snap = true }).ShouldNotBe(a);
        new CadViewSettings(true, true, false, false, false, CadSnapKinds.Endpoint).ShouldBe(
            new CadViewSettings(true, true, false, false, false, CadSnapKinds.Endpoint, PolarAdditionalAngles: []));
    }
}
