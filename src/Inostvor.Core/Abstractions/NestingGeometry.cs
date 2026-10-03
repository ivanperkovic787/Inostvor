using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Abstractions;

/// <summary>
/// N1: parametri iz kojih nastaje nesting geometrija. Dio ključa determinizma — isti dio uz iste
/// parametre mora dati isti poligon.
/// </summary>
public sealed record NestingGeometryOptions
{
    /// <summary>
    /// N5.4 (S2): JEDINI imenovani izvor tolerancije tessellacije. [mm]
    ///
    /// <para><c>NestingProfile</c> nema polje za toleranciju, a ona je dio identiteta
    /// <c>PreparedNfpSet</c>. Orkestracija je zato uzima odavde izričito i predaje je u plan — nitko je
    /// ne smije nagađati ni zapisati kao drugi literal.</para>
    /// </summary>
    public const double DefaultTessellationToleranceMm = 0.05;

    /// <summary>
    /// Razmak između dva SUSJEDNA komada. [mm]
    ///
    /// <para><b>Semantika je UKUPAN razmak, ne margina po strani.</b> Tako je već definirano u
    /// <c>ShelfNestingStrategy</c> (<c>cursorX += w + spacing</c>) i zaključano njezinim testovima.
    /// Posljedica za offset: poligon se napuhuje za <b>polovicu</b> ove vrijednosti, pa dodir dvaju
    /// napuhanih poligona znači točno ovaj razmak između stvarnih kontura. Napuhivanje punom
    /// vrijednošću dalo bi sustavno dvostruko veći razmak.</para>
    /// </summary>
    public double SpacingBetweenPartsMm { get; init; }

    /// <summary>
    /// Najveće dopušteno odstupanje tetive od luka pri tesselaciji. [mm]
    ///
    /// <para>Određuje i točnost i brzinu kasnijeg NFP-a: sitnija tolerancija daje više točaka, dakle
    /// precizniji, ali sporiji nesting. 0.05 mm je red veličine ispod širine reza plazme, pa je za
    /// slaganje komada bogato dovoljno.</para>
    /// </summary>
    public double TessellationToleranceMm { get; init; } = DefaultTessellationToleranceMm;

    /// <summary>A: zadana tolerancija konzervativnog pojednostavljenja nesting obrisa. [mm] (odluka nakon V3)</summary>
    public const double DefaultSimplificationToleranceMm = 0.1;

    /// <summary>A: zadani prag — pojednostavljuje se samo obris čija NEROTIRANA tesselirana vanjska kontura ima VIŠE vrhova. (odluka nakon V4)</summary>
    public const int DefaultSimplificationThresholdVertices = 2000;

    /// <summary>
    /// A: tolerancija t konzervativnog pojednostavljenja (Douglas–Peucker prije napuhavanja, napuhavanje za S/2 + t). [mm]
    /// <c>0</c> isključuje pojednostavljenje. Dio identiteta geometrije — vidi <see cref="NestingGeometryKey.SimplificationToleranceMm"/>.
    /// </summary>
    public double SimplificationToleranceMm { get; init; } = DefaultSimplificationToleranceMm;

    /// <summary>
    /// A: prag režima — obris se pojednostavljuje samo kad tesselirana NEROTIRANA vanjska kontura ima VIŠE od ovoliko vrhova.
    /// Odluka je jedna po dijelu (ista za sve kutove). Ispod praga je obris točno postojeći.
    /// </summary>
    public int SimplificationThresholdVertices { get; init; } = DefaultSimplificationThresholdVertices;
}

/// <summary>
/// N1: vanjski obris jednog dijela, pripremljen za nesting — tessellirani zatvoreni poligon u
/// milimetrima, već odmaknut za polovicu nesting razmaka.
///
/// <para><b>Nije <c>Contour</c>:</b> lukovi su razriješeni u tetive, jer algoritmi slaganja (NFP,
/// provjera preklapanja) rade nad poligonima. Zadržati lukove ovdje značilo bi da svaki potrošač
/// tessellira sam, svaki sa svojom tolerancijom.</para>
///
/// <para><b>Ne ulazi u <c>NestingPart</c>.</b> <c>NestingInput</c> opisuje PROBLEM slaganja i ne smije
/// nositi potencijalno veliku geometriju po dijelu; geometrija se dobavlja zasebno, po potrebi. Keš
/// NE smije biti po <c>PartId</c>-u — vidi <see cref="NestingGeometryKey"/> (N5.4 §0).</para>
/// </summary>
public sealed record NestingPolygon
{
    public required Guid PartId { get; init; }

    /// <summary>
    /// N4: deterministički identitet OVE geometrije — sve o čemu ovisi njezin oblik.
    ///
    /// <para>Nosi ga sama geometrija, a ne pozivatelj, da ključ i poligon ne mogu razići. Na njemu se
    /// keširaju NFP rezultati, koji ovise o paru geometrija — ne o paru dijelova.</para>
    /// </summary>
    public required NestingGeometryKey Key { get; init; }

    /// <summary>
    /// Točke obrisa, CCW, BEZ ponovljene zadnje točke (zatvorenost je implicitna).
    ///
    /// <para>Redoslijed je deterministički: prsten počinje leksikografski najmanjom točkom (X pa Y).
    /// Bez toga isti ulaz može dati isti oblik s drukčijom početnom točkom — a raspored se sprema u
    /// projekt, pa bi isti posao dvaput dao različit lim.</para>
    /// </summary>
    public required IReadOnlyList<Point2> Outline { get; init; }

    /// <summary>Okvir <see cref="Outline"/> — broad-phase prije skupe provjere po konturi.</summary>
    public required Aabb Bounds { get; init; }
}

/// <summary>
/// N5.4 (S7, I2): zašto je dio dobio baš takvu nesting geometriju — tri stanja, semantički minimalno.
/// </summary>
public enum NestingOutlineStatus
{
    /// <summary>Točno jedna vanjska kontura i valjan obris → NFP varijanta nad stvarnim obrisom.</summary>
    Outline = 0,

    /// <summary>
    /// Više vanjskih kontura (više tijela). Geometrija postoji, ali NFP je ne može jednoznačno predstaviti
    /// → varijanta po OKVIRU (N1: „ostaje na okviru — lošije, ali ispravno"). Nije greška.
    /// </summary>
    BoundingFrame = 1,

    /// <summary>
    /// Nema valjane osnove za slaganje: nijedna vanjska kontura, ili degeneriran obris (tessellacija /
    /// napuhivanje). Okvir se namjerno NE koristi — sakrio bi neispravnu geometriju.
    /// </summary>
    Unresolved = 2,
}

/// <summary>
/// N5.4 (I2): ishod <see cref="INestingGeometryService.FromContours"/>.
///
/// <para><b>Invarijanta tipom:</b> <see cref="Polygon"/> nije <c>null</c> za
/// <see cref="NestingOutlineStatus.Outline"/> i <see cref="NestingOutlineStatus.BoundingFrame"/>, a jest za
/// <see cref="NestingOutlineStatus.Unresolved"/>. Nastaje samo tvorničkim članovima, pa nemoguća kombinacija
/// ne postoji kao stanje.</para>
/// </summary>
public sealed record NestingOutlineResult
{
    private NestingOutlineResult(NestingOutlineStatus status, NestingPolygon? polygon)
    {
        Status = status;
        Polygon = polygon;
    }

    public NestingOutlineStatus Status { get; }

    public NestingPolygon? Polygon { get; }

    public static NestingOutlineResult Unresolved { get; } = new(NestingOutlineStatus.Unresolved, null);

    public static NestingOutlineResult Outline(NestingPolygon polygon)
    {
        ArgumentNullException.ThrowIfNull(polygon);
        return new NestingOutlineResult(NestingOutlineStatus.Outline, polygon);
    }

    public static NestingOutlineResult BoundingFrame(NestingPolygon polygon)
    {
        ArgumentNullException.ThrowIfNull(polygon);
        return new NestingOutlineResult(NestingOutlineStatus.BoundingFrame, polygon);
    }
}

/// <summary>
/// N1 — JEDINI izvor ulazne geometrije za nesting.
///
/// <para><b>Zašto zaseban ugovor, a ne <c>IKerfOffsetService</c>:</b> kerf je kompenzacija širine reza
/// (kuda ide baklja), a nesting razmak je razdvajanje komada. Da dijele put, promjena tehnologije tiho
/// bi mijenjala raspored na limu. Ovdje kerf NE ulazi ni u jednom obliku.</para>
///
/// <para><b>Gdje se implementira:</b> ovo je ugovor u jezgri; implementacija živi ondje gdje smije
/// stajati Clipper (<c>Inostvor.Cam</c>, uz <c>ClipperAdapter</c>). Jezgra ostaje bez znanja o
/// geometrijskoj biblioteci — isti obrazac koji već vrijedi za <c>IKerfOffsetService</c>.</para>
/// </summary>
public interface INestingGeometryService
{
    /// <summary>
    /// Vanjski obris dijela spreman za slaganje; <c>null</c> kad se ne može pouzdano odrediti.
    ///
    /// <para><b>Kada vraća <c>null</c>:</b> dio bez geometrije, dio bez ijedne zatvorene vanjske konture,
    /// ili dio s VIŠE vanjskih kontura (više tijela). Zadnji slučaj je namjerno odbijen umjesto da se
    /// uzme najveće tijelo: tiho ispuštanje jednog tijela značilo bi da se komadi na limu preklapaju.
    /// Pozivatelj tada ostaje na okviru, što je lošije slaganje ali nije neispravno.</para>
    /// </summary>
    NestingPolygon? Resolve(
        Part part,
        IReadOnlyList<ProjectDxfSource> dxfSources,
        NestingGeometryOptions options);

    /// <summary>
    /// N5.4: obris iz VEĆ RAZRIJEŠENIH kontura (<c>PartResult.Contours</c>), pod zadanim kutom — bez
    /// drugog uvoza. Vraća <c>null</c> u istim slučajevima kao <see cref="Resolve"/>.
    ///
    /// <para><b>Izvor kontura je dio ugovora:</b> to moraju biti konture u okviru u kojem žive
    /// <c>Placement.Position</c> i canvas — dakle <c>PartResult.Contours</c>, s već primijenjenom
    /// nul-točkom (ADR-021). <see cref="Resolve"/> nul-točku ne primjenjuje.</para>
    ///
    /// <para><b>Kut</b> se normalizira na [0, 360) prije transformacije; 0° i 360° daju isti ključ i
    /// istu geometriju. Otisak u ključu uzima se s NEROTIRANE konture, a kut je zasebno polje.
    /// Zrcaljenje nije podržano.</para>
    /// </summary>
    /// <param name="partId">Poslovni identitet dijela — ide na poligon, NE u ključ.</param>
    /// <returns>
    /// N5.4 (S7, I2): rezultat S RAZLOGOM — točno ono što NFP priprema mora znati, ne katalog kvarova.
    /// Vidi <see cref="NestingOutlineStatus"/>.
    /// </returns>
    NestingOutlineResult FromContours(
        Guid partId,
        IReadOnlyList<Contour> contours,
        double rotationDegrees,
        NestingGeometryOptions options);
}
