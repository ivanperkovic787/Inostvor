using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;

namespace Inostvor.Cam.Rules;

/// <summary>
/// ADR-040 A-3/A-6: mapira DEKLARATIVNE <see cref="PathRuleDef"/> u izvršne <see cref="ResolvedPathRule"/> (interne
/// CAM: <see cref="IPathRule"/> + aditivni <see cref="PathRuleTag"/>). Od ADR-045 A-8.2b.3 produkcijski put ide kroz
/// <see cref="ResolveConditions"/> (nad <see cref="ConditionRuleDef"/>); <see cref="Resolve"/> je ostao kao LEGACY
/// ORACLE (ekvivalencijski/golden testovi) i više NE čita <see cref="TechnologySettings.PathRules"/> (koji su sada
/// ConditionRuleDef) — uzima eksplicitnu listu <see cref="PathRuleDef"/>. Redoslijed rezultata = deklarirani redoslijed.
/// </summary>
internal static class PathRuleFactory
{
    public static IReadOnlyList<ResolvedPathRule> Resolve(IReadOnlyList<PathRuleDef> defs, string? rulesetName = null)
    {
        ArgumentNullException.ThrowIfNull(defs);
        if (defs.Count == 0)
        {
            return [];
        }

        var rules = new List<ResolvedPathRule>(defs.Count);
        foreach (var def in defs)
        {
            IPathRule? rule = def.Kind switch
            {
                PathRuleKind.SmallCircle => new SmallCircleRule(def.Threshold, def.FeedFactor),
                PathRuleKind.SmallHole => new SmallHoleRule(def.Threshold, def.FeedFactor), // A-7.2: reuse Contour.Kind
                // A-7.1: SharpCorner s distancama > 0 → distance-varijanta (parcijalne zone); inače whole-move (A-1).
                PathRuleKind.SharpCorner when def.DistanceBeforeMm > 0.0 || def.DistanceAfterMm > 0.0
                    => new SharpCornerDistanceRule(def.Threshold, def.DistanceBeforeMm, def.DistanceAfterMm, def.FeedFactor),
                PathRuleKind.SharpCorner => new SharpCornerRule(def.Threshold, def.FeedFactor),
                _ => null, // nepoznata vrsta (buduće proširenje) → preskoči
            };

            if (rule is not null)
            {
                // A-7.2b: scope != All → omotaj dekoratorom; All → izvorno pravilo BEZ omota (identičan execution path).
                var scoped = def.AppliesTo == RuleScope.All ? rule : new ScopedPathRule(rule, def.AppliesTo);
                // Tag identificira KONKRETAN def (Kind + Threshold), nosi njegov Factor i naziv ruleseta (provenance).
                var tag = new PathRuleTag(def.Kind, def.Threshold, def.FeedFactor, rulesetName);
                rules.Add(new ResolvedPathRule(scoped, tag));
            }
        }

        return rules;
    }

    /// <summary>
    /// ADR-045 A-8.1: razrješuje PLOSNATE „WHEN → THEN" definicije (<see cref="ConditionRuleDef"/>) u izvršne pravila.
    /// Paralelno uz <see cref="Resolve"/>; motor (PathRuleProcessor) je isti. NAPOMENA (A-8.1): <see cref="PathRuleTag"/>
    /// se ovdje tvori TRANZICIJSKI (izveden Kind samo za preview) — pravi tag (Name + uvjeti) dolazi u A-8.3;
    /// ekvivalencijski testovi uspoređuju feed/geometriju/G-kod, ne tag.
    /// </summary>
    public static IReadOnlyList<ResolvedPathRule> ResolveConditions(IReadOnlyList<ConditionRuleDef> defs, string? rulesetName = null)
    {
        ArgumentNullException.ThrowIfNull(defs);
        if (defs.Count == 0)
        {
            return [];
        }

        var rules = new List<ResolvedPathRule>(defs.Count);
        foreach (var def in defs)
        {
            rules.Add(new ResolvedPathRule(new ConditionRule(def), TransitionalTag(def, rulesetName)));
        }

        return rules;
    }

    // A-8.3.7: tag nosi SAMU definiciju (Definition) — legenda odatle opisuje cijelo pravilo. Legacy Kind/prag
    // se i dalje izvode, ali su sada samo FALLBACK za stare zapise; nikad više jedini izvor prikaza. Izvedeni
    // potpis je nužno lossy (kut pobjeđuje veličinu), zbog čega je legenda i pokazivala krivo pravilo.
    private static PathRuleTag TransitionalTag(ConditionRuleDef def, string? rulesetName)
    {
        var (kind, threshold) = def switch
        {
            { MaxArcDiameter: { } d } => (PathRuleKind.SmallCircle, d),
            { MaxCornerAngleDeg: { } a } => (PathRuleKind.SharpCorner, a),
            { Kind: ContourKind.Hole, MinSize: { } s } => (PathRuleKind.SmallHole, s),
            { Kind: ContourKind.Hole, MaxSize: { } s } => (PathRuleKind.SmallHole, s),
            { MinSize: { } s } => (PathRuleKind.SmallCircle, s),
            { MaxSize: { } s } => (PathRuleKind.SmallCircle, s),
            _ => (PathRuleKind.SmallCircle, 0.0),
        };

        return new PathRuleTag(kind, threshold, def.FeedFactor, rulesetName) { Definition = def };
    }
}
