using Inostvor.Core.Model.Geometry;

namespace Inostvor.Core.Model.Toolpath;

/// <summary>
/// ADR-045: PLOSNATI „WHEN → THEN" model path-pravila. SVI ne-null uvjeti moraju vrijediti (AND) — bez OR/grupa/
/// izraza (namjerno „glupo", NE DSL). Akcija je feed-faktor s dosegom (cijeli potez ILI dionica oko kuta).
/// Identitet = <see cref="Name"/> + sam skup uvjeta/akcije. Serijalizabilan (.ino/biblioteka); zamjenjuje
/// <see cref="PathRuleDef"/> kao produkcijski model (A-8.2). Vokabular = ADR-044 §10.
/// </summary>
public sealed record ConditionRuleDef
{
    // ---- WHEN (uvjeti; null = „nije bitno") ----

    /// <summary>Vrsta konture (Hole/Outer/Open). Zamjenjuje stari <c>AppliesTo</c>/RuleScope.</summary>
    public ContourKind? Kind { get; init; }

    /// <summary>Oblik konture (Circular/Polygonal/Open) — A-7.2c.</summary>
    public ContourShape? Shape { get; init; }

    /// <summary>Najmanja dimenzija konture ≤ [mm]; <c>MinSize = min(W,H)</c>. Zamjenjuje stari SmallHole (min-semantika).</summary>
    public double? MinSize { get; init; }

    /// <summary>Najveća dimenzija konture ≤ [mm]; <c>MaxSize = max(W,H)</c>.</summary>
    public double? MaxSize { get; init; }

    /// <summary>Potez je LUK promjera (2·R) ≤ [mm]. Zamjenjuje stari SmallCircle.</summary>
    public double? MaxArcDiameter { get; init; }

    /// <summary>Uz potez postoji oštar kut (unutarnji ≤ [°]). Zamjenjuje stari SharpCorner.</summary>
    public double? MaxCornerAngleDeg { get; init; }

    // ---- THEN (akcija) ----

    /// <summary>Množitelj feeda (0..1].</summary>
    public double FeedFactor { get; init; } = 1.0;

    /// <summary>Doseg oko kuta: mm PRIJE kuta (0 = cijeli potez). Relevantno uz <see cref="MaxCornerAngleDeg"/>.</summary>
    public double DistanceBeforeMm { get; init; }

    /// <summary>Doseg oko kuta: mm POSLIJE kuta (0 = cijeli potez). Relevantno uz <see cref="MaxCornerAngleDeg"/>.</summary>
    public double DistanceAfterMm { get; init; }

    // ---- Identitet (za preview/legendu) ----

    /// <summary>Opcijski naziv; ako je prazan, legenda se izvede iz uvjeta/akcije.</summary>
    public string? Name { get; init; }

    // Nemoguć uvjet: kontura ima MinSize ≥ 0, pa "MinSize ≤ -1" nikad ne vrijedi → pravilo NIKAD ne okida.
    // Koristi se za KONTRADIKTORNU legacy kombinaciju (npr. SmallHole scoped na Outer), koja i u starom modelu
    // (SmallHole zahtijeva Hole, scope zahtijeva Outer) nikad ne okida.
    private const double NeverMatch = -1.0;

    /// <summary>
    /// ADR-045 A-8.2: JEDINI autoritet preslikavanja legacy <see cref="PathRuleDef"/> → <see cref="ConditionRuleDef"/>
    /// (ADR-044 §10). Semantika mora biti ekvivalentna starom modelu (dokazano byte-identičnim G-kodom). Koriste ga
    /// projektne/biblioteke migracije (Data) i, prijelazno, generator (Cam) — nema paralelne logike mapiranja drugdje.
    /// </summary>
    public static ConditionRuleDef FromLegacy(PathRuleDef def)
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
            cond = ik == sk ? cond with { Kind = ik } : cond with { Kind = sk, MinSize = NeverMatch };
        }
        else
        {
            cond = cond with { Kind = intrinsicKind ?? scopeKind };
        }

        return cond;
    }
}
