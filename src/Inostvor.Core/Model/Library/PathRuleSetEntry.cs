using Inostvor.Core.Model.Toolpath;

namespace Inostvor.Core.Model.Library;

/// <summary>
/// ADR-040 A-4 / ADR-045 A-8.2b.3: imenovani skup path-pravila u BIBLIOTECI (predložak, npr. „Plasma – Fine
/// contours"). Od A-8.2b.3 <see cref="Rules"/> su PLOSNATI <see cref="ConditionRuleDef"/> (WHEN→THEN). Primjena
/// kopira <see cref="Rules"/> u <see cref="TechnologySettings.PathRules"/> (snapshot) — biblioteka živa, posao
/// zamrznut, BEZ live linka. Simetrično: <c>TechnologyEntry ↔ TechnologySettings</c> :: <c>PathRuleSetEntry ↔ PathRuleSet</c>.
/// </summary>
public sealed record PathRuleSetEntry : IIdentifiable
{
    /// <summary>Stabilan identitet (ADR-006).</summary>
    public Guid Id { get; init; } = Guid.NewGuid();

    public required string Name { get; init; }

    public IReadOnlyList<ConditionRuleDef> Rules { get; init; } = [];
}
