using System.Collections.Frozen;
using System.Collections.ObjectModel;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;

namespace Inostvor.Core.Abstractions;

/// <summary>
/// N5.4: identitet jedne varijante unutar <see cref="PreparedNfpSet"/> — dio pod kanonskim kutom.
///
/// <para><b>Lokalni identitet, ne identitet geometrije.</b> Unutar jednog pripremljenog skupa
/// <c>PartId</c> preslikava na točno jednu geometriju (skup se gradi iz geometrije tog trenutka). Izvan
/// skupa to ne vrijedi — zato singleton NFP keš koristi otisak geometrije (N5.4 §0).</para>
///
/// <para><b>Kut je kanonski</b>: onaj iz <c>NestingPolygon.Key.RotationDegrees</c>, u [0, 360). Pretraga
/// smije tražiti samo kutove iz <see cref="PreparedNfpSet.Rotations"/>.</para>
/// </summary>
public readonly record struct NfpVariantKey(Guid PartId, double RotationDegrees)
{
    /// <summary>
    /// N5.11 M2/M3: zrcaljenje varijante (fiksni komad, zrcaljeni kandidat). Zadano <see cref="MirrorMode.None"/> — postojeći ključ <c>(PartId, kut)</c>
    /// semantički je isti kao prije. Zrcaljene varijante postoje samo za stvarne orijentacije FIKSNIH komada. Ključ
    /// opisuje TRANSFORMACIJU (kut + zrcaljenje), ne kanonizira geometrijski rezultat.
    /// </summary>
    public MirrorMode Mirror { get; init; }
}

/// <summary>N5.4: napredak pripreme — obrađenih parova od ukupno. <c>Total</c> je poznat prije prvog para.</summary>
internal readonly record struct NfpPreparationProgress(int Done, int Total);

/// <summary>N5.4: već razriješene konture jednog dijela (<c>PartResult.Contours</c>) — ulaz pripreme.</summary>
public sealed record NfpPartContours
{
    public required Guid PartId { get; init; }

    /// <summary>Konture u okviru u kojem žive <c>Placement.Position</c> i canvas (s nul-točkom, ADR-021).</summary>
    public required IReadOnlyList<Contour> Contours { get; init; }
}

/// <summary>N5.4: ulaz pripreme NFP skupa za jedan poziv raspoređivača.</summary>
public sealed record NfpPreparationInput
{
    /// <summary>Različiti dijelovi na limu — svaki <c>PartId</c> najviše jednom.</summary>
    public required IReadOnlyList<NfpPartContours> Parts { get; init; }

    /// <summary>Dopušteni kutovi, kako ih daje profil. Kanonizira ih geometrijski servis.</summary>
    public required IReadOnlyList<double> RotationsDegrees { get; init; }

    public required NestingGeometryOptions Options { get; init; }

    /// <summary>
    /// N5.11 M2/M3: DODATNE varijante (dio, kut višekratnik 90° u [0, 360), zrcaljenje) uz osnovne (svaki dio pod
    /// svakim dopuštenim kutom, bez zrcaljenja). Trebaju ih fiksni komadi u STVARNOJ orijentaciji i ZRCALJENI kandidati
    /// (pod svakim dopuštenim kutom, sa svojim zrcaljenjem). Dio mora biti u <see cref="Parts"/>. Ne mijenja osnovne
    /// varijante; parove i dalje računa izvor na zahtjev. Zadano prazno.
    /// </summary>
    public IReadOnlyList<NfpVariantKey> AdditionalVariants { get; init; } = [];
}

/// <summary>
/// N5.4 (faza 1 producenta): ishod razrješavanja varijanti — JEFTINA odluka o tome smije li se uopće
/// krenuti u skupi NFP dio.
///
/// <para><b>Nastaje samo iz <c>PreparedNfpSetBuilder.ResolveVariants</c></b> (internal konstruktor), pa
/// ga nitko ne može sastaviti ručno i time zaobići provjeru potpunosti.</para>
///
/// <para><b>Nepotpuno razrješenje</b> (<see cref="IsComplete"/> = <c>false</c>) je valjan rezultat — on
/// NOSI informaciju za odluku o ishodu (S7). Ali iz njega se NFP skup ne može napraviti:
/// <c>PreparePairs</c> ga odbija prije ijednog izračuna.</para>
///
/// <para><b>Nepromjenjivo:</b> kolekcije se pri konstrukciji kopiraju.</para>
/// </summary>
public sealed class NfpVariantResolution
{
    internal NfpVariantResolution(
        double spacingMm,
        double toleranceMm,
        double simplificationToleranceMm,
        int simplificationThresholdVertices,
        IEnumerable<NfpVariantKey> variantOrder,
        IEnumerable<KeyValuePair<NfpVariantKey, NestingPolygon>> polygons,
        IEnumerable<Guid> unresolvedPartIds)
    {
        SpacingMm = spacingMm;
        ToleranceMm = toleranceMm;
        SimplificationToleranceMm = simplificationToleranceMm;
        SimplificationThresholdVertices = simplificationThresholdVertices;
        Variants = Array.AsReadOnly(variantOrder.ToArray());
        UnresolvedPartIds = Array.AsReadOnly(unresolvedPartIds.ToArray());
        Polygons = polygons.ToFrozenDictionary();
    }

    /// <summary>Razmak iz kojega su obrisi izvedeni. [mm]</summary>
    public double SpacingMm { get; }

    /// <summary>Tolerancija tessellacije iz koje su obrisi izvedeni. [mm]</summary>
    public double ToleranceMm { get; }

    /// <summary>A: tolerancija pojednostavljenja iz opcija razrješenja. [mm]</summary>
    public double SimplificationToleranceMm { get; }

    /// <summary>A: prag režima iz opcija razrješenja (tesselirani vrhovi nerotirane vanjske konture).</summary>
    public int SimplificationThresholdVertices { get; }

    /// <summary>Varijante RIJEŠENIH dijelova, deterministički: <c>PartId</c>, pa kanonski kut.</summary>
    public ReadOnlyCollection<NfpVariantKey> Variants { get; }

    /// <summary>
    /// Dijelovi kojima se obris ne može odrediti pod barem jednim kutom — bez ijedne varijante.
    /// Što operacija s njima radi NIJE odluka ovog tipa.
    /// </summary>
    public ReadOnlyCollection<Guid> UnresolvedPartIds { get; }

    /// <summary>Svi dijelovi riješeni — jedini slučaj u kojem se smije pripremati NFP skup.</summary>
    public bool IsComplete => UnresolvedPartIds.Count == 0;

    internal FrozenDictionary<NfpVariantKey, NestingPolygon> Polygons { get; }
}

/// <summary>
/// N5.4: POTPUN, NEPROMJENJIV skup NFP-ova za jedan poziv raspoređivača (definicija (a),
/// <c>N5-4-ODLUKA-PREDAJA.md</c>): svi uređeni parovi varijanti, uključujući dio sam sa sobom.
///
/// <para><b>Nema izračuna.</b> Skup ne drži referencu na <see cref="INestingCollisionService"/>, pa
/// dohvat strukturno ne može pokrenuti <c>MinkowskiDiff</c>. Promašaj je greška ugovora
/// (<see cref="InvalidOperationException"/>), nikad izračun ni <c>null</c>.</para>
///
/// <para><b>Nepromjenjiv:</b> sve kolekcije se pri konstrukciji kopiraju; ništa iza javnih lista i
/// internih mapa ne ostaje dijeljeno s pozivateljem.</para>
///
/// <para><b>Nikad djelomičan.</b> Nastaje isključivo u <c>PreparedNfpSetBuilder.PreparePairs</c>, i to
/// samo nad POTPUNIM <see cref="NfpVariantResolution"/>. Skup s neriješenim dijelom zato ne postoji kao
/// stanje, pa ne može ni završiti u pretrazi (N5.4 dizajn spajanja §1.2).</para>
///
/// <para><b>Interno (odluka nakon N5.11, opcija A):</b> nije produkcijski put — produkcija ide kroz
/// <c>CreateProvider</c>. Ostaje kao eager izvor za testove i sonde, jer je NEOVISNA referenca za P4d
/// (pripremljeno ≡ na zahtjev).</para>
/// </summary>
internal sealed class PreparedNfpSet : INfpProvider
{
    private readonly FrozenDictionary<NfpVariantKey, NestingPolygon> _variants;
    private readonly FrozenDictionary<(NfpVariantKey Stationary, NfpVariantKey Moving), NfpRegion> _nfps;

    internal PreparedNfpSet(
        double spacingMm,
        double toleranceMm,
        double simplificationToleranceMm,
        int simplificationThresholdVertices,
        IEnumerable<NfpVariantKey> variantOrder,
        IEnumerable<KeyValuePair<NfpVariantKey, NestingPolygon>> variants,
        IEnumerable<KeyValuePair<(NfpVariantKey Stationary, NfpVariantKey Moving), NfpRegion>> nfps)
    {
        SpacingMm = spacingMm;
        ToleranceMm = toleranceMm;
        SimplificationToleranceMm = simplificationToleranceMm;
        SimplificationThresholdVertices = simplificationThresholdVertices;

        var order = variantOrder.ToArray();
        Variants = Array.AsReadOnly(order);
        Rotations = Array.AsReadOnly(order.Select(v => v.RotationDegrees).Distinct().Order().ToArray());

        _variants = variants.ToFrozenDictionary();
        _nfps = nfps.ToFrozenDictionary();
    }

    /// <summary>Razmak iz kojega su obrisi izvedeni. [mm]</summary>
    public double SpacingMm { get; }

    /// <summary>Tolerancija tessellacije iz koje su obrisi izvedeni. [mm]</summary>
    public double ToleranceMm { get; }

    /// <summary>A: tolerancija pojednostavljenja iz koje su obrisi izvedeni. [mm]</summary>
    public double SimplificationToleranceMm { get; }

    /// <summary>A: prag režima iz kojega su obrisi izvedeni.</summary>
    public int SimplificationThresholdVertices { get; }

    /// <summary>Kanonski kutovi prisutni u skupu, uzlazno. Pretraga smije tražiti samo njih.</summary>
    public ReadOnlyCollection<double> Rotations { get; }

    /// <summary>Varijante u determinističkom poretku: <c>PartId</c>, pa kut.</summary>
    public ReadOnlyCollection<NfpVariantKey> Variants { get; }

    /// <summary>Broj pripremljenih NFP-ova — za potpun skup točno <c>Variants.Count²</c>.</summary>
    public int NfpCount => _nfps.Count;

    /// <summary>Nesting obris varijante. Promašaj = greška ugovora.</summary>
    public NestingPolygon Variant(NfpVariantKey key)
        => _variants.TryGetValue(key, out var polygon)
            ? polygon
            : throw new InvalidOperationException(FormattableString.Invariant(
                $"Varijanta {key.PartId} pod {key.RotationDegrees} stupnjeva nije u pripremljenom skupu."));

    /// <summary>
    /// Zabranjene translacije pomične varijante oko nepomične. Promašaj = greška ugovora, nikad izračun.
    /// Poredak argumenata je zaključan kao u <see cref="INestingCollisionService"/>.
    /// </summary>
    public NfpRegion Get(NfpVariantKey stationary, NfpVariantKey moving)
        => _nfps.TryGetValue((stationary, moving), out var region)
            ? region
            : throw new InvalidOperationException(FormattableString.Invariant(
                $"NFP za par {stationary.PartId} pod {stationary.RotationDegrees} / {moving.PartId} pod {moving.RotationDegrees} stupnjeva nije pripremljen. Pretraga smije tražiti samo parove iz pripremljenog skupa."));

    /// <summary>N5.10: kao izvor NFP-ova pripremljeni skup ništa ne računa, pa token ne treba.</summary>
    NfpRegion INfpProvider.GetForbiddenTranslations(NfpVariantKey stationary, NfpVariantKey moving, CancellationToken cancellationToken)
        => Get(stationary, moving);

    /// <summary>Skupni dohvat iz pripremljenog skupa — slijedno, ništa se ne računa.</summary>
    IReadOnlyList<NfpRegion> INfpProvider.GetForbiddenTranslations(
        IReadOnlyList<NfpVariantKey> stationary, NfpVariantKey moving, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stationary);

        var rezultat = new NfpRegion[stationary.Count];
        for (var i = 0; i < stationary.Count; i++)
        {
            rezultat[i] = Get(stationary[i], moving);
        }

        return rezultat;
    }

    /// <summary>
    /// Provjera da je skup pripremljen za ISTE parametre koje pretraga očekuje. NFP za razmak 5 ne vrijedi
    /// za razmak 10; nesklad je greška ugovora, isto kao promašaj ključa.
    /// </summary>
    public void EnsureCompatible(NestingGeometryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!options.SpacingBetweenPartsMm.Equals(SpacingMm) || !options.TessellationToleranceMm.Equals(ToleranceMm))
        {
            throw new InvalidOperationException(FormattableString.Invariant(
                $"Pripremljeni skup je za razmak {SpacingMm} i toleranciju {ToleranceMm}, a traži se razmak {options.SpacingBetweenPartsMm} i tolerancija {options.TessellationToleranceMm}."));
        }

        // A: opcije pojednostavljenja određuju geometriju obrisa — nesklad je ista greška ugovora.
        if (!options.SimplificationToleranceMm.Equals(SimplificationToleranceMm)
            || options.SimplificationThresholdVertices != SimplificationThresholdVertices)
        {
            throw new InvalidOperationException(FormattableString.Invariant(
                $"Pripremljeni skup je za pojednostavljenje t = {SimplificationToleranceMm} uz prag {SimplificationThresholdVertices}, a traži se t = {options.SimplificationToleranceMm} uz prag {options.SimplificationThresholdVertices}."));
        }
    }
}
