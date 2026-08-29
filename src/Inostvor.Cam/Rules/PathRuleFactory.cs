using Inostvor.Core.Model.Toolpath;

namespace Inostvor.Cam.Rules;

/// <summary>
/// ADR-040 A-3/A-6: mapira DEKLARATIVNE <see cref="PathRuleDef"/> (iz <see cref="TechnologySettings.PathRules"/>) u
/// izvršne <see cref="ResolvedPathRule"/> (interne CAM: <see cref="IPathRule"/> + aditivni <see cref="PathRuleTag"/>).
/// Čista podatak→objekt mapa — NE pretražuje biblioteku ni UI. Redoslijed rezultata = deklarirani redoslijed defova.
/// Nepoznata vrsta se preskače (forward-compat). Naziv ruleseta (<paramref name="set"/>.Name) ide u tag za legendu.
/// </summary>
internal static class PathRuleFactory
{
    public static IReadOnlyList<ResolvedPathRule> Resolve(PathRuleSet set)
    {
        ArgumentNullException.ThrowIfNull(set);
        if (set.Rules.Count == 0)
        {
            return [];
        }

        var rules = new List<ResolvedPathRule>(set.Rules.Count);
        foreach (var def in set.Rules)
        {
            IPathRule? rule = def.Kind switch
            {
                PathRuleKind.SmallCircle => new SmallCircleRule(def.Threshold, def.FeedFactor),
                PathRuleKind.SharpCorner => new SharpCornerRule(def.Threshold, def.FeedFactor),
                _ => null, // nepoznata vrsta (buduće proširenje) → preskoči
            };

            if (rule is not null)
            {
                // Tag identificira KONKRETAN def (Kind + Threshold), nosi njegov Factor i naziv ruleseta (provenance).
                var tag = new PathRuleTag(def.Kind, def.Threshold, def.FeedFactor, set.Name);
                rules.Add(new ResolvedPathRule(rule, tag));
            }
        }

        return rules;
    }
}
