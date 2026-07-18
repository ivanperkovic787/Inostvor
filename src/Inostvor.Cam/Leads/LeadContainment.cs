using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Cam.Leads;

/// <summary>
/// Provjera da lead reže ISKLJUČIVO otpad — i to RAČUNAJUĆI KERF SAMOG LEADA.
/// Kriterij je zato OFFSET PRSTEN (centerline zona), a ne originalna kontura:
/// lead centerline unutar prstena rupe → njegov kerf izgara samo slug; centerline
/// između prstena i ruba rupe → kerf grize zdravi zid (regresija: lead 0.1 mm od
/// ruba rupe pali 0.65 mm u dio). Za vanjsku konturu vrijedi zrcalno: centerline
/// mora ostati IZVAN offset prstena. Točke NA prstenu su dopuštene (attach/pierce).
/// </summary>
internal static class LeadContainment
{
    private const int SamplesPerMove = 16;

    /// <summary>Tolerancija za točke na samoj granici prstena (attach, pierce). [mm]</summary>
    private const double BoundaryEpsilon = 0.02;

    public static bool CutsOnlyScrap(IReadOnlyList<CutMove> moves, ContourKind kind, IReadOnlyList<Point2> ring)
    {
        ArgumentNullException.ThrowIfNull(moves);
        ArgumentNullException.ThrowIfNull(ring);

        if (moves.Count == 0 || kind == ContourKind.Open || ring.Count < 3)
        {
            return true; // otvorene konture nemaju leadove (V1)
        }

        var scrapIsInside = kind == ContourKind.Hole; // otpad rupe = slug unutar prstena

        foreach (var move in moves)
        {
            for (var k = 0; k <= SamplesPerMove; k++)
            {
                var point = move.Geometry.PointAt((double)k / SamplesPerMove);
                var allowed = IsInside(ring, point) == scrapIsInside
                    || DistanceToBoundary(ring, point) <= BoundaryEpsilon;
                if (!allowed)
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Ray casting (paran/neparan broj presjeka horizontalne zrake).</summary>
    private static bool IsInside(IReadOnlyList<Point2> polygon, Point2 point)
    {
        var inside = false;
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
        {
            var a = polygon[i];
            var b = polygon[j];
            if (a.Y > point.Y != b.Y > point.Y
                && point.X < ((b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y)) + a.X)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    private static double DistanceToBoundary(IReadOnlyList<Point2> polygon, Point2 point)
    {
        var best = double.MaxValue;
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
        {
            var d = DistanceToSegment(polygon[j], polygon[i], point);
            if (d < best)
            {
                best = d;
            }
        }

        return best;
    }

    private static double DistanceToSegment(Point2 a, Point2 b, Point2 p)
    {
        var ab = b - a;
        var lengthSquared = (ab.X * ab.X) + (ab.Y * ab.Y);
        if (lengthSquared <= double.Epsilon)
        {
            return p.DistanceTo(a);
        }

        var t = Math.Clamp((((p.X - a.X) * ab.X) + ((p.Y - a.Y) * ab.Y)) / lengthSquared, 0.0, 1.0);
        return p.DistanceTo(new Point2(a.X + (t * ab.X), a.Y + (t * ab.Y)));
    }
}
