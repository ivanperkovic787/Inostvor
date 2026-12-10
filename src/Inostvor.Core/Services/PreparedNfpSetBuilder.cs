using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Services;

/// <summary>
/// N5.4: producent <see cref="PreparedNfpSet"/> u DVIJE FAZE — JEDINO mjesto s tokenom i napretkom u
/// NFP toku.
///
/// <code>
/// ResolveVariants  →  NfpVariantResolution
///                         ├── nepotpuno → pozivatelj odlučuje o ishodu, 0 NFP izračuna
///                         └── potpuno   → PreparePairs → PreparedNfpSet (v²)
/// </code>
///
/// <para><b>Zašto dvije faze:</b> varijante su jeftine, parovi skupi (do desetaka sekundi po paru).
/// Neriješen dio mora se otkriti PRIJE nego što se plati <c>v²</c> — inače bi se cijela priprema
/// platila da bi se na kraju reklo da operacija ionako ne može završiti. Odluka o ishodu nije ovdje:
/// producent daje činjenicu, pozivatelj odlučuje.</para>
///
/// <para><b>Sinkrono, s tokenom.</b> Asinkronost je odgovornost pozivatelja (<c>Task.Run</c>).
/// <c>Inostvor.Cam</c> i Clipper token ne vide: jedan <c>GetForbiddenTranslations</c> je nedjeljiv,
/// pa je točka prekida IZMEĐU parova.</para>
///
/// <para><b>Bez drugog uvoza:</b> geometrija dolazi isključivo kroz
/// <see cref="INestingGeometryService.FromContours"/> nad već razriješenim konturama.</para>
///
/// <para><b>Deterministički poredak:</b> dijelovi po <c>PartId</c>, unutar dijela kanonski kut uzlazno,
/// parovi nepomični × pomični istim redom — neovisno o redoslijedu dijelova na ulazu.</para>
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
    /// Faza 1: varijante svih dijelova pod svim dopuštenim kutovima. NE poziva kolizijski servis.
    ///
    /// <para><b>Varijanta</b> nastaje iz <see cref="NestingOutlineStatus.Outline"/> (stvarni obris) ili
    /// <see cref="NestingOutlineStatus.BoundingFrame"/> (okvir za dio s više tijela, S7). Okvir je samo
    /// druga geometrija istog <c>PartId</c>-a — nije nov skup dijelova ni poseban tip varijante.</para>
    ///
    /// <para><b>Dio bez valjanog obrisa</b> (<see cref="NestingOutlineStatus.Unresolved"/> pod BILO KOJIM
    /// kutom) ide u <see cref="NfpVariantResolution.UnresolvedPartIds"/> bez ijedne varijante — djelomične
    /// varijante jednog dijela bile bi zamka. Razrješavanje se nastavlja s ostalim dijelovima, da ishod
    /// nosi potpun popis.</para>
    /// </summary>
    public NfpVariantResolution ResolveVariants(NfpPreparationInput input, CancellationToken cancellationToken)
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

        ArgumentNullException.ThrowIfNull(input.AdditionalVariants);
        foreach (var dodatna in input.AdditionalVariants)
        {
            if (!seen.Contains(dodatna.PartId))
            {
                throw new ArgumentException(
                    FormattableString.Invariant($"Dodatna varijanta traži dio {dodatna.PartId} koji nije na ulazu."), nameof(input));
            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        var variantOrder = new List<NfpVariantKey>();
        var polygons = new Dictionary<NfpVariantKey, NestingPolygon>();
        var unresolved = new List<Guid>();

        foreach (var part in input.Parts.OrderBy(p => p.PartId))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var perPart = new Dictionary<NfpVariantKey, NestingPolygon>();
            var resolved = true;
            foreach (var rotation in input.RotationsDegrees)
            {
                // N5.4 4.4b (S7): obris I okvir daju varijantu — okvir je samo drugačija geometrija istog
                // PartId-a, pa skup ostaje potpun. Neriješen je samo dio bez valjanog obrisa (0 vanjskih
                // kontura ili degeneracija), i on vodi u InvalidGeometry, ne u okvir.
                var result = _geometry.FromContours(part.PartId, part.Contours, rotation, input.Options);
                if (result.Status == NestingOutlineStatus.Unresolved || result.Polygon is not { } polygon)
                {
                    resolved = false;
                    break;
                }

                // Kanonski kut iz ključa: 0 i 360 postaju ista varijanta.
                perPart.TryAdd(new NfpVariantKey(part.PartId, polygon.Key.RotationDegrees), polygon);
            }

            // N5.11 M2/M3: dodatne orijentacije tog dijela — fiksni u stvarnoj orijentaciji i zrcaljeni kandidati (samo
            // one koje već nisu osnovna varijanta).
            foreach (var dodatna in input.AdditionalVariants.Where(f => f.PartId == part.PartId))
            {
                if (!resolved)
                {
                    break;
                }

                if (DodatnaVarijanta(part, dodatna, input.Options) is not { } varijanta)
                {
                    resolved = false;
                    break;
                }

                perPart.TryAdd(varijanta.Kljuc, varijanta.Poligon);
            }

            if (!resolved)
            {
                unresolved.Add(part.PartId);
                continue;
            }

            foreach (var entry in perPart.OrderBy(e => e.Key.RotationDegrees).ThenBy(e => e.Key.Mirror))
            {
                variantOrder.Add(entry.Key);
                polygons.Add(entry.Key, entry.Value);
            }
        }

        return new NfpVariantResolution(
            input.Options.SpacingBetweenPartsMm,
            input.Options.TessellationToleranceMm,
            input.Options.SimplificationToleranceMm,
            input.Options.SimplificationThresholdVertices,
            variantOrder,
            polygons,
            unresolved);
    }

    /// <summary>
    /// N5.11 M2/M3: dodatna varijanta — dio u zadanoj orijentaciji (kut + zrcaljenje), za fiksne komade i zrcaljene
    /// kandidate.
    ///
    /// <para><b>Jedan transformacijski lanac</b> s onim što korisnik vidi na limu: bez zrcaljenja ide postojeći
    /// <c>FromContours</c> pod kutom (koji interno koristi <see cref="PlacementTransform"/>); sa zrcaljenjem se konture
    /// transformiraju ISTIM <see cref="PlacementTransform"/> (zrcaljenje → rotacija, kao crtanje), pa se predaju pod 0°.
    /// Zrcaljenje obrne namotaj, pa se konture obrnu natrag (vanjska CCW) — geometrija je ista, a napuhivanje razmaka
    /// ostaje prema van.</para>
    ///
    /// <para><b>Ključ</b> opisuje transformaciju: otisak NEtransformirane konture + kanonski kut + zrcaljenje.</para>
    /// </summary>
    private (NfpVariantKey Kljuc, NestingPolygon Poligon)? DodatnaVarijanta(
        NfpPartContours part,
        NfpVariantKey fiksna,
        NestingGeometryOptions options)
    {
        var osnovna = _geometry.FromContours(part.PartId, part.Contours, fiksna.RotationDegrees, options);
        if (osnovna.Status == NestingOutlineStatus.Unresolved || osnovna.Polygon is not { } osnovniPoligon)
        {
            return null;
        }

        var kut = osnovniPoligon.Key.RotationDegrees;
        if (fiksna.Mirror == MirrorMode.None)
        {
            return (new NfpVariantKey(part.PartId, kut), osnovniPoligon);
        }

        var transformacija = new PlacementTransform(new Placement
        {
            PartId = part.PartId,
            SheetId = Guid.Empty,
            Position = Point2.Origin,
            RotationDegrees = kut,
            Mirror = fiksna.Mirror,
        });
        var konture = part.Contours.Select(c => transformacija.Apply(c).Reversed()).ToList();
        var zrcaljena = _geometry.FromContours(part.PartId, konture, 0.0, options);
        if (zrcaljena.Status == NestingOutlineStatus.Unresolved || zrcaljena.Polygon is not { } poligon)
        {
            return null;
        }

        return (
            new NfpVariantKey(part.PartId, kut) { Mirror = fiksna.Mirror },
            poligon with { Key = osnovniPoligon.Key with { Mirror = fiksna.Mirror } });
    }

    /// <summary>
    /// N5.10: NFP izvor NA ZAHTJEV nad istim razrješenjem i istim kolizijskim servisom (i njegovim kešom) kao
    /// <see cref="PreparePairs"/>. Ništa ne računa unaprijed.
    ///
    /// <para><b>Jedino mjesto provjera</b>: nepotpuno razrješenje i razmak/tolerancija različiti od očekivanih su
    /// greška ugovora (<see cref="InvalidOperationException"/>), prije ijednog izračuna.</para>
    /// </summary>
    /// <summary>
    /// Ostatak lima: poligoni prepreka (koordinate lima) → napuhani <see cref="NestingPolygon"/>-i istim putem kao obrisi komada
    /// (pola razmaka, isti otisak/ključ). Prepreka koja se ne može razriješiti (degenerirana) se ispušta.
    /// </summary>
    public IReadOnlyList<NestingPolygon> ResolveObstacles(
        IReadOnlyList<IReadOnlyList<Point2>> polygons, NestingGeometryOptions options)
    {
        ArgumentNullException.ThrowIfNull(polygons);
        ArgumentNullException.ThrowIfNull(options);

        var rezultat = new List<NestingPolygon>(polygons.Count);
        for (var i = 0; i < polygons.Count; i++)
        {
            var tocke = polygons[i];
            if (tocke.Count < 3)
            {
                continue;
            }

            var segmenti = new List<ISegment>(tocke.Count);
            for (var k = 0; k < tocke.Count; k++)
            {
                var a = tocke[k];
                var b = tocke[(k + 1) % tocke.Count];
                if (a.DistanceTo(b) > 1e-9)
                {
                    segmenti.Add(new LineSeg(a, b));
                }
            }

            if (segmenti.Count < 3)
            {
                continue;
            }

            var kontura = new Contour(-1 - i, new Polyline2(segmenti), "REMNANT", ContourKind.Outer, false);
            var ishod = _geometry.FromContours(Guid.Empty, [kontura], 0.0, options);
            if (ishod.Polygon is { } poligon)
            {
                rezultat.Add(poligon);
            }
        }

        return rezultat;
    }

    public INfpProvider CreateProvider(NfpVariantResolution resolution, NestingGeometryOptions expectedOptions)
    {
        ArgumentNullException.ThrowIfNull(resolution);
        ArgumentNullException.ThrowIfNull(expectedOptions);

        // Hladni preslagivanje: produkcijski izvor računa nedostajuće parove jednog koraka paralelno (rezultat isti).
        var izvor = CreateLazyProvider(resolution, paralelno: true);
        izvor.EnsureCompatible(expectedOptions);
        return izvor;
    }

    /// <summary>
    /// Kao <see cref="CreateProvider"/>, bez provjere opcija; konkretan tip zbog brojača (testovi, mjerenja). Zadano
    /// SLIJEDNO — produkcija (<see cref="CreateProvider"/>) je paralelna.
    /// </summary>
    internal LazyNfpProvider CreateLazyProvider(NfpVariantResolution resolution, bool paralelno = false)
        => new(resolution, _collision, paralelno);

    /// <summary>
    /// Faza 2: svi uređeni parovi varijanti, uključujući dio sam sa sobom — <c>v²</c> NFP-ova.
    ///
    /// <para><b>Samo nad POTPUNIM razrješenjem.</b> Nepotpuno je greška ugovora
    /// (<see cref="InvalidOperationException"/>) i odbija se PRIJE ijednog izračuna — djelomičan NFP
    /// skup ne smije postojati.</para>
    ///
    /// <para><b>Prekid</b> baca <see cref="OperationCanceledException"/>; djelomičan skup se NIKAD ne
    /// vraća. Najgora latencija prekida je trajanje jednog para.</para>
    /// </summary>
    internal PreparedNfpSet PreparePairs(
        NfpVariantResolution resolution,
        IProgress<NfpPreparationProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resolution);

        if (!resolution.IsComplete)
        {
            throw new InvalidOperationException(FormattableString.Invariant(
                $"NFP skup se ne priprema nad nepotpunim razrješenjem: {resolution.UnresolvedPartIds.Count} dijelova nema jednoznačan obris. Odluka o ishodu pripada pozivatelju."));
        }

        cancellationToken.ThrowIfCancellationRequested();

        var variants = resolution.Variants;
        var total = variants.Count * variants.Count;
        var nfps = new Dictionary<(NfpVariantKey Stationary, NfpVariantKey Moving), NfpRegion>(total);
        var done = 0;
        progress?.Report(new NfpPreparationProgress(0, total));

        foreach (var stationary in variants)
        {
            foreach (var moving in variants)
            {
                cancellationToken.ThrowIfCancellationRequested();   // točka prekida: između parova

                nfps.Add(
                    (stationary, moving),
                    _collision.GetForbiddenTranslations(resolution.Polygons[stationary], resolution.Polygons[moving], cancellationToken));

                done++;
                progress?.Report(new NfpPreparationProgress(done, total));
            }
        }

        return new PreparedNfpSet(
            resolution.SpacingMm,
            resolution.ToleranceMm,
            resolution.SimplificationToleranceMm,
            resolution.SimplificationThresholdVertices,
            variants,
            resolution.Polygons,
            nfps);
    }
}
