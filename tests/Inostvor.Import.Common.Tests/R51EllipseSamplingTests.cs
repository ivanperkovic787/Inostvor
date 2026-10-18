using System.Numerics;
using Inostvor.Core.Model.Import;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Import.Common.Tests;

/// <summary>
/// Common v5.1, korak V1 (docs/design/R3-DWG-PLAN.md §16.19, §16.19.9): uzorkovanje elipse sa sigurnim brojem tetiva
/// i domenom D2–D6. Odstupanje se mjeri gusto (64 točke po tetivi, udaljenost do PRIPADNE tetive, što je gornja
/// ograda udaljenosti do polilinije) — empirijska provjera implementacije, ne dokaz (dokaz je §16.19.2).
/// Očekivani brojevi tetiva izračunati su neovisno (Python, isti propis §16.19.5.2) i zapisani u V0 (§16.19.7).
/// </summary>
public sealed class R51EllipseSamplingTests
{
    private const double Epsilon = 0.005; // TessellationTolerance / 2
    private const int SamplesPerChord = 64;

    // ------------------------------------------------------------------ pomoćne

    private static CadEllipse Ellipse(
        double a, double b, double start = 0.0, double end = Math.Tau, bool isFull = true,
        double rotationDeg = 0.0, double cx = 0.0, double cy = 0.0, string handle = "E")
        => new(handle, "0", false, true, new CadPoint3(0, 0, 1), "Ellipse",
            new CadPoint3(cx, cy, 0), 2 * a, 2 * b, rotationDeg, CadEllipseBounds.ParameterRadians, start, end, isFull);

    private static CadLine Line(string handle = "L")
        => new(handle, "0", false, true, new CadPoint3(0, 0, 1), "Line", new CadPoint3(0, 0, 0), new CadPoint3(10, 0, 0));

    private static CadInsert Insert(
        IReadOnlyList<CadEntity> children, double sx = 1, double sy = 1, double rotation = 0,
        CadAngleUnit unit = CadAngleUnit.Degrees, double px = 0, double py = 0)
        => new("I", "0", false, true, new CadPoint3(0, 0, 1), "Insert",
            new Lazy<CadBlock>(() => new CadBlock("B", new CadPoint3(0, 0, 0), children)),
            new CadPoint3(px, py, 0), sx, sy, rotation, unit);

    private static ImportResult Convert(params CadEntity[] entities)
        => CadConversion.Convert(new CadDocument(CadUnits.Millimeters, "Millimeters", entities), ImportSettings.Default);

    private static ImportedEntity ConvertSingle(params CadEntity[] entities)
        => Convert(entities).Entities.ShouldHaveSingleItem();

    /// <summary>Lokalna točka elipse za parametar t (isti oblik kao CadEllipseTests).</summary>
    private static Point2 Local(double a, double b, double t, double rotationDeg, double cx, double cy)
    {
        var r = rotationDeg * Math.PI / 180.0;
        var x = a * Math.Cos(t);
        var y = b * Math.Sin(t);
        return new Point2(cx + (x * Math.Cos(r)) - (y * Math.Sin(r)), cy + (x * Math.Sin(r)) + (y * Math.Cos(r)));
    }

    /// <summary>INSERT bez ishodišta bloka: p' = poz + R(φ)·S·p (row-vector, kao Matrix3x2d).</summary>
    private static Point2 World(Point2 p, double sx, double sy, double rotationDeg, double px, double py)
    {
        var r = rotationDeg * Math.PI / 180.0;
        var x = p.X * sx;
        var y = p.Y * sy;
        return new Point2((x * Math.Cos(r)) - (y * Math.Sin(r)) + px, (x * Math.Sin(r)) + (y * Math.Cos(r)) + py);
    }

    private static double DistanceToSegment(Point2 p, ISegment s)
    {
        var ax = s.StartPoint.X;
        var ay = s.StartPoint.Y;
        var dx = s.EndPoint.X - ax;
        var dy = s.EndPoint.Y - ay;
        var len2 = (dx * dx) + (dy * dy);
        var u = len2 == 0 ? 0 : Math.Clamp((((p.X - ax) * dx) + ((p.Y - ay) * dy)) / len2, 0, 1);
        var qx = ax + (u * dx) - p.X;
        var qy = ay + (u * dy) - p.Y;
        return Math.Sqrt((qx * qx) + (qy * qy));
    }

    /// <summary>Najveća udaljenost krivulje od PRIPADNE tetive (uniformni koraci parametra, kao u kodu).</summary>
    private static double MaxDeviation(ImportedEntity e, double start, double range, Func<double, Point2> curve)
    {
        var n = e.Segments.Count;
        var max = 0.0;
        for (var i = 0; i < n; i++)
        {
            for (var j = 1; j < SamplesPerChord; j++)
            {
                var t = start + (range * (i + ((double)j / SamplesPerChord)) / n);
                max = Math.Max(max, DistanceToSegment(curve(t), e.Segments[i]));
            }
        }

        return max;
    }

    // ------------------------------------------------------------------ T-A1, T-A2: tablica §16.17 / V0

    [Theory]
    [InlineData(30.0, 15.0, false, 173)]  // ellipse_full
    [InlineData(40.0, 16.0, true, 100)]   // ellipse_arc (t 0 → π)
    [InlineData(50.0, 24.4, false, 223)]  // LUBANJA_sub 2580
    [InlineData(59.8, 27.5, false, 243)]  // LUBANJA_sub 2651
    [InlineData(100.0, 10.0, false, 315)] // sintetička 100 × 10
    [InlineData(500.0, 100.0, false, 703)] // sintetička 500 × 100
    public void T_A1_A2_OdstupanjeIspodEpsilonaIBrojTetiva(double a, double b, bool halfArc, int expectedChords)
    {
        var range = halfArc ? Math.PI : Math.Tau;
        var e = ConvertSingle(Ellipse(a, b, 0.0, range, isFull: !halfArc));

        e.Segments.Count.ShouldBe(expectedChords, "N prema §16.19.5.2 (V0)");
        MaxDeviation(e, 0.0, range, t => Local(a, b, t, 0, 0, 0)).ShouldBeLessThanOrEqualTo(Epsilon);
    }

    [Fact]
    public void T_A1_RotiranaPomaknutaElipsa_OdstupanjeIspodEpsilona()
    {
        var e = ConvertSingle(Ellipse(30.0, 15.0, rotationDeg: 37.0, cx: 5.0, cy: -3.0));

        e.Segments.Count.ShouldBe(173);
        MaxDeviation(e, 0.0, Math.Tau, t => Local(30.0, 15.0, t, 37.0, 5.0, -3.0)).ShouldBeLessThanOrEqualTo(Epsilon);
    }

    // ------------------------------------------------------------------ T-A3: luk preko nule

    [Fact]
    public void T_A3_LukPrekoNule_KrajeviSmjerIOdstupanje()
    {
        const double a = 40.0;
        const double b = 20.0;
        const double start = 4.993;
        const double end = 7.573;
        var e = ConvertSingle(Ellipse(a, b, start, end, isFull: false, rotationDeg: 37.0));
        var range = end - start;

        e.Segments.Count.ShouldBe(82);
        Distance(e.Segments[0].StartPoint, Local(a, b, start, 37.0, 0, 0)).ShouldBeLessThan(1e-9, "početak");
        Distance(e.Segments[^1].EndPoint, Local(a, b, end, 37.0, 0, 0)).ShouldBeLessThan(1e-9, "kraj");
        MaxDeviation(e, start, range, t => Local(a, b, t, 37.0, 0, 0)).ShouldBeLessThanOrEqualTo(Epsilon);
    }

    // ------------------------------------------------------------------ T-A4: INSERT (σ_M u svijetu)

    [Theory]
    [InlineData(2.0, 2.0, 244)]
    [InlineData(-1.0, 1.0, 173)]
    [InlineData(3.0, 1.0, 299)]
    [InlineData(1.0, 0.2, 173)]
    public void T_A4_ElipsaPodInsertom_OdstupanjeUSvijetuIspodEpsilona(double sx, double sy, int expectedChords)
    {
        var e = ConvertSingle(Insert([Ellipse(30.0, 15.0)], sx, sy, px: 100.0, py: -50.0));

        e.Segments.Count.ShouldBe(expectedChords);
        MaxDeviation(e, 0.0, Math.Tau, t => World(Local(30.0, 15.0, t, 0, 0, 0), sx, sy, 0, 100.0, -50.0))
            .ShouldBeLessThanOrEqualTo(Epsilon);
    }

    // ------------------------------------------------------------------ T-A5: N > 4096

    [Fact]
    public void T_A5_ViseOd4096Tetiva_OdbijenoSRazlogom_OstaloNetaknuto()
    {
        var r = Convert(Ellipse(50000.0, 25000.0, handle: "BIG"), Line());

        r.Entities.ShouldHaveSingleItem().SourceType.ShouldBe("LINE");
        var w = r.Warnings.Single(x => x.Handle == "BIG");
        w.Code.ShouldBe(ImportWarningCodes.UnsupportedEntity);
        w.Message.ShouldStartWith("ELLIPSE zahtijeva 7025 tetiva za toleranciju 0.005 mm (najviše 4096)");
    }

    // ------------------------------------------------------------------ T-A6: omjer 1, omjer > 1, male poluosi

    [Fact]
    public void T_A6_Omjer1_IOmjerMaloIznad1_IMalePoluosi()
    {
        var circle = ConvertSingle(Ellipse(25.0, 25.0));
        circle.Segments.Count.ShouldBe(158);
        MaxDeviation(circle, 0.0, Math.Tau, t => Local(25.0, 25.0, t, 0, 0, 0)).ShouldBeLessThanOrEqualTo(Epsilon);

        var b = 25.0 * (1 + 1e-10);
        var over = ConvertSingle(Ellipse(25.0, b));
        over.Segments.Count.ShouldBe(158);
        MaxDeviation(over, 0.0, Math.Tau, t => Local(25.0, b, t, 0, 0, 0)).ShouldBeLessThanOrEqualTo(Epsilon);

        ConvertSingle(Ellipse(1e-5, 8e-6)).Segments.Count.ShouldBe(8, "najmanje 8 tetiva");
    }

    // ------------------------------------------------------------------ T-N: siguran N (§16.19.5.2), točan račun

    [Fact]
    public void T_N_KvocijentOkoCijelogBroja_NNikadManjiOdTocnogQ()
    {
        var range = Math.Tau;
        for (var n = 8; n <= 4000; n += 97)
        {
            // σ̄ = 1, ε = 0,005: q = raspon/√(8ε/a) = n za a = 8ε·n²/raspon².
            var axis0 = 8.0 * Epsilon * n * n / (range * range);
            for (var k = -3; k <= 3; k++)
            {
                var axis = Step(axis0, k);
                SafeTessellation.TryChordCount(range, 1.0, axis, Epsilon, 8, out var chords, out _).ShouldBeTrue();
                CoversExactly(chords, range, 1.0, axis, Epsilon).ShouldBeTrue(Inv($"n={n}, k={k}, N={chords}"));
                chords.ShouldBeLessThanOrEqualTo(n + 2, "najviše jedna tetiva iznad nužnog (+ zaokruživanje)");
            }
        }
    }

    [Fact]
    public void T_N_ViseOd4096_Odbijeno()
    {
        SafeTessellation.TryChordCount(Math.Tau, 1.0, 50000.0, Epsilon, 8, out var chords, out var required).ShouldBeFalse();
        chords.ShouldBe(0);
        required.ShouldBe(7025.0);
    }

    /// <summary>Točno: N ≥ q ⇔ N²·8ε ≥ raspon²·σ̄·a (sve vrijednosti binary64 kao točni racionalni brojevi).</summary>
    private static bool CoversExactly(int n, double range, double sigma, double axis, double eps)
    {
        var left = Mul(Mul(Exact(n), Exact(n)), Mul(Exact(8.0), Exact(eps)));
        var right = Mul(Mul(Exact(range), Exact(range)), Mul(Exact(sigma), Exact(axis)));
        return Compare(left, right) >= 0;
    }

    private static double Step(double x, int k)
    {
        for (var i = 0; i < Math.Abs(k); i++)
        {
            x = k > 0 ? Math.BitIncrement(x) : Math.BitDecrement(x);
        }

        return x;
    }

    private static (BigInteger M, int E) Exact(double x)
    {
        var bits = BitConverter.DoubleToInt64Bits(x);
        var exp = (int)((bits >> 52) & 0x7FF);
        var man = bits & 0xFFFFFFFFFFFFFL;
        if (exp == 0)
        {
            exp = 1;
        }
        else
        {
            man |= 1L << 52;
        }

        return (new BigInteger(man) * (bits < 0 ? -1 : 1), exp - 1075);
    }

    private static (BigInteger M, int E) Mul((BigInteger M, int E) a, (BigInteger M, int E) b) => (a.M * b.M, a.E + b.E);

    private static int Compare((BigInteger M, int E) a, (BigInteger M, int E) b)
    {
        var e = Math.Min(a.E, b.E);
        return (a.M << (a.E - e)).CompareTo(b.M << (b.E - e));
    }

    // ------------------------------------------------------------------ D2–D6

    [Theory]
    [InlineData(450.0, 90.0)]
    [InlineData(-400.0, -40.0)]
    [InlineData(720.0, 0.0)]
    [InlineData(360.0, 0.0)]
    [InlineData(-360.0, 0.0)]
    public void D2_KutInsertaUStupnjevima_ReduciraSeModulo360_IstaRotacija(double angle, double reduced)
    {
        var big = ConvertSingle(Insert([Ellipse(30.0, 15.0)], rotation: angle));
        var small = ConvertSingle(Insert([Ellipse(30.0, 15.0)], rotation: reduced));

        big.Segments.Count.ShouldBe(small.Segments.Count);
        for (var i = 0; i < big.Segments.Count; i++)
        {
            Distance(big.Segments[i].StartPoint, small.Segments[i].StartPoint).ShouldBeLessThanOrEqualTo(1e-12, Inv($"segment {i}"));
        }
    }

    [Fact]
    public void D2_KutInsertaURadijanimaIzvan2Pi_OdbijaSamoElipsu()
    {
        var r = Convert(Insert([Ellipse(30.0, 15.0, handle: "E1"), Line("L1")], rotation: 7.0, unit: CadAngleUnit.Radians));

        r.Entities.ShouldHaveSingleItem().SourceType.ShouldBe("INSERT/LINE");
        var w = r.Warnings.Single(x => x.Handle == "E1");
        w.Code.ShouldBe(ImportWarningCodes.UnsupportedEntity);
        w.Message.ShouldStartWith("ELLIPSE: INSERT s kutom rotacije 7 rad izvan podržanog raspona");
    }

    [Fact]
    public void D3_ParametarIzvan64_Odbijeno()
    {
        var w = Convert(Ellipse(30.0, 15.0, start: 100.0, end: 101.0, isFull: false)).Warnings
            .Single(x => x.Code == ImportWarningCodes.UnsupportedEntity);
        w.Message.ShouldBe("ELLIPSE s parametrom 100 rad izvan [-64, 64] i preskočena je.");
    }

    [Fact]
    public void D4_OvojnicaIznad1e9_Odbijeno()
    {
        var w = Convert(Ellipse(30.0, 15.0, cx: 2e9)).Warnings.Single(x => x.Code == ImportWarningCodes.UnsupportedEntity);
        w.Message.ShouldStartWith("ELLIPSE: koordinate izvan podržanog raspona (ovojnica");
    }

    [Theory]
    [InlineData(1e-9)] // σ̄·a ≈ 3·10⁻⁸ < 10⁻⁶
    [InlineData(1e5)]  // σ̄·a ≈ 3·10⁶ > 10⁶
    public void D5_VelicinaPodTransformacijomIzvanRaspona_Odbijeno(double scale)
    {
        var w = Convert(Insert([Ellipse(30.0, 15.0)], scale, scale)).Warnings.Single(x => x.Code == ImportWarningCodes.UnsupportedEntity);
        w.Message.ShouldStartWith("ELLIPSE: veličina pod transformacijom");
    }

    [Fact]
    public void D6_MjeriloInsertaIspod2naMinus500_Odbijeno()
    {
        var w = Convert(Insert([Ellipse(30.0, 15.0)], 1e-160, 1e-160)).Warnings.Single(x => x.Code == ImportWarningCodes.UnsupportedEntity);
        w.Message.ShouldBe("ELLIPSE: međurezultat transformacije INSERT-a izvan podržanog numeričkog raspona, preskočena.");
    }

    [Fact]
    public void D6_SicusnaRotacijaElipse_Odbijeno()
    {
        var w = Convert(Ellipse(30.0, 15.0, rotationDeg: 1e-160)).Warnings.Single(x => x.Code == ImportWarningCodes.UnsupportedEntity);
        w.Message.ShouldBe("ELLIPSE: numerički međurezultat izvan podržanog raspona, preskočena.");
    }

    [Fact]
    public void UnutarDomene_ZadrzanoUpozorenjeTessellacije()
        => Convert(Ellipse(30.0, 15.0)).Warnings.ShouldHaveSingleItem().Code.ShouldBe(ImportWarningCodes.EllipseTessellated);

    private static double Distance(Point2 p, Point2 q) => Math.Sqrt(((p.X - q.X) * (p.X - q.X)) + ((p.Y - q.Y) * (p.Y - q.Y)));

    private static string Inv(FormattableString s) => FormattableString.Invariant(s);
}
