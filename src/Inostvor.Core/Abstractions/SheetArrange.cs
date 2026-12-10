using Inostvor.Core.Model.Project;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Abstractions;

/// <summary>
/// N5.2: ključ geometrije po PLACEMENTU I ORIJENTACIJI.
///
/// <para>Gabarit ovisi o orijentaciji — komad 100 × 40 zakrenut 90° ima gabarit 40 × 100. Jedan
/// gabarit po placementu zato ne bi dopustio raspoređivaču da isproba ni jednu rotaciju, a dopuštene
/// rotacije su mu ulaz.</para>
///
/// <para><b>Ovaj ključ je trajni konceptualni ugovor</b>, ne detalj N5.2: N5.4 (NFP) koristi ISTI
/// ključ, samo s drugom vrijednošću — transformiranim nesting obrisom umjesto gabarita. Stabilan je
/// dakle ključ, a ne tip geometrije, pa zajednički apstraktni geometrijski tip nije potreban.</para>
///
/// <para><c>RotationDegrees</c> je <c>double</c> radi točnog poklapanja s
/// <see cref="Placement.RotationDegrees"/>. Vrijednosti su diskretne i već kanonizirane —
/// normalizirane u [0°, 360°) i kvantizirane (docs/design/N5-DEFINICIJE.md §1.3a, §6.2), jer bi
/// <c>90.0</c> i <c>90.000000001</c> inače bila dva ključa za isti oblik.</para>
///
/// <para>Zrcaljenje NIJE dio ključa: <c>NestingProfile</c> nema polje za dopušteno zrcaljenje, pa je
/// u V1 izvan dopuštenih orijentacija. Kad ga dobije, ključ se proširuje, u kanonskom obliku
/// {None, Horizontal} — jer je <c>Vertical ≡ Horizontal + 180°</c> dokazano (N5.1.1).</para>
/// </summary>
public readonly record struct SheetArrangeOrientationKey(Guid PlacementId, double RotationDegrees);

/// <summary>
/// Ulaz raspoređivača jednog lima (N5.2). <b>Čisti podatak</b> — bez pristupa projektu, zalihi,
/// ViewModelu, provideru i geometrijskom resolveru.
///
/// <para>Time je zajamčeno TIPOVIMA, a ne disciplinom, da raspoređivač ne može djelomično promijeniti
/// raspored: sve što vidi dolazi ovdje, a sve je nepromjenjivo.</para>
///
/// <para>Puni opis polja, koordinatnih sustava i izuzetaka: <c>docs/design/N5-2-ARRANGE-INPUT.md</c>.</para>
/// </summary>
public sealed record SheetArrangeInput
{
    /// <summary>
    /// Ploha na kojoj komadi smiju stajati, u koordinatama lima — <b>s marginom već odbijenom</b>.
    ///
    /// <para>Margina NIJE zasebno polje: ona je geometrija, ne skalar koji se primjenjuje na kraju
    /// (N5-DEFINICIJE §3.2). Dva polja značila bi dvije točke gdje se može zaboraviti ili primijeniti
    /// dvaput.</para>
    /// </summary>
    public required Aabb UsableSheetBounds { get; init; }

    /// <summary>
    /// UKUPAN razmak između dva komada. [mm]
    ///
    /// <para>Ista vrijednost, različita primjena po izvedbi: u N5.2 (gabariti) izravno kao praznina
    /// između okvira; u N5.4 (NFP) kao napuhivanje SVAKOG obrisa za polovicu. Napuhati obrise I
    /// ostaviti prazninu značilo bi dvostruki razmak.</para>
    /// </summary>
    public required double SpacingBetweenPartsMm { get; init; }

    /// <summary>
    /// Diskretan skup dopuštenih rotacija, već kanoniziran (vidi <see cref="SheetArrangeOrientationKey"/>).
    ///
    /// <para>Slobodan kut nije podržan, i to je odluka o TROŠKU a ne o geometriji: neomeđen broj
    /// orijentacija znači neomeđen broj geometrija, a jedan skupi NFP par mjeri se u sekundama
    /// (artifacts/nfp-spike/ZAKLJUCAK-N4.md).</para>
    /// </summary>
    public required IReadOnlyList<double> AllowedRotationsDegrees { get; init; }

    /// <summary>
    /// Postojeći placementi na limu, u <b>zatečenom redoslijedu</b>.
    ///
    /// <para>Predaju se kao <see cref="Placement"/>, ne kao svedeni DTO: identitet se mora očuvati, a
    /// zapis već nosi točno ono što treba — <c>Id</c>, <c>PartId</c> i trenutnu orijentaciju, koja
    /// daje determinističku početnu točku.</para>
    ///
    /// <para>REDOSLIJED JE AUTORITET redoslijeda rezanja. Raspoređivač mora iterirati OVU listu, nikada
    /// <see cref="OrientedBounds"/> — iteracija rječnika nije stabilna, a determinizam je uvjet.</para>
    /// </summary>
    public required IReadOnlyList<Placement> Placements { get; init; }

    /// <summary>
    /// Gabarit po (placement, rotacija), u <b>orijentiranim lokalnim</b> koordinatama, tj. uz
    /// <c>Position = (0,0)</c>.
    ///
    /// <para>Iz <c>p_lim = R·M·p_dio + Position</c> slijedi da takav gabarit nosi OBOJE što treba:
    /// veličinu za pakiranje i <c>Min</c> za izvod položaja. Zasebno polje za pomak ishodišta zato
    /// nije potrebno.</para>
    ///
    /// <para><b>Položaj se izvodi, nikad ne vraća izravno:</b>
    /// <c>Position = željeniKut − gabarit.Min</c>. Raspoređivač radi u prostoru gabarita i pitanje
    /// „gdje je ishodište dijela" mu se uopće ne postavlja — upravo zato što je
    /// <c>ShelfNestingStrategy</c> na tome pogriješila, a ručni smještaj je tu grešku već morao
    /// popravljati.</para>
    ///
    /// <para><see cref="Placement.BoundingBox"/> se NE koristi: izvedeni je podatak koji je u stvarnim
    /// projektima već zastario (mjereno: okvir [394..594] uz crtež [294..494]).</para>
    /// </summary>
    public required IReadOnlyDictionary<SheetArrangeOrientationKey, Aabb> OrientedBounds { get; init; }

    /// <summary>
    /// N5.11: FIKSNI komadi na istom limu — raspoređivač ih NE pomiče i NE vraća; kandidati
    /// (<see cref="Placements"/>) se slažu oko njih (geometrijske prepreke raspoređivač izvodi sam). Zadano prazno —
    /// tada je ponašanje identično onome prije N5.11.
    ///
    /// <para><b>Ugovor:</b> za svaki fiksni komad <see cref="OrientedBounds"/> sadrži unos pod NJEGOVIM kutom (gabarit u
    /// njegovoj stvarnoj orijentaciji, uključujući zrcaljenje); kut je višekratnik 90° u [0, 360) i NE mora biti među
    /// <see cref="AllowedRotationsDegrees"/> (M2); <c>Id</c> nije među kandidatima ni ponovljen. NFP uz to traži
    /// varijantu (dio, kut, zrcaljenje) u izvoru. Povreda je greška ugovora (<see cref="InvalidOperationException"/>).</para>
    /// </summary>
    public IReadOnlyList<Placement> Fixed { get; init; } = [];

    /// <summary>
    /// Ostatak lima: NEPOMIČNE prepreke (rupe od prije izrezanih komada, prazno područje izvan stepeničastog obrisa) —
    /// poligoni u koordinatama lima, već napuhani za pola razmaka. Samo NFP raspoređivač ih poštuje; zadano prazno.
    /// </summary>
    public IReadOnlyList<NestingPolygon> Obstacles { get; init; } = [];

    /// <summary>
    /// OPCIONALNI prioritet obrade po <see cref="Placement.PartId"/> (manji broj = ranije; dio bez unosa ide na kraj).
    /// <c>null</c> (zadano) = uobičajeni FFD redoslijed (najveća stranica ↓). Služi za pokuse s drukčijim redoslijedom obrade
    /// (koji komadi dijele lim); sve geometrijske i proizvodne provjere ostaju iste.
    /// </summary>
    public IReadOnlyDictionary<Guid, int>? PartPriority { get; init; }
}

/// <summary>
/// Ishod RASPOREĐIVAČA — samo ono što on može proizvesti.
///
/// <para><c>InvalidSheet</c> i <c>StrategyContractViolation</c> nisu ovdje: prvi nastaje prije poziva
/// raspoređivača, drugi nakon njega. Enum vrijednost koju njezin proizvođač ne može vratiti bila bi
/// mrtvo polje (kao <c>PlacementStatus.Collision</c>) — zato
/// postoje dva odvojena ishoda (vidi <see cref="SheetArrangeOperationOutcome"/>).</para>
/// </summary>
public enum SheetArrangeOutcome
{
    /// <summary>Potpun raspored; svi placementi imaju valjanu poziciju.</summary>
    Success = 0,

    /// <summary>Izračunani raspored je jednak postojećem — nema što predati.</summary>
    NoChange = 1,

    /// <summary>
    /// Jedan komad ne stane ni na prazan lim, u nijednoj dopuštenoj orijentaciji. TRAJNO nemoguće:
    /// operater mora promijeniti lim, marginu ili dopuštene rotacije.
    /// </summary>
    PieceDoesNotFit = 2,

    /// <summary>
    /// Svi komadi pojedinačno stanu, ali ne svi zajedno. Druga intervencija: skloniti komad, dodati
    /// lim ili smanjiti razmak.
    /// </summary>
    CannotArrangeAll = 3,
}

/// <summary>
/// Rezultat raspoređivača: ishod + podaci koji tom ishodu pripadaju.
///
/// <para>Stvara se isključivo tvorničkim metodama, pa nemoguća kombinacija (npr. uspjeh bez
/// placementa) ne postoji kao stanje. C# nema sum tipove, a hijerarhija rezultata nema precedenta u
/// projektu — postojeći obrazac je povratna vrijednost s ishodom
/// (<c>SheetPropertiesOutcome</c>).</para>
///
/// <para>ZAKLJUČANO: <see cref="Placements"/> je neprazna samo uz <see cref="SheetArrangeOutcome.Success"/>
/// i prazna inače; <see cref="FailedPlacementId"/> ima vrijednost samo uz
/// <see cref="SheetArrangeOutcome.PieceDoesNotFit"/>.</para>
/// </summary>
public sealed record SheetArrangeResult
{
    private static readonly IReadOnlyList<Placement> Nista = [];

    private SheetArrangeResult(
        SheetArrangeOutcome outcome,
        IReadOnlyList<Placement> placements,
        Guid? failedPlacementId)
    {
        Outcome = outcome;
        Placements = placements;
        FailedPlacementId = failedPlacementId;
    }

    public SheetArrangeOutcome Outcome { get; }

    /// <summary>Novi raspored. Prazna za svaki ishod osim <see cref="SheetArrangeOutcome.Success"/>.</summary>
    public IReadOnlyList<Placement> Placements { get; }

    /// <summary>
    /// Komad na kojem je raspoređivanje stalo. Ima vrijednost SAMO uz
    /// <see cref="SheetArrangeOutcome.PieceDoesNotFit"/>.
    ///
    /// <para><see cref="SheetArrangeOutcome.CannotArrangeAll"/> ga namjerno NE nosi: uzrok je
    /// kolektivan, pa bi jedan „krivac" bio izmišljen. Zahtijevati broj nerazmještenih značilo bi
    /// tjerati algoritam da nastavi tražiti nakon što je odustao, što je u sukobu s all-or-nothing
    /// semantikom operacije.</para>
    /// </summary>
    public Guid? FailedPlacementId { get; }

    /// <summary>
    /// Potpun raspored.
    ///
    /// <para>Prazna lista se NE odbija iznimkom: neispravan raspoređivač ne smije rušiti aplikaciju, a
    /// nepoklapanje skupa placementa ionako hvata invariant identiteta na razini operacije.</para>
    /// </summary>
    public static SheetArrangeResult Success(IReadOnlyList<Placement> placements)
    {
        ArgumentNullException.ThrowIfNull(placements);
        return new SheetArrangeResult(SheetArrangeOutcome.Success, placements, null);
    }

    public static SheetArrangeResult NoChange()
        => new(SheetArrangeOutcome.NoChange, Nista, null);

    public static SheetArrangeResult PieceDoesNotFit(Guid placementId)
        => new(SheetArrangeOutcome.PieceDoesNotFit, Nista, placementId);

    public static SheetArrangeResult CannotArrangeAll()
        => new(SheetArrangeOutcome.CannotArrangeAll, Nista, null);
}

/// <summary>
/// Ishod OPERACIJE „Automatski rasporedi otvoreni lim" — širi od ishoda raspoređivača.
///
/// <para>Dva dodatna člana imaju druge proizvođače: <see cref="InvalidSheet"/> daje adapter prije nego
/// raspoređivač bude pozvan, <see cref="StrategyContractViolation"/> daje provjera identiteta nakon
/// njega. Zato su ishodi razdvojeni u dva tipa — svaki s potpunom proizvođačkom odgovornošću.</para>
///
/// <para>Povratna VRIJEDNOST, ne event ni iznimka — isti obrazac kao <c>SheetPropertiesOutcome</c>:
/// odluka je testabilna bez mocka, a tekst poruke ostaje u App sloju.</para>
/// </summary>
public enum SheetArrangeOperationOutcome
{
    /// <summary>Raspored je promijenjen i predan; jedan korak povijesti.</summary>
    Success = 0,

    /// <summary>
    /// Ništa se nije promijenilo, i to nije greška: lim je bez komada, ili je izračunani raspored
    /// jednak postojećem. Bez commita, bez koraka povijesti.
    /// </summary>
    NoChange = 1,

    /// <summary>
    /// Korisna ploha nije pozitivna — lim manji od dvostruke margine, ili zaliha više ne postoji.
    ///
    /// <para>Legitimno korisničko stanje, NE greška našeg koda, pa nije iznimka. Otkriva ga adapter
    /// prije sastavljanja ulaza, pa raspoređivač neispravnu plohu nikada ne vidi.</para>
    /// </summary>
    InvalidSheet = 2,

    /// <summary>Vidi <see cref="SheetArrangeOutcome.PieceDoesNotFit"/>.</summary>
    PieceDoesNotFit = 3,

    /// <summary>Vidi <see cref="SheetArrangeOutcome.CannotArrangeAll"/>.</summary>
    CannotArrangeAll = 4,

    /// <summary>
    /// Raspoređivač se nije držao ugovora — vratio je drukčiji multiset <c>Placement.Id</c>.
    ///
    /// <para>Ishod, a ne iznimka: raspoređivač je komponenta iza ugovora, i neispravna komponenta ne
    /// smije rušiti aplikaciju. Ovo je prijava greške, ne uputa operateru — zato je razlučivo od
    /// domenskih neuspjeha.</para>
    /// </summary>
    StrategyContractViolation = 5,

    /// <summary>
    /// N5.4: operater je prekinuo operaciju. Raspored nije promijenjen, korak povijesti nije nastao.
    ///
    /// <para>Proizvodi ga isključivo operacija, nikad raspoređivač — pa nije član
    /// <see cref="SheetArrangeOutcome"/>.</para>
    /// </summary>
    Cancelled = 6,

    /// <summary>
    /// N5.4: lim se promijenio dok je raspoređivač radio (ručna izmjena, Undo, drugi lim). Rezultat je
    /// izračunat nad stanjem koje više ne postoji, pa je ODBAČEN — upisati ga značilo bi tiho prepisati
    /// operaterovu izmjenu.
    ///
    /// <para>Multiset <c>Placement.Id</c> to NE hvata: nakon pukog pomaka komada identiteti su isti, a
    /// položaji bi se prepisali. Zato postoji zasebna provjera i zaseban ishod.</para>
    /// </summary>
    Stale = 7,

    /// <summary>
    /// N5.4 (S7): dio na limu nema valjanu geometrijsku osnovu za NFP raspored — nijednu vanjsku konturu,
    /// ili je njegov obris degeneriran. Raspored nije promijenjen, korak povijesti nije nastao.
    ///
    /// <para><b>Nije <see cref="PieceDoesNotFit"/>:</b> dio možda savršeno stane na lim; nema valjane
    /// geometrije za ovu operaciju. Dio s VIŠE tijela ovdje ne završava — on se slaže po okviru.</para>
    ///
    /// <para>Proizvodi ga isključivo operacija (nakon pripreme varijanti, prije NFP parova), nikad
    /// raspoređivač — pa nije član <see cref="SheetArrangeOutcome"/>.</para>
    /// </summary>
    InvalidGeometry = 8,

    /// <summary>
    /// N5.11: zaključan (fiksni) komad je izvan lima ili u stvarnom metalnom preklopu (uključujući dodir) s drugim
    /// zaključanim komadom. Greška ULAZA — raspored nije promijenjen, korak povijesti nije nastao. Fiksni komad u pojasu
    /// margine NIJE greška.
    ///
    /// <para>Proizvodi ga isključivo operacija, PRIJE raspoređivača — pa nije član <see cref="SheetArrangeOutcome"/>.</para>
    /// </summary>
    InvalidFixedPlacement = 9,
}

/// <summary>
/// Raspoređivanje komada na JEDNOM postojećem limu (N5.2) — čista funkcija nad
/// <see cref="SheetArrangeInput"/>.
///
/// <para><b>PRESLOŽI, ne NAPUNI:</b> mijenjaju se položaji i orijentacije već postavljenih komada.
/// Dodavanje komada s liste je zasebna operacija s vlastitim ugovorom.</para>
///
/// <para><b>All-or-nothing:</b> ako za bilo koji placement nema valjane pozicije, NE vraća se
/// djelomičan raspored. Djelomična primjena nije blaža varijanta nego greška — komadi bi bili
/// smješteni ne znajući gdje ostaju oni koje algoritam nije dotakao.</para>
///
/// <para>Smije mijenjati samo <see cref="Placement.Position"/>, <see cref="Placement.RotationDegrees"/>
/// (iz dopuštenog skupa) i izvedeni <see cref="Placement.BoundingBox"/>. Ne smije dodati ni izgubiti
/// placement, dirati <c>SheetId</c>, <c>Status</c> ni <c>LockedByUser</c>.</para>
///
/// <para>Otvoren skup izvedbi: gabaritna u N5.2, NFP u N5.4 — ista granica, drukčija izvedba.</para>
/// </summary>
public interface ISheetArrangeStrategy
{
    /// <summary>Stabilan id (ADR-006), npr. <c>"inostvor.arrange.rows"</c>.</summary>
    string Id { get; }

    /// <summary>Naziv za operatera.</summary>
    string DisplayName { get; }

    SheetArrangeResult Arrange(SheetArrangeInput input);
}

/// <summary>
/// N5.4 (odluka 1a): raspoređivač koji radi nad PRIPREMLJENIM NFP skupom.
///
/// <para><b>Tip je ugovor.</b> Orkestracija gradi <see cref="PreparedNfpSet"/> samo kad je razriješena
/// strategija OVOG tipa — Row i ostale gabaritne strategije predračun ne plaćaju, i ne mogu ga ni
/// zatražiti. Nema zasebnog providera ni svojstva-zastavice.</para>
///
/// <para><b>Naslijeđena <see cref="ISheetArrangeStrategy.Arrange(SheetArrangeInput)"/> je NEDOPUŠTEN
/// poziv</b> (odluka S3). Implementacija ga mora odbiti <see cref="InvalidOperationException"/>-om, bez
/// ikakvog izračuna i bez rezervnog ponašanja: interna priprema bi vratila skriveni predračun koji je
/// arhitekturno uklonjen. Jedini valjani put je async priprema pa
/// <c>Arrange(input, izvor, napredak, token)</c> (N5.10: izvor NFP-ova na zahtjev).</para>
///
/// <para><b>Ulazne provjere</b> su zajedničke: implementacija na ulazu zove
/// <c>NfpArrangeContract.EnsureValid</c>. Tolerancija NIJE njezina briga — nju provjerava orkestracija
/// (<see cref="PreparedNfpSet.EnsureCompatible"/>) prije poziva.</para>
///
/// <para><b>Rub lima (odluka A):</b> IFP se računa iz SIROVOG orijentiranog okvira
/// (<see cref="SheetArrangeInput.OrientedBounds"/>) i korisne plohe; razmak pripada isključivo NFP-u
/// među komadima. Napuhani obris varijante se za IFP ne koristi.</para>
/// </summary>
public interface INfpSheetArrangeStrategy : ISheetArrangeStrategy
{
    /// <summary>
    /// N5.10: pretraga nad IZVOROM NFP-ova (produkcijski put — parovi se računaju na zahtjev). Token putuje do izvora,
    /// pa je prekid stvaran prekid rada (<see cref="OperationCanceledException"/>). Napredak je KOMAD k / N: (0, N) prije
    /// prvog komada, (k, N) nakon svakog smještenog; neuspjeh (<c>CannotArrangeAll</c>) nikad ne javi (N, N).
    /// </summary>
    SheetArrangeResult Arrange(
        SheetArrangeInput input,
        INfpProvider provider,
        IProgress<SheetArrangeProgress>? progress,
        CancellationToken cancellationToken);
}

/// <summary>N5.10: napredak pretrage — smještenih komada od ukupno. <c>Total</c> = broj placementa na ulazu.</summary>
public readonly record struct SheetArrangeProgress(int Done, int Total);

/// <summary>
/// Rezolucija raspoređivača po Id-u. Nepoznat Id → <b>deterministički fallback, nikad iznimka</b> —
/// isti obrazac kao <see cref="ISheetCutOrderStrategyProvider"/>.
/// </summary>
public interface ISheetArrangeStrategyProvider
{
    IReadOnlyList<ISheetArrangeStrategy> Strategies { get; }

    ISheetArrangeStrategy Resolve(string strategyId);
}
