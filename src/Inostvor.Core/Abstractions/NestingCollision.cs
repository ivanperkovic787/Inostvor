using Inostvor.Core.Model.Project;
using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Abstractions;

/// <summary>
/// N5.4 §0: otisak SAMO geometrije koja ulazi u nesting — vanjske konture dijela, prije rotacije,
/// tessellacije i napuhivanja.
///
/// <para><b>Zašto ne <c>PartId</c>:</b> <c>PartId</c> je identitet poslovnog dijela, ne njegove
/// geometrije. Parametarski oblik se regenerira s ISTIM <c>Id</c>-om, pa bi keš po <c>PartId</c>-u nakon
/// izmjene dimenzija vraćao NFP stare geometrije.</para>
///
/// <para><b>Zašto ne <c>PartProcessingFingerprint</c>:</b> on uključuje tehnologiju, debljinu i
/// isključene konture — ništa od toga ne mijenja nesting obris. NFP keš tehnologiju ne smije
/// poznavati.</para>
///
/// <para><b>Pravilo:</b> ako geometrija nije ista, otisak nije isti. Obrnuto ne vrijedi strogo — isti
/// oblik zapisan drukčije (npr. druga početna točka) daje drugi otisak; to je samo dodatni promašaj
/// keša, nikad pogrešan NFP.</para>
/// </summary>
/// <param name="Value">Kanonski heksadecimalni SHA-256 zapis.</param>
public readonly record struct NestingGeometryFingerprint(string Value);

/// <summary>
/// N4 / N5.4 §0: deterministički identitet JEDNE nesting geometrije — sve o čemu ona ovisi, i ništa
/// više.
///
/// <para><b>Zašto postoji:</b> NFP se keširа po PARU geometrija, a ne po paru dijelova. Druga kontura,
/// druga tolerancija, drugi razmak ili druga rotacija je druga geometrija i traži drugi NFP.</para>
///
/// <para><b>Nema <c>PartId</c>.</b> Do N5.4 je ključ nosio <c>PartId</c> i zato mogao zastarjeti:
/// izmjena parametara oblika čuva <c>Id</c>. Sada ga nosi otisak geometrije. Stari unos smije ostati u
/// kešu — samo se više nikad ne vraća za novu geometriju. Posljedica: dva dijela istog oblika dijele
/// NFP, što je ispravno.</para>
/// </summary>
/// <param name="Geometry">Otisak vanjske konture iz koje je obris izveden, u NEROTIRANOM okviru.</param>
/// <param name="RotationDegrees">Kut pod kojim je obris uzet.</param>
/// <param name="SpacingMm">Nesting razmak iz kojega je izveden offset (pola vrijednosti, ADR N1).</param>
/// <param name="ToleranceMm">Tolerancija tesselacije — mijenja broj točaka, dakle i sam poligon.</param>
public readonly record struct NestingGeometryKey(
    NestingGeometryFingerprint Geometry,
    double RotationDegrees,
    double SpacingMm,
    double ToleranceMm)
{
    /// <summary>
    /// N5.11 M2/M3: zrcaljenje (fiksni komad u stvarnoj orijentaciji, zrcaljeni kandidat). Zadano <see cref="MirrorMode.None"/> — postojeći
    /// ključevi su isti kao prije. Dio je ključa keša: zrcaljena i nezrcaljena varijanta nikad ne dijele unos, čak i kad
    /// je geometrijski otisak slučajno jednak (ključ opisuje transformaciju, ne kanonizira rezultat).
    /// </summary>
    public MirrorMode Mirror { get; init; }

    /// <summary>
    /// A (konzervativno pojednostavljenje obrisa, <c>docs/design/A-POJEDNOSTAVLJENJE-OBRISA.md</c>): EFEKTIVNA tolerancija
    /// pojednostavljenja s kojom je obris izveden. [mm] <c>0</c> = postojeći režim (bez pojednostavljenja); &gt; 0 = obris je
    /// <c>Inflate(DP(tess, t), S/2 + t)</c>. Dio je ključa keša: A i ne-A obris iste konture nikad ne dijele NFP.
    /// </summary>
    public double SimplificationToleranceMm { get; init; }
}

/// <summary>
/// N4: područje ZABRANJENIH TRANSLACIJA pomičnog dijela u odnosu na nepomični.
///
/// <para>Nije samo odgovor „sudaraju se ili ne" za jednu translaciju — to je cijeli skup translacija
/// pri kojima se dijelovi preklapaju. Upravo je to vrijednost NFP-a za nester: jednom izračunata
/// geometrija opisuje sve zabranjene položaje, pa pretraga ne mora ispitivati poziciju po poziciju
/// skupim booleovim presjekom.</para>
///
/// <para><b>Čita se kao POPUNJEN vanjski obris</b> (N3): <c>MinkowskiDiff</c> vraća i unutarnju rupu
/// koja odgovara translacijama „B je u cijelosti unutar A" — a to jest kolizija, pa se rupa namjerno
/// zanemaruje. Vrijedi dok su obrisi jednostruko povezani, što N1 jamči jer vraća samo vanjsku
/// konturu.</para>
/// </summary>
public sealed record NfpRegion
{
    public required NestingGeometryKey Stationary { get; init; }

    public required NestingGeometryKey Moving { get; init; }

    /// <summary>Vanjski obris zabranjenog područja, u koordinatnom sustavu translacije pomičnog dijela.</summary>
    public required IReadOnlyList<Point2> Outline { get; init; }

    public required Aabb Bounds { get; init; }

    /// <summary>
    /// Sudaraju li se dijelovi ako se pomični postavi na <paramref name="translation"/>.
    ///
    /// <para><b>Dodir nije kolizija</b> (N3.4) — razmak već nosi <c>SpacingBetweenParts</c>, pa dodir
    /// napuhanih obrisa znači pun razmak između stvarnih kontura. Točke točno NA granici su numerički
    /// neodređene (<see cref="MathUtil.PointInPolygon"/> ih ne definira); u praksi ih nema jer
    /// kandidat-pozicije dolaze iz geometrije, a ne s ruba.</para>
    ///
    /// <para><b>Prvo okvir.</b> Velika većina upita pada izvan okvira, a taj je test nekoliko usporedbi
    /// umjesto prolaska kroz stotine točaka.</para>
    /// </summary>
    public bool Forbids(Point2 translation)
        => Bounds.Contains(translation) && MathUtil.PointInPolygon(Outline, translation);
}

/// <summary>
/// N4: izračun područja zabranjenih translacija za par nesting geometrija.
///
/// <para><b>Što NIJE:</b> ovo nije nester. Ne bira pozicije, ne zna za lim, rotacije ni redoslijed —
/// odgovara na jedno pitanje i pamti odgovor.</para>
///
/// <para>Implementacija smije keširati po paru ključeva; keš je vezan uz životni vijek servisa i ne
/// sprema se u projekt (N4.2 — trajni keš je zasebna, kasnija odluka). Ispravnost keša počiva na
/// tome da <see cref="NestingGeometryKey"/> nosi otisak geometrije, ne identitet dijela (N5.4 §0).</para>
/// </summary>
public interface INestingCollisionService
{
    /// <summary>
    /// Zabranjene translacije pomičnog dijela oko nepomičnog.
    ///
    /// <para>Poredak argumenata je ZAKLJUČAN i nije simetričan: mijenjanje mjesta daje zrcaljeno
    /// područje. Nepomični je onaj koji već leži na limu.</para>
    /// </summary>
    NfpRegion GetForbiddenTranslations(NestingPolygon stationary, NestingPolygon moving);

    /// <summary>
    /// C: isto, uz prekid TIJEKOM izračuna para. Prekid baca <see cref="OperationCanceledException"/>; prekinut par se
    /// ne kešira i ne vraća djelomično. Zadana izvedba (implementacije bez prekida) provjeri token i zove izračun bez
    /// prekida.
    /// </summary>
    NfpRegion GetForbiddenTranslations(NestingPolygon stationary, NestingPolygon moving, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return GetForbiddenTranslations(stationary, moving);
    }
}
