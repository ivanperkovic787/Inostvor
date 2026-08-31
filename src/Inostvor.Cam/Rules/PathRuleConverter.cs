using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;

namespace Inostvor.Cam.Rules;

/// <summary>
/// ADR-045 A-8.2a: JEDINI autoritet preslikavanja starog deklarativnog <see cref="PathRuleDef"/> u novi plosnati
/// <see cref="ConditionRuleDef"/> (WHEN→THEN), TOČNO prema tablici u ADR-044 §10. Nema paralelne logike mapiranja
/// nigdje drugdje. Semantika mora biti ekvivalentna starom modelu (dokazano byte-identičnim G-kodom).
/// </summary>
internal static class PathRuleConverter
{
    // Nemoguć uvjet: kontura ima MinSize ≥ 0, pa "MinSize ≤ -1" nikad ne vrijedi → pravilo NIKAD ne okida.
    // Koristi se samo za KONTRADIKTORNU kombinaciju (npr. SmallHole scoped na Outer) koja u starom modelu
    // (SmallHole zahtijeva Hole, scope zahtijeva Outer) također nikad ne okida.
    private const double NeverMatch = -1.0;

    public static ConditionRuleDef ToCondition(PathRuleDef def)
    {
        ArgumentNullException.ThrowIfNull(def);

        // 1) Intrinzična logika po vrsti (ADR-044 §10).
        var cond = new ConditionRuleDef { FeedFactor = def.FeedFactor };
        ContourKind? intrinsicKind = null;

        switch (def.Kind)
        {
            case PathRuleKind.SmallCircle:
                cond = cond with { MaxArcDiameter = def.Threshold };
                break;

            case PathRuleKind.SharpCorner:
                cond = cond with
                {
                    MaxCornerAngleDeg = def.Threshold,
                    DistanceBeforeMm = def.DistanceBeforeMm,
                    DistanceAfterMm = def.DistanceAfterMm,
                };
                break;

            case PathRuleKind.SmallHole:
                cond = cond with { MinSize = def.Threshold }; // SmallHole ≡ MinSize (min-semantika A-7.2a)
                intrinsicKind = ContourKind.Hole;
                break;
        }

        // 2) Scope (stari AppliesTo/RuleScope) → uvjet Kind.
        ContourKind? scopeKind = def.AppliesTo switch
        {
            RuleScope.Hole => ContourKind.Hole,
            RuleScope.Outer => ContourKind.Outer,
            RuleScope.Open => ContourKind.Open,
            _ => null, // All → bez ograničenja
        };

        // 3) Kombiniraj intrinzični Kind i scope Kind (oba su "Kind ==" uvjeti; plosnati AND).
        if (intrinsicKind is { } ik && scopeKind is { } sk)
        {
            // Slažu se → jedan Kind; kontradikcija (npr. Hole vs Outer) → nikad ne okida (kao stari model).
            cond = ik == sk ? cond with { Kind = ik } : cond with { Kind = sk, MinSize = NeverMatch };
        }
        else
        {
            cond = cond with { Kind = intrinsicKind ?? scopeKind };
        }

        return cond;
    }
}
