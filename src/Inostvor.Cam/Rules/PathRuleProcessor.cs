using Inostvor.Core.Model.Toolpath;

namespace Inostvor.Cam.Rules;

/// <summary>
/// ADR-040 A-1/A-6: primjenjuje skup <see cref="ResolvedPathRule"/> na gotovi <see cref="ToolpathProgram"/> —
/// mijenja SAMO <see cref="CutMove.FeedRate"/> na <see cref="MoveKind.Cut"/> potezima. Geometrija ostaje ISTA
/// referenca (dokazano testom). Kombinacija faktora = MIN (najkonzervativniji feed). Pobjednik MIN-a dodatno
/// ožigosa potez svojim <see cref="PathRuleTag"/>-om (A-6, aditivno; preview/legenda ga čitaju). Prazan skup →
/// identičan program (ista referenca). Deterministički, bez skrivenog stanja.
/// </summary>
internal static class PathRuleProcessor
{
    public static ToolpathProgram Apply(ToolpathProgram program, IReadOnlyList<ResolvedPathRule> rules)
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
            sequences.Add(ApplyToSequence(sequence, rules));
        }

        // Napomena (A-1): Statistics se NE preračunava ovdje — to radi generator iz POST-rules sekvenci.
        return program with { Sequences = sequences };
    }

    private static CutSequence ApplyToSequence(CutSequence sequence, IReadOnlyList<ResolvedPathRule> rules)
    {
        var moves = sequence.Moves;
        var result = new List<CutMove>(moves.Count);

        for (var i = 0; i < moves.Count; i++)
        {
            var move = moves[i];
            if (move.Kind != MoveKind.Cut)
            {
                result.Add(move); // LeadIn/LeadOut/Overcut ostaju netaknuti (ista referenca)
                continue;
            }

            var ctx = new PathRuleContext(
                move,
                i > 0 ? moves[i - 1] : null,
                i < moves.Count - 1 ? moves[i + 1] : null,
                move.FeedRate);

            var factor = 1.0;
            PathRuleTag? winner = null;
            foreach (var resolved in rules)
            {
                if (resolved.Rule.FeedFactor(ctx) is double f && f < factor)
                {
                    factor = f;          // MIN — najsporiji (najkonzervativniji) feed pobjeđuje
                    winner = resolved.Tag; // efektivno pravilo = pobjednik MIN-a (A-6 tag)
                }
            }

            // factor == 1.0 → vrati ISTI potez (bez alokacije, bez taga); inače novi potez sa SAMO promijenjenim
            // feedom + tagom efektivnog pravila (Geometry se kopira kao ista referenca → geometrija netaknuta).
            result.Add(factor < 1.0
                ? move with { FeedRate = move.FeedRate * factor, Rule = winner }
                : move);
        }

        return sequence with { Moves = result };
    }
}
