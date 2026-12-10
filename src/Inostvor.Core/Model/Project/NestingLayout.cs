using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Model.Project;

/// <summary>Dio (i koliko komada) koji nije stao ni na jedan lim.</summary>
public sealed record UnplacedPart
{
    public required Guid PartId { get; init; }

    public int Quantity { get; init; }
}

/// <summary>
/// N6.0: odakle je vrijednost margine / razmaka LIMA. Odlučuje se pri stvaranju lima i nakon toga se NE računa ponovno
/// (lim je jedini autoritet); operaterova promjena je <see cref="Manual"/>.
/// </summary>
public enum NestingValueSource
{
    /// <summary>Preuzeto iz biblioteke tehnologija (materijal + debljina) pri stvaranju lima.</summary>
    Technology = 0,

    /// <summary>Tehnologija nema vrijednost — preuzeto iz profila posla (legacy fallback) pri stvaranju ili migraciji.</summary>
    Fallback = 1,

    /// <summary>Operater je promijenio vrijednost.</summary>
    Manual = 2,
}

/// <summary>
/// Jedan fizički lim u nesting rasporedu, iz zalihe <see cref="SheetStock"/>, s postavljenim
/// dijelovima. Trajni domenski objekt (ADR-011).
/// </summary>
public sealed record NestedSheet
{
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>Id <see cref="SheetStock"/> (zaliha) iz koje je lim uzet.</summary>
    public required Guid SheetStockId { get; init; }

    /// <summary>
    /// Stroj kojim se ovaj lim reže (N2b-1, varijanta A). Zaliha NEMA stroj — lim je sirovina — ali stvarni
    /// lim u rasporedu ga mora imati: na jednom limu smiju biti samo pozicije jednog stroja, a N4
    /// (<c>SheetProgram</c> → G-kod) po stroju bira postprocesor.
    ///
    /// Zajedno s materijalom i debljinom iz zalihe ovo rekonstruira <see cref="ManufacturingGroupKey"/> —
    /// NE uvodi se novi identitet grupe, jer taj već postoji i već je vrijednosno usporediv.
    ///
    /// <c>Guid.Empty</c> = lim nije vezan uz stroj: stari raspored ili <c>ShelfNestingStrategy</c> (N5), koji
    /// nema strojni kontekst. Takav lim po ključu ne odgovara nijednoj grupi — sigurno ponašanje, jer se
    /// pozicije na njega ne mogu zalutati.
    /// </summary>
    public Guid MachineId { get; init; }

    /// <summary>
    /// Dimenzije VIRTUALNOG RADNOG OKVIRA (Single Part, kad lim nije odabran). [mm]
    ///
    /// Za lim IZ ZALIHE ovo NIJE autoritet — dimenzije tada dolaze iz <see cref="SheetStock"/>. Uvijek koristi
    /// <see cref="NestedSheetSize.Resolve"/>; izravno čitanje ovih polja vraća kopiju koja može zastarjeti
    /// (N2c, odluka A1).
    /// </summary>
    public double Width { get; init; }

    /// <inheritdoc cref="Width"/>
    public double Height { get; init; }

    /// <summary>
    /// STVARNI REDOSLIJED REZANJA (N3) — jedini autoritet. Sprema se točno ovakav kakav jest i pri učitavanju
    /// se NE sortira ni po čemu.
    /// </summary>
    public IReadOnlyList<Placement> Placements { get; init; } = [];

    /// <summary>
    /// N4c: TRAG zadnje primijenjene strategije redoslijeda — čisti podatak za sučelje, NIKAD autoritet.
    ///
    /// Stvarni red je i ostaje <see cref="Placements"/>. Strategija se NE izvršava pri učitavanju projekta:
    /// da se izvršava, promjena algoritma ili geometrije tiho bi promijenila red koji je operater već vidio i
    /// odobrio. Zato se red materijalizira u trenutku primjene, a ovdje ostaje samo ime onoga što ga je
    /// proizvelo.
    ///
    /// Ručni pomak (N3 ↑/↓) vraća ovo na <c>manual</c>, jer oznaka mora opisivati STANJE liste, a ne povijest
    /// klikova — inače bi pisalo „Cik-cak" nad redom koji to više nije.
    ///
    /// Prazno = stariji zapis ili nikad primijenjena strategija; čita se kao <c>manual</c>.
    /// </summary>
    public string CutOrderStrategyId { get; init; } = "";

    /// <summary>
    /// C: NUL-TOČKA LIMA — točka u koordinatama lima koju stroj vidi kao <c>X0 Y0</c>.
    ///
    /// <para><b>Nije transformacija geometrije.</b> Cijeli nesting model — <see cref="Placements"/>, redoslijed,
    /// putanja, gabarit reza, koordinate u sučelju — ostaje u KOORDINATAMA LIMA i ne mrda. Jedino se pri
    /// emisiji od svake apsolutne XY oduzme ova točka:</para>
    /// <code>
    /// X_stroj = X_lim − WorkOrigin.X
    /// Y_stroj = Y_lim − WorkOrigin.Y
    /// </code>
    ///
    /// <para>Zato promjena nul-točke NE dira otisak, cache ni izvedeno stanje — mijenja se samo tekst
    /// programa. To je i razlog zašto ovo NIJE isti mehanizam kao <c>Part.OriginOffset</c> u Single Partu:
    /// ondje nula pomiče ULAZNU geometriju prije CAM-a i po definiciji traži reobradu.</para>
    ///
    /// <para>Bez <c>G92</c> i <c>G54</c>: program izlazi u koordinatama u kojima je nula stvarno (0,0), pa ne
    /// ovisi o tome podržava li kontroler radne offsete ni o tome što je operater ostavio u njegovoj tablici.</para>
    ///
    /// <para>Pripada LIMU, ne zalihi: isti komad lima iz zalihe može u dva rasporeda imati različitu nulu.</para>
    /// </summary>
    public Point2 WorkOrigin { get; init; } = Point2.Origin;

    /// <summary>
    /// ROTACIJA koordinatnog sustava stroja uz <see cref="WorkOrigin"/>: kut osi X stroja mjeren od osi X lima suprotno od kazaljke na satu.
    /// Dopušteno 0, 90, 180, 270; <c>0</c> je zadano (X udesno, Y gore) i ostavlja izlaz bajt-identičan starom. Npr. ishodište gore lijevo,
    /// X dolje, Y udesno = 270.
    ///
    /// <para>Kao i <see cref="WorkOrigin"/> NIJE transformacija geometrije: raspored, redoslijed i putanja ostaju u koordinatama lima, a
    /// pri emisiji se svaka točka preslika <c>R(−θ)·(p − WorkOrigin)</c>. Promjena rotacije mijenja samo tekst programa i prikaz osi.</para>
    /// </summary>
    public int WorkRotationDegrees { get; init; }

    /// <summary>Iskorištenost lima [0..1] — udio površine pokriven dijelovima.</summary>
    public double Utilization { get; init; }

    /// <summary>
    /// N6.0: margina od ruba OVOG lima (jedna vrijednost za sva četiri ruba). [mm] Postavlja se pri stvaranju lima
    /// (tehnologija → profil posla) i nakon toga je lim JEDINI autoritet — nikad se implicitno ne računa ponovno.
    /// Zadano 10 vrijedi samo za limove nastale izvan nesting toka (virtualni okvir); migracija v2→v3 je upisuje iz profila.
    /// </summary>
    public double EdgeMarginMm { get; init; } = 10.0;

    /// <summary>N6.0: izvor <see cref="EdgeMarginMm"/>.</summary>
    public NestingValueSource EdgeMarginSource { get; init; } = NestingValueSource.Fallback;

    /// <summary>
    /// N6.0: UKUPAN razmak između komada na OVOM limu. [mm] Isto pravilo autoriteta kao <see cref="EdgeMarginMm"/>.
    /// Ulazi u Row, NFP (obris, ključ, kompatibilnost), ručni smještaj i oznaku povrede razmaka (S1).
    /// </summary>
    public double PartSpacingMm { get; init; } = 5.0;

    /// <summary>N6.0: izvor <see cref="PartSpacingMm"/>.</summary>
    public NestingValueSource PartSpacingSource { get; init; } = NestingValueSource.Fallback;

    /// <summary>
    /// Razmak komada UNUTAR rupe ili udubine domaćina kao postotak <see cref="PartSpacingMm"/> (zadano 90 %; prioritet je ušteda
    /// materijala, a unutarnji komad se reže prije domaćina). Razmak u prazninama između komada ostaje pun. [%, 0..100]
    /// </summary>
    public double HoleSpacingPercent { get; init; } = 90.0;

    /// <summary>Stvarni razmak unutar rupe/udubine [mm] = <see cref="PartSpacingMm"/> × <see cref="HoleSpacingPercent"/>.</summary>
    public double HoleSpacingMm => Math.Max(0.0, PartSpacingMm) * Math.Clamp(double.IsFinite(HoleSpacingPercent) ? HoleSpacingPercent : 100.0, 0.0, 100.0) / 100.0;

    /// <summary>Scenarij linije korisnog ostatka (zadnji rez od ruba do ruba lima). Zadano: nema ostatka.</summary>
    public RemnantMode RemnantMode { get; init; } = RemnantMode.None;

    /// <summary>Odmak linije ostatka od gabarita komada. [mm]</summary>
    public double RemnantOffsetMm { get; init; } = 10.0;

    /// <summary>Najmanja širina korisnog ostatka. [mm]</summary>
    public double RemnantMinWidthMm { get; init; } = 100.0;

    /// <summary>Najmanja širina okomite trake ostatka (X). [mm]</summary>
    public double RemnantMinStripXMm { get; init; } = 100.0;

    /// <summary>Najmanja visina vodoravne trake ostatka (Y). [mm]</summary>
    public double RemnantMinStripYMm { get; init; } = 100.0;

    /// <summary>Radijus zaobljenja kuta dviju linija reza ostatka (0 = bez). [mm]</summary>
    public double RemnantCornerRadiusMm { get; init; }

    /// <summary>
    /// Prostoručna polilinija reza (<see cref="RemnantMode.Manual"/>): točke redom, koordinate lima [mm]. Krajevi se produžuju
    /// do ruba lima, a višak izvan lima se odreže (trim).
    /// </summary>
    public IReadOnlyList<Point2>? RemnantPath { get; init; }

    /// <summary>Ulazi li rez ostatka (zadnji rez, od ruba do ruba) u G-code. Zadano da.</summary>
    public bool RemnantCutInGCode { get; init; } = true;

    /// <summary>Broj ponavljanja ovog lima (koliko se puta isti program reže). Samo za izvještaj; zadano 1.</summary>
    public int RepeatCount { get; init; } = 1;

    /// <summary>Korisnik je zadao „Kreiraj putanju" za ovaj lim (snima se u JOB; geometrija putanje se ponovno izračuna). Briše se kad se raspored lima promijeni.</summary>
    public bool PathCreated { get; init; }
}

/// <summary>Oblik linije zadnjeg reza kojim se odvaja koristan ostatak lima.</summary>
public enum RemnantMode
{
    /// <summary>Bez ostatka.</summary>
    None = 0,

    /// <summary>Okomita crta: ostatak je desni dio lima.</summary>
    Vertical = 1,

    /// <summary>Vodoravna crta: ostatak je gornji dio lima.</summary>
    Horizontal = 2,

    /// <summary>L-crta: ostatak je desni i gornji pojas.</summary>
    LShape = 3,

    /// <summary>Stepenasta crta koja zaobilazi najistureniji komad.</summary>
    Stepped = 4,

    /// <summary>Dva ostatka: gornji preko cijele širine lima i desni ispod njega.</summary>
    TwoTopFull = 5,

    /// <summary>Dva ostatka: desni preko cijele visine lima i gornji lijevo od njega.</summary>
    TwoRightFull = 6,

    /// <summary>Prostoručna linija: korisnik zadaje dvije točke, linija se reže na rubovima lima.</summary>
    Manual = 7,
}

/// <summary>
/// Nesting raspored (ADR-011): KORISNIČKA ODLUKA, sprema se u projekt i reproducira identično
/// nakon reotvaranja. Auto Nest daje početnu vrijednost; ručno zaključani dijelovi ostaju.
/// </summary>
public sealed record NestingLayout
{
    public IReadOnlyList<NestedSheet> Sheets { get; init; } = [];

    public IReadOnlyList<UnplacedPart> Unplaced { get; init; } = [];

    /// <summary>Id profila (strategija + pravila) kojim je raspored napravljen.</summary>
    public Guid NestingProfileId { get; init; }
}
