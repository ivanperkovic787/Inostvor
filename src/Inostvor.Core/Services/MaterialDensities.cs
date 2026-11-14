namespace Inostvor.Core.Services;

/// <summary>Uobičajena gustoća materijala za brzi odabir u biblioteci tehnologija. Nije autoritet — to je polje tehnologije.</summary>
public sealed class MaterialDensityPreset
{
    public MaterialDensityPreset(string name, double kgPerM3)
    {
        Name = name;
        KgPerM3 = kgPerM3;
    }

    /// <summary>Naziv skupine materijala.</summary>
    public string Name { get; }

    /// <summary>Gustoća. [kg/m³]</summary>
    public double KgPerM3 { get; }

    /// <summary>Tekst za birač, npr. „Crni (konstrukcijski) čelik — 7850 kg/m³".</summary>
    public string Label => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Name} — {KgPerM3:0} kg/m³");
}

/// <summary>Popis uobičajenih gustoća (orijentacijske vrijednosti; stvarnu zadaje korisnik u tehnologiji).</summary>
public static class MaterialDensities
{
    public static IReadOnlyList<MaterialDensityPreset> Presets { get; } =
    [
        new("Crni (konstrukcijski) čelik", 7850),
        new("Nehrđajući čelik", 8000),
        new("Bakar i legure (mjed, bronca)", 8960),
        new("Aluminij i legure", 2700),
        new("Titan i legure", 4500),
        new("Cink", 7140),
    ];
}
