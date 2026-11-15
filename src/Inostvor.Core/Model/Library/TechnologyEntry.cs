using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;

namespace Inostvor.Core.Model.Library;

/// <summary>
/// Jedna tehnologija u biblioteci (npr. "Steel 2 mm"): materijal + parametri
/// rezanja, primjenjiva na više projekata. Extra vreća prima parametre koje
/// eksplicitna polja ne pokrivaju (proizvođačke tablice i sl.).
/// </summary>
public sealed record TechnologyEntry : IIdentifiable
{
    /// <summary>Stabilan identitet (ADR-006).</summary>
    public Guid Id { get; init; } = Guid.NewGuid();

    public required string Name { get; init; }

    public string Material { get; init; } = "";

    /// <summary>Debljina materijala. [mm]</summary>
    public double ThicknessMm { get; init; }

    /// <summary>Plin (Air, O2, N2…).</summary>
    public string Gas { get; init; } = "Air";

    public double Amperage { get; init; }

    /// <summary>Parametri rezanja (kerf, feed, pierce delay, visine, THC…).</summary>
    public TechnologySettings Settings { get; init; } = TechnologySettings.Default;

    /// <summary>ADR-031: status recepta (Tested/Recommended/Experimental) — utječe na default u lookupu.</summary>
    public ProfileStatus Status { get; init; } = ProfileStatus.Experimental;

    /// <summary>ADR-031: monotona verzija; raste svakim uređivanjem. Snapshot bilježi primijenjenu verziju.</summary>
    public int Version { get; init; } = 1;

    /// <summary>ADR-031: izvor/napomena recepta (proizvođač, tablica, komentar). Bez logike, samo trag.</summary>
    public string Source { get; init; } = "";

    /// <summary>Preferirani profil stroja za ovu tehnologiju (null = nije zadan). Stabilan Id (ADR-006).</summary>
    public Guid? DefaultMachineProfileId { get; init; }

    /// <summary>Preferirani postprocesor za ovu tehnologiju (null = izvedi iz stroja).</summary>
    public string? DefaultPostProcessorId { get; init; }

    /// <summary>
    /// N6.0: zadana margina od ruba lima za ovaj materijal i debljinu. [mm] <c>null</c> = nije zadano (fallback).
    /// Namjerno NIJE u <see cref="TechnologySettings"/>: ona ulazi u otisak dijela, a nesting default ne smije pokrenuti
    /// reobradu putanja.
    /// </summary>
    public double? EdgeMarginMm { get; init; }

    /// <summary>N6.0: zadani razmak između komada za ovaj materijal i debljinu. [mm] <c>null</c> = nije zadano.</summary>
    public double? PartSpacingMm { get; init; }

    /// <summary>
    /// Zadani scenarij korisnog ostatka za nove limove ovog materijala i debljine. <c>null</c> = nije zadano (bez ostatka).
    /// <see cref="RemnantMode.Manual"/> se ne zadaje u tehnologiji. Kao margina i razmak, nije u <see cref="TechnologySettings"/>.
    /// </summary>
    public RemnantMode? DefaultRemnantMode { get; init; }

    /// <summary>Zadani razmak linije ostatka od komada. [mm] <c>null</c> = nije zadano.</summary>
    public double? RemnantOffsetMm { get; init; }

    /// <summary>Zadana najmanja širina korisnog ostatka. [mm] <c>null</c> = nije zadano.</summary>
    public double? RemnantMinWidthMm { get; init; }

    /// <summary>Zadana najmanja širina trake ostatka X. [mm] <c>null</c> = nije zadano.</summary>
    public double? RemnantMinStripXMm { get; init; }

    /// <summary>Zadana najmanja visina trake ostatka Y. [mm] <c>null</c> = nije zadano.</summary>
    public double? RemnantMinStripYMm { get; init; }

    /// <summary>Zadani radijus zaobljenja kuta linija ostatka. [mm] <c>null</c> = nije zadano.</summary>
    public double? RemnantCornerRadiusMm { get; init; }

    /// <summary>Ulazi li rez ostatka u G-code po zadanom. <c>null</c> = nije zadano (da).</summary>
    public bool? RemnantCutInGCode { get; init; }

    /// <summary>
    /// Gustoća materijala. [kg/m³] <c>null</c> = nije zadano: mase se tada NE računaju (bez pogađanja po nazivu).
    /// Kao margina i razmak, nije u <see cref="TechnologySettings"/> — ne ulazi u otisak dijela.
    /// </summary>
    public double? DensityKgPerM3 { get; init; }

    public IReadOnlyDictionary<string, string> Extra { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);
}
