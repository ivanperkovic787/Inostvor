using Inostvor.Core.Model.Toolpath;

namespace Inostvor.Core.Model.Machines;

/// <summary>
/// E1b-2 — IZRIČITO stanje touch-offa stroja.
///
/// <para><b>Zašto uopće postoji:</b> prazan <see cref="MachineProfile.ProbeMacro"/> znači dvije potpuno
/// različite stvari — „stroj nema touch-off" i „touch-off nije konfiguriran". Iz podataka se nisu
/// razlikovale, pa je stroj s plutajućom glavom tiho rezao bez sondiranja, a nijedno upozorenje nije
/// moglo planuti bez lažnih pozitiva na strojevima koji sondu doista nemaju.</para>
///
/// <para><b>Zašto ne kroz <c>Capabilities</c>:</b> SheetCAM postovi pokazuju da touch-off i THC nisu ista
/// stvar (EaziCNC post ima oboje, odvojeno), a postoje i plazme bez ikakvog referenciranja. Sposobnost
/// stroja zato ne određuje je li odluka donesena — odluka mora biti zapisana sama za sebe.</para>
///
/// <para><b>Granica:</b> ovo opisuje STROJ, ne način zapisa. Kako se touch-off emitira — makro
/// (<c>M31</c>), inline <c>G31</c> s offsetom sklopke, <c>G38.2</c>, <c>G29/G92</c> — odluka je
/// POSTPROCESORA, koji pripada upravljačkom programu (UCCNC, Mach3, MASSO…), a ne stroju. Enum se zato
/// NIKAD ne smije proširiti članovima tipa <c>UCCNC_M31</c>.</para>
/// </summary>
public enum TouchOffMode
{
    /// <summary>
    /// Odluka NIJE donesena — zatečeno stanje svih profila i projekata starijih od ovog polja.
    ///
    /// <para>MORA ostati 0: JSON bez tog svojstva deserijalizira se u <c>default</c>, pa je to cijela
    /// migracija. Posljedica koju treba poštovati: članovi se smiju dodavati samo na KRAJ.</para>
    /// </summary>
    NotSet = 0,

    /// <summary>Stroj namjerno nema touch-off (kontroler ga radi sam ili ga nema). Legitimno stanje.</summary>
    None = 1,

    /// <summary>
    /// Touch-off se izvodi makro naredbom iz <see cref="MachineProfile.ProbeMacro"/>. Prazan makro uz
    /// ovu vrijednost je NEPOTPUNA konfiguracija — deklarirano je da touch-off postoji, a naredbe nema.
    /// </summary>
    Macro = 2,
}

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
    /// E1b-2: je li touch-off na ovom stroju ODREĐEN, i kako. Vidi <see cref="TouchOffMode"/>.
    ///
    /// <para>Emisija ovo polje NE čita — G-kod i dalje ovisi isključivo o <see cref="ProbeMacro"/>.
    /// Ovdje živi DEKLARACIJA, koju čita izvještaj; time se razlikuje „nema sonde" od „nije podešeno"
    /// bez lažnih upozorenja.</para>
    /// </summary>
    public TouchOffMode TouchOff { get; init; } = TouchOffMode.NotSet;

    /// <summary>
    /// M-makro za touch-off/probe prije probijanja (npr. "M101"); prazno = bez probe
    /// linije (kontroleri s vlastitim THC/IHS ciklusom).
    ///
    /// <para>JEDINI podatak koji stvarno određuje emisiju. <see cref="TouchOff"/> govori je li odluka
    /// donesena; ovo govori što se ispisuje.</para>
    /// </summary>
    public string ProbeMacro { get; init; } = "";

    /// <summary>
    /// ADR-046 §5.3: koliko baklja smije prijeći između dva referenciranja visine. [mm]
    ///
    /// <para><c>0</c> = referenca prije SVAKOG proboda; to je zatečeno ponašanje i zato default.
    /// <c>&gt; 0</c> = referenca tek kad je prag prijeđen, s tim da prvi probod uvijek referencira.</para>
    ///
    /// <para><b>Zašto na stroju:</b> koliko se lim izvitoperi i koliko glava odluta ovisi o stolu i
    /// plutajućoj glavi, ne o upravljačkom programu ni o cut-chartu. U SheetCAM postovima je to varijabla
    /// POSTA samo zato što ondje pojam profila stroja ne postoji.</para>
    ///
    /// <para>Odluku donosi <see cref="Services.ReferencePlanner"/>; kako se referenca zapisuje u G-kod
    /// ostaje postu (<see cref="ProbeMacro"/> ili inline slijed).</para>
    /// </summary>
    public double ReferenceDistanceMm { get; init; }

    /// <summary>Otvorena vreća strojno specifičnih parametara za sekvence u kodu.</summary>
    public IReadOnlyDictionary<string, string> Extra { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);
}
