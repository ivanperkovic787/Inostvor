using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel;

namespace Inostvor.Cam.Rules;

/// <summary>
/// ADR-040 A-1/A-6/A-7.1: primjenjuje <see cref="ResolvedPathRule"/> na gotovi <see cref="ToolpathProgram"/> —
/// mijenja SAMO feed na <see cref="MoveKind.Cut"/> potezima, po KOMADNOM feed-profilu (zone). Kombinacija = MIN
/// po poziciji. Pobjednik zone ožigosa potez svojim <see cref="PathRuleTag"/>-om (A-6). Distance-zone (A-7.1)
/// koje pokrivaju samo dio poteza → potez se REŽE na sub-segmente (<see cref="SegmentSplitter"/>, lossless);
/// <see cref="CutMove"/> ostaje atoman (jedan feed po potezu). Whole-move pravila (jedna zona [0, Length]) i
/// „bez pravila" ostaju behavior-preserving (potez se NE reže, geometrija = ista referenca). Deterministički.
/// </summary>
internal static class PathRuleProcessor
{
    private const double Tol = Tolerance.Geometric;

    public static ToolpathProgram Apply(
        ToolpathProgram program,
        IReadOnlyList<ResolvedPathRule> rules,
        IReadOnlyDictionary<int, ContourClass>? contourClasses = null)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(rules);

        if (rules.Count == 0)
        {
            return program; // nema pravila → ništa se ne radi
        }

        var sequences = new List<CutSequence>(program.Sequences.Count);
        foreach (var sequence in program.Sequences)
        {
            // A-7.2: klasifikacija konture kojoj sekvenca pripada (po SourceContourId). Nema mape/unosa → Unknown
            // (konturna pravila ne okidaju; per-move pravila rade kao dosad → backward-compat za sve pozivatelje).
            var contour = contourClasses is not null && contourClasses.TryGetValue(sequence.SourceContourId, out var cc)
                ? cc
                : ContourClass.Unknown;
            sequences.Add(ApplyToSequence(sequence, rules, contour));
        }

        return program with { Sequences = sequences };
    }

    private static CutSequence ApplyToSequence(CutSequence sequence, IReadOnlyList<ResolvedPathRule> rules, ContourClass contour)
    {
        var moves = sequence.Moves;
        var result = new List<CutMove>(moves.Count);
        var buffer = new List<FeedZone>();
        var zones = new List<(FeedZone Zone, PathRuleTag Tag)>();

        for (var i = 0; i < moves.Count; i++)
        {
            var move = moves[i];
            if (move.Kind != MoveKind.Cut)
            {
                result.Add(move); // LeadIn/LeadOut/Overcut netaknuti (ista referenca)
                continue;
            }

            var ctx = new PathRuleContext(
                move,
                i > 0 ? moves[i - 1] : null,
                i < moves.Count - 1 ? moves[i + 1] : null,
                move.FeedRate,
                contour);

            // Skupi zone svih pravila; zadrži samo one koje STVARNO usporavaju (faktor < 1).
            zones.Clear();
            foreach (var resolved in rules)
            {
                buffer.Clear();
                resolved.Rule.Contribute(ctx, buffer);
                foreach (var zone in buffer)
                {
                    if (zone.Factor < 1.0 - 1e-12)
                    {
                        zones.Add((zone, resolved.Tag));
                    }
                }
            }

            if (zones.Count == 0)
            {
                result.Add(move); // nijedno pravilo → potez netaknut (ista referenca)
                continue;
            }

            EmitProfiled(result, move, zones);
        }

        return sequence with { Moves = result };
    }

    // Izgradi komadni MIN-profil po potezu i emitiraj poteze: jedan (whole-move) ili više (distance split).
    private static void EmitProfiled(List<CutMove> result, CutMove move, List<(FeedZone Zone, PathRuleTag Tag)> zones)
    {
        var length = move.Length;
        var breaks = Breakpoints(zones, length);

        // Jedan interval [0, Length] (nema unutarnjih granica) → whole-move: NE režemo, čuvamo referencu geometrije.
        if (breaks.Count == 2)
        {
            var (factor, tag) = MinAt(zones, length * 0.5);
            result.Add(factor < 1.0
                ? move with { FeedRate = move.FeedRate * factor, Rule = tag }
                : move);
            return;
        }

        // Više intervala → reži na sub-segmente; svaki komad dobiva svoj MIN faktor + tag (ili null za 100 %).
        for (var i = 0; i < breaks.Count - 1; i++)
        {
            var a = breaks[i];
            var b = breaks[i + 1];
            if (!SegmentSplitter.IsMeaningful(move.Geometry, a / length, b / length))
            {
                continue; // degeneriran komad (ispod tolerancije) — dedup granica to ne bi smio pustiti, obrana u dubinu
            }

            var (factor, tag) = MinAt(zones, (a + b) * 0.5);
            var geom = SegmentSplitter.SubSegment(move.Geometry, a / length, b / length);
            result.Add(new CutMove(geom, move.Kind, move.FeedRate * factor) { Rule = factor < 1.0 ? tag : null });
        }
    }

    // Sortirane, deduplirane granice: {0, Length} ∪ svaka clampana zone.From / zone.To.
    private static List<double> Breakpoints(List<(FeedZone Zone, PathRuleTag Tag)> zones, double length)
    {
        var points = new List<double> { 0.0, length };
        foreach (var (zone, _) in zones)
        {
            points.Add(Math.Clamp(zone.FromDistance, 0.0, length));
            points.Add(Math.Clamp(zone.ToDistance, 0.0, length));
        }

        points.Sort();

        var deduped = new List<double>(points.Count);
        foreach (var p in points)
        {
            if (deduped.Count == 0 || p - deduped[^1] > Tol)
            {
                deduped.Add(p);
            }
        }

        return deduped;
    }

    // MIN faktor (i tag pobjednika) među zonama koje pokrivaju poziciju 'pos'. Nijedna → (1.0, null).
    private static (double Factor, PathRuleTag? Tag) MinAt(List<(FeedZone Zone, PathRuleTag Tag)> zones, double pos)
    {
        var factor = 1.0;
        PathRuleTag? tag = null;
        foreach (var (zone, zoneTag) in zones)
        {
            if (pos >= zone.FromDistance - Tol && pos <= zone.ToDistance + Tol && zone.Factor < factor)
            {
                factor = zone.Factor; // MIN — najsporiji (najkonzervativniji) feed pobjeđuje; prvi u redu kod izjednačenja
                tag = zoneTag;
            }
        }

        return (factor, tag);
    }
}
