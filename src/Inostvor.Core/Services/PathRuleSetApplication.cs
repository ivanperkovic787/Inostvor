using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Toolpath;

namespace Inostvor.Core.Services;

/// <summary>
/// ADR-040 A-4: primjena Path Rules iz biblioteke. Library=predložak → Technology=snapshot (→ Part=snapshot
/// kroz postojeći <see cref="TechnologyApplication"/>). Kopira <see cref="PathRuleSetEntry.Rules"/> u
/// <see cref="TechnologySettings.PathRules"/> kao NEOVISNU listu — NEMA live linka prema biblioteci, pa
/// kasnije uređivanje biblioteke ne mijenja zamrznute tehnologije/dijelove (reproducibilnost .ino).
/// </summary>
public static class PathRuleSetApplication
{
    /// <summary>
    /// Primijeni ruleset na tehnologiju → nova <see cref="TechnologyEntry"/> sa snapshotom pravila. Lista Rules
    /// se DUBOKO kopira (nova lista); <see cref="PathRuleSet.Id"/>/<see cref="PathRuleSet.Name"/> nose provenance.
    /// </summary>
    public static TechnologyEntry ApplyToTechnology(TechnologyEntry technology, PathRuleSetEntry ruleSet)
    {
        ArgumentNullException.ThrowIfNull(technology);
        ArgumentNullException.ThrowIfNull(ruleSet);

        return technology with
        {
            Settings = technology.Settings with
            {
                PathRules = new PathRuleSet
                {
                    Id = ruleSet.Id.ToString("D"),
                    Name = ruleSet.Name,
                    Rules = [.. ruleSet.Rules], // NOVA lista (ConditionRuleDef je immutable record) → bez dijeljene reference
                },
            },
        };
    }

    /// <summary>Dupliciraj: novi stabilan Id + NEOVISNA lista pravila (mutacija izvora ne dira kopiju).</summary>
    public static PathRuleSetEntry Duplicate(PathRuleSetEntry entry, string newName)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentException.ThrowIfNullOrWhiteSpace(newName);

        return entry with { Id = Guid.NewGuid(), Name = newName, Rules = [.. entry.Rules] };
    }
}
