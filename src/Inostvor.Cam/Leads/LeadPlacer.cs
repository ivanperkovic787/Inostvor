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

        // Garda 2: prostorni indeks nad SVIM bridovima prstenova gradi se JEDNOM po konturi;
        // svi kandidati (lead-in i lead-out) dijele isti indeks. Semantika identična brute-force
        // evaluatoru (dokazano parity testom) — indeks samo ubrzava pronalazak segmenata.
        IRingGeometry geometry = new IndexedRingGeometry(allRings);

        var tested = 0;
        var rejWaste = 0;
        var rejCross = 0;
        var rejClear = 0;
        var rejDegen = 0;

        LeadCandidate? best = null;
        var bestScore = double.NegativeInfinity;

        // Proboj na SREDINU brida (ne na vrh) kod poligona/utora — tada je lead uvijek TANGENTAN
        // (dolazni = odlazni smjer) i par tvori „V". Iznimka: glatki start (krug — vrh nepostoji) i
        // KERF-SPLITANE konture (npr. dumbbell s tankim vratom, allRings>1) gdje bi pomak proboda
        // mogao odvesti lead u most materijala — te ostaju konzervativne (start pierce).
        var preferReanchor = allRings.Count == 1 && !StartIsSmooth(ring);

        if (technology.LeadInStyle != LeadStyle.None)
        {
            foreach (var (pose, anchorEdge) in Poses(ring, kind, isCcw))
            {
                foreach (var candidate in LeadInCandidates(pose, anchorEdge, technology.LeadInStyle, technology.LeadInLength, feed))
                {
                    tested++;
                    var eval = LeadEvaluator.Evaluate(candidate, kind, geometry, kerf, technology.LeadInLength);
                    switch (eval.Reason)
                    {
                        case LeadRejection.OutsideWaste: rejWaste++; break;
                        case LeadRejection.SelfIntersection: rejCross++; break;
                        case LeadRejection.Clearance: rejClear++; break;
                        case LeadRejection.Degenerate: rejDegen++; break;
                        case LeadRejection.Accepted:
                            // G1 kontinuitet (fix reverse-smjer bug): lead-in mora izaći U SMJERU reza (pose.Tangent).
                            // Anti-tangentni kandidat (dot < 0) je valjan (u otpadu), ali uzrokuje 180° preokret na
                            // spoju lead-in→rez (baklja u simulaciji ide unatrag). Odbaci ga — ALI SAMO za JEDNOPRSTENASTE
                            // konture (krug/kvadrat), gdje su oba kandidata u istom otpadu pa je tangentni uvijek dostupan.
                            // Kod KERF-SPLITANIH (allRings > 1, npr. dumbbell) sadržavanje u slugu dominira i jedini
                            // dobro-sadržani lead može biti anti-tangentan — tamo NE filtriramo (rule #5: ne gubi valjani lead).
                            if (allRings.Count == 1
                                && LeadInExitDir(candidate.Moves[^1].Geometry).Dot(pose.Tangent) < 0.0)
                            {
                                break;
                            }

                            var isReanchor = anchorEdge >= 0;
                            var score = eval.Score + (preferReanchor == isReanchor ? NoReanchorBonus : 0.0);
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
        // Lead-out attach = kraj reza (= početak prstena). Za LUK: tangenta = smjer KOJIM rez DOLAZI
        // (zadnji segment) — na sredini brida isti brid kao lead-in, u KUTU dolazni brid (edge0) → oba
        // luka idu u otpad i tvore „V"; predznak biramo tako da lead-out bude ŠTO DALJE od lead-ina.
        // Za LINIJU zadržavamo lead-inovu pozu (ponašanje nepromijenjeno).
        var leadOutPose = technology.LeadOutStyle == LeadStyle.Arc
            ? PoseAt(anchoredRing[0], anchoredRing[0] - anchoredRing[^1], kind, isCcw)
            : chosen.Pose;
        var leadInMid = chosen.Moves[0].Geometry.PointAt(0.5);
        var leadOut = BestLeadOut(leadOutPose, leadInMid, kind, geometry, technology, feed);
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

    /// <summary>Izlazni smjer lead-ina (tangenta na KRAJU, u točki prianjanja na rez) — za G1 provjeru.</summary>
    private static Vector2 LeadInExitDir(ISegment geometry)
        => (geometry.PointAt(1.0) - geometry.PointAt(0.999)).Normalized();

    /// <summary>
    /// Je li kontura GLATKA u startnoj točki (ring[0]) — susjedni segmenti gotovo kolinearni
    /// (npr. tesalirani krug)? Tada nema „vrha" pa je start pierce već tangentan. Oštar vrh
    /// (poligon, spoj ravno↔luk kod utora) → nije glatko, bolje proboj na sredinu ravnog brida.
    /// </summary>
    private static bool StartIsSmooth(IReadOnlyList<Point2> ring)
    {
        var n = ring.Count;
        if (n < 3)
        {
            return true;
        }

        var vin = ring[0] - ring[n - 1];
        var vout = ring[1] - ring[0];
        if (vin.Length < Tolerance.Geometric || vout.Length < Tolerance.Geometric)
        {
            return true;
        }

        return vin.Normalized().Dot(vout.Normalized()) > 0.99; // < ~8° skretanja = glatko
    }

    // ---- Kandidati oblika/duljine ----

    private static IEnumerable<LeadCandidate> LeadInCandidates(
        LeadPose pose, int anchorEdge, LeadStyle style, double requested, double feed)
    {
        foreach (var length in Lengths(requested))
        {
            if (style == LeadStyle.Arc)
            {
                // Lead-in: OBA zamaha su kandidati (jedan na uglu izlazi kroz susjedni brid, drugi ne);
                // evaluator bira valjani. Smjer reza čuva se izborom NAJBOLJEG (Ivan potvrdio lead-in OK).
                yield return new LeadCandidate(style, length, +1, pose, anchorEdge, [LeadShapes.ArcIn(pose, length, +1, feed)]);
                yield return new LeadCandidate(style, length, -1, pose, anchorEdge, [LeadShapes.ArcIn(pose, length, -1, feed)]);
            }
            else if (style == LeadStyle.Line)
            {
                yield return new LeadCandidate(style, length, 0, pose, anchorEdge, [LeadShapes.LineIn(pose, length, feed)]);
            }
        }
    }

    /// <summary>
    /// Lead-out mora s lead-inom tvoriti „V" — biramo predznak zamaha luka čiji je luk ŠTO DALJE od
    /// lead-ina (<paramref name="leadInMid"/>), među VALJANIMA (u otpadu). Na sredini brida to je
    /// suprotna strana istog brida; u kutu je to dolazni brid u otpad. Prije se predznak birao samo
    /// po scoreu pa je lead-out znao pasti na ISTU stranu kao lead-in („isti smjer"). Linijski lead
    /// nema izbor strane (predznak 0).
    /// </summary>
    private static IReadOnlyList<CutMove> BestLeadOut(
        LeadPose pose, Point2 leadInMid, ContourKind kind, IRingGeometry geometry, TechnologySettings technology, double feed)
    {
        if (technology.LeadOutStyle == LeadStyle.None)
        {
            return [];
        }

        var signs = technology.LeadOutStyle == LeadStyle.Arc ? new[] { +1, -1 } : new[] { 0 };

        IReadOnlyList<CutMove> best = [];
        var bestDist = double.NegativeInfinity;   // primarno: dalje od lead-ina (V, ne preklapanje)
        var bestScore = double.NegativeInfinity;  // sekundarno: kvaliteta (duljina/razmak)

        foreach (var sign in signs)
        {
            foreach (var length in Lengths(technology.LeadOutLength))
            {
                var move = technology.LeadOutStyle == LeadStyle.Arc
                    ? LeadShapes.ArcOut(pose, length, sign, feed)
                    : LeadShapes.LineOut(pose, length, feed);

                var candidate = new LeadCandidate(technology.LeadOutStyle, length, sign, pose, -1, [move]);
                var eval = LeadEvaluator.Evaluate(candidate, kind, geometry, technology.KerfWidth, technology.LeadOutLength);
                if (!eval.Accepted)
                {
                    continue;
                }

                var dist = move.Geometry.PointAt(0.5).DistanceTo(leadInMid);
                if (dist > bestDist + Tolerance.Geometric
                    || (dist > bestDist - Tolerance.Geometric && eval.Score > bestScore))
                {
                    bestDist = dist;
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
