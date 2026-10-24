using System.Diagnostics;
using System.Security.Cryptography;
using Inostvor.Cad.Dxf;
using Inostvor.Import.Common;
using Shouldly;
using Xunit;
using Xunit.Abstractions;

namespace Inostvor.Cad.Tests;

/// <summary>Izrez 6a: SPLINE kao pravi CAD entitet (neperiodicni, racionalni i neracionalni), sigurno odbijanje ostalog.</summary>
public sealed class CadSplineTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-cad-spl-" + Guid.NewGuid().ToString("N"));

    public CadSplineTests(ITestOutputHelper output)
    {
        _out = output;
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static string TestData(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Inostvor.sln")))
            {
                return Path.Combine(dir.FullName, "tests", "TestData", Path.Combine(parts));
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Korijen repozitorija (Inostvor.sln) nije pronađen.");
    }

    private CadDocument ReadSynthetic(params string[] entities)
    {
        var path = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".dxf");
        File.WriteAllText(path, SplineDxfBuilder.Document(entities));
        var r = CadDxfReader.Read(path);
        r.Success.ShouldBeTrue(r.Error);
        return r.Document!;
    }

    // ------------------------------------------------------------------ pomocno: neovisna mjera odstupanja

    /// <summary>Najveca udaljenost SREDISTA tetiva aproksimacije od prave krivulje (gusto uzorkovane), konzervativna mjera.</summary>
    private static double MaxChordMidDeviation(Func<double, (double X, double Y)> curve, IReadOnlyList<CadPoint> approx)
    {
        const int dense = 40000;
        var samples = new (double X, double Y)[dense + 1];
        for (var i = 0; i <= dense; i++)
        {
            samples[i] = curve((double)i / dense);
        }

        var max = 0.0;
        for (var i = 1; i < approx.Count; i++)
        {
            var mx = (approx[i - 1].X + approx[i].X) / 2.0;
            var my = (approx[i - 1].Y + approx[i].Y) / 2.0;
            var best = double.PositiveInfinity;
            foreach (var s in samples)
            {
                var d = Math.Sqrt(((s.X - mx) * (s.X - mx)) + ((s.Y - my) * (s.Y - my)));
                best = Math.Min(best, d);
            }

            max = Math.Max(max, best);
        }

        return max;
    }

    // ------------------------------------------------------------------ stupnjevi 1-3, otvoreni

    [Fact]
    public void Stupanj1_Otvoren_LomljenaLinijaKrozKontrolneTocke()
    {
        var doc = ReadSynthetic(SplineDxfBuilder.Spline("A1", 8, 1, [0, 0, 1, 2, 2], [(0, 0, 0), (10, 0, 0), (10, 10, 0)]));

        doc.Unsupported.ShouldBeEmpty();
        var s = doc.Entities.OfType<CadSpline>().Single();
        s.Degree.ShouldBe(1);
        s.IsRational.ShouldBeFalse();
        s.Closed.ShouldBeFalse();
        s.Approximation[0].ShouldBe(new CadPoint(0, 0));
        s.Approximation[^1].ShouldBe(new CadPoint(10, 10));
        s.Approximation.ShouldContain(new CadPoint(10, 0));
        s.TypeName.ShouldBe("SPLINE");
        s.Bounds.ShouldBe(new CadBounds(0, 0, 10, 10));
        s.DistanceTo(new CadPoint(5, 0)).ShouldBe(0, 1e-9);
        s.DistanceTo(new CadPoint(5, 3)).ShouldBe(3, 1e-9);
    }

    [Fact]
    public void Stupanj2_Otvoren_Parabola_TocnaITolerancijaPostignuta()
    {
        var doc = ReadSynthetic(SplineDxfBuilder.Spline("A2", 8, 2, [0, 0, 0, 1, 1, 1], [(0, 0, 0), (5, 10, 0), (10, 0, 0)]));

        var s = doc.Entities.OfType<CadSpline>().Single();
        s.Approximation.Count.ShouldBeGreaterThan(3);
        foreach (var p in s.Approximation)
        {
            p.Y.ShouldBe(0.2 * p.X * (10 - p.X), 1e-9); // svaka tocka lezi na pravoj paraboli
        }

        MaxChordMidDeviation(t => (10 * t, 20 * t * (1 - t)), s.Approximation).ShouldBeLessThanOrEqualTo(s.Tolerance * 1.05);
    }

    [Fact]
    public void Stupanj3_Otvoren_KubniBezier_TolerancijaPostignuta()
    {
        var doc = ReadSynthetic(SplineDxfBuilder.Spline(
            "A3", 8, 3, [0, 0, 0, 0, 1, 1, 1, 1], [(0, 0, 0), (0, 10, 0), (10, 10, 0), (10, 0, 0)]));

        var s = doc.Entities.OfType<CadSpline>().Single();
        s.DistanceTo(new CadPoint(5, 7.5)).ShouldBeLessThanOrEqualTo(s.Tolerance * 1.05); // B(0.5) = (5, 7.5)
        MaxChordMidDeviation(
            t =>
            {
                var u = 1 - t;
                return (
                    (3 * u * t * t * 10) + (t * t * t * 10),
                    (3 * u * u * t * 10) + (3 * u * t * t * 10));
            },
            s.Approximation).ShouldBeLessThanOrEqualTo(s.Tolerance * 1.05);
    }

    // ------------------------------------------------------------------ racionalni

    [Fact]
    public void Racionalni_CetvrtinaKruznice_SvaTockaNaKruznici()
    {
        var w = Math.Sqrt(0.5);
        var doc = ReadSynthetic(SplineDxfBuilder.Spline(
            "A4", 8 | 4, 2, [0, 0, 0, 1, 1, 1], [(10, 0, 0), (10, 10, 0), (0, 10, 0)], [1, w, 1]));

        var s = doc.Entities.OfType<CadSpline>().Single();
        s.IsRational.ShouldBeTrue();
        s.Weights!.Count.ShouldBe(3);
        foreach (var p in s.Approximation)
        {
            Math.Sqrt((p.X * p.X) + (p.Y * p.Y)).ShouldBe(10, 1e-9);
        }

        s.Approximation.Count.ShouldBeGreaterThan(4);
        MaxChordMidDeviation(
            t =>
            {
                var u = 1 - t;
                var den = (u * u) + (2 * u * t * w) + (t * t);
                return (
                    ((u * u * 10) + (2 * u * t * w * 10)) / den,
                    ((2 * u * t * w * 10) + (t * t * 10)) / den);
            },
            s.Approximation).ShouldBeLessThanOrEqualTo(s.Tolerance * 1.05);
    }

    // ------------------------------------------------------------------ zatvoreni, neperiodicni

    [Fact]
    public void Zatvoren_Neperiodican_JeSplineSOznakomZatvorenosti()
    {
        var doc = ReadSynthetic(SplineDxfBuilder.Spline(
            "A5", 1 | 8, 1, [0, 0, 1, 2, 3, 4, 4], [(0, 0, 0), (10, 0, 0), (10, 10, 0), (0, 10, 0), (0, 0, 0)]));

        doc.Unsupported.ShouldBeEmpty();
        var s = doc.Entities.OfType<CadSpline>().Single();
        s.Closed.ShouldBeTrue();
        s.Approximation[0].ShouldBe(s.Approximation[^1]);
    }

    // ------------------------------------------------------------------ periodicni (izrez 6b)

    // DXF periodicni zapis = STANDARDNI NURBS (n + p + 1 cvorova, prva = zadnja tocka) sa zastavicom periodican (kao u JOB-u).
    private static readonly (double X, double Y, double Z)[] ClosedSquare =
        [(0, 0, 0), (10, 0, 0), (10, 10, 0), (0, 10, 0), (0, 0, 0)];

    private static readonly double[] ClosedSquareKnots = [0, 0, 0, 1, 2, 3, 3, 3];

    [Fact]
    public void Periodicni_ZatvoreniKvadrat_Stupanj2_ModeliranIzSirovogZapisa_BezNormalizacije()
    {
        var doc = ReadSynthetic(SplineDxfBuilder.Spline("B2", 1 | 2 | 8, 2, ClosedSquareKnots, ClosedSquare));

        doc.Unsupported.ShouldBeEmpty();
        var s = doc.Entities.OfType<CadSpline>().Single();
        s.Periodic.ShouldBeTrue();
        s.Closed.ShouldBeTrue();
        s.Degree.ShouldBe(2);
        s.Knots.ShouldBe(ClosedSquareKnots);                 // izvorni podaci, bez normalizacije
        s.ControlPoints.Count.ShouldBe(5);
        s.Approximation[0].ShouldBe(new CadPoint(0, 0));
        s.Approximation[^1].ShouldBe(s.Approximation[0]);    // zatvorena
        s.DistanceTo(new CadPoint(0, 0)).ShouldBeLessThan(1e-9);

        // krivulja ostaje unutar konveksne ljuske kontrolnih tocaka
        s.Bounds.MinX.ShouldBeGreaterThanOrEqualTo(-1e-9);
        s.Bounds.MaxX.ShouldBeLessThanOrEqualTo(10 + 1e-9);
        s.Bounds.MinY.ShouldBeGreaterThanOrEqualTo(-1e-9);
        s.Bounds.MaxY.ShouldBeLessThanOrEqualTo(10 + 1e-9);
        s.Approximation.Count.ShouldBeGreaterThan(8);
    }

    [Fact]
    public void Periodicni_Neperiodicni_UIstomCrtezu_OstajuNepromijenjeni()
    {
        var doc = ReadSynthetic(
            SplineDxfBuilder.Spline("B1", 8, 2, [0, 0, 0, 1, 1, 1], [(0, 0, 0), (5, 10, 0), (10, 0, 0)]),
            SplineDxfBuilder.Spline("B2", 1 | 2 | 8, 2, ClosedSquareKnots, ClosedSquare));

        doc.Unsupported.ShouldBeEmpty();
        var splines = doc.Entities.OfType<CadSpline>().ToList();
        splines.Count.ShouldBe(2);
        splines.Count(x => x.Periodic).ShouldBe(1);
        var open = splines.Single(x => !x.Periodic);
        open.Closed.ShouldBeFalse();
        foreach (var p in open.Approximation)
        {
            p.Y.ShouldBe(0.2 * p.X * (10 - p.X), 1e-9);
        }
    }

    [Fact]
    public void Periodicni_BezOznakeZatvoren_NepodrzanSRazlogom()
    {
        var doc = ReadSynthetic(SplineDxfBuilder.Spline("B3", 2 | 8, 2, ClosedSquareKnots, ClosedSquare));

        doc.Entities.OfType<CadSpline>().ShouldBeEmpty();
        doc.Unsupported.Single(u => u.TypeName == "SPLINE").Reason.ShouldContain("oznake zatvoren");
    }

    [Fact]
    public void Periodicni_KrivBrojCvorova_SigurnoOdbijen_NikadNormaliziran()
    {
        // 5 tocaka, stupanj 2 trazi 8 cvorova; zapisano je 7. netDxf moze odbiti cijelu datoteku (jasna greska) ili je ucitati,
        // a tada SPLINE mora ostati nepodrzan s razlogom. U oba slucaja nema modeliranog SPLINE-a i nista nije tiho promijenjeno.
        var path = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".dxf");
        File.WriteAllText(path, SplineDxfBuilder.Document(
            SplineDxfBuilder.Spline("B4", 1 | 2 | 8, 2, [0, 0, 0, 1, 2, 3, 3], ClosedSquare)));

        var r = CadDxfReader.Read(path);

        if (r.Success)
        {
            r.Document!.Entities.OfType<CadSpline>().ShouldBeEmpty();
            r.Document.Unsupported.Single(u => u.TypeName == "SPLINE").Reason.ShouldContain("SPLINE nepodržan");
        }
        else
        {
            r.Error.ShouldNotBeNullOrWhiteSpace();
        }
    }

    [Fact]
    public void Periodicni_ZNijeNula_NepodrzanSRazlogom()
    {
        var doc = ReadSynthetic(SplineDxfBuilder.Spline(
            "B5", 1 | 2 | 8, 2, ClosedSquareKnots, [(0, 0, 3), (10, 0, 3), (10, 10, 3), (0, 10, 3), (0, 0, 3)]));

        doc.Entities.OfType<CadSpline>().ShouldBeEmpty();
        doc.Unsupported.Single(u => u.TypeName == "SPLINE").Reason.ShouldContain("Z");
    }

    [Fact]
    public void Periodicni_ViseOd4096Tetiva_CijeliEntitetOdbijen()
    {
        var doc = ReadSynthetic(SplineDxfBuilder.Spline(
            "B6", 1 | 2 | 8, 3, [0, 0, 0, 0, 1, 2, 2, 2, 2],
            [(0, 0, 0), (1e6, 0, 0), (1e6, 1e6, 0), (0, 1e6, 0), (0, 0, 0)]));

        doc.Entities.OfType<CadSpline>().ShouldBeEmpty();
        doc.Unsupported.Single(u => u.TypeName == "SPLINE").Reason.ShouldContain("4096");
    }

    [Theory]
    [InlineData("S1_Closed.dxf")]
    [InlineData("S2_rational.dxf")]
    [InlineData("S3_periodic_deg2.dxf")]
    public void Periodicni_StvarniUzorci_ModeliraniIzSirovogZapisa_SZastavicamaIzDatoteke(string file)
    {
        var path = TestData("ByVendor", "dwg dopuna", file);
        var before = SHA256.HashData(File.ReadAllBytes(path));
        var raw = DxfEntityScanner.Scan(File.ReadAllBytes(path)).Single(x => x.Type == "SPLINE");
        (raw.Flags & 2).ShouldNotBe(0, "uzorak mora biti periodican u SIROVOM zapisu");
        raw.Spline.ShouldNotBeNull();
        raw.Spline.Problem.ShouldBeNull();

        var r = CadDxfReader.Read(path);
        r.Success.ShouldBeTrue(r.Error);
        var doc = r.Document!;

        doc.Unsupported.Where(u => u.TypeName == "SPLINE").ShouldBeEmpty();
        var s = doc.Entities.OfType<CadSpline>().Single();
        _out.WriteLine($"{file}: stupanj {s.Degree}; točaka {s.ControlPoints.Count}; čvorova {s.Knots.Count}; racionalni {s.IsRational}; aproksimacija {s.Approximation.Count} točaka");

        // zastavice i podaci iz izvornog zapisa
        s.Periodic.ShouldBeTrue();
        s.Closed.ShouldBe((raw.Flags & 1) != 0);
        s.Degree.ShouldBe(raw.Spline.Degree!.Value);
        s.Knots.ShouldBe(raw.Spline.Knots);
        s.ControlPoints.Count.ShouldBe(raw.Spline.PointsXyz.Length / 3);
        for (var i = 0; i < s.ControlPoints.Count; i++)
        {
            s.ControlPoints[i].X.ShouldBe(raw.Spline.PointsXyz[3 * i]);
            s.ControlPoints[i].Y.ShouldBe(raw.Spline.PointsXyz[(3 * i) + 1]);
        }

        s.IsRational.ShouldBe(raw.Spline.Weights.Any(w => w != 1.0));
        s.Approximation[0].ShouldBe(s.Approximation[^1]);
        SHA256.HashData(File.ReadAllBytes(path)).ShouldBe(before);
    }

    [Fact]
    public void Periodicni_Izvoz_JeIzricitoOdbijen()
    {
        var doc = ReadSynthetic(SplineDxfBuilder.Spline("B2", 1 | 2 | 8, 2, ClosedSquareKnots, ClosedSquare));
        var dest = Path.Combine(_dir, "izvoz_p.dxf");

        var result = CadDxfWriter.Write(doc, dest, acknowledgeUnsupported: true);

        result.Success.ShouldBeFalse();
        result.Error.ShouldNotBeNull().ShouldContain("SPLINE");
        File.Exists(dest).ShouldBeFalse();
    }

    [Theory]
    [InlineData("Decorative", "spline_wave.dxf")]
    [InlineData("Decorative", "spline_closed.dxf")]
    [InlineData("ByVendor", "dwg dopuna", "S1_Closed.dxf")]
    [InlineData("ByVendor", "dwg dopuna", "S1_Coincident_open.dxf")]
    [InlineData("ByVendor", "dwg dopuna", "S3_periodic_deg2.dxf")]
    public void StvarniCrtezi_SplineSeNeGubi_PrikazanIliEvidentiran(params string[] parts)
    {
        var path = TestData(parts);
        var before = SHA256.HashData(File.ReadAllBytes(path));
        var raw = DxfEntityScanner.Scan(File.ReadAllBytes(path)).Count(x => x.Type == "SPLINE" && !x.PaperSpace);

        var r = CadDxfReader.Read(path);
        r.Success.ShouldBeTrue(r.Error);
        var doc = r.Document!;
        var modelled = doc.Entities.OfType<CadSpline>().Count();
        var unsupported = doc.Unsupported.Count(u => u.TypeName == "SPLINE");

        _out.WriteLine($"{parts[^1]}: SPLINE sirovo {raw}; modelirano {modelled}; nepodrzano {unsupported}");
        (modelled + unsupported).ShouldBe(raw);
        doc.Warnings.ShouldNotContain(w => w.Contains("Nesklad", StringComparison.Ordinal));
        SHA256.HashData(File.ReadAllBytes(path)).ShouldBe(before);
    }

    [Fact]
    public void SplineWave_Neperiodicni_JeModeliran()
    {
        var r = CadDxfReader.Read(TestData("Decorative", "spline_wave.dxf"));
        r.Success.ShouldBeTrue(r.Error);
        r.Document!.Entities.OfType<CadSpline>().ShouldNotBeEmpty();
    }

    // ------------------------------------------------------------------ nevaljani / nepodrzani ulazi kroz citac

    [Fact]
    public void ZNijeNula_JeNepodrzan_SRazlogom()
    {
        var doc = ReadSynthetic(SplineDxfBuilder.Spline("C1", 8, 1, [0, 0, 1, 1], [(0, 0, 5), (10, 0, 5)]));

        doc.Entities.OfType<CadSpline>().ShouldBeEmpty();
        doc.Unsupported.Single(u => u.TypeName == "SPLINE").Reason.ShouldContain("Z");
    }

    [Fact]
    public void ViseOd4096Tetiva_CijeliEntitetOdbijen_SKonkretnimRazlogom_BezSkracivanja()
    {
        var doc = ReadSynthetic(SplineDxfBuilder.Spline(
            "C2", 8, 3, [0, 0, 0, 0, 1, 1, 1, 1], [(0, 0, 0), (0, 1e6, 0), (1e6, 1e6, 0), (1e6, 0, 0)]));

        doc.Entities.OfType<CadSpline>().ShouldBeEmpty();
        var u = doc.Unsupported.Single(x => x.TypeName == "SPLINE");
        u.Reason.ShouldContain("4096");
        u.Reason.ShouldContain("Ništa nije nacrtano skraćeno");
    }

    // ------------------------------------------------------------------ sampler: nevaljani ulazi (bez iznimki)

    [Theory]
    [InlineData(0, new double[] { 0, 1 }, new double[] { 0, 0, 0, 1, 0, 0 })]                 // stupanj 0
    [InlineData(2, new double[] { 0, 0, 1, 1 }, new double[] { 0, 0, 0, 1, 0, 0, 2, 0, 0 })]  // pogresan broj cvorova
    [InlineData(1, new double[] { 0, 0, 1, 1 }, new double[] { 0, 0, 0, 1, 0 })]               // nisu trojke
    [InlineData(1, new double[] { 0, 0, 1, 1 }, new double[] { 0, 0, 0, double.NaN, 0, 0 })]   // NaN
    [InlineData(1, new double[] { 1, 0, 1, 1 }, new double[] { 0, 0, 0, 1, 0, 0 })]            // cvorovi padaju
    [InlineData(1, new double[] { 0, 0, 0, 0 }, new double[] { 0, 0, 0, 1, 0, 0 })]            // nulta domena
    public void Sampler_NevaljaniUlazi_VracajuFalse_BezIznimke(int degree, double[] knots, double[] xyz)
    {
        SplineSampler.TrySample(degree, knots, xyz, null, out var points, out var reason).ShouldBeFalse();
        points.ShouldBeEmpty();
        reason.ShouldNotBeNullOrWhiteSpace();
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    [InlineData(double.NaN)]
    public void Sampler_NevaljanaTezina_Odbijena(double weight)
    {
        SplineSampler.TrySample(
            2, [0, 0, 0, 1, 1, 1], [0, 0, 0, 5, 10, 0, 10, 0, 0], [1, weight, 1], out _, out var reason).ShouldBeFalse();
        reason.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public void Sampler_Granica4096_JeJavnaIIsta()
    {
        SplineSampler.MaxChords.ShouldBe(4096);
        SplineSampler.ChordTolerance.ShouldBe(0.005);
    }

    // ------------------------------------------------------------------ model

    [Fact]
    public void Model_ListeSuKopije_IzmjenaIzvoraNeMijenjaEntitet()
    {
        var approx = new List<CadPoint> { new(0, 0), new(1, 1) };
        var s = new CadSpline(1, "0", 1, [0.0, 0, 1, 1], [new CadPoint(0, 0), new CadPoint(1, 1)], null, false, approx, 0.005);

        approx.Add(new CadPoint(9, 9));

        s.Approximation.Count.ShouldBe(2);
        s.Bounds.ShouldBe(new CadBounds(0, 0, 1, 1));
    }

    [Fact]
    public void Lanci_OtvoreniSplineSeSpajaNaKrajevima_ZatvoreniJeSamostalan()
    {
        var doc = new CadDocument();
        var open = doc.Add(new CadSpline(0, "0", 1, [0.0, 0, 1, 1], [new CadPoint(0, 0), new CadPoint(10, 0)], null, false,
            [new CadPoint(0, 0), new CadPoint(10, 0)], 0.005));
        var line = doc.Add(new CadLine(0, "0", new CadPoint(10, 0), new CadPoint(10, 10)));
        var closed = doc.Add(new CadSpline(0, "0", 1, [0.0, 0, 1, 1], [new CadPoint(50, 0), new CadPoint(50, 0)], null, true,
            [new CadPoint(50, 0), new CadPoint(60, 0), new CadPoint(50, 0)], 0.005));

        CadChains.ConnectedIds(doc, open.Id).ShouldBe(new[] { open.Id, line.Id });
        CadChains.ConnectedIds(doc, closed.Id).ShouldBe(new[] { closed.Id });
    }

    // ------------------------------------------------------------------ izvoz: izricito odbijanje

    [Fact]
    public void Izvoz_SDokumentomSaSplineom_JeIzricitoOdbijen_BezDatoteke()
    {
        var doc = new CadDocument();
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(1, 1)));
        doc.Add(new CadSpline(0, "0", 1, [0.0, 0, 1, 1], [new CadPoint(0, 0), new CadPoint(10, 0)], null, false,
            [new CadPoint(0, 0), new CadPoint(10, 0)], 0.005));
        var dest = Path.Combine(_dir, "izvoz.dxf");

        var assessment = CadExportPolicy.Assess(doc, dest);
        assessment.Allowed.ShouldBeFalse();
        assessment.RefusalReason.ShouldNotBeNull().ShouldContain("SPLINE");

        var result = CadDxfWriter.Write(doc, dest, acknowledgeUnsupported: true);
        result.Success.ShouldBeFalse();
        result.Error.ShouldNotBeNull().ShouldContain("SPLINE");
        File.Exists(dest).ShouldBeFalse();
    }

    [Fact]
    public void Izvoz_BezSplinea_RadiKaoPrije()
    {
        var doc = new CadDocument();
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(1, 1)));
        var dest = Path.Combine(_dir, "izvoz2.dxf");

        CadDxfWriter.Write(doc, dest).Success.ShouldBeTrue();
        File.Exists(dest).ShouldBeTrue();
    }

    // ------------------------------------------------------------------ skener

    [Fact]
    public void Skener_Spline_ZastavicaIzKoda70()
    {
        string[] lines =
        [
            "  0", "SECTION", "  2", "ENTITIES",
            "  0", "SPLINE", "  5", "1A", "  8", "A", " 70", "11",
            "  0", "ENDSEC",
        ];

        var raw = DxfEntityScanner.ScanLines(lines).Single();

        raw.Type.ShouldBe("SPLINE");
        raw.Flags.ShouldBe(11);
        (raw.Flags & 2).ShouldNotBe(0); // periodican
    }

    // ------------------------------------------------------------------ mjerenje (bez pragova)

    [Theory]
    [InlineData("ByVendor", "sub_93x51.dxf")]
    [InlineData("ByVendor", "grunf_boljenesto_700x850.dxf")]
    public void Mjerenje_Citanje_SaSplineima_BezPragova(string category, string file)
    {
        var path = TestData(category, file);
        var raw = DxfEntityScanner.Scan(File.ReadAllBytes(path)).Count(x => x.Type == "SPLINE" && !x.PaperSpace);

        var sw = Stopwatch.StartNew();
        var r = CadDxfReader.Read(path);
        var ms = sw.ElapsedMilliseconds;
        r.Success.ShouldBeTrue(r.Error);
        var doc = r.Document!;
        var splines = doc.Entities.OfType<CadSpline>().ToList();
        var rejected = doc.Unsupported.Where(u => u.TypeName == "SPLINE").ToList();

        _out.WriteLine($"{file}: čitanje {ms} ms; SPLINE sirovo {raw}; modelirano {splines.Count}; nepodržano {rejected.Count}; " +
                       $"točaka aproksimacije ukupno {splines.Sum(s => s.Approximation.Count)}; najviše točaka u jednom {(splines.Count == 0 ? 0 : splines.Max(s => s.Approximation.Count))}");
        foreach (var g in rejected.GroupBy(u => u.Reason).OrderByDescending(g => g.Count()))
        {
            _out.WriteLine($"  nepodržano ×{g.Count()}: {g.Key}");
        }

        (splines.Count + rejected.Count).ShouldBe(raw);
        doc.Warnings.ShouldNotContain(w => w.Contains("Nesklad", StringComparison.Ordinal));
    }
}
