namespace Inostvor.Core.Model.Toolpath;

/// <summary>
/// ADR-040 A-6: izvodi legendu Path Rules preview-a iz STVARNO POGOĐENIH poteza (<see cref="CutMove.Rule"/>) u
/// programu — NE iz aktivnih pravila u biblioteci. Deduplicira po vrijednosti taga (Kind + Threshold + Factor +
/// RuleSetName; <see cref="PathRuleTag"/> je record → value-equality), pa dva poteza s istim tagom = JEDNA stavka.
/// Redoslijed = redoslijed prvog pojavljivanja u programu (stabilno). Renderer/legenda samo čitaju, ne računaju.
/// </summary>
public static class PathRuleLegend
{
    public static IReadOnlyList<PathRuleTag> From(ToolpathProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);

        var seen = new HashSet<PathRuleTag>();
        var result = new List<PathRuleTag>();
        foreach (var sequence in program.Sequences)
        {
            foreach (var move in sequence.Moves)
            {
                if (move.Rule is { } tag && seen.Add(tag))
                {
                    result.Add(tag);
                }
            }
        }

        return result;
    }
}
