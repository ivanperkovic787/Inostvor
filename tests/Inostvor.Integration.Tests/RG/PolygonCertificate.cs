using System.Numerics;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Integration.Tests.RG;

/// <summary>
/// RGD3 v3 (artifacts/c6/w1/rgd3-prijedlog.md, dopune v2/v3): certifikat usporedbe dva zatvorena poligona zadana
/// IZRAČUNATIM vrhovima (isti vrhovi nad kojima test računa površinu). Sve tvrdnje su o tim poligonima:
/// <list type="bullet">
/// <item>P1 jednostavnost — egzaktni predikat orijentacije (dijadski racionalni brojevi, <see cref="BigInteger"/>),
/// plutajući filtar sa Shewchukovom granicom samo ubrzava;</item>
/// <item>P2 orijentacija — predznak površine samo ako |Ŝ| &gt; certificirana pogreška;</item>
/// <item>δ⁺ — diskretni Fréchet nad vrhovima (DP), zaokružen prema gore: δ⁺ = fl(fl(δ̂ + 2⁻⁵⁰⁰)·(1 + 2⁻⁴⁰)) ≥ prava
/// najveća udaljenost u spajanju (dokaz u dopuni v4); po Lemi 0 to je gornja ograda kontinuirane Fréchetove udaljenosti;</item>
/// <item>granica površine (Teorem v3): |P_A − P_B| ≤ 2δL + πδ², uz a posteriori pogreške izračuna.</item>
/// </list>
/// Ako P1 ili P2 nije dokazivo, rezultat je „nedokazivo" (test pada), nikad tihi prolaz.
/// </summary>
internal static class PolygonCertificate
{
    private const double Unit = 1.1102230246251565E-16; // 2⁻⁵³

    /// <summary>Shewchuk, ccwerrboundA = (3 + 16ε)ε, ε = 2⁻⁵³.</summary>
    private const double CcwErrBoundA = (3.0 + (16.0 * Unit)) * Unit;

    /// <summary>a posteriori rezerva za zbrojeve N članova (N ≤ 2²⁰ → γ_{2N+4} ≤ 2,4·10⁻¹⁰ &lt; 2⁻³⁰).</summary>
    private static readonly double SumSlack = 1.0 + Math.ScaleB(1.0, -30);

    private static readonly double DistanceSlack = 1.0 + Math.ScaleB(1.0, -40);

    private static readonly double Tiny = Math.ScaleB(1.0, -500);

    /// <summary>π prema gore (Math.PI &lt; π).</summary>
    private static readonly double PiUpper = Math.PI * (1.0 + Math.ScaleB(1.0, -50));

    internal const int MaxVertices = 1 << 20;

    internal sealed record Result(
        bool Provable, string? Reason, double FrechetUpper, double AreaA, double AreaB, double AreaDifference, double AreaBound);

    internal static Result Certify(List<Point2> a, List<Point2> b)
    {
        if (a.Count < 3 || b.Count < 3 || a.Count > MaxVertices || b.Count > MaxVertices)
        {
            return Fail("broj vrhova izvan [3, 2^20]");
        }

        if (!IsSimple(a) || !IsSimple(b))
        {
            return Fail("poligon nije dokazivo jednostavan (P1)");
        }

        var (sa, ea) = TwiceSignedArea(a);
        var (sb, eb) = TwiceSignedArea(b);
        if (!(Math.Abs(sa) > ea) || !(Math.Abs(sb) > eb))
        {
            return Fail("predznak površine nije certificiran (P2)");
        }

        var bb = b;
        if (Math.Sign(sa) != Math.Sign(sb))
        {
            bb = [.. b];
            bb.Reverse();
        }

        var delta = FrechetUpper(a, bb);
        var areaA = Math.Abs(sa) / 2.0;
        var areaB = Math.Abs(sb) / 2.0;
        var length = Math.Min(Length(a), Length(b)) * SumSlack;
        var bound = (((2.0 * delta * length) + (PiUpper * delta * delta)) * SumSlack) + (((ea + eb) / 2.0) * SumSlack);
        return new Result(true, null, delta, areaA, areaB, Math.Abs(areaA - areaB), bound);
    }

    private static Result Fail(string reason) => new(false, reason, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN);

    /// <summary>
    /// Dvostruka predznačena površina istim redoslijedom kao <c>RgStepDTests.Area</c> (parovi (q, p) uzastopnih vrhova,
    /// zatim zatvaranje (zadnji, prvi)) i a posteriori granica pogreške γ_{N+1}·Σ(|q_x p_y| + |p_x q_y|) (Higham, pogl. 3),
    /// zaokružena prema gore.
    /// </summary>
    internal static (double Twice, double Error) TwiceSignedArea(List<Point2> v)
    {
        var sum = 0.0;
        var mag = 0.0;
        for (var i = 1; i < v.Count; i++)
        {
            var q = v[i - 1];
            var p = v[i];
            sum += (q.X * p.Y) - (p.X * q.Y);
            mag += Math.Abs(q.X * p.Y) + Math.Abs(p.X * q.Y);
        }

        var last = v[^1];
        var first = v[0];
        sum += (last.X * first.Y) - (first.X * last.Y);
        mag += Math.Abs(last.X * first.Y) + Math.Abs(first.X * last.Y);
        var n = v.Count + 1.0;
        var gamma = n * Unit / (1.0 - (n * Unit));
        return (sum, gamma * mag * SumSlack * SumSlack);
    }

    internal static double Length(List<Point2> v)
    {
        var sum = 0.0;
        for (var i = 0; i < v.Count; i++)
        {
            sum += v[i].DistanceTo(v[(i + 1) % v.Count]);
        }

        return sum;
    }

    /// <summary>
    /// Diskretni Fréchet zatvorenih nizova: B ciklički pomaknut na vrh najbliži a₀; DP od (0, 0) do (M, K), indeks M ≡ a₀,
    /// K ≡ b₀. Vraća δ⁺ = fl(fl(δ̂ + 2⁻⁵⁰⁰)·(1 + 2⁻⁴⁰)).
    /// </summary>
    internal static double FrechetUpper(List<Point2> a, List<Point2> b)
    {
        var start = 0;
        var best = double.PositiveInfinity;
        for (var j = 0; j < b.Count; j++)
        {
            var d = a[0].DistanceTo(b[j]);
            if (d < best)
            {
                best = d;
                start = j;
            }
        }

        var m = a.Count;
        var k = b.Count;
        Point2 B(int j) => b[(start + j) % k];
        var prev = new double[k + 1];
        var cur = new double[k + 1];
        for (var i = 0; i <= m; i++)
        {
            var ai = a[i % m];
            for (var j = 0; j <= k; j++)
            {
                var d = ai.DistanceTo(B(j));
                double c;
                if (i == 0 && j == 0)
                {
                    c = d;
                }
                else if (i == 0)
                {
                    c = Math.Max(cur[j - 1], d);
                }
                else if (j == 0)
                {
                    c = Math.Max(prev[0], d);
                }
                else
                {
                    c = Math.Max(Math.Min(Math.Min(prev[j], prev[j - 1]), cur[j - 1]), d);
                }

                cur[j] = c;
            }

            (prev, cur) = (cur, prev);
        }

        return (prev[k] + Tiny) * DistanceSlack;
    }

    /// <summary>P1: nijedan par nesusjednih bridova se ne dodiruje; susjedni bridovi se ne preklapaju; nema ponovljenih vrhova.</summary>
    internal static bool IsSimple(List<Point2> v)
    {
        var n = v.Count;
        for (var i = 0; i < n; i++)
        {
            if (v[i] == v[(i + 1) % n])
            {
                return false;
            }
        }

        for (var i = 0; i < n; i++)
        {
            var p1 = v[i];
            var p2 = v[(i + 1) % n];
            var p3 = v[(i + 2) % n];
            if (n > 3 && Orient(p1, p2, p3) == 0 && Dot(p1, p2, p3) > 0)
            {
                return false; // susjedni bridovi kolinearni s povratkom (preklapanje)
            }

            var minX = Math.Min(p1.X, p2.X);
            var maxX = Math.Max(p1.X, p2.X);
            var minY = Math.Min(p1.Y, p2.Y);
            var maxY = Math.Max(p1.Y, p2.Y);
            for (var j = i + 2; j < n; j++)
            {
                if (i == 0 && j == n - 1)
                {
                    continue; // susjedni preko zatvaranja
                }

                var q1 = v[j];
                var q2 = v[(j + 1) % n];
                if (Math.Max(q1.X, q2.X) < minX || Math.Min(q1.X, q2.X) > maxX || Math.Max(q1.Y, q2.Y) < minY || Math.Min(q1.Y, q2.Y) > maxY)
                {
                    continue;
                }

                if (SegmentsTouch(p1, p2, q1, q2))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>(a − b)·(c − b) &gt; 0 ⇔ a i c s iste strane od b (povratak), egzaktno.</summary>
    private static int Dot(Point2 a, Point2 b, Point2 c)
    {
        var (ax, ay, bx, by, cx, cy, _) = Scaled(a, b, c);
        return (((ax - bx) * (cx - bx)) + ((ay - by) * (cy - by))).Sign;
    }

    private static bool SegmentsTouch(Point2 p1, Point2 p2, Point2 q1, Point2 q2)
    {
        var o1 = Orient(p1, p2, q1);
        var o2 = Orient(p1, p2, q2);
        var o3 = Orient(q1, q2, p1);
        var o4 = Orient(q1, q2, p2);
        if (o1 * o2 < 0 && o3 * o4 < 0)
        {
            return true;
        }

        return (o1 == 0 && OnSegment(p1, p2, q1)) || (o2 == 0 && OnSegment(p1, p2, q2))
            || (o3 == 0 && OnSegment(q1, q2, p1)) || (o4 == 0 && OnSegment(q1, q2, p2));
    }

    /// <summary>r kolinearan s [p, q]: leži li u njegovom pravokutniku (egzaktne usporedbe doubleova).</summary>
    private static bool OnSegment(Point2 p, Point2 q, Point2 r)
        => r.X >= Math.Min(p.X, q.X) && r.X <= Math.Max(p.X, q.X) && r.Y >= Math.Min(p.Y, q.Y) && r.Y <= Math.Max(p.Y, q.Y);

    /// <summary>Predznak (a − c)×(b − c): filtar (Shewchuk orient2d, ccwerrboundA), inače egzaktno.</summary>
    internal static int Orient(Point2 a, Point2 b, Point2 c)
    {
        var detLeft = (a.X - c.X) * (b.Y - c.Y);
        var detRight = (a.Y - c.Y) * (b.X - c.X);
        var det = detLeft - detRight;
        var sum = Math.Abs(detLeft) + Math.Abs(detRight);
        if (sum > 1e-280 && Math.Abs(det) > CcwErrBoundA * sum)
        {
            return Math.Sign(det);
        }

        var (ax, ay, bx, by, cx, cy, _) = Scaled(a, b, c);
        return (((ax - cx) * (by - cy)) - ((ay - cy) * (bx - cx))).Sign;
    }

    /// <summary>Šest koordinata kao cijeli brojevi uz zajednički eksponent 2^e (vrijednost = cijeli·2^e); egzaktno.</summary>
    private static (BigInteger, BigInteger, BigInteger, BigInteger, BigInteger, BigInteger, int) Scaled(Point2 a, Point2 b, Point2 c)
    {
        double[] xs = [a.X, a.Y, b.X, b.Y, c.X, c.Y];
        var mant = new long[6];
        var exps = new int[6];
        var eMin = int.MaxValue;
        for (var i = 0; i < 6; i++)
        {
            (mant[i], exps[i]) = Decompose(xs[i]);
            if (mant[i] != 0)
            {
                eMin = Math.Min(eMin, exps[i]);
            }
        }

        if (eMin == int.MaxValue)
        {
            eMin = 0;
        }

        BigInteger S(int i) => mant[i] == 0 ? BigInteger.Zero : new BigInteger(mant[i]) << (exps[i] - eMin);
        return (S(0), S(1), S(2), S(3), S(4), S(5), eMin);
    }

    /// <summary>x = mantisa·2^eksponent (egzaktno; konačni doubleovi).</summary>
    private static (long Mantissa, int Exponent) Decompose(double x)
    {
        if (x == 0.0)
        {
            return (0, 0);
        }

        var bits = BitConverter.DoubleToInt64Bits(x);
        var negative = bits < 0;
        var exponent = (int)((bits >> 52) & 0x7FF);
        var mantissa = bits & 0xFFFFFFFFFFFFFL;
        if (exponent == 0)
        {
            exponent = 1; // subnormalan
        }
        else
        {
            mantissa |= 1L << 52;
        }

        exponent -= 1075;
        return (negative ? -mantissa : mantissa, exponent);
    }
}
