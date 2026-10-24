using System.Diagnostics;
using Shouldly;
using Xunit;
using Xunit.Abstractions;

namespace Inostvor.Cad.Tests;

/// <summary>
/// C1 izrez 3: <see cref="CadEllipse.DistanceTo"/> mora vracati STVARNU najkracu udaljenost (odabir klikom).
/// Uzrok ranijeg promasaja: pretraga oko jednog najboljeg uzorka na savu t0 / t0 + 2*pi pune elipse gledala je samo jednu
/// stranu (prozor [0, 1] umjesto [179, 1]); kod tanke elipse to je dalo 0,0088 mm umjesto 0,0000125 mm.
/// Referenca ovdje je NEOVISNA o implementaciji: gusto uzorkovanje + fino trazenje oko svakog lokalnog minimuma uzoraka.
/// </summary>
public sealed class CadEllipseDistanceTests(ITestOutputHelper output)
{
    private static CadEllipse E(double cx, double cy, double rotationRad, double major, double ratio, double t0 = 0, double t1 = 2 * Math.PI)
        => new(1, "0", new CadPoint(cx, cy), new CadPoint(major * Math.Cos(rotationRad), major * Math.Sin(rotationRad)), ratio, t0, t1);

    private static double Dist(CadPoint a, CadPoint b) => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));

    /// <summary>Referentna najkraca udaljenost (neovisna o <see cref="CadEllipse.DistanceTo"/>).</summary>
    private static double Reference(CadEllipse e, CadPoint p)
    {
        const int N = 20000;
        var t0 = e.StartParameter;
        var sweep = e.SweepRadians;
        var d = new double[N + 1];
        for (var i = 0; i <= N; i++)
        {
            d[i] = Dist(e.PointAt(t0 + (sweep * i / N)), p);
        }

        var best = double.PositiveInfinity;
        for (var i = 0; i <= N; i++)
        {
            best = Math.Min(best, d[i]);
            var left = i > 0 ? d[i - 1] : (e.IsFull ? d[N - 1] : double.PositiveInfinity);
            var right = i < N ? d[i + 1] : (e.IsFull ? d[1] : double.PositiveInfinity);
            if (d[i] > left || d[i] > right)
            {
                continue; // nije lokalni minimum uzoraka
            }

            var lo = t0 + (sweep * (i - 1) / N);
            var hi = t0 + (sweep * (i + 1) / N);
            if (!e.IsFull)
            {
                lo = Math.Max(lo, t0);
                hi = Math.Min(hi, t0 + sweep);
            }

            for (var k = 0; k < 100; k++)
            {
                var m1 = lo + ((hi - lo) / 3);
                var m2 = hi - ((hi - lo) / 3);
                if (Dist(e.PointAt(m1), p) < Dist(e.PointAt(m2), p))
                {
                    hi = m2;
                }
                else
                {
                    lo = m1;
                }
            }

            best = Math.Min(best, Dist(e.PointAt((lo + hi) / 2), p));
        }

        return best;
    }

    [Fact]
    public void SavPuneElipse_TankaElipsa_SredisteTetiveDajeStvarnoOdstupanje()
    {
        // Tocno slucaj iz izreza 2: a = 10, omjer 0,05, zakrenuta 0,4 rad, 1987 tetiva; sredista tetiva leze ~1e-5 mm od elipse.
        var e = E(30, -20, 0.4, 10, 0.05);
        const int Segments = 1987;
        var worst = 0.0;
        for (var i = 1; i <= Segments; i += 7)
        {
            var a = e.PointAt(2 * Math.PI * (i - 1) / Segments);
            var b = e.PointAt(2 * Math.PI * i / Segments);
            var mid = new CadPoint((a.X + b.X) / 2, (a.Y + b.Y) / 2);
            var d = e.DistanceTo(mid);
            var r = Reference(e, mid);
            worst = Math.Max(worst, Math.Abs(d - r));
            d.ShouldBeLessThanOrEqualTo(r + 1e-9);
            d.ShouldBe(r, 1e-6);
        }

        output.WriteLine($"najveca razlika prema referenci: {worst:0.#########}");
    }

    [Fact]
    public void KonkretanPromasaj_IzIzreza2_ViseNeMasi_IKlikPogada()
    {
        var e = E(30, -20, 0.4, 10, 0.05);
        const int Segments = 1987;
        var a = e.PointAt(2 * Math.PI * 1981 / Segments);
        var b = e.PointAt(2 * Math.PI * 1982 / Segments);
        var mid = new CadPoint((a.X + b.X) / 2, (a.Y + b.Y) / 2);

        // Prije: 0,0088281 mm. Pravo odstupanje ~0,000012 mm.
        e.DistanceTo(mid).ShouldBeLessThan(1e-4);

        var doc = new CadDocument();
        var added = doc.Add(e);
        CadHitTester.Pick(doc, mid, 0.001)!.Id.ShouldBe(added.Id);
    }

    [Fact]
    public void TockeNaElipsi_ImajuUdaljenostNula_UkljucujuciSav()
    {
        foreach (var e in new[] { E(0, 0, 0, 10, 0.05), E(5, 5, 1.1, 50, 0.6), E(0, 0, 0, 20, 1.0), E(-3, 4, 2.5, 100, 0.001) })
        {
            for (var k = 0; k < 400; k++)
            {
                var t = 2 * Math.PI * k / 400.0;
                e.DistanceTo(e.PointAt(t)).ShouldBeLessThan(1e-9);
            }

            // Uz sam sav (t0 = 0, t = 2*pi) i s male strane.
            e.DistanceTo(e.PointAt(1e-7)).ShouldBeLessThan(1e-9);
            e.DistanceTo(e.PointAt((2 * Math.PI) - 1e-7)).ShouldBeLessThan(1e-9);
        }
    }

    [Theory]
    [InlineData(10, 0.05, 0.0)]
    [InlineData(10, 0.05, 0.5235987755982988)]
    [InlineData(10, 0.05, 1.5707963267948966)]
    [InlineData(10, 0.05, 2.356194490192345)]
    [InlineData(10, 0.05, 4.71238898038469)]
    [InlineData(100, 0.001, 0.3)]
    [InlineData(100, 0.001, 3.0)]
    [InlineData(50, 0.6, 1.0)]
    [InlineData(50, 0.6, 5.0)]
    [InlineData(20, 1.0, 0.7)]
    public void SlucajneTocke_PuneElipse_PodudaraSeSReferencom(double major, double ratio, double rotation)
    {
        var e = E(12.5, -7.25, rotation, major, ratio);
        var rnd = new Random(1234 + (int)(major * 10) + (int)(rotation * 100));
        for (var k = 0; k < 60; k++)
        {
            CadPoint p;
            if (k % 3 == 0)
            {
                // uz samu elipsu (najzahtjevniji slucaj za klik)
                var t = rnd.NextDouble() * 2 * Math.PI;
                var q = e.PointAt(t);
                p = new CadPoint(q.X + ((rnd.NextDouble() - 0.5) * 2e-3), q.Y + ((rnd.NextDouble() - 0.5) * 2e-3));
            }
            else
            {
                p = new CadPoint(12.5 + ((rnd.NextDouble() - 0.5) * 2.6 * major), -7.25 + ((rnd.NextDouble() - 0.5) * 2.6 * major));
            }

            var d = e.DistanceTo(p);
            var r = Reference(e, p);
            d.ShouldBeLessThanOrEqualTo(r + 1e-9, $"p=({p.X},{p.Y}) d={d} ref={r}");
            (r - d).ShouldBeLessThan(1e-6, $"p=({p.X},{p.Y}) d={d} ref={r}");
        }
    }

    [Theory]
    [InlineData(0.0, 1.5707963267948966)]            // prvi kvadrant
    [InlineData(5.5, 8.0)]                           // preko 2*pi (luk koji prelazi sav)
    [InlineData(2.0, 2.2)]                           // vrlo kratak luk
    [InlineData(1.0, 6.0)]                           // dugi luk
    public void Lukovi_PodudaraSeSReferencom_IKrajeviSeRacunaju(double t0, double t1)
    {
        var e = E(0, 0, 0.7, 10, 0.05, t0, t1);
        var rnd = new Random(99);
        for (var k = 0; k < 80; k++)
        {
            var p = new CadPoint((rnd.NextDouble() - 0.5) * 30, (rnd.NextDouble() - 0.5) * 30);
            var d = e.DistanceTo(p);
            var r = Reference(e, p);
            d.ShouldBeLessThanOrEqualTo(r + 1e-9);
            (r - d).ShouldBeLessThan(1e-6);
        }
    }

    [Fact]
    public void Kruznica_Omjer1_JeTocnoAbsRazlikaUdaljenostiIRadijusa()
    {
        var e = E(3, -2, 0.9, 7, 1.0);
        var rnd = new Random(5);
        for (var k = 0; k < 100; k++)
        {
            var p = new CadPoint(3 + ((rnd.NextDouble() - 0.5) * 40), -2 + ((rnd.NextDouble() - 0.5) * 40));
            var expected = Math.Abs(Dist(p, new CadPoint(3, -2)) - 7);
            e.DistanceTo(p).ShouldBe(expected, 1e-9);
        }

        e.DistanceTo(new CadPoint(3, -2)).ShouldBe(7, 1e-9); // središte: svi su na istoj udaljenosti
    }

    [Fact]
    public void UobicajenaElipsa_StareVrijednostiOstajuIste()
    {
        // Isti brojevi kao u CadEllipseTests (a = 10, b = 5, središte (1, 2)).
        var e = new CadEllipse(1, "0", new CadPoint(1, 2), new CadPoint(10, 0), 0.5, 0, 2 * Math.PI);
        e.DistanceTo(new CadPoint(11, 2)).ShouldBe(0, 1e-9);
        e.DistanceTo(new CadPoint(1, 7)).ShouldBe(0, 1e-9);
        e.DistanceTo(new CadPoint(13, 2)).ShouldBe(2, 1e-9);
        e.DistanceTo(new CadPoint(1, 2)).ShouldBe(5, 1e-9);
    }

    [Fact]
    public void Degenerirano_NultaVelikaOs_JeUdaljenostDoSredista()
    {
        var e = new CadEllipse(1, "0", new CadPoint(2, 3), new CadPoint(0, 0), 0.5, 0, 2 * Math.PI);
        e.DistanceTo(new CadPoint(5, 7)).ShouldBe(5, 1e-12);
    }

    [Fact]
    public void Degenerirano_ProizvoljnoTankaElipsa_PonasaSeKaoDuzina()
    {
        var e = new CadEllipse(1, "0", new CadPoint(0, 0), new CadPoint(10, 0), 1e-12, 0, 2 * Math.PI);
        e.DistanceTo(new CadPoint(5, 3)).ShouldBe(3, 1e-6);
        e.DistanceTo(new CadPoint(15, 0)).ShouldBe(5, 1e-6);
        e.DistanceTo(new CadPoint(-13, 4)).ShouldBe(5, 1e-6);
    }

    [Fact]
    public void NenumerickiUlaz_DajeNaN()
    {
        var e = E(0, 0, 0, 10, 0.5);
        double.IsNaN(e.DistanceTo(new CadPoint(double.NaN, 0))).ShouldBeTrue();
        double.IsNaN(e.DistanceTo(new CadPoint(0, double.PositiveInfinity))).ShouldBeTrue();
    }

    [Fact]
    public void Trosak_JedanPoziv_UnutarPrihvatljivogOkvira()
    {
        var thin = E(30, -20, 0.4, 10, 0.05);
        var normal = E(0, 0, 0, 50, 0.6);
        var rnd = new Random(1);
        var points = new CadPoint[1000];
        for (var i = 0; i < points.Length; i++)
        {
            points[i] = new CadPoint((rnd.NextDouble() - 0.5) * 120, (rnd.NextDouble() - 0.5) * 120);
        }

        // zagrijavanje JIT-a
        _ = thin.DistanceTo(points[0]) + normal.DistanceTo(points[0]);

        var sw = Stopwatch.StartNew();
        var sum = 0.0;
        foreach (var p in points)
        {
            sum += thin.DistanceTo(p) + normal.DistanceTo(p);
        }

        sw.Stop();
        output.WriteLine($"2000 poziva DistanceTo: {sw.Elapsed.TotalMilliseconds:0.0} ms (prosjek {sw.Elapsed.TotalMilliseconds * 1000.0 / 2000.0:0.0} us; suma {sum:0.0})");

        // Hit-test zove DistanceTo jednom po entitetu po kliku; ovdje je okvir izrazito velikodusan.
        sw.Elapsed.TotalMilliseconds.ShouldBeLessThan(1000);
    }
}
