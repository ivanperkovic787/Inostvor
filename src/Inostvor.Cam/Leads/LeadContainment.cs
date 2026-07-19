using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Cam.Leads;

/// <summary>
/// Provjera da lead reže ISKLJUČIVO otpad — kerf-svjesno i preko SVIH prstenova
/// konture (even-odd pravilo). Jedan prsten nije dovoljan: kad se kerf offset
/// RASPADNE na više prstenova (uski kanal, ADR-007 KERF_SPLITS), "izvan jednog
/// prstena" može geometrijski značiti "u materijalu drugog prstena" — lead bi
/// tada zarezao zdravi dio (regresija: LUBANJA kontura #9). Otpad rupe = slug
/// (even-odd unutar njezinih prstenova); otpad vanjske = sve izvan even-odd
/// područja dijela. Kerf-svjesno: kriterij je offset prsten, ne originalna kontura.
/// </summary>
internal static class LeadContainment
{
    private const int SamplesPerMove = 16;

    /// <summary>Tolerancija za točke na samoj granici prstena (attach, pierce). [mm]</summary>
    private const double BoundaryEpsilon = 0.02;

    public static bool CutsOnlyScrap(
        IReadOnlyList<CutMove> moves, ContourKind kind, IReadOnlyList<IReadOnlyList<Point2>> rings)
    {
        ArgumentNullException.ThrowIfNull(moves);
        ArgumentNullException.ThrowIfNull(rings);

        if (moves.Count == 0 || kind == ContourKind.Open || rings.Count == 0)
        {
            return true; // otvorene konture nemaju leadove (V1)
        }

        var scrapIsInside = kind == ContourKind.Hole; // otpad rupe = slug unutar prstenova

        foreach (var move in moves)
        {
            for (var k = 0; k <= SamplesPerMove; k++)
            {
                var point = move.Geometry.PointAt((double)k / SamplesPerMove);
                var onBoundary = DistanceToBoundary(rings, point) <= BoundaryEpsilon;
                if (!onBoundary && EvenOddInside(rings, point) != scrapIsInside)
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Even-odd test preko SVIH prstenova (neparan broj presjeka horizontalne zrake = unutra).</summary>
    private static bool EvenOddInside(IReadOnlyList<IReadOnlyList<Point2>> rings, Point2 point)
    {
        var inside = false;
        foreach (var ring in rings)
        {
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            {
                var a = ring[i];
                var b = ring[j];
                if (a.Y > point.Y != b.Y > point.Y
                    && point.X < ((b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y)) + a.X)
                {
                    inside = !inside;
                }
            }
        }

        return inside;
    }

    private static double DistanceToBoundary(IReadOnlyList<IReadOnlyList<Point2>> rings, Point2 point)
    {
        var best = double.MaxValue;
        foreach (var ring in rings)
        {
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            {
                var d = DistanceToSegment(ring[j], ring[i], point);
                if (d < best)
                {
                    best = d;
                }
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
