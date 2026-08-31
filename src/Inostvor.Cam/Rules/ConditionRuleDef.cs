using Inostvor.Core.Model.Geometry;

namespace Inostvor.Cam.Rules;

/// <summary>
/// ADR-045 A-8.1: PLOSNATI „WHEN → THEN" model path-pravila (paralelno uz stari <c>PathRuleDef</c>, bez brisanja).
/// SVI ne-null uvjeti moraju vrijediti (AND) — bez OR/grupa/izraza (namjerno „glupo", ne DSL). Akcija je feed-faktor
/// s dosegom (cijeli potez ILI dionica oko kuta). Identitet = <see cref="Name"/> + sam skup uvjeta/akcije.
/// </summary>
internal sealed record ConditionRuleDef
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

    /// <summary>Opcijski naziv; ako je prazan, legenda se izvede iz uvjeta/akcije (A-8.3).</summary>
    public string? Name { get; init; }
}
