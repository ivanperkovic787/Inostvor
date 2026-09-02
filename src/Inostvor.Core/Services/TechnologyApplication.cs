using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Project;

namespace Inostvor.Core.Services;

/// <summary>
/// ADR-031/033: primjena profila iz biblioteke na dio — jedini izvor apply-semantike (koriste ga i
/// PartItemViewModel i Single Part tok). KOPIRA SAMO rezne parametre u <see cref="Part.Technology"/>
/// (snapshot, nepromjenjiv record — NE živa referenca) + <see cref="TechnologyProvenance"/>.
///
/// ADR-033 GRANICA: profil je RECEPT, Part je autoritet KLASIFIKACIJE. Apply NIKAD ne mijenja
/// <c>Material</c>, <c>ThicknessMm</c> ni <c>Machine</c> dijela — te vrijednosti postavlja korisnik
/// (uvoz/Properties), a profil se BIRA da im odgovara. Proveniencija pamti klasifikaciju u trenutku
/// primjene radi kasnije detekcije nekompatibilnosti. Biblioteka živa, posao zamrznut.
/// </summary>
public static class TechnologyApplication
{
    public static Part Apply(Part part, TechnologyEntry profile, DateTime appliedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(part);
        ArgumentNullException.ThrowIfNull(profile);

        return part with
        {
            TechnologyId = profile.Id,
            Technology = profile.Settings, // SAMO rezni parametri (snapshot) — NE klasifikacija dijela
            TechnologyProvenance = new TechnologyProvenance
            {
                ProfileId = profile.Id,
                ProfileNameAtApply = profile.Name,
                ProfileVersion = profile.Version,
                StatusAtApply = profile.Status,
                AppliedAtUtc = appliedAtUtc,
                MaterialAtApply = part.Material,
                ThicknessMmAtApply = part.ThicknessMm,
                MachineIdAtApply = part.Machine?.Id ?? Guid.Empty,
            },
        };
    }

    /// <summary>
    /// ADR-045 A-8.3.5b: je li SNAPSHOT tehnologije na dijelu zastario u odnosu na profil u biblioteci.
    /// Lanac ima DVA zamrzavanja (biblioteka → tehnologija → dio), pa promjena tehnologije NE stiže sama do
    /// dijela — operateru to treba reći, a ne pustiti ga da gleda stari rez.
    ///
    /// Usporedba ide preko <see cref="CacheKey.CanonicalTechnology"/> — istog izraza koji odlučuje hoće li se
    /// G-kod razlikovati (uključuje i PathRules). Time je detekcija točna PO DEFINICIJI i ne uvodi paralelnu
    /// logiku usporedbe niti ovisi o <c>TechnologyEntry.Version</c> (koji se nigdje ne inkrementira).
    /// </summary>
    public static bool IsStale(Part part, TechnologyEntry profile)
    {
        ArgumentNullException.ThrowIfNull(part);
        ArgumentNullException.ThrowIfNull(profile);

        if (part.Technology is null)
        {
            return false; // dio nema snapshot → nema što zastarjeti
        }

        return !string.Equals(
            CacheKey.CanonicalTechnology(part.Technology),
            CacheKey.CanonicalTechnology(profile.Settings),
            StringComparison.Ordinal);
    }
}
