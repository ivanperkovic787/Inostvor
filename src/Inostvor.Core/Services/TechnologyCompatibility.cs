using Inostvor.Core.Model.Project;

namespace Inostvor.Core.Services;

/// <summary>
/// ADR-033/034: je li primijenjena tehnologija još KOMPATIBILNA s klasifikacijom dijela. Kriterij je
/// (Material + Thickness) — STROJ NIJE dio kompatibilnosti (ADR-034: tehnologija je neovisna o kontroleru).
/// Uspoređuje proveniencijom zapamćenu klasifikaciju-u-trenutku-primjene s trenutnom — bez čitanja žive
/// biblioteke (copy-semantics ostaje). Promjena materijala/debljine koja razbije podudaranje čini snapshot
/// nekompatibilnim → G2 pada. Promjena STROJA je NE dira (prlja samo G-kod/izvoz). Nikad auto-prebacivanje.
/// </summary>
public static class TechnologyCompatibility
{
    private const double DefaultThicknessTolerance = 0.001;

    public static bool IsCompatible(Part part, double thicknessTolerance = DefaultThicknessTolerance)
    {
        ArgumentNullException.ThrowIfNull(part);

        if (part.Technology is null)
        {
            return false; // nema primijenjene tehnologije = nema kompatibilnog snapshota
        }

        var provenance = part.TechnologyProvenance;
        if (provenance is null)
        {
            return true; // ručno postavljena tehnologija bez proveniencije (legacy) — ne blokiramo
        }

        // ADR-034: SAMO materijal + debljina. Stroj (MachineIdAtApply) se NAMJERNO ne uspoređuje.
        return string.Equals(provenance.MaterialAtApply.Trim(), part.Material.Trim(), StringComparison.OrdinalIgnoreCase)
            && Math.Abs(provenance.ThicknessMmAtApply - part.ThicknessMm) <= thicknessTolerance;
    }
}
