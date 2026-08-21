namespace Inostvor.Core.Model.Library;

/// <summary>
/// ADR-031: proveniencija primijenjene tehnologije na poziciji. Bilježi IZ KOJEG je profila (i koje
/// verzije/statusa) nastao snapshot, u trenutku primjene. Omogućuje:
///  • čitljivost starog posla (<see cref="ProfileNameAtApply"/> — ne samo goli Id),
///  • detekciju „biblioteka je novija od snapshota" (SOFT signal, nikad auto-primjena).
///
/// Snapshot parametara je i dalje <c>TechnologySettings</c> na Partu (nepromjenjiv kopija); ovo je
/// SAMO trag podrijetla. Biblioteka je živa, posao je zamrznut.
/// </summary>
public sealed record TechnologyProvenance
{
    /// <summary>Stabilan Id profila iz kojeg je snapshot nastao.</summary>
    public Guid ProfileId { get; init; }

    /// <summary>Naziv profila u trenutku primjene (povijesni zapis radi čitljivosti).</summary>
    public string ProfileNameAtApply { get; init; } = "";

    /// <summary>Verzija profila primijenjena na posao.</summary>
    public int ProfileVersion { get; init; } = 1;

    /// <summary>Status profila u trenutku primjene.</summary>
    public ProfileStatus StatusAtApply { get; init; } = ProfileStatus.Experimental;

    /// <summary>Trenutak primjene (UTC).</summary>
    public DateTime AppliedAtUtc { get; init; }

    // ADR-033: klasifikacija dijela ZA KOJU je tehnologija primijenjena. Part je autoritet klasifikacije;
    // ovo pamti (Machine+Material+Thickness) u trenutku primjene da se kasnija promjena klasifikacije može
    // detektirati kao NEKOMPATIBILNOST (bez čitanja žive biblioteke — copy-semantics ostaje).

    /// <summary>Materijal dijela u trenutku primjene tehnologije.</summary>
    public string MaterialAtApply { get; init; } = "";

    /// <summary>Debljina dijela [mm] u trenutku primjene tehnologije.</summary>
    public double ThicknessMmAtApply { get; init; }

    /// <summary>Id stroja dijela u trenutku primjene (<c>Guid.Empty</c> = neklasificiran stroj).</summary>
    public Guid MachineIdAtApply { get; init; }
}
