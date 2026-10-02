using System.Collections.ObjectModel;
using Inostvor.Core.Abstractions;

namespace Inostvor.Core.Services;

/// <summary>
/// N5.10: NFP na zahtjev (produkcijski izvor; javno se vidi samo kao <see cref="INfpProvider"/>). Računa SAMO parove koje pretraga zatraži
/// (P4b: na poslu od 52 DXF-a 2 652 od 10 816), istim putem kao <c>PreparedNfpSetBuilder.PreparePairs</c>:
/// isti poligoni iz <see cref="NfpVariantResolution"/>, isti <see cref="INestingCollisionService"/> (i njegov
/// geometrijski keš) — pa je obris para isti.
///
/// <list type="bullet">
///   <item><b>Varijante su eager</b>: nastaje samo nad POTPUNIM razrješenjem (S7 ostaje prije pretrage).</item>
///   <item><b>Keš</b>: jedini je onaj u servisu (po <c>NestingGeometryKey</c>). Lokalno se pamte samo već
///     dohvaćeni parovi ovog poziva — da ponovni zahtjev ne ide u servis i da se može prebrojiti.</item>
///   <item><b>Prekid</b>: token se provjerava PRIJE izračuna nedostajućeg para; izračun koji je počeo se
///     dovrši (ista granica kao danas između parova).</item>
///   <item><b>Jedan pozivatelj</b> po instanci (nije dretveno siguran).</item>
/// </list>
/// </summary>
internal sealed class LazyNfpProvider : INfpProvider
{
    private readonly NfpVariantResolution _resolution;
    private readonly INestingCollisionService _collision;
    private readonly Dictionary<(NfpVariantKey Stationary, NfpVariantKey Moving), NfpRegion> _dohvaceni = new();

    internal LazyNfpProvider(NfpVariantResolution resolution, INestingCollisionService collision)
    {
        ArgumentNullException.ThrowIfNull(resolution);
        ArgumentNullException.ThrowIfNull(collision);

        if (!resolution.IsComplete)
        {
            throw new InvalidOperationException(FormattableString.Invariant(
                $"NFP izvor se ne gradi nad nepotpunim razrješenjem: {resolution.UnresolvedPartIds.Count} dijelova nema jednoznačan obris. Odluka o ishodu pripada pozivatelju."));
        }

        _resolution = resolution;
        _collision = collision;
        Rotations = Array.AsReadOnly(resolution.Variants.Select(v => v.RotationDegrees).Distinct().Order().ToArray());
    }

    public double SpacingMm => _resolution.SpacingMm;

    /// <summary>Tolerancija tessellacije iz koje su obrisi izvedeni. [mm]</summary>
    public double ToleranceMm => _resolution.ToleranceMm;

    public ReadOnlyCollection<double> Rotations { get; }

    public ReadOnlyCollection<NfpVariantKey> Variants => _resolution.Variants;

    /// <summary>Broj zahtjeva (s ponavljanjem) — mjerni podatak, ne ugovor.</summary>
    public int Requests { get; private set; }

    /// <summary>Broj različitih zatraženih parova = broj poziva kolizijskog servisa iz ovog izvora.</summary>
    public int DistinctPairs => _dohvaceni.Count;

    public NfpRegion GetForbiddenTranslations(NfpVariantKey stationary, NfpVariantKey moving, CancellationToken cancellationToken)
    {
        Requests++;
        if (_dohvaceni.TryGetValue((stationary, moving), out var region))
        {
            return region;
        }

        cancellationToken.ThrowIfCancellationRequested();   // točka prekida: prije izračuna para

        if (!_resolution.Polygons.TryGetValue(stationary, out var nepomicni)
            || !_resolution.Polygons.TryGetValue(moving, out var pomicni))
        {
            throw new InvalidOperationException(FormattableString.Invariant(
                $"Varijanta para {stationary.PartId} pod {stationary.RotationDegrees} / {moving.PartId} pod {moving.RotationDegrees} stupnjeva nije u razrješenju."));
        }

        region = _collision.GetForbiddenTranslations(nepomicni, pomicni);
        _dohvaceni.Add((stationary, moving), region);
        return region;
    }

    /// <summary>Kao <see cref="PreparedNfpSet.EnsureCompatible"/>: razmak i tolerancija moraju biti očekivani.</summary>
    public void EnsureCompatible(NestingGeometryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!options.SpacingBetweenPartsMm.Equals(SpacingMm) || !options.TessellationToleranceMm.Equals(ToleranceMm))
        {
            throw new InvalidOperationException(FormattableString.Invariant(
                $"NFP izvor je za razmak {SpacingMm} i toleranciju {ToleranceMm}, a traži se razmak {options.SpacingBetweenPartsMm} i tolerancija {options.TessellationToleranceMm}."));
        }
    }
}
