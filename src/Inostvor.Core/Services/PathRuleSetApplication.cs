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

    /// <summary>
    /// ADR-045 A-8.3.5: usporedi SNAPSHOT pravila u tehnologiji s izvornim zapisom u biblioteci. Snapshot je kopija
    /// (ADR-031) — biblioteka se može mijenjati nakon primjene, pa operateru treba reći RAZILAZE li se.
    /// Uspoređuje se SADRŽAJ PRAVILA (ono što utječe na rez), ne naziv ruleseta.
    ///
    /// <paramref name="library"/> je zapis pronađen po <see cref="PathRuleSet.Id"/> (provenance) ili <c>null</c>.
    /// Bez provenance Id-a ne možemo DOKAZATI iz kojeg je ruleseta snapshot nastao → <see cref="PathRuleSnapshotStatus.SourceMissing"/>
    /// (nikad lažni „InSync").
    /// </summary>
    public static PathRuleSnapshotStatus CompareSnapshot(PathRuleSet snapshot, PathRuleSetEntry? library)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        if (snapshot.Rules.Count == 0)
        {
            return PathRuleSnapshotStatus.NoRules;
        }

        if (!Guid.TryParse(snapshot.Id, out var sourceId))
        {
            return PathRuleSnapshotStatus.SourceMissing; // nema provenance → izvor nedokaziv
        }

        if (library is null || library.Id != sourceId)
        {
            return PathRuleSnapshotStatus.SourceMissing; // ruleset obrisan/preimenovan Id-om
        }

        return snapshot.Rules.SequenceEqual(library.Rules)
            ? PathRuleSnapshotStatus.InSync
            : PathRuleSnapshotStatus.LibraryChanged;
    }
}

/// <summary>
/// ADR-045 A-8.3.5: odnos SNAPSHOT-a pravila u tehnologiji prema izvornom rulesetu u biblioteci (ADR-031).
/// </summary>
public enum PathRuleSnapshotStatus
{
    /// <summary>Tehnologija nema path-pravila.</summary>
    NoRules = 0,

    /// <summary>Snapshot je sadržajno identičan rulesetu u biblioteci.</summary>
    InSync = 1,

    /// <summary>Isti ruleset postoji, ali mu se sadržaj promijenio — primjena je zastarjela.</summary>
    LibraryChanged = 2,

    /// <summary>Izvorni ruleset nije u biblioteci (obrisan) ili snapshot nema provenance Id.</summary>
    SourceMissing = 3,
}
