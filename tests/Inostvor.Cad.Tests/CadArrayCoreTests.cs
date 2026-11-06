using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>ARRAY (pravokutni, polarni, po putanji), ALIGN, DONUT i put po krivulji (DIVIDE/MEASURE): čista geometrija.</summary>
public sealed class CadArrayCoreTests
{
    private const double Tol = 1e-6;

    private static CadLine Unit() => new(1, "0", new CadPoint(0, 0), new CadPoint(10, 0));

    private static CadCurvePath PathOf(CadEntity entity)
    {
        CadCurvePath.TryCreate(entity, out var path).ShouldBeTrue();
        return path!;
    }

    // ---- put po krivulji ------------------------------------------------------------------------------------------------

    [Fact]
    public void Put_dužina_duljina_i_tocka()
    {
        var path = PathOf(new CadLine(1, "0", new CadPoint(0, 0), new CadPoint(30, 40)));

        path.Length.ShouldBe(50, Tol);
        var mid = path.At(25);
        mid.Point.X.ShouldBe(15, Tol);
        mid.Point.Y.ShouldBe(20, Tol);
        mid.TangentRadians.ShouldBe(Math.Atan2(40, 30), Tol);
    }

    [Fact]
    public void Put_kruznica_je_zatvorena_pocinje_na_nula_stupnjeva()
    {
        var path = PathOf(new CadCircle(1, "0", new CadPoint(5, 5), 10));

        path.Closed.ShouldBeTrue();
        path.Length.ShouldBe(2 * Math.PI * 10, Tol);
        path.At(0).Point.X.ShouldBe(15, Tol);
        path.At(0).Point.Y.ShouldBe(5, Tol);
    }

    [Fact]
    public void Put_polilinija_s_lukom_ima_tocnu_duljinu()
    {
        // Polukrug radijusa 10 (bulge 1) + dužina 20 natrag.
        var poly = new CadPolyline(1, "0", [new CadVertex(0, 0, 1), new CadVertex(20, 0, 0), new CadVertex(20, 20, 0)], false);

        var path = PathOf(poly);

        path.Length.ShouldBe((Math.PI * 10) + 20, Tol);
        path.At(Math.PI * 10).Point.X.ShouldBe(20, Tol);
    }

    [Fact]
    public void Put_polilinija_s_negativnim_bulgeom_ide_u_smjeru_kazaljke()
    {
        var poly = new CadPolyline(1, "0", [new CadVertex(0, 0, -1), new CadVertex(20, 0, 0)], false);

        var path = PathOf(poly);
        var mid = path.At(Math.PI * 5);

        path.Length.ShouldBe(Math.PI * 10, Tol);
        mid.Point.X.ShouldBe(10, Tol);
        mid.Point.Y.ShouldBe(10, Tol); // negativan bulge = luk iznad tetive od (0,0) prema (20,0)
    }

    [Fact]
    public void Put_tocka_nije_podrzana()
        => CadCurvePath.TryCreate(new CadPointMark(1, "0", new CadPoint(0, 0)), out _).ShouldBeFalse();

    [Fact]
    public void Divide_otvorena_krivulja_daje_n_minus_1_tocaka()
    {
        var points = PathOf(new CadLine(1, "0", new CadPoint(0, 0), new CadPoint(100, 0))).Divide(4);

        points.Select(p => p.Point.X).ShouldBe([25.0, 50.0, 75.0], Tol);
    }

    [Fact]
    public void Divide_zatvorena_krivulja_daje_n_tocaka_od_pocetka()
    {
        var points = PathOf(new CadCircle(1, "0", new CadPoint(0, 0), 10)).Divide(4);

        points.Count.ShouldBe(4);
        points[0].Point.X.ShouldBe(10, Tol);
        points[1].Point.Y.ShouldBe(10, Tol);
    }

    [Fact]
    public void Measure_postavlja_tocke_na_d_2d_i_ne_na_sam_kraj()
    {
        var points = PathOf(new CadLine(1, "0", new CadPoint(0, 0), new CadPoint(100, 0))).Measure(25);

        points.Select(p => p.Point.X).ShouldBe([25.0, 50.0, 75.0], Tol); // 100 je kraj i ne postavlja se
    }

    [Fact]
    public void Measure_od_kraja_krece_s_drugog_kraja()
    {
        var points = PathOf(new CadLine(1, "0", new CadPoint(0, 0), new CadPoint(100, 0))).Measure(30, fromEnd: true);

        points.Select(p => p.Point.X).ShouldBe([70.0, 40.0, 10.0], Tol);
    }

    // ---- ARRAY ----------------------------------------------------------------------------------------------------------

    [Fact]
    public void Pravokutni_niz_ima_r_puta_c_minus_1_kopija_na_ispravnim_mjestima()
    {
        var result = CadArrayOps.Rectangular([Unit()], rows: 2, columns: 3, rowSpacing: 5, columnSpacing: 20);

        result.Success.ShouldBeTrue();
        result.Items.Count.ShouldBe(5);
        result.Items.OfType<CadLine>().Select(l => (l.Start.X, l.Start.Y)).OrderBy(t => t.Y).ThenBy(t => t.X)
            .ShouldBe([(20.0, 0.0), (40.0, 0.0), (0.0, 5.0), (20.0, 5.0), (40.0, 5.0)]);
        result.Items.All(e => e.Id == 0).ShouldBeTrue();
    }

    [Fact]
    public void Pravokutni_niz_negativni_razmak_ide_u_suprotnom_smjeru()
    {
        var result = CadArrayOps.Rectangular([Unit()], 1, 3, 0, -15);

        result.Items.OfType<CadLine>().Select(l => l.Start.X).OrderBy(x => x).ShouldBe([-30.0, -15.0]);
    }

    [Fact]
    public void Pravokutni_niz_odbija_nula_redaka_i_preveliki_broj()
    {
        CadArrayOps.Rectangular([Unit()], 0, 3, 1, 1).Success.ShouldBeFalse();
        CadArrayOps.Rectangular([Unit()], 1000, 1000, 1, 1).Success.ShouldBeFalse();
    }

    [Fact]
    public void Polarni_niz_puni_krug_6_stavki_zakrece_stavke()
    {
        var circle = new CadCircle(1, "0", new CadPoint(10, 0), 2);

        var result = CadArrayOps.Polar([circle], new CadPoint(0, 0), new CadPoint(10, 0), 4, 360, rotateItems: true);

        result.Success.ShouldBeTrue();
        result.Items.OfType<CadCircle>().Select(c => (Math.Round(c.Center.X, 6), Math.Round(c.Center.Y, 6)))
            .ShouldBe([(0.0, 10.0), (-10.0, 0.0), (0.0, -10.0)]);
    }

    [Fact]
    public void Polarni_niz_bez_zakretanja_zadrzava_orijentaciju_stavke()
    {
        var line = new CadLine(1, "0", new CadPoint(10, 0), new CadPoint(14, 0)); // horizontalna dužina
        var result = CadArrayOps.Polar([line], new CadPoint(0, 0), new CadPoint(10, 0), 4, 360, rotateItems: false);

        foreach (var l in result.Items.OfType<CadLine>())
        {
            (l.End.Y - l.Start.Y).ShouldBe(0, Tol);
            (l.End.X - l.Start.X).ShouldBe(4, Tol);
        }
    }

    [Fact]
    public void Polarni_niz_djelomicni_kut_korak_je_raspon_kroz_n_minus_1()
    {
        var p = new CadPointMark(1, "0", new CadPoint(10, 0));

        var result = CadArrayOps.Polar([p], new CadPoint(0, 0), new CadPoint(10, 0), 3, 90, true);

        var marks = result.Items.OfType<CadPointMark>().OrderBy(m => Math.Atan2(m.Position.Y, m.Position.X)).ToList();
        Math.Atan2(marks[0].Position.Y, marks[0].Position.X).ShouldBe(Math.PI / 4, Tol);
        Math.Atan2(marks[1].Position.Y, marks[1].Position.X).ShouldBe(Math.PI / 2, Tol);
    }

    [Fact]
    public void Polarni_niz_negativni_kut_ide_u_smjeru_kazaljke()
    {
        var p = new CadPointMark(1, "0", new CadPoint(10, 0));

        var result = CadArrayOps.Polar([p], new CadPoint(0, 0), new CadPoint(10, 0), 2, -180, true);

        var mark = result.Items.OfType<CadPointMark>().Single();
        mark.Position.X.ShouldBe(-10, Tol);
        mark.Position.Y.ShouldBe(0, 1e-6);
    }

    [Fact]
    public void Polarni_niz_reci_dodaju_koncentricne_kopije_radijalno()
    {
        var p = new CadPointMark(1, "0", new CadPoint(10, 0));

        var result = CadArrayOps.Polar([p], new CadPoint(0, 0), new CadPoint(10, 0), 2, 360, true, rows: 2, rowSpacing: 5);

        result.Items.Count.ShouldBe(3); // 2 stavke × 2 reda − izvornik
        result.Items.OfType<CadPointMark>().Any(m => Math.Abs(m.Position.X - 15) < Tol && Math.Abs(m.Position.Y) < Tol).ShouldBeTrue();
    }

    [Fact]
    public void Polarni_niz_odbija_nulti_kut()
        => CadArrayOps.Polar([Unit()], new CadPoint(0, 0), new CadPoint(0, 0), 4, 0, true).Success.ShouldBeFalse();

    [Fact]
    public void Niz_po_putanji_mjerenje_prva_stavka_zadrzava_Id_ostale_su_nove()
    {
        var path = PathOf(new CadLine(9, "0", new CadPoint(0, 0), new CadPoint(100, 0)));
        var mark = new CadPointMark(5, "0", new CadPoint(0, 0));

        var result = CadArrayOps.Path([mark], path, new CadPoint(0, 0), CadPathMethod.Measure, 30, alignItems: false);

        result.Items.Count.ShouldBe(4); // 0, 30, 60, 90
        result.Items.Count(e => e.Id == 5).ShouldBe(1);
        result.Items.OfType<CadPointMark>().Select(m => m.Position.X).OrderBy(x => x).ShouldBe([0.0, 30.0, 60.0, 90.0], Tol);
    }

    [Fact]
    public void Niz_po_putanji_podjela_razmjesta_krajeve_i_poravnava_s_tangentom()
    {
        var path = PathOf(new CadLine(9, "0", new CadPoint(0, 0), new CadPoint(0, 90))); // okomita putanja
        var line = new CadLine(5, "0", new CadPoint(0, 0), new CadPoint(10, 0)); // stavka duž X

        var result = CadArrayOps.Path([line], path, new CadPoint(0, 0), CadPathMethod.Divide, 4, alignItems: true);

        result.Items.Count.ShouldBe(4);
        foreach (var l in result.Items.OfType<CadLine>())
        {
            (l.End.X - l.Start.X).ShouldBe(0, Tol); // zakrenuta na +Y
            (l.End.Y - l.Start.Y).ShouldBe(10, Tol);
        }

        result.Items.OfType<CadLine>().Select(l => l.Start.Y).OrderBy(y => y).ShouldBe([0.0, 30.0, 60.0, 90.0], Tol);
    }

    [Fact]
    public void Niz_po_putanji_zatvorena_putanja_podjela_ne_duplira_kraj()
    {
        var path = PathOf(new CadCircle(9, "0", new CadPoint(0, 0), 10));
        var mark = new CadPointMark(5, "0", new CadPoint(0, 0));

        var result = CadArrayOps.Path([mark], path, new CadPoint(0, 0), CadPathMethod.Divide, 4, false);

        result.Items.Count.ShouldBe(4);
        result.Items.OfType<CadPointMark>().Select(m => Math.Round(m.Position.X, 6)).Distinct().Count().ShouldBe(3); // (10,0),(0,10),(-10,0),(0,-10)
    }

    // ---- ALIGN ----------------------------------------------------------------------------------------------------------

    [Fact]
    public void Align_jedan_par_je_pomak()
    {
        var aligned = (CadLine)CadArrayOps.Align(Unit(), new CadPoint(0, 0), new CadPoint(5, 7), null, null, false)!;

        aligned.Start.X.ShouldBe(5, Tol);
        aligned.Start.Y.ShouldBe(7, Tol);
        aligned.End.X.ShouldBe(15, Tol);
    }

    [Fact]
    public void Align_dva_para_zakrece_bez_mjerila()
    {
        // Izvor: os X duljine 10; odredište: os Y duljine 20, bez mjerila → samo zakretanje o 90°.
        var aligned = (CadLine)CadArrayOps.Align(Unit(), new CadPoint(0, 0), new CadPoint(0, 0), new CadPoint(10, 0), new CadPoint(0, 20), false)!;

        aligned.End.X.ShouldBe(0, Tol);
        aligned.End.Y.ShouldBe(10, Tol);
    }

    [Fact]
    public void Align_dva_para_s_mjerilom_rasteze_na_odredisnu_udaljenost()
    {
        var aligned = (CadLine)CadArrayOps.Align(Unit(), new CadPoint(0, 0), new CadPoint(0, 0), new CadPoint(10, 0), new CadPoint(0, 20), true)!;

        aligned.End.X.ShouldBe(0, Tol);
        aligned.End.Y.ShouldBe(20, Tol);
    }

    // ---- DONUT ----------------------------------------------------------------------------------------------------------

    [Fact]
    public void Donut_je_zatvorena_polilinija_od_dva_luka_sa_sirinom()
    {
        var donut = CadDonut.Create("0", new CadPoint(100, 50), 10, 20)!;

        donut.Closed.ShouldBeTrue();
        donut.Vertices.Count.ShouldBe(2);
        donut.Vertices.All(v => Math.Abs(v.Bulge - 1) < Tol).ShouldBeTrue();
        donut.Vertices.All(v => Math.Abs(v.StartWidth - 5) < Tol && Math.Abs(v.EndWidth - 5) < Tol).ShouldBeTrue(); // (20−10)/2
        donut.Vertices[0].X.ShouldBe(92.5, Tol); // središnji radijus (10+20)/4 = 7.5
        donut.Vertices[1].X.ShouldBe(107.5, Tol);
    }

    [Fact]
    public void Donut_nulti_unutarnji_je_puni_disk_a_jednaki_promjeri_kruznica_bez_sirine()
    {
        var disc = CadDonut.Create("0", new CadPoint(0, 0), 0, 10)!;
        disc.Vertices[0].StartWidth.ShouldBe(5, Tol);

        var ring = CadDonut.Create("0", new CadPoint(0, 0), 10, 10)!;
        ring.Vertices[0].StartWidth.ShouldBe(0, Tol);
    }

    [Fact]
    public void Donut_odbija_neispravne_promjere()
    {
        CadDonut.Create("0", new CadPoint(0, 0), 5, 0).ShouldBeNull();
        CadDonut.Create("0", new CadPoint(0, 0), -1, 10).ShouldBeNull();
        CadDonut.Create("0", new CadPoint(0, 0), 20, 10).ShouldBeNull();
    }
}
