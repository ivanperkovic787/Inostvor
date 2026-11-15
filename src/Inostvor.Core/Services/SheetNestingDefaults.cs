using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Project;

namespace Inostvor.Core.Services;

/// <summary>
/// N6.0 (<c>docs/design/N6-0-MINIPLAN-MARGINE.md</c>, D1): početne vrijednosti margine i razmaka NOVOG lima.
///
/// <para>Lanac: tehnologija za materijal + debljinu (<see cref="TechnologyProfileLookup.Find"/>, prvi kandidat) →
/// ako tehnologija vrijednost nema, profil posla (legacy fallback). Vrijednost i izvor se upisuju u lim PRI STVARANJU;
/// nakon toga je lim jedini autoritet i ništa se ne računa ponovno.</para>
/// </summary>
public static class SheetNestingDefaults
{
    /// <summary>Lim s upisanim početnim vrijednostima (ostala polja nepromijenjena).</summary>
    public static NestedSheet Apply(
        NestedSheet sheet,
        IReadOnlyList<TechnologyEntry> technologies,
        string material,
        double thicknessMm,
        NestingProfile profile)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(technologies);
        ArgumentNullException.ThrowIfNull(material);
        ArgumentNullException.ThrowIfNull(profile);

        var kandidati = TechnologyProfileLookup.Find(technologies, material, thicknessMm);
        var tehnologija = kandidati.Count > 0 ? kandidati[0] : null;
        var (margina, izvorMargine) = tehnologija?.EdgeMarginMm is { } m
            ? (m, NestingValueSource.Technology)
            : (Math.Max(0.0, profile.MarginFromEdge), NestingValueSource.Fallback);
        var (razmak, izvorRazmaka) = tehnologija?.PartSpacingMm is { } s
            ? (s, NestingValueSource.Technology)
            : (Math.Max(0.0, profile.SpacingBetweenParts), NestingValueSource.Fallback);

        var result = sheet with
        {
            EdgeMarginMm = margina,
            EdgeMarginSource = izvorMargine,
            PartSpacingMm = razmak,
            PartSpacingSource = izvorRazmaka,
        };

        // Zadani ostatak iz tehnologije (lim ga može promijeniti; vrijednosti koje tehnologija ne zadaje ostaju kakve jesu).
        if (tehnologija is null)
        {
            return result;
        }

        return result with
        {
            RemnantMode = tehnologija.DefaultRemnantMode is { } rm && rm != RemnantMode.Manual ? rm : result.RemnantMode,
            RemnantOffsetMm = tehnologija.RemnantOffsetMm ?? result.RemnantOffsetMm,
            RemnantMinWidthMm = tehnologija.RemnantMinWidthMm ?? result.RemnantMinWidthMm,
            RemnantMinStripXMm = tehnologija.RemnantMinStripXMm ?? result.RemnantMinStripXMm,
            RemnantMinStripYMm = tehnologija.RemnantMinStripYMm ?? result.RemnantMinStripYMm,
            RemnantCornerRadiusMm = tehnologija.RemnantCornerRadiusMm ?? result.RemnantCornerRadiusMm,
            RemnantCutInGCode = tehnologija.RemnantCutInGCode ?? result.RemnantCutInGCode,
        };
    }
}
