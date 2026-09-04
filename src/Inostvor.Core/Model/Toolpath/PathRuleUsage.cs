namespace Inostvor.Core.Model.Toolpath;

/// <summary>
/// ADR-045 A-8.3.8: koliko je KONTURA pogodilo jedno deklarirano path-pravilo na ovom programu.
/// <see cref="ContourCount"/> = 0 je LEGITIMNO stanje (pravilo je valjano, samo nema odgovarajuće konture),
/// a ne greška — validaciju pravila radi <c>ConditionRuleDefValidator</c>, i to ranije, u editoru.
/// </summary>
public sealed record PathRuleUsage(ConditionRuleDef Rule, int ContourCount)
{
    /// <summary>Je li pravilo išta pogodilo (za razlikovanje prikaza u legendi).</summary>
    public bool HasMatches => ContourCount > 0;

    /// <summary>
    /// Iskoristivost SVIH pravila tehnologije ovog programa.
    ///
    /// INVARIJANTA: za svako deklarirano pravilo TOČNO JEDAN zapis, u deklariranom redoslijedu; broji se broj
    /// RAZLIČITIH <see cref="CutSequence.SourceContourId"/> čiji barem jedan potez nosi tu istu definiciju.
    /// Zato pravila bez pogodaka ne mogu ispasti iz popisa — što je i cijela svrha: legenda izvedena samo iz
    /// pogođenih poteza (<see cref="PathRuleLegend"/>) po definiciji ne može prikazati nulu.
    ///
    /// NE evaluira geometriju niti ponovno primjenjuje pravila — čita <see cref="PathRuleTag.Definition"/> koji je
    /// motor već ostavio na potezima. Usporedba je value-equality (<see cref="ConditionRuleDef"/> je record).
    /// </summary>
    public static IReadOnlyList<PathRuleUsage> From(ToolpathProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);

        var declared = program.Technology.PathRules.Rules;
        if (declared.Count == 0)
        {
            return [];
        }

        // Jedan prolaz kroz program: definicija → skup pogođenih kontura.
        var hits = new Dictionary<ConditionRuleDef, HashSet<int>>();
        foreach (var sequence in program.Sequences)
        {
            foreach (var move in sequence.Moves)
            {
                if (move.Rule?.Definition is { } definition)
                {
                    if (!hits.TryGetValue(definition, out var contours))
                    {
                        contours = [];
                        hits[definition] = contours;
                    }

                    contours.Add(sequence.SourceContourId);
                }
            }
        }

        var result = new List<PathRuleUsage>(declared.Count);
        foreach (var rule in declared)
        {
            result.Add(new PathRuleUsage(rule, hits.TryGetValue(rule, out var contours) ? contours.Count : 0));
        }

        return result;
    }
}
