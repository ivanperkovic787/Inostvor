using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Toolpath;

namespace Inostvor.Core.Model.Project;

/// <summary>
/// ADR-035 Inc 1 — jedan per-part unos izvedenog toolpath cachea. NIJE izvor istine (ADR-005/006):
/// samo ubrzanje/perzistencija izvedenog rezultata; brisanje ne mijenja projektne odluke.
/// <see cref="ValidityFingerprint"/> je <see cref="Inostvor.Core.Services.SinglePartFingerprint.ToolpathValidity"/>
/// u trenutku izračuna; pri učitavanju se uspoređuje s TRENUTNIM otiskom (iznad persistence sloja).
/// Sprema se <see cref="ToolpathProgram"/> + <see cref="SheetStatistics"/> (serijalizabilno), a NE
/// <c>SheetProgram</c> (nosi <c>ISheetOperation</c> interface bez JSON diskriminatora).
/// </summary>
public sealed record PartToolpathEntry(
    Guid PartId,
    string ValidityFingerprint,
    ToolpathProgram Program,
    SheetStatistics Statistics);

/// <summary>
/// ADR-035 Inc 1 — per-part toolpath cache jednog projekta. Sprema se ODVOJENO od
/// <see cref="ProjectDocument"/> (cache ≠ izvor istine) u .ino (<c>cache/part-toolpaths.json</c>).
/// Cijeli cache se ODBACUJE ako <see cref="PipelineVersion"/> ne odgovara aktualnom (ADR-006 „nikad
/// možda-valjan"); per-part valjanost (fingerprint) provjerava se TEK iznad persistence sloja
/// (ViewModels), NIKAD u store-u — store ostaje „glup".
/// </summary>
public sealed record PartToolpathCache(int PipelineVersion, IReadOnlyList<PartToolpathEntry> Entries)
{
    /// <summary>
    /// Vraća unos za dio SAMO ako mu se spremljeni fingerprint podudara s trenutnim
    /// <see cref="Inostvor.Core.Services.SinglePartFingerprint.ToolpathValidity"/>; inače <c>null</c>
    /// (→ „Potrebno ponovno izračunati"). JEDINO mjesto per-part odluke o valjanosti.
    /// </summary>
    public PartToolpathEntry? FindValid(Guid partId, string currentValidityFingerprint)
    {
        ArgumentNullException.ThrowIfNull(currentValidityFingerprint);

        foreach (var entry in Entries)
        {
            if (entry.PartId == partId
                && string.Equals(entry.ValidityFingerprint, currentValidityFingerprint, StringComparison.Ordinal))
            {
                return entry;
            }
        }

        return null;
    }
}
