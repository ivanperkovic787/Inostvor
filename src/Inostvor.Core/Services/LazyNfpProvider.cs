using System.Collections.ObjectModel;
using System.Runtime.ExceptionServices;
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
///   <item><b>Paralelno (hladni preslagivanje):</b> uz <c>paralelno</c> skupni dohvat računa NEDOSTAJUĆE parove
///     paralelno nad kolizijskim servisom (njegov keš je dretveno siguran). Rezultat i lokalni zapis slažu se u
///     poretku zahtjeva, pa je raspored bit-identičan slijednom. Produkcija (<c>CreateProvider</c>) je paralelna;
///     zadani <c>CreateLazyProvider</c> je slijedan (mjerni i postojeći testovi broje pozive točno).</item>
/// </list>
/// </summary>
internal sealed class LazyNfpProvider : INfpProvider
{
    private readonly NfpVariantResolution _resolution;
    private readonly INestingCollisionService _collision;
    private readonly Dictionary<(NfpVariantKey Stationary, NfpVariantKey Moving), NfpRegion> _dohvaceni = new();

    private readonly bool _paralelno;

    internal LazyNfpProvider(NfpVariantResolution resolution, INestingCollisionService collision, bool paralelno = false)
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
        _paralelno = paralelno;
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

        region = _collision.GetForbiddenTranslations(nepomicni, pomicni, cancellationToken);
        _dohvaceni.Add((stationary, moving), region);
        return region;
    }

    public IReadOnlyList<NfpRegion> GetObstacleForbiddenTranslations(
        NfpVariantKey moving, IReadOnlyList<NestingPolygon> obstacles, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(obstacles);
        if (obstacles.Count == 0)
        {
            return [];
        }

        if (!_resolution.Polygons.TryGetValue(moving, out var pomicni))
        {
            throw new InvalidOperationException(FormattableString.Invariant(
                $"Varijanta {moving.PartId} pod {moving.RotationDegrees} stupnjeva nije u razrješenju."));
        }

        var rezultat = new NfpRegion[obstacles.Count];
        for (var i = 0; i < obstacles.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            rezultat[i] = _collision.GetForbiddenTranslations(obstacles[i], pomicni, cancellationToken);
        }

        return rezultat;
    }

    public IReadOnlyList<NfpRegion> GetForbiddenTranslations(
        IReadOnlyList<NfpVariantKey> stationary, NfpVariantKey moving, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stationary);

        var rezultat = new NfpRegion[stationary.Count];

        // Slijedno: isto što i pojedinačni pozivi redom (točka prekida prije SVAKOG nedostajućeg para).
        if (!_paralelno)
        {
            for (var i = 0; i < stationary.Count; i++)
            {
                rezultat[i] = GetForbiddenTranslations(stationary[i], moving, cancellationToken);
            }

            return rezultat;
        }

        Requests += stationary.Count;

        // 1. Što već imamo, i koji RAZLIČITI parovi nedostaju (u poretku prvog pojavljivanja).
        var nedostaju = new List<NfpVariantKey>();
        var vidjeni = new HashSet<NfpVariantKey>();
        for (var i = 0; i < stationary.Count; i++)
        {
            if (_dohvaceni.TryGetValue((stationary[i], moving), out var region))
            {
                rezultat[i] = region;
            }
            else if (vidjeni.Add(stationary[i]))
            {
                nedostaju.Add(stationary[i]);
            }
        }

        if (nedostaju.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();   // točka prekida: prije izračuna

            // 2. Greška ugovora PRIJE ijednog izračuna (kao kod pojedinačnog dohvata).
            if (!_resolution.Polygons.TryGetValue(moving, out var pomicni))
            {
                throw NemaVarijante(nedostaju[0], moving);
            }

            var nepomicni = new NestingPolygon[nedostaju.Count];
            for (var j = 0; j < nedostaju.Count; j++)
            {
                nepomicni[j] = _resolution.Polygons.TryGetValue(nedostaju[j], out var p) ? p : throw NemaVarijante(nedostaju[j], moving);
            }

            // 3. Izračun nedostajućih — paralelno. Token se provjerava prije pokretanja svakog para; započeti se dovrše.
            var izracunati = new NfpRegion[nedostaju.Count];
            var profil = NfpArrangeStats.ProfileEnabled;
            var serijaStart = profil ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
            long zbrojTicks = 0;
            long najduziTicks = 0;
            if (nedostaju.Count == 1)
            {
                izracunati[0] = _collision.GetForbiddenTranslations(nepomicni[0], pomicni, cancellationToken);
                if (profil)
                {
                    zbrojTicks = najduziTicks = System.Diagnostics.Stopwatch.GetTimestamp() - serijaStart;
                }
            }
            else
            {
                try
                {
                    Parallel.For(
                        0,
                        nedostaju.Count,
                        new ParallelOptions { CancellationToken = cancellationToken },
                        j =>
                        {
                            var p0 = profil ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
                            izracunati[j] = _collision.GetForbiddenTranslations(nepomicni[j], pomicni, cancellationToken);
                            if (profil)
                            {
                                var d = System.Diagnostics.Stopwatch.GetTimestamp() - p0;
                                Interlocked.Add(ref zbrojTicks, d);
                                long stari;
                                do
                                {
                                    stari = Interlocked.Read(ref najduziTicks);
                                }
                                while (d > stari && Interlocked.CompareExchange(ref najduziTicks, d, stari) != stari);
                            }
                        });
                }
                catch (AggregateException ex) when (ex.InnerExceptions.All(e => e is OperationCanceledException))
                {
                    // C: više parova prekinuto istodobno → JEDAN prekid, ne greška (VM ga prikazuje kao „prekinuto").
                    throw new OperationCanceledException(cancellationToken);
                }
                catch (AggregateException ex) when (ex.InnerExceptions.Count == 1)
                {
                    ExceptionDispatchInfo.Throw(ex.InnerExceptions[0]);
                }
            }

            if (profil)
            {
                NfpArrangeStats.AddBatch(
                    nedostaju.Count, System.Diagnostics.Stopwatch.GetTimestamp() - serijaStart, zbrojTicks, najduziTicks, Environment.ProcessorCount);
            }

            // 4. Zapis i popuna u POREDKU zahtjeva — deterministički, na dretvi pozivatelja.
            for (var j = 0; j < nedostaju.Count; j++)
            {
                _dohvaceni.Add((nedostaju[j], moving), izracunati[j]);
            }

            for (var i = 0; i < stationary.Count; i++)
            {
                if (rezultat[i] is null)
                {
                    rezultat[i] = _dohvaceni[(stationary[i], moving)];
                }
            }
        }

        return rezultat;
    }

    /// <summary>
    /// Predračun (samo paralelni izvor): SVI nedostajući parovi (nepomični × pomični) za sve kutove jednog komada u JEDNOJ
    /// paralelnoj seriji, najveći prvi. Skup izračunatih parova je isti kao da je pretraga tražila kut po kut; samo nema
    /// čekanja na najsporiji par po kutu. Rezultat se zapisuje kasnije kroz uobičajeni dohvat (isti keš) — raspored je nepromijenjen.
    /// </summary>
    internal void Prefetch(IReadOnlyList<NfpVariantKey> stationary, IReadOnlyList<NfpVariantKey> movings, CancellationToken cancellationToken)
    {
        if (!_paralelno)
        {
            return;
        }

        var parovi = new List<(NfpVariantKey S, NfpVariantKey M, NestingPolygon PS, NestingPolygon PM)>();
        var vidjeni = new HashSet<(NfpVariantKey, NfpVariantKey)>();
        var odgodjeni = new List<(NfpVariantKey S, NfpVariantKey M, NestingPolygon PS, NestingPolygon PM)>();
        foreach (var m in movings)
        {
            if (!_resolution.Polygons.TryGetValue(m, out var pm))
            {
                return;   // greška ugovora se prijavljuje običnim putem
            }

            foreach (var s in stationary)
            {
                if (_dohvaceni.ContainsKey((s, m)) || !vidjeni.Add((s, m)))
                {
                    continue;
                }

                if (!_resolution.Polygons.TryGetValue(s, out var ps))
                {
                    return;
                }

                // Obrnuti par već u ovoj seriji: izravno se računa samo prvi, drugi se izvodi refleksijom NAKON serije
                // (inače bi o utrci dretvi ovisilo koji je izravan — a to mora biti deterministički).
                if (!s.Equals(m) && vidjeni.Contains((m, s)))
                {
                    odgodjeni.Add((s, m, ps, pm));
                    continue;
                }

                parovi.Add((s, m, ps, pm));
            }
        }

        if (parovi.Count + odgodjeni.Count < 2)
        {
            return;   // nema se što skupiti; običan put
        }

        cancellationToken.ThrowIfCancellationRequested();

        var redoslijed = Enumerable.Range(0, parovi.Count)
            .OrderByDescending(i => (long)parovi[i].PS.Outline.Count * parovi[i].PM.Outline.Count)
            .ToArray();
        var izracunati = new NfpRegion[parovi.Count];
        var profil = NfpArrangeStats.ProfileEnabled;
        var start = profil ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
        long zbroj = 0;
        long najduzi = 0;
        try
        {
            Parallel.For(
                0,
                redoslijed.Length,
                new ParallelOptions { CancellationToken = cancellationToken },
                k =>
                {
                    var j = redoslijed[k];
                    var p0 = profil ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
                    izracunati[j] = _collision.GetForbiddenTranslations(parovi[j].PS, parovi[j].PM, cancellationToken);
                    if (profil)
                    {
                        var d = System.Diagnostics.Stopwatch.GetTimestamp() - p0;
                        Interlocked.Add(ref zbroj, d);
                        long stari;
                        do
                        {
                            stari = Interlocked.Read(ref najduzi);
                        }
                        while (d > stari && Interlocked.CompareExchange(ref najduzi, d, stari) != stari);
                    }
                });
        }
        catch (AggregateException ex) when (ex.InnerExceptions.All(e => e is OperationCanceledException))
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (AggregateException ex) when (ex.InnerExceptions.Count == 1)
        {
            ExceptionDispatchInfo.Throw(ex.InnerExceptions[0]);
        }

        if (profil)
        {
            NfpArrangeStats.AddBatch(
                parovi.Count, System.Diagnostics.Stopwatch.GetTimestamp() - start, zbroj, najduzi, Environment.ProcessorCount);
        }

        for (var j = 0; j < parovi.Count; j++)
        {
            _dohvaceni.Add((parovi[j].S, parovi[j].M), izracunati[j]);
        }

        // Odgođeni obrnuti parovi: servis ih sada nalazi kao reflekciju već izračunatog para.
        foreach (var (s, m, ps, pm) in odgodjeni)
        {
            _dohvaceni.Add((s, m), _collision.GetForbiddenTranslations(ps, pm, cancellationToken));
        }
    }

    private static InvalidOperationException NemaVarijante(NfpVariantKey stationary, NfpVariantKey moving)
        => new(FormattableString.Invariant(
            $"Varijanta para {stationary.PartId} pod {stationary.RotationDegrees} / {moving.PartId} pod {moving.RotationDegrees} stupnjeva nije u razrješenju."));

    /// <summary>Kao <see cref="PreparedNfpSet.EnsureCompatible"/>: razmak i tolerancija moraju biti očekivani.</summary>
    public void EnsureCompatible(NestingGeometryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!options.SpacingBetweenPartsMm.Equals(SpacingMm) || !options.TessellationToleranceMm.Equals(ToleranceMm))
        {
            throw new InvalidOperationException(FormattableString.Invariant(
                $"NFP izvor je za razmak {SpacingMm} i toleranciju {ToleranceMm}, a traži se razmak {options.SpacingBetweenPartsMm} i tolerancija {options.TessellationToleranceMm}."));
        }

        // A: opcije pojednostavljenja određuju geometriju obrisa — nesklad je ista greška ugovora.
        if (!options.SimplificationToleranceMm.Equals(_resolution.SimplificationToleranceMm)
            || options.SimplificationThresholdVertices != _resolution.SimplificationThresholdVertices)
        {
            throw new InvalidOperationException(FormattableString.Invariant(
                $"NFP izvor je za pojednostavljenje t = {_resolution.SimplificationToleranceMm} uz prag {_resolution.SimplificationThresholdVertices}, a traži se t = {options.SimplificationToleranceMm} uz prag {options.SimplificationThresholdVertices}."));
        }
    }
}
