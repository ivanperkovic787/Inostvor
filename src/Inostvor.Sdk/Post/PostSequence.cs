namespace Inostvor.Sdk.Post;

/// <summary>
/// ADR-042 §12/§14 — ČETVRTI POJAM: operacijska sekvenca. Dosad su postojala tri (dijalekt = format,
/// profil stroja = sposobnosti, tehnologija = parametri reza), a redoslijed koraka živio je isključivo
/// kao C# kod u <c>EmitPierceSequence</c>. Zato se razlika između dva kontrolera nije mogla izreći
/// podatkom, nego samo novim razredom.
///
/// <para><b>Zašto vrsta koraka, a ne naredba:</b> korak kaže ŠTO se radi (probij, upali, čekaj), ne kako
/// se to zapisuje. Kako je stvar dijalekta. Isti <see cref="PostStepKind.TorchOn"/> na jednom kontroleru
/// postaje <c>M03</c>, na drugom nešto sasvim drugo, bez ijedne nove vrste koraka.</para>
/// </summary>
public enum PostStepKind
{
    /// <summary>Brzi hod na točku proboda (i na sigurnu visinu prije toga).</summary>
    RapidMove = 0,

    /// <summary>
    /// Sondiranje visine lima (plutajuća glava). Nosi nuspojavu
    /// <see cref="PostStepEffects.ResetsModalFeed"/> — vidi ADR-042 §13.
    ///
    /// <para><b>ADR-046 §5.5:</b> jedini korak koji prima <b>1..N</b> tekstualnih parametara. Jedan je
    /// makro (<c>M31</c>), a više njih je inline slijed (<c>G31</c> → <c>G92</c> → <c>G28.1</c>) —
    /// i jedno i drugo je JEDNA semantička operacija, pa se nuspojave primjenjuju jednom, za cijeli
    /// korak. Brojke u tim redcima (dubina i posmak sondiranja, hod sklopke) dio su reprezentacije
    /// posta; motor ih ne parsira ni ne formatira. Stroj kojemu trebaju druge vrijednosti zasad dobiva
    /// drugu sekvencu — <c>MachineProfile</c> se zbog toga NE širi dok ne postoji stvaran zahtjev.</para>
    /// </summary>
    Probe = 1,

    /// <summary>Spuštanje na visinu proboda.</summary>
    MoveToPierceHeight = 2,

    /// <summary>Paljenje luka / vretena / lasera.</summary>
    TorchOn = 3,

    /// <summary>Zadržavanje (dwell). Trajanje može doći iz tehnologije ILI biti literal — vidi EC300.</summary>
    Dwell = 4,

    /// <summary>Spuštanje na visinu reza.</summary>
    MoveToCutHeight = 5,

    /// <summary>
    /// SAM REZ — potezi konture.
    ///
    /// <para>Zaseban je namjerno, iako danas nije eksplicitan nego je „ono što slijedi nakon proboda".
    /// Bez njega budući <c>ThcOn</c>/<c>ThcOff</c> nemaju oko čega stajati, pa bi se THC morao
    /// zalijepiti uz probod ili uz kraj — a on pripada baš rezu.</para>
    /// </summary>
    CutMotion = 6,

    /// <summary>Gašenje luka / vretena / lasera.</summary>
    TorchOff = 7,

    /// <summary>ADR-027: zastoj za operatera na sigurnoj točki. Zaseban jer ga planira <c>PausePlanner</c>.</summary>
    OperatorPause = 8,

    /// <summary>Završetak programa.</summary>
    EndProgram = 9,
}

/// <summary>
/// ODAKLE korak uzima vrijednost. Inventar ADR-042 §14 pokazao je točno četiri izvora — tri modela i
/// literal; peti ne postoji i ne smije se izmišljati.
/// </summary>
public enum PostParameterSource
{
    /// <summary>Iz <c>MachineProfile</c> (npr. <c>SafeZ</c>, <c>ProbeMacro</c>).</summary>
    MachineProfile = 0,

    /// <summary>Iz <c>TechnologySettings</c> (npr. <c>PierceHeight</c>, <c>CutHeight</c>, <c>PierceTime</c>).</summary>
    Technology = 1,

    /// <summary>Iz <c>GCodeDialect</c> (npr. <c>TorchOnCode</c>, <c>RapidCode</c>).</summary>
    Dialect = 2,

    /// <summary>
    /// Vrijednost upisana U SAMU SEKVENCU.
    ///
    /// <para>Nije rupa u modelu nego dokazana potreba: EC300 nakon paljenja luka čeka <c>G04 P0.3</c>,
    /// a ta 0.3 nije ni svojstvo stroja ni tehnologije — ona je dio te sekvence i nigdje drugdje ne
    /// postoji. Da literal ne postoji, takav bi kontroler opet tražio vlastiti razred.</para>
    /// </summary>
    Literal = 3,
}

/// <summary>
/// Što korak čini MODALNOM STANJU emittera. Deklaracija, ne komentar — upravo je nezapisanost ove
/// činjenice uzrok kvara iz ADR-042 §13.
/// </summary>
[Flags]
public enum PostStepEffects
{
    /// <summary>Korak ne dira modalno stanje.</summary>
    None = 0,

    /// <summary>
    /// Posmak postaje „prljav" — prvi sljedeći rezni potez mora ponovno emitirati <c>F</c>.
    ///
    /// <para>Ovo je ta jedna izgubljena činjenica: UCCNC nakon izlaska iz G31 zadržava probni posmak.
    /// Dok je živjela kao <c>_lastFeed = null</c> usred metode, EC300 ju je prepisivanjem sekvence tiho
    /// izgubio. Kao deklaracija koraka ne može se izgubiti prepisivanjem, jer se prepisuje sekvenca, a
    /// nuspojava putuje s korakom.</para>
    /// </summary>
    ResetsModalFeed = 1,

    /// <summary>Modalni motion kod više ne vrijedi — sljedeći potez mora ponovno emitirati G01/G02/G03.</summary>
    ResetsModalMotion = 2,
}

/// <summary>
/// JEDNA vrijednost koju korak traži: ili put do polja u jednom od tri modela, ili literal.
///
/// <para><b>Zašto put kao niz, a ne izravna referenca:</b> ovo je podatak koji budući editor (§4) mora
/// moći spremiti i učitati, a referenca na svojstvo se ne serijalizira. Cijena je gubitak provjere pri
/// prevođenju; nju vraća motor (042-1e), koji nepoznat put mora odbiti, a ne tiho emitirati nulu.</para>
///
/// <para><b>Invarijante</b> (provjerava ih motor, ne ovaj tip — model ostaje bez ponašanja):
/// uz <see cref="PostParameterSource.Literal"/> popunjen je točno jedan od <see cref="Number"/> /
/// <see cref="Text"/>, a <see cref="Path"/> je prazan; uz ostale izvore vrijedi obrnuto.</para>
/// </summary>
public sealed record PostParameter
{
    public required PostParameterSource Source { get; init; }

    /// <summary>Ime svojstva u izvornom modelu (npr. <c>SafeZ</c>). Prazno za literal.</summary>
    public string Path { get; init; } = "";

    /// <summary>Brojčani literal (npr. EC300 dwell 0.3). <c>null</c> ako vrijednost nije broj.</summary>
    public double? Number { get; init; }

    /// <summary>Tekstualni literal (npr. vlastita M-naredba). <c>null</c> ako vrijednost nije tekst.</summary>
    public string? Text { get; init; }
}

/// <summary>
/// Jedan korak sekvence: vrsta + vrijednosti koje traži + što čini modalnom stanju.
///
/// <para>Namjerno NEMA ničega izvršnog — ni delegata, ni izraza, ni sirovog retka G-koda. Korak ne zna
/// da <c>GCodeBuilder</c> postoji. To je granica zbog koje SDK ostaje deklarativan i zbog koje korisnička
/// definicija postprocesora nikad ne može postati izvršavanje tuđeg koda (§4).</para>
/// </summary>
public sealed record PostSequenceStep
{
    public required PostStepKind Kind { get; init; }

    /// <summary>Vrijednosti koje korak traži, redoslijedom koji vrsta koraka podrazumijeva.</summary>
    public IReadOnlyList<PostParameter> Parameters { get; init; } = [];

    /// <summary>Učinak na modalno stanje; vidi <see cref="PostStepEffects"/>.</summary>
    public PostStepEffects Effects { get; init; } = PostStepEffects.None;
}

/// <summary>
/// Imenovani niz koraka — potpun opis JEDNE operacije (npr. probod i rez jedne konture).
///
/// <para>ADR-042 §14.1: ovo je sekvenca jedne operacije, a NE interpreter CAM strategije. Redoslijed
/// rezanja, leadovi, kerf i prolazi pripadaju Toolpathu i ovamo ne ulaze ni u jednom obliku.</para>
///
/// <para><b>Napomena o jednakosti:</b> <c>record</c> uspoređuje <see cref="Steps"/> po referenci, jer je
/// to lista. Dvije sekvence s istim koracima zato NISU jednake — usporedba se radi po koracima, ili se
/// piše vlastita provjera. Zapisano ovdje da se na to ne naleti u testu.</para>
/// </summary>
public sealed record PostSequence
{
    public required string Name { get; init; }

    public IReadOnlyList<PostSequenceStep> Steps { get; init; } = [];
}
