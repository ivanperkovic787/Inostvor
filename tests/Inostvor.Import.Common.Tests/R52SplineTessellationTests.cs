using System.Text.Json;
using Inostvor.Core.Model.Import;
using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;
using Inostvor.Kernel.Transforms;
using Shouldly;
using Xunit;

namespace Inostvor.Import.Common.Tests;

/// <summary>
/// B1, korak W1 (docs/design/R3-DWG-PLAN.md §16.20.6): uzorkovanje SPLINE-a po rasponima čvorova s ogradom |C″|.
/// Odstupanje se mjeri gusto u OBA smjera, uz pridruživanje po parametru (točke krivulje na [u_i, u_{i+1}] → tetiva i;
/// točke tetive i → fina polilinija krivulje na istom intervalu), što je gornja ograda Hausdorffove udaljenosti do
/// rezolucije uzorkovanja. Referentni evaluator je VLASTITI de Boor u ovom testu (ne <see cref="NurbsCurve"/>, ne ezdxf,
/// koji neclampane čvorove evaluira pogrešno, §16.20.9). Empirijska provjera implementacije, ne dokaz (dokaz je
/// §16.20.2/16.20.3, razina 1).
/// </summary>
public sealed class R52SplineTessellationTests
{
    private const double Epsilon = 0.005; // TessellationTolerance / 2
    private const int SamplesPerChord = 32;

    /// <summary>Rezerva mjerenja: fina polilinija (32 podtetive) odstupa od krivulje ≤ ε/1024; plus zaokruživanje.</summary>
    private const double MeasureSlack = 1e-5;

    // ------------------------------------------------------------------ pomoćne

    private static CadSpline Spline(
        int degree, double[] knots, CadPoint3[] points, double[]? weights = null, bool closed = false,
        CadSplineForm form = CadSplineForm.Standard, string handle = "S")
        => new(handle, "0", false, true, new CadPoint3(0, 0, 1), "Spline", degree, knots, points, weights ?? [],
            closed ? CadClosure.Closed : CadClosure.Open, CadClosureSource.SourceFlag, form);

    private static CadLine Line(string handle = "L")
        => new(handle, "0", false, true, new CadPoint3(0, 0, 1), "Line", new CadPoint3(0, 0, 0), new CadPoint3(10, 0, 0));

    private static CadInsert Insert(IReadOnlyList<CadEntity> children, double sx, double sy, double rotationDeg, double px, double py)
        => new("I", "0", false, true, new CadPoint3(0, 0, 1), "Insert",
            new Lazy<CadBlock>(() => new CadBlock("B", new CadPoint3(0, 0, 0), children)),
            new CadPoint3(px, py, 0), sx, sy, rotationDeg, CadAngleUnit.Degrees);

    private static ImportResult Convert(CadUnits units, params CadEntity[] entities)
        => CadConversion.Convert(new CadDocument(units, units.ToString(), entities), ImportSettings.Default);

    private static CadPoint3 P(double x, double y) => new(x, y, 0);

    /// <summary>Neovisni de Boor (homogene koordinate), domena [k_p, k_n], raspon j: k_j ≤ u &lt; k_{j+1}.</summary>
    private static Point2 DeBoor(int p, double[] k, CadPoint3[] pts, double[]? w, double u)
    {
        var n = pts.Length;
        var j = p;
        while (j < n - 1 && k[j + 1] <= u)
        {
            j++;
        }

        var dx = new double[p + 1];
        var dy = new double[p + 1];
        var dw = new double[p + 1];
        for (var r = 0; r <= p; r++)
        {
            var i = j - p + r;
            var wi = w is null || w.Length == 0 ? 1.0 : w[i];
            dx[r] = pts[i].X * wi;
            dy[r] = pts[i].Y * wi;
            dw[r] = wi;
        }

        for (var r = 1; r <= p; r++)
        {
            for (var i = p; i >= r; i--)
            {
                var lo = k[j - p + i];
                var a = (u - lo) / (k[i + 1 + j - r] - lo);
                dx[i] = ((1 - a) * dx[i - 1]) + (a * dx[i]);
                dy[i] = ((1 - a) * dy[i - 1]) + (a * dy[i]);
                dw[i] = ((1 - a) * dw[i - 1]) + (a * dw[i]);
            }
        }

        return new Point2(dx[p] / dw[p], dy[p] / dw[p]);
    }

    private static double DistanceToSegment(Point2 p, Point2 a, Point2 b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var len2 = (dx * dx) + (dy * dy);
        var t = len2 == 0 ? 0 : Math.Clamp((((p.X - a.X) * dx) + ((p.Y - a.Y) * dy)) / len2, 0, 1);
        var qx = a.X + (t * dx) - p.X;
        var qy = a.Y + (t * dy) - p.Y;
        return Math.Sqrt((qx * qx) + (qy * qy));
    }

    /// <summary>
    /// Odstupanje u oba smjera uz pridruživanje po parametru. <paramref name="parameters"/> su parametri vrhova (zatvoreno:
    /// bez krajnjeg, segment zatvaranja ide do <paramref name="end"/>); <paramref name="world"/> je svjetska točka krivulje.
    /// Vrhovi se uspoređuju i s točkama krivulje (moraju biti na njoj).
    /// </summary>
    private static (double CurveToPolyline, double PolylineToCurve, double Vertex) Measure(
        IReadOnlyList<ISegment> segs, List<double> parameters, bool closed, double end, Func<double, Point2> world)
    {
        List<double> u = closed ? [.. parameters, end] : [.. parameters];
        segs.Count.ShouldBe(u.Count - 1);
        double c2p = 0, p2c = 0, vertex = 0;
        for (var i = 0; i < segs.Count; i++)
        {
            var a = segs[i].StartPoint;
            var b = segs[i].EndPoint;
            vertex = Math.Max(vertex, a.DistanceTo(world(u[i])));
            var fine = new Point2[SamplesPerChord + 1];
            for (var s = 0; s <= SamplesPerChord; s++)
            {
                var t = s == SamplesPerChord ? u[i + 1] : u[i] + ((u[i + 1] - u[i]) * s / SamplesPerChord);
                fine[s] = world(t);
                c2p = Math.Max(c2p, DistanceToSegment(fine[s], a, b));
            }

            for (var s = 0; s <= SamplesPerChord; s++)
            {
                var q = new Point2(a.X + ((b.X - a.X) * s / SamplesPerChord), a.Y + ((b.Y - a.Y) * s / SamplesPerChord));
                var best = double.PositiveInfinity;
                for (var f = 0; f < SamplesPerChord; f++)
                {
                    best = Math.Min(best, DistanceToSegment(q, fine[f], fine[f + 1]));
                }

                p2c = Math.Max(p2c, best);
            }
        }

        return (c2p, p2c, vertex);
    }

    /// <summary>Neovisni izračun pravila 16.20.2 (neracionalno): m_j = max(1, ⌈raspon/√(8ε/(σ̄·M_j))⌉).</summary>
    private static int RuleCount(int p, double[] k, CadPoint3[] pts, double sigma)
    {
        var total = 0;
        for (var j = p; j < pts.Length; j++)
        {
            if (!(k[j + 1] > k[j]))
            {
                continue;
            }

            var m = 0.0;
            for (var i = j - p; i <= j - 2; i++)
            {
                double Dx(int t) => p * (pts[t + 1].X - pts[t].X) / (k[t + p + 1] - k[t + 1]);
                double Dy(int t) => p * (pts[t + 1].Y - pts[t].Y) / (k[t + p + 1] - k[t + 1]);
                var ex = (p - 1) * (Dx(i + 1) - Dx(i)) / (k[i + p + 1] - k[i + 2]);
                var ey = (p - 1) * (Dy(i + 1) - Dy(i)) / (k[i + p + 1] - k[i + 2]);
                m = Math.Max(m, Math.Sqrt((ex * ex) + (ey * ey)));
            }

            total += m == 0 ? 1 : Math.Max(1, (int)Math.Ceiling((k[j + 1] - k[j]) / Math.Sqrt(8 * Epsilon / (sigma * m))));
        }

        return total;
    }

    private static readonly double IdentitySigma = SafeTessellation.SigmaUpper(Matrix3x2d.Identity, 1.0);

    private static readonly double[] CubicKnots = [0, 0, 0, 0, 1, 2.5, 3, 4.2, 5, 5, 5, 5];

    private static readonly CadPoint3[] CubicPoints = [P(0, 0), P(10, 25), P(30, -5), P(45, 40), P(60, 0), P(75, 30), P(80, -10), P(100, 5)];

    private static readonly double[] QuadKnots = [0, 0, 0, 2, 3, 7, 7, 7];

    private static readonly CadPoint3[] QuadPoints = [P(0, 0), P(20, 50), P(40, -20), P(60, 10), P(90, 0)];

    // ------------------------------------------------------------------ T-S1

    public static TheoryData<int> OpenDegrees => new() { 2, 3 };

    [Theory]
    [MemberData(nameof(OpenDegrees))]
    public void TS1_NeracionalniOtvoreni_OdstupanjeDoEpsilonIBrojPoPravilu(int degree)
    {
        var (k, pts) = degree == 2 ? (QuadKnots, QuadPoints) : (CubicKnots, CubicPoints);
        var entity = Convert(CadUnits.Millimeters, Spline(degree, k, pts)).Entities.ShouldHaveSingleItem();
        var curve = NurbsCurve.Create(degree, k, pts);
        var u = CadConversion.SplineParameters(curve, isClosed: false);

        (u.Count - 1).ShouldBe(RuleCount(degree, k, pts, IdentitySigma));
        var (c2p, p2c, vertex) = Measure(entity.Segments, u, closed: false, curve.End, t => DeBoor(degree, k, pts, null, t));
        c2p.ShouldBeLessThanOrEqualTo(Epsilon + MeasureSlack);
        p2c.ShouldBeLessThanOrEqualTo(Epsilon + MeasureSlack);
        vertex.ShouldBeLessThanOrEqualTo(1e-9);
        entity.Segments[^1].EndPoint.DistanceTo(DeBoor(degree, k, pts, null, curve.End)).ShouldBeLessThanOrEqualTo(1e-9);
    }

    // ------------------------------------------------------------------ T-S2 / T-S3 (stvarni uzorci, DXF i DWG zapis)

    public static TheoryData<string> Samples => new() { "S1_Closed", "S2_rational", "S3_periodic_deg2" };

    private sealed record Raw(int Degree, double[] Knots, CadPoint3[] Points, double[] Weights);

    private static (Raw Dxf, Raw Dwg, int Insunits) LoadSample(string name)
    {
        var folder = Path.Combine(Acis.AcisRegionReaderTests.RepoRoot(), "tests", "TestData", "References", "R3");
        using var refs = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "periodic-refs.json")));
        using var dwg = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "periodic-dwg-raw.json")));
        static Raw Read(JsonElement e) => new(
            e.GetProperty("degree").GetInt32(),
            e.GetProperty("knots").EnumerateArray().Select(x => x.GetDouble()).ToArray(),
            e.GetProperty("controlPoints").EnumerateArray().Select(p => new CadPoint3(p[0].GetDouble(), p[1].GetDouble(), p[2].GetDouble())).ToArray(),
            e.GetProperty("weights").EnumerateArray().Select(x => x.GetDouble()).ToArray());
        var s = refs.RootElement.GetProperty("samples").GetProperty(name);
        return (Read(s.GetProperty("raw")), Read(dwg.RootElement.GetProperty("samples").GetProperty(name)), s.GetProperty("insunits").GetInt32());
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void TS2_TS3_ZatvoreniPeriodicniRacionalni_DxfIDwgZapis_OdstupanjeDoEpsilon(string name)
    {
        var (dxf, dwg, insunits) = LoadSample(name);
        var (units, scale) = insunits switch
        {
            4 => (CadUnits.Millimeters, 1.0),
            1 => (CadUnits.Inches, 25.4),
            _ => throw new InvalidOperationException("Neočekivane jedinice uzorka."),
        };

        // DXF: standardni (clampani) zapis.
        var a = Convert(units, Spline(dxf.Degree, dxf.Knots, dxf.Points, dxf.Weights, closed: true));
        a.Warnings.ShouldAllBe(w => w.Code == ImportWarningCodes.SplineTessellated);
        var curveA = NurbsCurve.Create(dxf.Degree, dxf.Knots, dxf.Points, dxf.Weights);
        var uA = CadConversion.SplineParameters(curveA, isClosed: true, scale);
        var mA = Measure(a.Entities.ShouldHaveSingleItem().Segments, uA, closed: true, curveA.End, t => Scale(DeBoor(dxf.Degree, dxf.Knots, dxf.Points, dxf.Weights, t), scale));

        // DWG: periodični zapis „jedan period", proširen (neclampani čvorovi); referenca nad proširenim podacima.
        var b = Convert(units, Spline(dwg.Degree, dwg.Knots, dwg.Points, dwg.Weights, closed: true, form: CadSplineForm.PeriodicOnePeriod));
        b.Warnings.ShouldAllBe(w => w.Code == ImportWarningCodes.SplineTessellated);
        NurbsCurve.TryCreatePeriodic(dwg.Degree, dwg.Knots, dwg.Points, dwg.Weights, out var curveB, out var problem).ShouldBeTrue(problem);
        var (q, qw, e) = NurbsCurve.ExtendPeriodic(dwg.Degree, dwg.Knots, dwg.Points, dwg.Weights);
        var uB = CadConversion.SplineParameters(curveB!, isClosed: true, scale);
        var mB = Measure(b.Entities.ShouldHaveSingleItem().Segments, uB, closed: true, curveB!.End, t => Scale(DeBoor(dwg.Degree, e, q, qw, t), scale));

        foreach (var m in new[] { mA, mB })
        {
            m.CurveToPolyline.ShouldBeLessThanOrEqualTo(Epsilon + MeasureSlack);
            m.PolylineToCurve.ShouldBeLessThanOrEqualTo(Epsilon + MeasureSlack);
            m.Vertex.ShouldBeLessThanOrEqualTo(1e-9 * 1e4);
        }

        if (name != "S2_rational")
        {
            // T-S2: neracionalni periodični — DXF i DWG zapis daju isti broj tetiva (Python zrcalo: S1 1121, S3 1047).
            uB.Count.ShouldBe(uA.Count);
        }
    }

    private static Point2 Scale(Point2 p, double s) => new(p.X * s, p.Y * s);

    [Fact]
    public void TS3_TezinaNijePozitivna_Degenerate()
    {
        double[] weights = [1, 1, 0, 1, 1];
        var r = Convert(CadUnits.Millimeters, Spline(2, QuadKnots, QuadPoints, weights));
        r.Entities.ShouldBeEmpty();
        r.Warnings.ShouldHaveSingleItem().Code.ShouldBe(ImportWarningCodes.DegenerateEntity);
    }

    // ------------------------------------------------------------------ T-S4

    public static TheoryData<double, double, double> Inserts => new()
    {
        { 2, 2, 0 },
        { -1, 1, 0 },
        { 3, 1, 0 },
        { 3, 1, 30 },
    };

    [Theory]
    [MemberData(nameof(Inserts))]
    public void TS4_PodInsertom_OdstupanjeUSvijetuDoEpsilon(double sx, double sy, double rotationDeg)
    {
        var w = new double[] { 1, 2, 0.5, 1.5, 1, 3, 1, 1 };
        var spline = Spline(3, CubicKnots, CubicPoints, w);
        var r = Convert(CadUnits.Millimeters, Insert([spline], sx, sy, rotationDeg, 100, -50));
        var entity = r.Entities.ShouldHaveSingleItem();

        // Ista ukupna matrica i ovojnica kao MapInsert (korijen: mjerilo 1).
        var local = Matrix3x2d.CreateTranslation(0, 0) * Matrix3x2d.CreateScale(sx, sy)
                    * Matrix3x2d.CreateRotation(MathUtil.DegToRad(rotationDeg % 360.0)) * Matrix3x2d.CreateTranslation(100, -50);
        var total = local * Matrix3x2d.CreateScale(1, 1);
        var envelope = new TransformEnvelope(SafeTessellation.LinearNorm(local), 0, null).ThenParent(TransformEnvelope.Root(1.0));
        var sigma = SafeTessellation.SigmaUpper(total, envelope.LinearNorm);
        var curve = NurbsCurve.Create(3, CubicKnots, CubicPoints, w);
        SplineTessellation.TryParameters(curve, false, sigma, Epsilon, out var u, out _, out var rejection).ShouldBeTrue(rejection);

        var m = Measure(entity.Segments, u, closed: false, curve.End, t => total.TransformPoint(DeBoor(3, CubicKnots, CubicPoints, w, t)));
        m.CurveToPolyline.ShouldBeLessThanOrEqualTo(Epsilon + MeasureSlack);
        m.PolylineToCurve.ShouldBeLessThanOrEqualTo(Epsilon + MeasureSlack);
        m.Vertex.ShouldBeLessThanOrEqualTo(1e-9);
    }

    // ------------------------------------------------------------------ T-S5

    [Fact]
    public void TS5_ViseOd4096Tetiva_UnsupportedSRazlogom_OstaliNetaknuti()
    {
        // |C″| = 2·|P0 − 2P1 + P2| = 4e6 na [0, 1] → Δ = 1e-4 → 10 000 tetiva > 4096.
        double[] knots = [0, 0, 0, 1, 1, 1];
        CadPoint3[] points = [P(0, 0), P(1e6, 1e6), P(2e6, 0)];
        var big = Spline(2, knots, points, handle: "BIG");
        var r = Convert(CadUnits.Millimeters, big, Line());
        r.Entities.ShouldHaveSingleItem().SourceType.ShouldBe("LINE");
        var warning = r.Warnings.ShouldHaveSingleItem();
        warning.Code.ShouldBe(ImportWarningCodes.UnsupportedEntity);
        warning.Handle.ShouldBe("BIG");
        warning.Message.ShouldStartWith("SPLINE zahtijeva ");
        warning.Message.ShouldContain("(najviše 4096)");
    }

    // ------------------------------------------------------------------ T-S6

    [Fact]
    public void TS6_Stupanj1_PoliliniJeTocna()
    {
        double[] k = [0, 0, 1, 2, 4, 4];
        CadPoint3[] pts = [P(0, 0), P(10, 5), P(20, -5), P(30, 0)];
        var segs = Convert(CadUnits.Millimeters, Spline(1, k, pts)).Entities.ShouldHaveSingleItem().Segments;
        segs.Count.ShouldBe(3);
        for (var i = 0; i < 3; i++)
        {
            segs[i].StartPoint.DistanceTo(new Point2(pts[i].X, pts[i].Y)).ShouldBeLessThanOrEqualTo(1e-12);
            segs[i].EndPoint.DistanceTo(new Point2(pts[i + 1].X, pts[i + 1].Y)).ShouldBeLessThanOrEqualTo(1e-12);
        }
    }

    [Fact]
    public void TS6_VisestrukiCvorIRavniDijelovi()
    {
        // Unutarnji čvor višestrukosti 3 (C⁰, raspon nulte duljine se preskače) + kolinearni dio (M_j = 0 → jedna tetiva).
        double[] k = [0, 0, 0, 0, 1, 1, 1, 2, 3, 3, 3, 3];
        CadPoint3[] pts = [P(0, 0), P(10, 0), P(20, 0), P(30, 0), P(40, 20), P(50, -20), P(60, 10), P(70, 0)];
        var curve = NurbsCurve.Create(3, k, pts);
        SplineTessellation.TrySpanBounds(curve, out var bounds).ShouldBeTrue();
        // [0, 1): kolinearne točke, egzaktno M = 0; izračunata ograda nosi samo apsolutni dodatak za zaokruživanje.
        double.IsFinite(bounds[3]).ShouldBeTrue();
        bounds[3].ShouldBeGreaterThanOrEqualTo(0.0);
        bounds[3].ShouldBeLessThanOrEqualTo(1e-12);
        bounds[4].ShouldBe(0.0); // nulti raspon [1, 1)
        bounds[5].ShouldBe(0.0); // nulti raspon [1, 1)

        var u = CadConversion.SplineParameters(curve, isClosed: false);
        u[0].ShouldBe(0.0);
        u[1].ShouldBe(1.0); // jedna tetiva na ravnom rasponu
        (u.Count - 1).ShouldBe(RuleCount(3, k, pts, IdentitySigma));
        var entity = Convert(CadUnits.Millimeters, Spline(3, k, pts)).Entities.ShouldHaveSingleItem();
        var m = Measure(entity.Segments, u, closed: false, curve.End, t => DeBoor(3, k, pts, null, t));
        m.CurveToPolyline.ShouldBeLessThanOrEqualTo(Epsilon + MeasureSlack);
        m.PolylineToCurve.ShouldBeLessThanOrEqualTo(Epsilon + MeasureSlack);
    }

    // ------------------------------------------------------------------ T-S7

    /// <summary>
    /// Parabola P0 = (0, 0), P1 = (1, h), P2 = (2, 0) na [0, 1]: C″ = (0, −4h), M = 4h. Za h = 100 mm egzaktni broj je
    /// točno √(h/(2ε)) = 100 (odstupanje točno ε) — siguran izračun mora dati 101 (faktori prema gore). Za q neposredno
    /// ispod cijelog broja (h·(1 − 1e-9)) daje 100 i odstupanje ostaje ≤ ε.
    /// </summary>
    [Theory]
    [InlineData(100.0, 101)]
    [InlineData(100.0 * (1 + 1e-12), 101)]
    [InlineData(100.0 * (1 - 1e-9), 100)]
    [InlineData(99.0, 100)]
    public void TS7_SiguranBroj_NaGraniciCijelogBroja(double h, int expected)
    {
        double[] k = [0, 0, 0, 1, 1, 1];
        CadPoint3[] pts = [P(0, 0), P(1, h), P(2, 0)];
        var curve = NurbsCurve.Create(2, k, pts);
        SplineTessellation.TryParameters(curve, false, IdentitySigma, Epsilon, out var u, out var chords, out var rejection).ShouldBeTrue(rejection);
        chords.ShouldBe(expected);
        u.Count.ShouldBe(expected + 1);

        var entity = Convert(CadUnits.Millimeters, Spline(2, k, pts)).Entities.ShouldHaveSingleItem();
        var m = Measure(entity.Segments, u, closed: false, curve.End, t => DeBoor(2, k, pts, null, t));
        m.CurveToPolyline.ShouldBeLessThanOrEqualTo(Epsilon + 1e-12);
    }

    // ------------------------------------------------------------------ T-S8

    /// <summary>
    /// Ograda M_j nad slučajnim krivuljama (stupanj 2–5; clampani, neclampani, s višestrukim unutarnjim čvorom;
    /// neracionalni i racionalni): |C″| izmjeren konačnim razlikama vlastitog evaluatora ≤ M_j (provjera implementacije
    /// ograde, ne dokaz; isto kao b1verify2.py, §16.20.9).
    /// </summary>
    [Fact]
    public void TS8_OgradaZakrivljenosti_SlucajneKrivulje_BezKrsenja()
    {
        var rng = new Random(20261019);
        var violations = 0;
        var spans = 0;
        for (var c = 0; c < 300; c++)
        {
            var p = 2 + rng.Next(4);
            var n = p + 1 + rng.Next(6);
            var kind = c % 3; // 0 clampani, 1 neclampani, 2 višestruki unutarnji čvor
            var k = new double[n + p + 1];
            var acc = 0.0;
            for (var i = 0; i < k.Length; i++)
            {
                acc += 0.2 + rng.NextDouble();
                k[i] = acc;
            }

            if (kind != 1)
            {
                for (var i = 0; i <= p; i++)
                {
                    k[i] = k[p];
                    k[k.Length - 1 - i] = k[k.Length - 1 - p];
                }
            }

            if (kind == 2 && n > p + 1)
            {
                var mid = p + 1;
                for (var i = mid; i < Math.Min(mid + p - 1, n); i++)
                {
                    k[i + 1] = k[mid];
                }
            }

            var pts = Enumerable.Range(0, n).Select(_ => P((rng.NextDouble() * 2e4) - 1e4, (rng.NextDouble() * 2e4) - 1e4)).ToArray();
            double[]? w = c % 2 == 0 ? null : Enumerable.Range(0, n).Select(_ => 0.1 + (rng.NextDouble() * 4.9)).ToArray();
            if (!NurbsCurve.TryCreate(p, k, pts, w, out var curve, out _))
            {
                continue;
            }

            SplineTessellation.TrySpanBounds(curve!, out var bounds).ShouldBeTrue();
            for (var j = p; j < n; j++)
            {
                if (!(k[j + 1] > k[j]))
                {
                    continue;
                }

                spans++;
                var len = k[j + 1] - k[j];
                var step = len * 1e-3;
                for (var s = 1; s < 50; s++)
                {
                    var u = k[j] + (len * s / 50);
                    var a = DeBoor(p, k, pts, w, u - step);
                    var b = DeBoor(p, k, pts, w, u);
                    var d = DeBoor(p, k, pts, w, u + step);
                    var ddx = (a.X - (2 * b.X) + d.X) / (step * step);
                    var ddy = (a.Y - (2 * b.Y) + d.Y) / (step * step);
                    var second = Math.Sqrt((ddx * ddx) + (ddy * ddy));
                    if (second > (bounds[j] * (1 + 1e-3)) + 1e-3)
                    {
                        violations++;
                    }
                }
            }
        }

        spans.ShouldBeGreaterThan(500);
        violations.ShouldBe(0);
    }
}
