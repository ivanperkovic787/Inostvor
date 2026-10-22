using System.Globalization;
using System.Text.Json;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Kernel;
using Shouldly;
using Xunit;
using Xunit.Abstractions;

namespace Inostvor.Import.Common.Tests;

/// <summary>
/// R3 P-B (docs/design/R3-DWG-PLAN.md §12.14, §12.14a, §12.14b): periodični zapis „jedan period" (DWG) kroz
/// <see cref="NurbsCurve.TryCreatePeriodic"/>. Reference su ISKLJUČIVO neovisne (<c>periodic-refs.json</c>, ezdxf nad sirovim
/// DXF-om) — nikad <see cref="NurbsCurve"/> sam sebi. DWG nizovi: <c>periodic-dwg-raw.json</c> (ACadSharp 3.8.0, bez obrade).
/// Primarni: B1–B5, B7; B6 struktura uzorkovanja; B8 sekundarno. Tolerancije su zaključane u planu — pad = STOP.
/// </summary>
public sealed class R3PeriodicSplineTests
{
    private const double PointTolerance = 1e-9;      // · dijagonala gabarita (B1, B2, B3, B4 šav)
    private const double TangentAngleTolerance = 1e-7; // rad (B4)
    private const double WeightEffect = 1e-3;        // · dijagonala (B5 b, c, d-unutar)
    private const double WeightLocality = 1e-12;     // · dijagonala (B5 d-izvan)

    private static readonly Lazy<Fixtures> Data = new(Fixtures.Load);
    private readonly ITestOutputHelper _output;

    public R3PeriodicSplineTests(ITestOutputHelper output) => _output = output;

    public static TheoryData<string> Samples => new() { "S1_Closed", "S2_rational", "S3_periodic_deg2" };

    // ------------------------------------------------------------------ B1 / B2 / B3

    [Theory]
    [MemberData(nameof(Samples))]
    public void B1_DwgPeriodicni_JednakNeovisnojReferenci_CijelaDomena(string name)
    {
        var (r, d) = Data.Value.Get(name);
        var curve = Periodic(d);
        var worst = MaxDeviation(curve, r.ReferencePoints);
        _output.WriteLine(Inv($"{name}: {r.ReferencePoints.Count} referentnih u, max odstupanje {worst:0.###E+0} (prag {PointTolerance * r.Diagonal:0.###E+0})"));
        worst.ShouldBeLessThanOrEqualTo(PointTolerance * r.Diagonal);
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void B2_DxfSiroviStandardni_JednakNeovisnojReferenci_CijelaDomena(string name)
    {
        var (r, _) = Data.Value.Get(name);
        var curve = Standard(r);
        var worst = MaxDeviation(curve, r.ReferencePoints);
        _output.WriteLine(Inv($"{name}: max odstupanje {worst:0.###E+0}"));
        worst.ShouldBeLessThanOrEqualTo(PointTolerance * r.Diagonal);
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void B3_DxfIDwg_IstaDomenaIIsteTocke(string name)
    {
        var (r, d) = Data.Value.Get(name);
        var dwg = Periodic(d);
        var dxf = Standard(r);
        dwg.Start.ShouldBe(dxf.Start);
        dwg.End.ShouldBe(dxf.End);
        dwg.Start.ShouldBe(r.Domain0);
        dwg.End.ShouldBe(r.Domain1);

        var us = r.ReferencePoints.Select(p => p.U)
            .Concat(Enumerable.Range(0, 10_000).Select(k => r.Domain0 + ((r.Domain1 - r.Domain0) * k / 9_999.0)));
        var worst = us.Max(u => Distance(dwg.Evaluate(u), dxf.Evaluate(u)));
        _output.WriteLine(Inv($"{name}: max |C_DWG − C_DXF| {worst:0.###E+0}"));
        worst.ShouldBeLessThanOrEqualTo(PointTolerance * r.Diagonal);
    }

    // ------------------------------------------------------------------ B4

    [Theory]
    [MemberData(nameof(Samples))]
    public void B4_Sav_ZatvaranjeITangentePremaReferenci(string name)
    {
        var (r, d) = Data.Value.Get(name);
        var curve = Periodic(d);
        var gap = Distance(curve.Evaluate(curve.Start), curve.Evaluate(curve.End));
        gap.ShouldBeLessThanOrEqualTo(PointTolerance * r.Diagonal);

        // Jednostrane razlike drugog reda (greška O(h²)), h = 1e-6 · T; usporedba s NEOVISNIM tangentama na oba kraja.
        var h = 1e-6 * (curve.End - curve.Start);
        var startTangent = Sub(Scale(curve.Evaluate(curve.Start), -3), Sub(Scale(curve.Evaluate(curve.Start + (2 * h)), 1), Scale(curve.Evaluate(curve.Start + h), 4)));
        var endTangent = Sub(Sub(Scale(curve.Evaluate(curve.End), 3), Scale(curve.Evaluate(curve.End - h), 4)), Scale(curve.Evaluate(curve.End - (2 * h)), -1));
        var a0 = Angle(startTangent, r.StartTangent);
        var a1 = Angle(endTangent, r.EndTangent);
        _output.WriteLine(Inv($"{name}: šav {gap:0.###E+0}, kut tangente početak {a0:0.###E+0}, kraj {a1:0.###E+0} rad"));
        a0.ShouldBeLessThanOrEqualTo(TangentAngleTolerance);
        a1.ShouldBeLessThanOrEqualTo(TangentAngleTolerance);
    }

    // ------------------------------------------------------------------ B5 (S2)

    [Fact]
    public void B5_Tezine_SudjelujuIPoravnateSuSaSvojimTockama()
    {
        var (r, d) = Data.Value.Get("S2_rational");
        d.Weights.Length.ShouldBe(d.Points.Length);
        d.Weights.Any(w => w != 1.0).ShouldBeTrue();

        // (a) s težinama = B1 (sidro).
        var withWeights = Periodic(d);
        MaxDeviation(withWeights, r.ReferencePoints).ShouldBeLessThanOrEqualTo(PointTolerance * r.Diagonal);

        // (b) bez težina; (c) težine ciklički pomaknute za 1 prema točkama.
        var noWeights = Periodic(d with { Weights = [] });
        var rotated = Periodic(d with { Weights = [.. d.Weights.Skip(1), d.Weights[0]] });
        var devB = MaxDeviation(noWeights, r.ReferencePoints);
        var devC = MaxDeviation(rotated, r.ReferencePoints);
        _output.WriteLine(Inv($"(b) bez težina {devB:0.###E+0}; (c) pomaknute težine {devC:0.###E+0}; prag > {WeightEffect * r.Diagonal:0.###E+0}"));
        devB.ShouldBeGreaterThan(WeightEffect * r.Diagonal);
        devC.ShouldBeGreaterThan(WeightEffect * r.Diagonal);
    }

    [Fact]
    public void B5d_Tezina_LokalnaUnutarPotporeSvojeBaze()
    {
        var (r, d) = Data.Value.Get("S2_rational");
        var n = d.Points.Length;
        var p = d.Degree;
        const int k = 0;
        d.Weights[k].ShouldBe(2.0);

        // Indeks u proširenom zapisu: i = (k + p) mod n; jedina pojava (duplikati samo za k ≥ n − p).
        var (q, w, e) = NurbsCurve.ExtendPeriodic(p, d.Knots, d.Points, d.Weights);
        var s = ((n - p) % n + n) % n;
        var i = (k + p) % n;
        i.ShouldBe(3);
        Enumerable.Range(0, n + p).Where(j => (j + s) % n == k).ToArray().ShouldBe(new[] { i });
        q[i].ShouldBe(d.Points[k]);
        w![i].ShouldBe(2.0);

        // Potpora N_{i,p}: [E[i], E[i+p+1]) — iz proširenog vektora čvorova, ne iz konstante.
        var lo = e[i];
        var hi = e[i + p + 1];
        _output.WriteLine(Inv($"i={i}, potpora [{lo:R}, {hi:R}], domena [{r.Domain0:R}, {r.Domain1:R}]"));
        lo.ShouldBeGreaterThanOrEqualTo(r.Domain0);
        hi.ShouldBeLessThanOrEqualTo(r.Domain1);

        var c0 = Periodic(d);
        var changed = d.Weights.ToArray();
        changed[k] = 1.0;
        var c1 = Periodic(d with { Weights = changed });

        var outside = r.ReferencePoints.Select(x => x.U)
            .Concat(Enumerable.Range(0, 10_000).Select(j => r.Domain0 + ((r.Domain1 - r.Domain0) * j / 9_999.0)))
            .Where(u => u < lo || u > hi)
            .ToList();
        var inside = Enumerable.Range(1, 64).Select(j => lo + ((hi - lo) * j / 65.0)).ToList();
        var devOut = outside.Max(u => Distance(c0.Evaluate(u), c1.Evaluate(u)));
        var devIn = inside.Max(u => Distance(c0.Evaluate(u), c1.Evaluate(u)));
        _output.WriteLine(Inv($"izvan potpore ({outside.Count} u): {devOut:0.###E+0}; unutar (64 u): {devIn:0.###E+0}"));
        devOut.ShouldBeLessThanOrEqualTo(WeightLocality * r.Diagonal);
        devIn.ShouldBeGreaterThan(WeightEffect * r.Diagonal);
    }

    // ------------------------------------------------------------------ B6

    [Theory]
    [MemberData(nameof(Samples))]
    public void B6_UzorkovanjeKrozPretvorbu_JednaZatvorenaKonturaNaKrivulji(string name)
    {
        var (r, d) = Data.Value.Get(name);
        var (units, scale) = r.Insunits switch
        {
            4 => (CadUnits.Millimeters, 1.0),
            1 => (CadUnits.Inches, 25.4),
            _ => throw new InvalidOperationException("Neočekivane jedinice uzorka: " + r.Insunits.ToString(CultureInfo.InvariantCulture)),
        };
        var spline = new CadSpline(d.Handle, "0", false, true, new CadPoint3(0, 0, 1), "Spline", d.Degree, d.Knots, d.Points, d.Weights,
            CadClosure.Closed, CadClosureSource.SourceFlag, CadSplineForm.PeriodicOnePeriod);
        var result = CadConversion.Convert(new CadDocument(units, units.ToString(), [spline]), ImportSettings.Default);

        var entity = result.Entities.ShouldHaveSingleItem();
        result.Warnings.ShouldAllBe(x => x.Code == ImportWarningCodes.SplineTessellated);
        var curve = Periodic(d);
        // B1 (§16.20, namjerna promjena B): parametri pravila po rasponima (uz mjerilo jedinica) umjesto uniformnih u_j.
        var parameters = CadConversion.SplineParameters(curve, isClosed: true, scale);
        var segs = entity.Segments;
        segs.Count.ShouldBe(parameters.Count);

        // Zatvorena: kraj zadnjeg = početak prvog; uzastopni segmenti spojeni.
        segs[^1].EndPoint.DistanceTo(segs[0].StartPoint).ShouldBeLessThanOrEqualTo(Tolerance.Geometric);
        for (var j = 1; j < segs.Count; j++)
        {
            segs[j - 1].EndPoint.DistanceTo(segs[j].StartPoint).ShouldBeLessThanOrEqualTo(Tolerance.Geometric);
        }

        // Nijedan segment kraći od praga ContourBuildera.
        segs.Min(x => x.Length).ShouldBeGreaterThanOrEqualTo(ContourBuildSettings.Default.MinimumSegmentLength);

        // Vrhovi su točke krivulje u parametrima pravila B1 (§16.20); krivulja je sidrena B1 (P-B).
        var count = parameters.Count;
        var worstVertex = 0.0;
        for (var j = 0; j < count; j++)
        {
            var c = curve.Evaluate(parameters[j]);
            var v = segs[j].StartPoint;
            worstVertex = Math.Max(worstVertex, Math.Sqrt(Sq(v.X - (c.X * scale)) + Sq(v.Y - (c.Y * scale))));
        }

        worstVertex.ShouldBeLessThanOrEqualTo(PointTolerance * r.Diagonal * scale);

        // Informativno (nema brojčane tolerancije teselacije u produkciji — vidi izvještaj P-B): udaljenost neovisnih
        // referentnih točaka od dobivenog poligona.
        var hausdorff = r.ReferencePoints.Max(rp => DistanceToPolygon(rp.X * scale, rp.Y * scale, segs));
        _output.WriteLine(Inv($"{name}: segmenata {segs.Count}, vrh–krivulja {worstVertex:0.###E+0} mm, referenca→poligon {hausdorff:0.####} mm (informativno)"));
    }

    // ------------------------------------------------------------------ B7

    // CA1861: nizovi kao statička polja, ne konstantni argumenti.
    private static readonly double[] None = [];
    private static readonly double[] K01234 = [0, 1, 2, 3, 4];
    private static readonly double[] K0123 = [0, 1, 2, 3];
    private static readonly double[] KNaN = [0, 1, double.NaN, 3, 4];
    private static readonly double[] KDecreasing = [0, 2, 1, 3, 4];
    private static readonly double[] KEqual = [1, 1, 1, 1, 1];
    private static readonly double[] KTriple = [0, 1, 1, 1, 4];
    private static readonly double[] KCyclic = [0, 0, 2, 3, 3];
    private static readonly double[] Square = [0, 0, 10, 0, 10, 10, 0, 10];
    private static readonly double[] SquareNaN = [0, 0, 10, 0, 10, double.NaN, 0, 10];
    private static readonly double[] W3 = [1, 1, 1];
    private static readonly double[] WZero = [1, 0, 1, 1];
    private static readonly double[] WNaN = [1, double.NaN, 1, 1];
    private static readonly CadPoint3[] SquarePoints = [new(0, 0, 0), new(10, 0, 0), new(10, 10, 0), new(0, 10, 0)];
    private static readonly CadClosure[] NotClosed = [CadClosure.Open, CadClosure.Unknown];

    public static TheoryData<string, int, double[], double[], double[], string> InvalidCases => new()
    {
        { "V2-0", 0, K01234, Square, None, "stupanj izvan 1 … 10" },
        { "V2-11", 11, K01234, Square, None, "stupanj izvan 1 … 10" },
        { "V3", 4, K01234, Square, None, "premalo kontrolnih točaka za stupanj" },
        { "V4", 2, K0123, Square, None, "broj čvorova nije n + 1" },
        { "V5-cvor-NaN", 2, KNaN, Square, None, "nekonačne vrijednosti ili opadajući čvorovi" },
        { "V5-opadajuci", 2, KDecreasing, Square, None, "nekonačne vrijednosti ili opadajući čvorovi" },
        { "V5-tocka-NaN", 2, K01234, SquareNaN, None, "nekonačne vrijednosti ili opadajući čvorovi" },
        { "V6", 2, KEqual, Square, None, "prazan period" },
        { "V7-unutarnji", 2, KTriple, Square, None, "višestrukost čvora veća od stupnja (neprovjereno)" },
        { "V7-ciklicki", 2, KCyclic, Square, None, "višestrukost čvora veća od stupnja (neprovjereno)" },
        { "V8-broj", 2, K01234, Square, W3, "neispravne težine" },
        { "V8-nula", 2, K01234, Square, WZero, "neispravne težine" },
        { "V8-NaN", 2, K01234, Square, WNaN, "neispravne težine" },
    };

    [Theory]
    [MemberData(nameof(InvalidCases))]
    public void B7_NeispravanPeriodicniUlaz_OdbijenSTocnimRazlogom(string label, int degree, double[] knots, double[] xy, double[] weights, string expected)
    {
        var points = Enumerable.Range(0, xy.Length / 2).Select(i => new CadPoint3(xy[2 * i], xy[(2 * i) + 1], 0)).ToArray();
        NurbsCurve.TryCreatePeriodic(degree, knots, points, weights, out var curve, out var problem).ShouldBeFalse(label);
        curve.ShouldBeNull(label);
        problem.ShouldBe(expected, label);
    }

    [Fact]
    public void B7_V1_PeriodicniBezOznakeZatvorenosti_OdbijenUPretvorbi()
    {
        foreach (var closure in NotClosed)
        {
            var spline = new CadSpline("P1", "0", false, true, new CadPoint3(0, 0, 1), "Spline", 2, K01234, SquarePoints, None, closure,
                CadClosureSource.None, CadSplineForm.PeriodicOnePeriod);
            var result = CadConversion.Convert(new CadDocument(CadUnits.Millimeters, "Millimeters", [spline]), ImportSettings.Default);
            result.Entities.ShouldBeEmpty();
            var w = result.Warnings.ShouldHaveSingleItem();
            w.Code.ShouldBe(ImportWarningCodes.DegenerateEntity);
            w.Message.ShouldBe("Periodični SPLINE: periodični zapis bez oznake zatvorenosti — preskočen.");
            w.Handle.ShouldBe("P1");
        }
    }

    [Fact]
    public void B7_ValjanSintetskiUlaz_Prihvacen()
    {
        NurbsCurve.TryCreatePeriodic(2, K01234, SquarePoints, None, out var curve, out var problem).ShouldBeTrue(problem);
        curve!.Start.ShouldBe(0.0);
        curve.End.ShouldBe(4.0);
    }

    // ------------------------------------------------------------------ B8 (sekundarno)

    [Theory]
    [MemberData(nameof(Samples))]
    public void B8_Sekundarno_GabaritPovrsinaDuljinaList(string name)
    {
        var (r, d) = Data.Value.Get(name);
        var curve = Periodic(d);
        const int bboxSamples = 262_145;
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        for (var j = 0; j < bboxSamples; j++)
        {
            var c = curve.Evaluate(curve.Start + ((curve.End - curve.Start) * j / (bboxSamples - 1)));
            minX = Math.Min(minX, c.X);
            minY = Math.Min(minY, c.Y);
            maxX = Math.Max(maxX, c.X);
            maxY = Math.Max(maxY, c.Y);
        }

        var bboxDev = new[] { minX - r.BboxMin[0], minY - r.BboxMin[1], maxX - r.BboxMax[0], maxY - r.BboxMax[1] }.Max(Math.Abs);
        bboxDev.ShouldBeLessThanOrEqualTo(1e-6 * r.Diagonal);

        // Gusti zatvoreni poligon (2¹⁸ točaka).
        var pts = curve.Sample(262_144, closed: true);
        double area = 0, length = 0;
        for (var j = 0; j < pts.Count; j++)
        {
            var a = pts[j];
            var b = pts[(j + 1) % pts.Count];
            area += (a.X * b.Y) - (b.X * a.Y);
            length += a.DistanceTo(b);
        }

        area = Math.Abs(area) / 2;
        var relArea = Math.Abs(area - r.Area) / r.Area;
        var relLength = Math.Abs(length - r.Length) / r.Length;
        var listArea = Math.Abs(area - r.ListArea) / r.ListArea;
        var listLength = Math.Abs(length - r.ListLength) / r.ListLength;
        _output.WriteLine(Inv($"{name}: gabarit {bboxDev:0.###E+0}; površina rel {relArea:0.###E+0}; duljina rel {relLength:0.###E+0}; LIST površina {listArea:0.###E+0}, duljina {listLength:0.###E+0}"));
        relArea.ShouldBeLessThanOrEqualTo(1e-8);
        relLength.ShouldBeLessThanOrEqualTo(1e-7);
        listArea.ShouldBeLessThanOrEqualTo(1e-5);
        listLength.ShouldBeLessThanOrEqualTo(1e-5);
    }

    // ------------------------------------------------------------------ pomoćno

    private static NurbsCurve Periodic(DwgSpline d)
    {
        NurbsCurve.TryCreatePeriodic(d.Degree, d.Knots, d.Points, d.Weights, out var curve, out var problem).ShouldBeTrue(problem);
        return curve!;
    }

    private static NurbsCurve Standard(RefSample r)
    {
        NurbsCurve.TryCreate(r.RawDegree, r.RawKnots, r.RawPoints, r.RawWeights, out var curve, out var problem).ShouldBeTrue(problem);
        return curve!;
    }

    private static double MaxDeviation(NurbsCurve curve, IReadOnlyList<RefPoint> refs)
        => refs.Max(p => Distance(curve.Evaluate(p.U), new CadPoint3(p.X, p.Y, p.Z)));

    private static double Distance(CadPoint3 a, CadPoint3 b) => Math.Sqrt(Sq(a.X - b.X) + Sq(a.Y - b.Y) + Sq(a.Z - b.Z));

    private static double Sq(double v) => v * v;

    private static CadPoint3 Scale(CadPoint3 a, double f) => new(a.X * f, a.Y * f, a.Z * f);

    private static CadPoint3 Sub(CadPoint3 a, CadPoint3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

    private static double Angle(CadPoint3 a, double[] b)
    {
        var la = Math.Sqrt(Sq(a.X) + Sq(a.Y) + Sq(a.Z));
        var lb = Math.Sqrt(Sq(b[0]) + Sq(b[1]) + Sq(b[2]));
        var cross = Math.Sqrt(Sq((a.Y * b[2]) - (a.Z * b[1])) + Sq((a.Z * b[0]) - (a.X * b[2])) + Sq((a.X * b[1]) - (a.Y * b[0])));
        var dot = (a.X * b[0]) + (a.Y * b[1]) + (a.Z * b[2]);
        return Math.Atan2(cross / (la * lb), dot / (la * lb));
    }

    private static double DistanceToPolygon(double px, double py, IReadOnlyList<Inostvor.Kernel.Primitives.ISegment> segs)
    {
        var best = double.MaxValue;
        foreach (var s in segs)
        {
            var (ax, ay, bx, by) = (s.StartPoint.X, s.StartPoint.Y, s.EndPoint.X, s.EndPoint.Y);
            var dx = bx - ax;
            var dy = by - ay;
            var len2 = (dx * dx) + (dy * dy);
            var t = len2 == 0 ? 0 : Math.Clamp((((px - ax) * dx) + ((py - ay) * dy)) / len2, 0, 1);
            best = Math.Min(best, Math.Sqrt(Sq(px - ax - (t * dx)) + Sq(py - ay - (t * dy))));
        }

        return best;
    }

    private static string Inv(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------ fiksture

    private sealed record RefPoint(double U, double X, double Y, double Z);

    private sealed record RefSample(
        double Domain0, double Domain1, IReadOnlyList<RefPoint> ReferencePoints, double[] StartTangent, double[] EndTangent,
        double Area, double Length, double[] BboxMin, double[] BboxMax, double Diagonal, double ListArea, double ListLength,
        int Insunits, int RawDegree, double[] RawKnots, CadPoint3[] RawPoints, double[] RawWeights);

    private sealed record DwgSpline(string Handle, int Degree, double[] Knots, CadPoint3[] Points, double[] Weights);

    private sealed class Fixtures
    {
        private readonly Dictionary<string, (RefSample, DwgSpline)> _samples = new(StringComparer.Ordinal);

        public (RefSample Ref, DwgSpline Dwg) Get(string name) => _samples[name];

        public static Fixtures Load()
        {
            var folder = Path.Combine(Acis.AcisRegionReaderTests.RepoRoot(), "tests", "TestData", "References", "R3");
            using var refs = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "periodic-refs.json")));
            using var dwg = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "periodic-dwg-raw.json")));
            var f = new Fixtures();
            foreach (var sample in refs.RootElement.GetProperty("samples").EnumerateObject())
            {
                var s = sample.Value;
                var us = s.GetProperty("u").EnumerateArray().Select(x => x.GetDouble()).ToArray();
                var pts = s.GetProperty("points").EnumerateArray().Select(Vec).ToArray();
                var points = us.Select((u, i) => new RefPoint(u, pts[i][0], pts[i][1], pts[i][2]))
                    .Concat(s.GetProperty("knotPoints").EnumerateArray().Select(k =>
                    {
                        var v = Vec(k.GetProperty("point"));
                        return new RefPoint(k.GetProperty("u").GetDouble(), v[0], v[1], v[2]);
                    }))
                    .ToList();
                var raw = s.GetProperty("raw");
                var bbox = s.GetProperty("bbox");
                var list = s.GetProperty("autocadList");
                var domain = s.GetProperty("domain");
                var refSample = new RefSample(
                    domain[0].GetDouble(), domain[1].GetDouble(), points,
                    Vec(s.GetProperty("start").GetProperty("unitTangent")), Vec(s.GetProperty("end").GetProperty("unitTangent")),
                    s.GetProperty("area").GetDouble(), s.GetProperty("length").GetDouble(),
                    Vec(bbox.GetProperty("min")), Vec(bbox.GetProperty("max")), bbox.GetProperty("diagonal").GetDouble(),
                    list.GetProperty("area").GetDouble(), list.GetProperty("circumference").GetDouble(),
                    s.GetProperty("insunits").GetInt32(),
                    raw.GetProperty("degree").GetInt32(),
                    raw.GetProperty("knots").EnumerateArray().Select(x => x.GetDouble()).ToArray(),
                    raw.GetProperty("controlPoints").EnumerateArray().Select(Point).ToArray(),
                    raw.GetProperty("weights").EnumerateArray().Select(x => x.GetDouble()).ToArray());

                var dw = dwg.RootElement.GetProperty("samples").GetProperty(sample.Name);
                var dwgSpline = new DwgSpline(
                    dw.GetProperty("handle").GetString()!,
                    dw.GetProperty("degree").GetInt32(),
                    dw.GetProperty("knots").EnumerateArray().Select(x => x.GetDouble()).ToArray(),
                    dw.GetProperty("controlPoints").EnumerateArray().Select(Point).ToArray(),
                    dw.GetProperty("weights").EnumerateArray().Select(x => x.GetDouble()).ToArray());
                f._samples[sample.Name] = (refSample, dwgSpline);
            }

            return f;
        }

        private static double[] Vec(JsonElement e) => e.EnumerateArray().Select(x => x.GetDouble()).ToArray();

        private static CadPoint3 Point(JsonElement e)
        {
            var v = Vec(e);
            return new CadPoint3(v[0], v[1], v.Length > 2 ? v[2] : 0);
        }
    }
}
