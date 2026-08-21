using Inostvor.Core.Model.Library;

namespace Inostvor.Core.Services;

/// <summary>
/// ADR-031/034: deterministički lookup tehnoloških profila po prirodnom ključu (Materijal, Debljina).
/// STROJ NIJE dio ključa (ADR-034): tehnologija = plazma-izvor + recept i neovisna je o kontroleru/postprocesoru.
/// Vraća SVE kandidate (raspoložive rezače) poredane po prioritetu (Status → Version → Name); prvi je default,
/// ali operater bira. Prazna lista = NEMA profila (→ ADR-031 §11: bez izmišljanja tehnologije).
///
/// Ne stvara snapshot i ne primjenjuje ništa — samo predlaže. Primjena (Apply/Copy) i snapshot su odvojeni korak.
/// </summary>
public static class TechnologyProfileLookup
{
    /// <summary>Default tolerancija podudaranja debljine [mm] — ključ je egzaktan, uz sitnu numeričku toleranciju.</summary>
    private const double DefaultThicknessTolerance = 0.001;

    /// <summary>
    /// Kandidati za (Materijal, Debljina), poredani: Status (Tested&lt;Recommended&lt;Experimental) → Version
    /// (najnovija prva) → Name. Materijal se uspoređuje trimano, bez obzira na velika/mala slova. Stroj se NE
    /// gleda (ADR-034) — tehnologija je neovisna o kontroleru.
    /// </summary>
    public static IReadOnlyList<TechnologyEntry> Find(
        IReadOnlyList<TechnologyEntry> profiles,
        string material,
        double thicknessMm,
        double thicknessTolerance = DefaultThicknessTolerance)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(material);

        var key = material.Trim();
        var matches = new List<TechnologyEntry>();
        foreach (var p in profiles)
        {
            var materialOk = string.Equals(p.Material.Trim(), key, StringComparison.OrdinalIgnoreCase);
            var thicknessOk = Math.Abs(p.ThicknessMm - thicknessMm) <= thicknessTolerance;
            if (materialOk && thicknessOk)
            {
                matches.Add(p);
            }
        }

        matches.Sort(static (a, b) =>
        {
            var byStatus = ((int)a.Status).CompareTo((int)b.Status); // Tested(0) prije
            if (byStatus != 0)
            {
                return byStatus;
            }

            var byVersion = b.Version.CompareTo(a.Version); // najnovija prva
            return byVersion != 0 ? byVersion : string.CompareOrdinal(a.Name, b.Name);
        });

        return matches;
    }

    /// <summary>
    /// SOFT signal (ADR-031 §10): postoji li u biblioteci NOVIJA verzija profila iz kojeg je snapshot nastao.
    /// Nikad ne mijenja posao — samo informira. Vraća <c>false</c> ako profil više ne postoji ili nije noviji.
    /// </summary>
    public static bool IsNewerAvailable(TechnologyProvenance provenance, IReadOnlyList<TechnologyEntry> profiles)
    {
        ArgumentNullException.ThrowIfNull(provenance);
        ArgumentNullException.ThrowIfNull(profiles);

        foreach (var p in profiles)
        {
            if (p.Id == provenance.ProfileId && p.Version > provenance.ProfileVersion)
            {
                return true;
            }
        }

        return false;
    }
}
