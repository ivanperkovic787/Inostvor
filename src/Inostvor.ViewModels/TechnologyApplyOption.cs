using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;

namespace Inostvor.ViewModels;

/// <summary>
/// ADR-045 A-8.3.6d: odnos JEDNE tehnologije prema rulesetu koji je trenutno otvoren u biblioteci.
/// Rješava to što izbornik „Primijeni na tehnologiju" prikazuje sve tehnologije jednako, pa se ne vidi
/// gdje je ruleset već primijenjen — ni to da primjena PREBRISUJE pravila koja su tamo već zatečena.
/// </summary>
public enum TechnologyApplyStatus
{
    /// <summary>Tehnologija nema path-pravila.</summary>
    NotApplied = 0,

    /// <summary>Primijenjen je OVAJ ruleset i snimka je aktualna.</summary>
    Applied = 1,

    /// <summary>Primijenjen je OVAJ ruleset, ali starija verzija (biblioteka je u međuvremenu izmijenjena).</summary>
    AppliedOlder = 2,

    /// <summary>Tehnologija ima pravila iz DRUGOG (ili nepoznatog) ruleseta — primjena bi ih prebrisala.</summary>
    HasOtherRules = 3,
}

/// <summary>
/// Stavka izbornika tehnologija s oznakom statusa. Oznaka je izvedena, ne pohranjena, pa se ne može razići
/// sa stvarnim stanjem snimke.
/// </summary>
public sealed record TechnologyApplyOption(TechnologyEntry Entry, TechnologyApplyStatus Status)
{
    /// <summary>Tekst za ComboBox: oznaka statusa + naziv tehnologije.</summary>
    public string Label => Status switch
    {
        TechnologyApplyStatus.Applied => $"✓ {Entry.Name}",
        TechnologyApplyStatus.AppliedOlder => $"↻ {Entry.Name}",
        TechnologyApplyStatus.HasOtherRules => $"⚠ {Entry.Name}",
        _ => Entry.Name,
    };

    /// <summary>
    /// Usporedba se radi prema SPREMLJENOM rulesetu (<paramref name="savedRuleSet"/>), nikad prema uređivanoj
    /// kopiji — inače bi nespremljena izmjena lažno prikazala tehnologiju kao „starija verzija".
    /// Logika usporedbe ostaje u Coreu (<see cref="PathRuleSetApplication.CompareSnapshot"/>).
    /// </summary>
    public static TechnologyApplyOption For(TechnologyEntry technology, PathRuleSetEntry? savedRuleSet)
    {
        ArgumentNullException.ThrowIfNull(technology);

        var snapshot = technology.Settings.PathRules;
        if (snapshot.Rules.Count == 0)
        {
            return new TechnologyApplyOption(technology, TechnologyApplyStatus.NotApplied);
        }

        if (savedRuleSet is null)
        {
            // Ruleset još nije spremljen → ne postoji ništa s čime bismo usporedili; sve što tehnologija ima
            // dolazi iz nekog drugog izvora i bilo bi prebrisano.
            return new TechnologyApplyOption(technology, TechnologyApplyStatus.HasOtherRules);
        }

        var status = PathRuleSetApplication.CompareSnapshot(snapshot, savedRuleSet) switch
        {
            PathRuleSnapshotStatus.InSync => TechnologyApplyStatus.Applied,
            PathRuleSnapshotStatus.LibraryChanged => TechnologyApplyStatus.AppliedOlder,
            // SourceMissing ovdje znači „snimka potječe iz drugog ruleseta ili nema provenance" — ne „greška".
            _ => TechnologyApplyStatus.HasOtherRules,
        };

        return new TechnologyApplyOption(technology, status);
    }
}
