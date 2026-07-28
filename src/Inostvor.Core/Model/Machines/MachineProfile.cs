using Inostvor.Core.Model.Toolpath;

namespace Inostvor.Core.Model.Machines;

/// <summary>
/// KONKRETAN STROJ — odvojen pojam od postprocesora: postprocesor opisuje
/// DIJALEKT kontrolera, profil opisuje stroj koji tim dijalektom govori.
/// Jedan postprocesor → mnogo profila (Mach3 Plasma, Mach3 Router, Mach3 Mill…).
/// </summary>
public sealed record MachineProfile : IIdentifiable
{
    /// <summary>Stabilan identitet (ADR-006): preživljava preimenovanje i prijenos među računalima.</summary>
    public Guid Id { get; init; } = Guid.NewGuid();

    public required string Name { get; init; }

    public string Manufacturer { get; init; } = "";

    /// <summary>
    /// Sposobnosti stroja (THC, plutajuća glava, marker, bušenje, rotacija…). Kod provjerava
    /// kroz <see cref="Has"/> — nikad ne grana po TIPU stroja (ADR-010). Otvoren skup.
    /// </summary>
    public IReadOnlyList<MachineCapability> Capabilities { get; init; } = [];

    /// <summary>Ima li stroj zadanu sposobnost.</summary>
    public bool Has(MachineCapability capability) => Capabilities.Contains(capability);

    /// <summary>Id postprocesora čijim dijalektom stroj govori (npr. "inostvor.post.mach3").</summary>
    public required string PostProcessorId { get; init; }

    public CutProcess Process { get; init; } = CutProcess.Plasma;

    /// <summary>Zadana tehnologija stroja (kerf, posmaci, leadovi…).</summary>
    public TechnologySettings DefaultTechnology { get; init; } = TechnologySettings.Default;

    /// <summary>Radna površina. [mm]</summary>
    public double TableWidth { get; init; } = 1500;

    public double TableHeight { get; init; } = 3000;

    /// <summary>
    /// Sigurna visina Z za brze pomake — emitira se kao `G00 Z{SafeZ}`. Podesiva po
    /// stroju; default je namjerno NIZAK (30 mm je bilo previsoko za stvarne stolove).
    /// [mm]
    /// </summary>
    public double SafeZ { get; init; } = 10.0;

    // Visine probijanja/rezanja su cut-chart parametri (ovise o materijalu/debljini):
    // žive u TechnologySettings.PierceHeight/CutHeight, ne na stroju (ADR-009).

    /// <summary>
    /// M-makro za touch-off/probe prije probijanja (npr. "M101"); prazno = bez probe
    /// linije (kontroleri s vlastitim THC/IHS ciklusom).
    /// </summary>
    public string ProbeMacro { get; init; } = "";

    /// <summary>Otvorena vreća strojno specifičnih parametara za sekvence u kodu.</summary>
    public IReadOnlyDictionary<string, string> Extra { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);
}
