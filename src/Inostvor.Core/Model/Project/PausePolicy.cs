namespace Inostvor.Core.Model.Project;

/// <summary>
/// ADR-027: politika periodične pauze operatera (provjera zraka / odvod kondenzata / pregled
/// potrošnih dijelova). Živi na Job/Project razini — operater ju bira prema kompresoru i poslu,
/// neovisno o stroju i tehnologiji dijela. Pauza se emitira ISKLJUČIVO na sigurnoj točki (granica
/// reznih sekvenci), a interval broji UKUPNO VRIJEME RADA stroja (rapid + pierce + cut) — zrak se
/// troši non-stop, i tijekom brzih hodova.
/// </summary>
public sealed record PausePolicy
{
    /// <summary>Je li automatska pauza uključena.</summary>
    public bool Enabled { get; init; }

    /// <summary>Interval između pauza, u minutama RADA stroja (rapid + pierce + cut; pauza se ne broji).</summary>
    public double IntervalMinutes { get; init; } = 5.0;

    /// <summary>
    /// V1: uvijek true — pauza samo na sigurnoj točki (baklja ugašena, glava na sigurnoj visini).
    /// Rezervirano za buduće opcije; RC ne dopušta pauzu izvan sigurne točke.
    /// </summary>
    public bool PauseAtSafePoint { get; init; } = true;

    /// <summary>Isključena politika (bez pauza) — default za nove projekte.</summary>
    public static PausePolicy Disabled { get; } = new();
}
