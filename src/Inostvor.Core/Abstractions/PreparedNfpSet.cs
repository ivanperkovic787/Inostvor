using System.Collections.Frozen;
using System.Collections.ObjectModel;
using Inostvor.Core.Model.Geometry;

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
public readonly record struct NfpVariantKey(Guid PartId, double RotationDegrees);

/// <summary>N5.4: napredak pripreme — obrađenih parova od ukupno. <c>Total</c> je poznat prije prvog para.</summary>
public readonly record struct NfpPreparationProgress(int Done, int Total);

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
/// <para><b>Dijelovi bez obrisa</b> (<see cref="UnresolvedPartIds"/>) nemaju ni varijanti ni NFP-ova.
/// Skup ne odlučuje što s njima — to je odluka pretrage, ne geometrijska činjenica.</para>
/// </summary>
public sealed class PreparedNfpSet
{
    private readonly FrozenDictionary<NfpVariantKey, NestingPolygon> _variants;
    private readonly FrozenDictionary<(NfpVariantKey Stationary, NfpVariantKey Moving), NfpRegion> _nfps;

    internal PreparedNfpSet(
        double spacingMm,
        double toleranceMm,
        IEnumerable<NfpVariantKey> variantOrder,
        IEnumerable<KeyValuePair<NfpVariantKey, NestingPolygon>> variants,
        IEnumerable<Guid> unresolvedPartIds,
        IEnumerable<KeyValuePair<(NfpVariantKey Stationary, NfpVariantKey Moving), NfpRegion>> nfps)
    {
        SpacingMm = spacingMm;
        ToleranceMm = toleranceMm;

        var order = variantOrder.ToArray();
        Variants = Array.AsReadOnly(order);
        Rotations = Array.AsReadOnly(order.Select(v => v.RotationDegrees).Distinct().Order().ToArray());
        UnresolvedPartIds = Array.AsReadOnly(unresolvedPartIds.ToArray());

        _variants = variants.ToFrozenDictionary();
        _nfps = nfps.ToFrozenDictionary();
    }

    /// <summary>Razmak iz kojega su obrisi izvedeni. [mm]</summary>
    public double SpacingMm { get; }

    /// <summary>Tolerancija tessellacije iz koje su obrisi izvedeni. [mm]</summary>
    public double ToleranceMm { get; }

    /// <summary>Kanonski kutovi prisutni u skupu, uzlazno. Pretraga smije tražiti samo njih.</summary>
    public ReadOnlyCollection<double> Rotations { get; }

    /// <summary>Varijante u determinističkom poretku: <c>PartId</c>, pa kut.</summary>
    public ReadOnlyCollection<NfpVariantKey> Variants { get; }

    /// <summary>Dijelovi kojima se obris ne može odrediti — bez varijanti i bez NFP-ova.</summary>
    public ReadOnlyCollection<Guid> UnresolvedPartIds { get; }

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
    }
}
