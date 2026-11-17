using System.Collections.Concurrent;
using Inostvor.Cam.Offset;
using Inostvor.Core.Abstractions;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Cam.Nesting;

/// <summary>
/// N4: <see cref="INestingCollisionService"/> nad <c>Clipper2.MinkowskiDiff</c>.
///
/// <para><b>Poredak je zaključan</b> (N2/N3): uzorak je POMIČNI dio, staza je NEPOMIČNI. Rezultat je u
/// koordinatnom sustavu translacije pomičnog dijela, pa se translacija ispituje izravno, bez pomaka
/// referentne točke.</para>
///
/// <para><b>Uzima se vanjski prsten i čita kao popunjen</b> (N3.1): drugi prsten koji Clipper vraća je
/// rupa koja odgovara translacijama „pomični je u cijelosti unutar nepomičnog" — a to jest kolizija.
/// Zanemarivanje rupe je odluka s razlogom, ne posljedica `TakeLargest` navike.</para>
///
/// <para><b>Keš je po PARU KLJUČEVA, ne po paru dijelova</b> (N4.2), i živi koliko i instanca servisa.
/// Ključ nosi otisak geometrije, ne <c>PartId</c> (N5.4 §0) — samo zato singleton keš ne može vratiti
/// NFP stare geometrije nakon izmjene oblika. Trajni keš u projektu namjerno NE postoji — dok se ne
/// izmjeri isplati li se.</para>
///
/// <para><b>Poznata granica — utrka:</b> provjera i upis nisu jedna atomarna operacija. Dva paralelna
/// poziva s istim ključem oba izračunaju NFP i drugi prepiše prvi. Rezultat je i dalje ispravan
/// (isti ulaz → isti NFP), samo je rad udvostručen. Predračun je sekvencijalan, pa se to danas ne
/// događa; sinkronizacija se uvodi tek ako paralelni predračun postane odluka. Brojači
/// <see cref="CacheHits"/> / <see cref="CacheMisses"/> iz istog razloga nisu atomarni — mjerni podatak,
/// ne ugovor.</para>
///
/// <para><b>Izračun (N5.5):</b> <c>ClipperAdapter.MinkowskiDiffBlocks</c> — isti četverokuti kao Clipperov
/// <c>MinkowskiDiff</c>, unija po blokovima umjesto jedne globalne unije (~319× brže na stvarnim DXF dijelovima,
/// isti vanjski prsten unutar rešetke). Vidi <c>docs/design/N5-5-ODLUKA-C1.md</c>.</para>
///
/// <para>Živi u <c>Inostvor.Cam</c> jer je to jedini projekt koji smije vidjeti Clipper. Sama PROVJERA
/// (<c>NfpRegion.Forbids</c>) Clipper ne treba — ona je u jezgri, nad <c>MathUtil.PointInPolygon</c>.</para>
/// </summary>
internal sealed class NestingCollisionService : INestingCollisionService
{
    private readonly ConcurrentDictionary<(NestingGeometryKey Stationary, NestingGeometryKey Moving), NfpRegion> _cache
        = new();

    private int _cacheHits;
    private int _cacheMisses;

    /// <summary>Koliko je puta odgovor došao iz keša — mjerni podatak za N4.3, ne dio ugovora. Dretveno sigurno.</summary>
    internal int CacheHits => Volatile.Read(ref _cacheHits);

    internal int CacheMisses => Volatile.Read(ref _cacheMisses);

    /// <summary>C: broj UPISANIH parova u kešu — mjerni podatak za test (prekinut par ne smije biti upisan).</summary>
    internal int CachedPairs => _cache.Count;

    public NfpRegion GetForbiddenTranslations(NestingPolygon stationary, NestingPolygon moving)
        => GetForbiddenTranslations(stationary, moving, CancellationToken.None);

    /// <summary>
    /// C: prekid TIJEKOM izračuna (<see cref="ClipperAdapter.MinkowskiDiffBlocks"/>). Upis u keš je tek NAKON potpunog
    /// izračuna — prekinut par se nikad ne kešira.
    /// </summary>
    public NfpRegion GetForbiddenTranslations(NestingPolygon stationary, NestingPolygon moving, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stationary);
        ArgumentNullException.ThrowIfNull(moving);

        var key = (stationary.Key, moving.Key);
        if (_cache.TryGetValue(key, out var cached))
        {
            Interlocked.Increment(ref _cacheHits);
            return cached;
        }

        Interlocked.Increment(ref _cacheMisses);
        cancellationToken.ThrowIfCancellationRequested();
        var shadow = NfpShadow.Enabled;

        // Egzaktna refleksija: NFP(B,A) = −NFP(A,B) (A ⊕ (−B) = −(B ⊕ (−A))). Ako je OBRNUTI par već u kešu, ovaj se dobiva
        // točkastom refleksijom njegovog obrisa — bez novog izračuna. Orijentacija (CCW) se čuva, redoslijed vrhova ostaje.
        // Isključeno u SHADOW načinu (tamo treba izravni izračun kao referencu). Sam sebi obrnut par (A,A) računa se izravno.
        if (!shadow && !stationary.Key.Equals(moving.Key) && _cache.TryGetValue((moving.Key, stationary.Key), out var reverse))
        {
            var r0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var reflected = Reflect(reverse, stationary.Key, moving.Key);
            Inostvor.Core.Services.NfpArrangeStats.AddReflected(System.Diagnostics.Stopwatch.GetTimestamp() - r0);
            _cache[key] = reflected;
            return reflected;
        }

        var allocBefore = shadow ? GC.GetAllocatedBytesForCurrentThread() : 0L;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var region = Compute(stationary, moving, cancellationToken);
        var ticks = System.Diagnostics.Stopwatch.GetTimestamp() - started;
        Inostvor.Core.Services.NfpArrangeStats.AddPair(
            ticks, stationary.Outline.Count + moving.Outline.Count, stationary.Key, moving.Key);
        if (shadow)
        {
            NfpShadow.Compare(stationary, moving, region.Outline, ticks, GC.GetAllocatedBytesForCurrentThread() - allocBefore);
        }

        _cache[key] = region;
        return region;
    }

    /// <summary>Točkasta refleksija obrisa kroz ishodište (x,y → −x,−y); CCW ostaje CCW. <c>0 − v</c> izbjegava −0.</summary>
    internal static NfpRegion Reflect(NfpRegion region, NestingGeometryKey stationary, NestingGeometryKey moving)
    {
        var outline = new List<Point2>(region.Outline.Count);
        foreach (var p in region.Outline)
        {
            outline.Add(new Point2(0.0 - p.X, 0.0 - p.Y));
        }

        return new NfpRegion
        {
            Stationary = stationary,
            Moving = moving,
            Outline = outline,
            Bounds = Aabb.FromPoints(outline),
        };
    }

    private static NfpRegion Compute(NestingPolygon stationary, NestingPolygon moving, CancellationToken cancellationToken)
    {
        // N5.5 C1 (docs/design/N5-5-ODLUKA-C1.md): ista Minkowski-difference unija kao
        // `ClipperAdapter.MinkowskiDiff`, unija po blokovima. Izbor vanjskog prstena (Outer) je nepromijenjen;
        // mikro-listići i otoci blok-unije se zanemaruju kao i dosad sve osim vanjskog prstena.
        if (NfpShadow.UseConvolution)
        {
            // ZADANI put: konvolucija + vlastito praćenje, uz povrat na Clipper kad vrati null (INOSTVOR_NFP_CONV=0 ga isključuje).
            var a0 = GC.GetAllocatedBytesForCurrentThread();
            var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var segs = 0;
            var conv = NfpShadow.SimulateConvolutionFailure
                ? null
                : ClipperAdapter.MinkowskiDiffConvolutionOuter(moving.Outline, stationary.Outline, out segs);
            cancellationToken.ThrowIfCancellationRequested();
            var convTicks = System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            Inostvor.Core.Services.NfpArrangeStats.AddShadow(new Inostvor.Core.Services.NfpShadowSample(
                0, 0, convTicks, GC.GetAllocatedBytesForCurrentThread() - a0, conv is not null, false, 0, segs));
            if (conv is not null)
            {
                NfpShadow.CountConvolution(accepted: true);
                return new NfpRegion
                {
                    Stationary = stationary.Key,
                    Moving = moving.Key,
                    Outline = conv,
                    Bounds = Aabb.FromPoints(conv),
                };
            }

            NfpShadow.CountConvolution(accepted: false);
        }

        var rings = ClipperAdapter.MinkowskiDiffBlocks(moving.Outline, stationary.Outline, cancellationToken);
        if (rings.Count == 0)
        {
            throw new InvalidOperationException(FormattableString.Invariant(
                $"MinkowskiDiff nije vratio nijedan prsten za par {stationary.PartId} / {moving.PartId}."));
        }

        var outer = Outer(rings);

        return new NfpRegion
        {
            Stationary = stationary.Key,
            Moving = moving.Key,
            Outline = outer,
            Bounds = Aabb.FromPoints(outer),
        };
    }

    /// <summary>
    /// Vanjski prsten = onaj najveće APSOLUTNE površine.
    ///
    /// <para>Ne bira se po orijentaciji iako je u svim mjerenjima vanjski bio CCW, a rupa CW: površina
    /// je izravna definicija „vanjskog", a orijentacija je konvencija biblioteke koja se može promijeniti
    /// između verzija.</para>
    /// </summary>
    private static List<Point2> Outer(List<List<Point2>> rings)
    {
        var best = rings[0];
        var bestArea = double.NegativeInfinity;

        foreach (var ring in rings)
        {
            var area = Math.Abs(SignedArea(ring));
            if (area > bestArea)
            {
                bestArea = area;
                best = ring;
            }
        }

        return best;
    }

    private static double SignedArea(List<Point2> ring)
    {
        var sum = 0.0;
        for (var i = 0; i < ring.Count; i++)
        {
            var p = ring[i];
            var q = ring[(i + 1) % ring.Count];
            sum += (p.X * q.Y) - (q.X * p.Y);
        }

        return sum / 2.0;
    }
}
