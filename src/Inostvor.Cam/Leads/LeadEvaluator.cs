using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Cam.Leads;

/// <summary>
/// Evaluacija JEDNOG kandidata leada STVARNOM geometrijom (bez heuristike veličine):
/// presijecanje s konturom, izlazak iz otpada, minimalni razmak do zida, tangentnost.
/// Vraća razlog (Accepted ili zašto odbijen) i numerički score (viši = bolji).
/// </summary>
internal static class LeadEvaluator
{
    private const int SamplesPerMove = 16;

    /// <summary>Točka bliža granici od ovoga smatra se "na granici" (attach, dodir). [mm]</summary>
    private const double BoundaryEpsilon = 0.02;

    public static LeadEvaluation Evaluate(
        LeadCandidate candidate,
        ContourKind kind,
        IReadOnlyList<IReadOnlyList<Point2>> rings,
        double kerfWidth,
        double requestedLength)
    {
        if (candidate.Moves.Count == 0 || rings.Count == 0)
        {
            return LeadEvaluation.Reject(LeadRejection.Degenerate);
        }

        var attach = candidate.Pose.Attach;
        var scrapInside = kind == ContourKind.Hole; // otpad rupe = slug UNUTAR prstenova
        var minClearanceRequired = kerfWidth / 2.0;  // krater probijanja ne smije zagristi rez

        var samples = SampleMoves(candidate.Moves);

        // 1) PRESIJECANJE: bilo koji segment leada koji PROPISNO križa segment prstena
        //    (interior × interior, ne dijeljeni attach) — to je uzrok kod ugla
        //    (luk izlazi kroz susjedni brid).
        if (CrossesAnyRing(samples, rings, attach))
        {
            return LeadEvaluation.Reject(LeadRejection.SelfIntersection);
        }

        // 2) SADRŽANOST U OTPADU: SVAKI uzorak (osim samog tangentnog dodira u attachu)
        //    mora ležati u otpadu. KLJUČNO: prstenovi su KERF-OFFSET, pa "u otpadu"
        //    ujedno znači ≥ kerf/2 od STVARNOG ruba — margina je već ugrađena u
        //    geometriju prstena. Zato NEMA fiksnog distance-skipa (bivša heuristika
        //    koja je i lažno odbijala pune tangentne lukove i lažno primala kratke
        //    leadove u pretankom otpadu).
        foreach (var p in samples)
        {
            if (p.DistanceTo(attach) <= BoundaryEpsilon)
            {
                continue; // dodir na rezu — legitiman
            }

            if (DistanceToRings(p, rings) > BoundaryEpsilon && EvenOddInside(rings, p) != scrapInside)
            {
                return LeadEvaluation.Reject(LeadRejection.OutsideWaste);
            }
        }

        // 3) RAZMAK PIERCEA: slobodni kraj leada (probijanje kod lead-ina, izlaz kod
        //    lead-outa — NE tangentni dodir) mora biti ≥ kerf/2 od reza; inače krater
        //    probijanja/gašenja zagriza reznu liniju.
        var freeEnd = samples[0].DistanceTo(attach) >= samples[^1].DistanceTo(attach) ? samples[0] : samples[^1];
        var pierceClearance = DistanceToRings(freeEnd, rings);
        if (pierceClearance < minClearanceRequired)
        {
            return LeadEvaluation.Reject(LeadRejection.Clearance);
        }

        // PRIHVAĆEN — score: puna duljina + razmak piercea + tangentnost (luk).
        var lengthRatio = requestedLength > 0 ? candidate.Length / requestedLength : 1.0;
        var clearanceMargin = kerfWidth > 0 ? Math.Min(pierceClearance / kerfWidth, 2.0) : 0.0;
        var tangentBonus = candidate.Style == LeadStyle.Arc ? 0.5 : 0.0;
        var score = (2.0 * lengthRatio) + clearanceMargin + tangentBonus;

        return new LeadEvaluation(LeadRejection.Accepted, score, pierceClearance);
    }

    private static List<Point2> SampleMoves(IReadOnlyList<CutMove> moves)
    {
        var points = new List<Point2>(moves.Count * (SamplesPerMove + 1));
        foreach (var move in moves)
        {
            for (var k = 0; k <= SamplesPerMove; k++)
            {
                points.Add(move.Geometry.PointAt((double)k / SamplesPerMove));
            }
        }

        return points;
    }

    private static bool CrossesAnyRing(List<Point2> leadSamples, IReadOnlyList<IReadOnlyList<Point2>> rings, Point2 attach)
    {
        for (var i = 0; i + 1 < leadSamples.Count; i++)
        {
            var a = leadSamples[i];
            var b = leadSamples[i + 1];

            // Segment koji dodiruje attach preskačemo (dijeljena točka s rezom nije presjek).
            if (a.DistanceTo(attach) <= BoundaryEpsilon || b.DistanceTo(attach) <= BoundaryEpsilon)
            {
                continue;
            }

            foreach (var ring in rings)
            {
                var n = ring.Count;
                for (var j = 0; j < n; j++)
                {
                    if (SegmentsProperlyIntersect(a, b, ring[j], ring[(j + 1) % n]))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static bool EvenOddInside(IReadOnlyList<IReadOnlyList<Point2>> rings, Point2 point)
    {
        var inside = false;
        foreach (var ring in rings)
        {
            inside ^= MathUtil.PointInPolygon(ring, point);
        }

        return inside;
    }

    private static double DistanceToRings(Point2 p, IReadOnlyList<IReadOnlyList<Point2>> rings)
    {
        var best = double.MaxValue;
        foreach (var ring in rings)
        {
            var n = ring.Count;
            for (var j = 0; j < n; j++)
            {
                var d = DistanceToSegment(ring[j], ring[(j + 1) % n], p);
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
    private static bool SegmentsProperlyIntersect(Point2 p1, Point2 p2, Point2 p3, Point2 p4)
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
