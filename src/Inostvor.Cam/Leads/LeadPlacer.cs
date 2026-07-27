using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Cam.Leads;

/// <summary>
/// Postavljanje leada kroz pretragu kandidata (bez heuristike veličine):
/// generira kandidate (više pozicija prianjanja × oba smjera luka × više duljina),
/// svaki evaluira STVARNOM geometrijom (<see cref="LeadEvaluator"/>) i bira
/// NAJBOLJI VALJANI (najviši score), ne prvi koji prođe. Lead se izostavlja SAMO
/// ako nijedan kandidat nije valjan. Proširivo: novi oblik/stil = novi kandidati,
/// bez posebnih slučajeva.
/// </summary>
internal static class LeadPlacer
{
    private const int MaxEdgePoses = 12;
    private const double MinLeadLength = 0.5;

    /// <summary>Bonus scorea kad se rez NE mora re-usidriti (izbjegava nepotrebnu perturbaciju npr. kruga).</summary>
    private const double NoReanchorBonus = 0.25;

    public static LeadPlacement Place(
        Contour contour,
        IReadOnlyList<Point2> ring,
        IReadOnlyList<IReadOnlyList<Point2>> allRings,
        TechnologySettings technology)
    {
        var kind = contour.Kind;
        var feed = technology.FeedRate;
        var kerf = technology.KerfWidth;
        var isCcw = MathUtil.IsCcw(ring);

        var tested = 0;
        var rejWaste = 0;
        var rejCross = 0;
        var rejClear = 0;
        var rejDegen = 0;

        LeadCandidate? best = null;
        var bestScore = double.NegativeInfinity;

        if (technology.LeadInStyle != LeadStyle.None)
        {
            foreach (var (pose, anchorEdge) in Poses(ring, kind, isCcw))
            {
                foreach (var candidate in LeadInCandidates(pose, anchorEdge, technology.LeadInStyle, technology.LeadInLength, feed))
                {
                    tested++;
                    var eval = LeadEvaluator.Evaluate(candidate, kind, allRings, kerf, technology.LeadInLength);
                    switch (eval.Reason)
                    {
                        case LeadRejection.OutsideWaste: rejWaste++; break;
                        case LeadRejection.SelfIntersection: rejCross++; break;
                        case LeadRejection.Clearance: rejClear++; break;
                        case LeadRejection.Degenerate: rejDegen++; break;
                        case LeadRejection.Accepted:
                            var score = eval.Score + (anchorEdge < 0 ? NoReanchorBonus : 0.0);
                            if (score > bestScore)
                            {
                                bestScore = score;
                                best = candidate;
                            }

                            break;
                    }
                }
            }
        }

        if (best is null)
        {
            var reportNo = new LeadPlacementReport(
                contour.Id, technology.LeadInStyle, technology.LeadInLength,
                tested, rejWaste, rejCross, rejClear, rejDegen, Accepted: false, 0.0, 0.0);
            return new LeadPlacement(ring, [], [], ring.Count > 0 ? ring[0] : default, reportNo);
        }

        var chosen = best;
        var anchoredRing = chosen.AnchorEdge < 0 ? ring : ReanchorAtEdgeMidpoint(ring, chosen.AnchorEdge);
        var leadOut = BestLeadOut(chosen.Pose, kind, allRings, technology, feed);
        var pierce = chosen.Moves[0].Geometry.StartPoint;

        var report = new LeadPlacementReport(
            contour.Id, technology.LeadInStyle, technology.LeadInLength,
            tested, rejWaste, rejCross, rejClear, rejDegen,
            Accepted: true, bestScore, chosen.Length);

        return new LeadPlacement(anchoredRing, chosen.Moves, leadOut, pierce, report);
    }

    // ---- Kandidati pozicija ----

    private static IEnumerable<(LeadPose Pose, int AnchorEdge)> Poses(
        IReadOnlyList<Point2> ring, ContourKind kind, bool isCcw)
    {
        var n = ring.Count;
        if (n < 2)
        {
            yield break;
        }

        // 1) Originalni start (bez re-usidravanja) — za glatke konture (krug) idealan.
        yield return (PoseAt(ring[0], ring[1] - ring[0], kind, isCcw), -1);

        // 2) Sredine najduljih bridova (dalje od kutova) — deterministički poredak.
        var byLength = Enumerable.Range(0, n)
            .Select(i => (Edge: i, Len: ring[i].DistanceTo(ring[(i + 1) % n])))
            .Where(e => e.Len > Tolerance.Geometric)
            .OrderByDescending(e => e.Len)
            .Take(MaxEdgePoses);

        foreach (var (edge, _) in byLength)
        {
            var a = ring[edge];
            var b = ring[(edge + 1) % n];
            yield return (PoseAt(a.MidPointTo(b), b - a, kind, isCcw), edge);
        }
    }

    private static LeadPose PoseAt(Point2 attach, Vector2 edge, ContourKind kind, bool isCcw)
    {
        var tangent = edge.Normalized();
        var interiorNormal = isCcw ? tangent.Perpendicular() : -tangent.Perpendicular();
        var inwardNormal = kind == ContourKind.Hole ? -interiorNormal : interiorNormal;
        return new LeadPose(attach, tangent, inwardNormal);
    }

    // ---- Kandidati oblika/duljine ----

    private static IEnumerable<LeadCandidate> LeadInCandidates(
        LeadPose pose, int anchorEdge, LeadStyle style, double requested, double feed)
    {
        foreach (var length in Lengths(requested))
        {
            if (style == LeadStyle.Arc)
            {
                yield return new LeadCandidate(style, length, +1, pose, anchorEdge, [LeadShapes.ArcIn(pose, length, +1, feed)]);
                yield return new LeadCandidate(style, length, -1, pose, anchorEdge, [LeadShapes.ArcIn(pose, length, -1, feed)]);
            }
            else if (style == LeadStyle.Line)
            {
                yield return new LeadCandidate(style, length, 0, pose, anchorEdge, [LeadShapes.LineIn(pose, length, feed)]);
            }
        }
    }

    private static IReadOnlyList<CutMove> BestLeadOut(
        LeadPose pose, ContourKind kind, IReadOnlyList<IReadOnlyList<Point2>> allRings, TechnologySettings technology, double feed)
    {
        if (technology.LeadOutStyle == LeadStyle.None)
        {
            return [];
        }

        IReadOnlyList<CutMove> best = [];
        var bestScore = double.NegativeInfinity;

        foreach (var length in Lengths(technology.LeadOutLength))
        {
            var variants = technology.LeadOutStyle == LeadStyle.Arc
                ? new[] { LeadShapes.ArcOut(pose, length, +1, feed), LeadShapes.ArcOut(pose, length, -1, feed) }
                : new[] { LeadShapes.LineOut(pose, length, feed) };

            foreach (var move in variants)
            {
                var candidate = new LeadCandidate(technology.LeadOutStyle, length, 0, pose, -1, [move]);
                var eval = LeadEvaluator.Evaluate(candidate, kind, allRings, technology.KerfWidth, technology.LeadOutLength);
                if (eval.Accepted && eval.Score > bestScore)
                {
                    bestScore = eval.Score;
                    best = [move];
                }
            }
        }

        return best;
    }

    private static IEnumerable<double> Lengths(double requested)
    {
        var length = requested;
        while (length >= MinLeadLength)
        {
            yield return length;
            length /= 2.0;
        }
    }

    private static List<Point2> ReanchorAtEdgeMidpoint(IReadOnlyList<Point2> ring, int edge)
    {
        var n = ring.Count;
        var mid = ring[edge].MidPointTo(ring[(edge + 1) % n]);

        var result = new List<Point2>(n + 1) { mid };
        for (var k = 1; k <= n; k++)
        {
            result.Add(ring[(edge + k) % n]);
        }

        return result;
    }
}
