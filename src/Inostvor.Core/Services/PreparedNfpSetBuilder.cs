using Inostvor.Core.Abstractions;

namespace Inostvor.Core.Services;

/// <summary>
/// N5.4: producent <see cref="PreparedNfpSet"/> — JEDINO mjesto s tokenom i napretkom u NFP toku.
///
/// <para><b>Sinkrono, s tokenom.</b> Asinkronost je odgovornost pozivatelja (<c>Task.Run</c>), isti
/// obrazac kao gabaritni raspoređivač. <c>Inostvor.Cam</c> i Clipper token ne vide: jedan
/// <c>GetForbiddenTranslations</c> je nedjeljiv, pa je točka prekida IZMEĐU parova.</para>
///
/// <para><b>Bez drugog uvoza:</b> geometrija dolazi isključivo kroz
/// <see cref="INestingGeometryService.FromContours"/> nad već razriješenim konturama.</para>
///
/// <para><b>Deterministički poredak:</b> dijelovi po <c>PartId</c>, unutar dijela kanonski kut uzlazno,
/// parovi nepomični × pomični istim redom. Isti ulaz → isti redoslijed izračuna i isti napredak,
/// neovisno o redoslijedu dijelova na ulazu.</para>
/// </summary>
public sealed class PreparedNfpSetBuilder
{
    private readonly INestingGeometryService _geometry;
    private readonly INestingCollisionService _collision;

    public PreparedNfpSetBuilder(INestingGeometryService geometry, INestingCollisionService collision)
    {
        ArgumentNullException.ThrowIfNull(geometry);
        ArgumentNullException.ThrowIfNull(collision);
        _geometry = geometry;
        _collision = collision;
    }

    /// <summary>
    /// Potpun skup: svi uređeni parovi varijanti, uključujući dio sam sa sobom — <c>v²</c> NFP-ova.
    ///
    /// <para><b>Prekid</b> baca <see cref="OperationCanceledException"/>; djelomičan skup se NIKAD ne
    /// vraća. Najgora latencija prekida je trajanje jednog para.</para>
    ///
    /// <para><b>Dio bez obrisa</b> (<c>FromContours</c> vrati <c>null</c> za bilo koji kut) ide u
    /// <see cref="PreparedNfpSet.UnresolvedPartIds"/> bez ijedne varijante — djelomične varijante jednog
    /// dijela bile bi zamka za pretragu. Priprema se nastavlja s ostalim dijelovima.</para>
    /// </summary>
    public PreparedNfpSet Prepare(
        NfpPreparationInput input,
        IProgress<NfpPreparationProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(input.Parts);
        ArgumentNullException.ThrowIfNull(input.RotationsDegrees);
        ArgumentNullException.ThrowIfNull(input.Options);

        if (input.RotationsDegrees.Count == 0)
        {
            throw new ArgumentException("Potreban je barem jedan dopušteni kut.", nameof(input));
        }

        var seen = new HashSet<Guid>();
        foreach (var part in input.Parts)
        {
            ArgumentNullException.ThrowIfNull(part);
            if (!seen.Add(part.PartId))
            {
                throw new ArgumentException(
                    FormattableString.Invariant($"Dio {part.PartId} se na ulazu pojavljuje više puta."), nameof(input));
            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        // 1. Varijante — deterministički: PartId, pa kanonski kut.
        var variantOrder = new List<NfpVariantKey>();
        var variants = new Dictionary<NfpVariantKey, NestingPolygon>();
        var unresolved = new List<Guid>();

        foreach (var part in input.Parts.OrderBy(p => p.PartId))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var perPart = new Dictionary<NfpVariantKey, NestingPolygon>();
            var resolved = true;
            foreach (var rotation in input.RotationsDegrees)
            {
                var polygon = _geometry.FromContours(part.PartId, part.Contours, rotation, input.Options);
                if (polygon is null)
                {
                    resolved = false;
                    break;
                }

                // Kanonski kut iz ključa: 0 i 360 postaju ista varijanta.
                perPart.TryAdd(new NfpVariantKey(part.PartId, polygon.Key.RotationDegrees), polygon);
            }

            if (!resolved)
            {
                unresolved.Add(part.PartId);
                continue;
            }

            foreach (var entry in perPart.OrderBy(e => e.Key.RotationDegrees))
            {
                variantOrder.Add(entry.Key);
                variants.Add(entry.Key, entry.Value);
            }
        }

        // 2. Parovi — v², uključujući (A, A). Ukupno poznato prije prvog para.
        var total = variantOrder.Count * variantOrder.Count;
        var nfps = new Dictionary<(NfpVariantKey Stationary, NfpVariantKey Moving), NfpRegion>(total);
        var done = 0;
        progress?.Report(new NfpPreparationProgress(0, total));

        foreach (var stationary in variantOrder)
        {
            foreach (var moving in variantOrder)
            {
                cancellationToken.ThrowIfCancellationRequested();   // točka prekida: između parova

                nfps.Add(
                    (stationary, moving),
                    _collision.GetForbiddenTranslations(variants[stationary], variants[moving]));

                done++;
                progress?.Report(new NfpPreparationProgress(done, total));
            }
        }

        return new PreparedNfpSet(
            input.Options.SpacingBetweenPartsMm,
            input.Options.TessellationToleranceMm,
            variantOrder,
            variants,
            unresolved,
            nfps);
    }
}
