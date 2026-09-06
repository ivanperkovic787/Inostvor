using Inostvor.Core.Model.Validation;

namespace Inostvor.Core.Model.Project;

/// <summary>ADR-032: jedan hard-gate (G1–G6) s ishodom i porukom za prikaz.</summary>
public sealed record ReadinessGate
{
    /// <summary>Kod gate-a: G1..G6.</summary>
    public required string Code { get; init; }

    public bool Passed { get; init; }

    public string Message { get; init; } = "";
}

/// <summary>
/// ADR-032: agregirano stanje „Ready for G-code" za jedan komad. <see cref="ReadyForGCode"/> je istinit
/// SAMO kad SVI gate-ovi drže. Eksplicitno stanje (odluka C) — Export je moguć isključivo kad je istinito.
/// </summary>
public sealed record SinglePartReadiness
{
    public IReadOnlyList<ReadinessGate> Gates { get; init; } = [];

    /// <summary>Svih šest gate-ova drži (i putanja je svježa). Jedini uvjet za Export G-koda.</summary>
    public bool ReadyForGCode { get; init; }
}

/// <summary>
/// Ulaz za <see cref="Services.ReadyForGCodeEvaluator"/>. Skuplja činjenice o kojima ovise gate-ovi:
/// validacija geometrije, isključene konture, tehnologija, klasifikacija, uklapanje, svježina, rez.
/// </summary>
public sealed record SinglePartReadinessInput
{
    /// <summary>Validacija geometrije (G1). Error-nalaz na konturi koja NIJE isključena = neriješen.</summary>
    public ValidationReport Validation { get; init; } = new([]);

    /// <summary>Konture svjesno isključene iz reza (Error na njima je „riješen odlukom").</summary>
    public IReadOnlyList<int> ExcludedContourIds { get; init; } = [];

    /// <summary>Ima li dio dodijeljen TechnologySettings snapshot (G2).</summary>
    public bool HasTechnology { get; init; }

    /// <summary>
    /// ADR-033: je li primijenjena tehnologija KOMPATIBILNA s trenutnom klasifikacijom (Machine+Material+Thickness).
    /// G2 traži i dodijeljen I kompatibilan snapshot; promjena klasifikacije ga obara. Default true (unatrag).
    /// </summary>
    public bool TechnologyCompatible { get; init; } = true;

    /// <summary>Materijal (G3).</summary>
    public string Material { get; init; } = "";

    /// <summary>Debljina [mm] (G3).</summary>
    public double ThicknessMm { get; init; }

    /// <summary>Stroj (G3). Empty = nije dodijeljen.</summary>
    public Guid MachineId { get; init; }

    /// <summary>Stane li dio na (stvarni ili virtualni) lim (G4).</summary>
    public bool FitsOnSheet { get; init; }

    /// <summary>Je li putanja svježa prema trenutnoj geometriji/tehnologiji/placementu (G5).</summary>
    public bool IsFresh { get; init; }

    /// <summary>Postoji li ijedan valjan rez (G6). Bez putanje → nije spremno.</summary>
    public bool HasToolpath { get; init; }

    /// <summary>Koliko je kontura AUTOMATSKI izostavljeno iz reza (samopresjek) — nikad tiho (odluka E).</summary>
    public int AutoExcludedCount { get; init; }

    /// <summary>
    /// Nalaz 7.5 (G7): koliko proizvodnih nalaza mijenja TOPOLOGIJU rezultata — rupe uže od kerfa koje nestaju
    /// (<c>KERF_REMOVES_CONTOUR</c>) i mostovi koje kerf ostavlja (<c>KERF_SPLITS_CONTOUR</c>). Lead nalazi
    /// NISU ovdje: geometrija je kod njih ispravna, postoji samo rizik kvalitete.
    /// </summary>
    public int DeviatingFindingCount { get; init; }

    /// <summary>
    /// Nalaz 7.5 (G7): je li operater izričito potvrdio odstupanje ZA OVAJ CAM-ulaz
    /// (<c>Part.DeviationAcknowledgedFingerprint</c> == trenutni otisak). Bez potvrde G7 pada i izvoz je blokiran.
    /// </summary>
    public bool DeviationAcknowledged { get; init; }
}
