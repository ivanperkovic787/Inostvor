using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Cam.Leads;

/// <summary>
/// Geometrijski upiti nad offset-prstenovima JEDNE konture koje <see cref="LeadEvaluator"/>
/// treba za evaluaciju kandidata leada. Apstrakcija postoji SAMO da bi se način PRONALAŽENJA
/// segmenata (brute-force skeniranje ili prostorni indeks) mogao mijenjati BEZ ikakve promjene
/// CAM-semantike: aritmetika (presjek, udaljenost, PNPOLY) je identična u svim implementacijama.
///
/// <see cref="BruteRingGeometry"/> je REFERENTNA implementacija (definicija ispravnog ponašanja);
/// <see cref="IndexedRingGeometry"/> mora dati bit-identičan rezultat (parity test).
/// </summary>
internal interface IRingGeometry
{
    /// <summary>Ima li ijedan prsten (barem jedan segment) — inače je kandidat degeneriran.</summary>
    bool HasGeometry { get; }

    /// <summary>
    /// Propisno (interior×interior) presijeca li ijedan segment leada ijedan segment prstena;
    /// segmenti koji dodiruju <paramref name="attach"/> se preskaču (dijeljena točka nije presjek).
    /// </summary>
    bool CrossesAnyRing(IReadOnlyList<Point2> leadSamples, Point2 attach);

    /// <summary>Najmanja udaljenost točke do bilo kojeg segmenta bilo kojeg prstena.</summary>
    double DistanceToRings(Point2 p);

    /// <summary>Even-odd sadržanost: XOR PNPOLY-a preko svih prstenova (isti algoritam kao MathUtil).</summary>
    bool EvenOddInside(Point2 p);
}

/// <summary>
/// REFERENTNA (brute-force) geometrija prstena: linearno skenira SVE segmente. Namjerno
/// jednostavna i očito točna — služi kao definicija ispravnog ponašanja i kao fallback.
/// </summary>
internal sealed class BruteRingGeometry : IRingGeometry
{
    private readonly IReadOnlyList<IReadOnlyList<Point2>> _rings;

    public BruteRingGeometry(IReadOnlyList<IReadOnlyList<Point2>> rings)
    {
        ArgumentNullException.ThrowIfNull(rings);
        _rings = rings;
    }

    public bool HasGeometry => _rings.Count > 0;

    public bool CrossesAnyRing(IReadOnlyList<Point2> leadSamples, Point2 attach)
    {
        for (var i = 0; i + 1 < leadSamples.Count; i++)
        {
            var a = leadSamples[i];
            var b = leadSamples[i + 1];

            if (a.DistanceTo(attach) <= RingGeometryMath.BoundaryEpsilon
                || b.DistanceTo(attach) <= RingGeometryMath.BoundaryEpsilon)
            {
                continue;
            }

            foreach (var ring in _rings)
            {
                var n = ring.Count;
                for (var j = 0; j < n; j++)
                {
                    if (RingGeometryMath.SegmentsProperlyIntersect(a, b, ring[j], ring[(j + 1) % n]))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    public double DistanceToRings(Point2 p)
    {
        var best = double.MaxValue;
        foreach (var ring in _rings)
        {
            var n = ring.Count;
            for (var j = 0; j < n; j++)
            {
                var d = RingGeometryMath.DistanceToSegment(ring[j], ring[(j + 1) % n], p);
                if (d < best)
                {
                    best = d;
                }
            }
        }

        return best;
    }

    public bool EvenOddInside(Point2 p)
    {
        var inside = false;
        foreach (var ring in _rings)
        {
            inside ^= MathUtil.PointInPolygon(ring, p);
        }

        return inside;
    }
}

/// <summary>
/// Zajednička aritmetika za sve implementacije <see cref="IRingGeometry"/> — IDENTIČNI izračuni
/// (presjek, udaljenost do segmenta) da indeksirana i brute verzija budu bit-identične.
/// </summary>
internal static class RingGeometryMath
{
    /// <summary>Točka bliža granici od ovoga smatra se "na granici" (attach, dodir). [mm]</summary>
    public const double BoundaryEpsilon = 0.02;

    public static double DistanceToSegment(Point2 a, Point2 b, Point2 p)
    {
        var abx = b.X - a.X;
        var aby = b.Y - a.Y;
        var lenSq = (abx * abx) + (aby * aby);
        if (lenSq <= double.Epsilon)
        {
            return p.DistanceTo(a);
        }

        var t = Math.Clamp((((p.X - a.X) * abx) + ((p.Y - a.Y) * aby)) / lenSq, 0.0, 1.0);
        return p.DistanceTo(new Point2(a.X + (t * abx), a.Y + (t * aby)));
    }

    /// <summary>Propisno sjecište (interior × interior) — dijeljeni krajevi se NE broje.</summary>
    public static bool SegmentsProperlyIntersect(Point2 p1, Point2 p2, Point2 p3, Point2 p4)
    {
        var d1 = Cross(p3, p4, p1);
        var d2 = Cross(p3, p4, p2);
        var d3 = Cross(p1, p2, p3);
        var d4 = Cross(p1, p2, p4);

        return ((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0))
            && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0));
    }

    private static double Cross(Point2 a, Point2 b, Point2 c)
        => ((b.X - a.X) * (c.Y - a.Y)) - ((b.Y - a.Y) * (c.X - a.X));
}
