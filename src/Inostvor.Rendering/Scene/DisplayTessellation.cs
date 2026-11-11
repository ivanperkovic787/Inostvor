using Inostvor.Core.Model.Geometry;
using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Rendering.Scene;

/// <summary>
/// Level-of-detail politika prikaza + cache tessellacije lukova za prikaz.
///
/// - Tolerancija tetive ovisi o zoomu: pola piksela u world jedinicama —
///   vizualno savršen luk bez rasipanja točaka pri odzumiranju.
/// - Bucket = potencija broja 2 tolerancije: cache se NE regenerira na svakom
///   pikselu zooma, nego kad se tolerancija promijeni ~2×.
/// - Segmenti manji od praga piksela preskaču se (sub-pixel cull).
///
/// Cache je vezan uz JEDNU scenu (nova scena → novi cache); prikazna
/// tessellacija je isključivo za crtanje — CAM nikad ne vidi ove točke,
/// izvor istine ostaje egzaktna geometrija konture.
/// </summary>
public sealed class DisplayTessellation
{
    /// <summary>Ciljna pogreška tetive u pikselima.</summary>
    public const double ChordTolerancePixels = 0.5;

    /// <summary>Segment čija je dijagonala AABB-a manja od ovoga (px) ne crta se.</summary>
    public const double SubPixelCullThreshold = 0.75;

    private readonly Dictionary<(int SegmentId, int Bucket), IReadOnlyList<Point2>> _arcCache = [];

    private static bool Near(Point2 a, Point2 b)
        => Math.Abs(a.X - b.X) <= 1e-6 && Math.Abs(a.Y - b.Y) <= 1e-6;

    /// <summary>World tolerancija tetive za zadanu skalu (px/mm), ograničena na razuman raspon.</summary>
    public static double WorldChordTolerance(double scale)
        => Math.Clamp(ChordTolerancePixels / scale, 1e-4, 5.0);

    /// <summary>Bucket tolerancije: log2 kvantizacija — stabilan ključ cachea kroz raspon zooma.</summary>
    public static int ToleranceBucket(double worldTolerance)
        => (int)Math.Floor(Math.Log2(worldTolerance));

    /// <summary>True ako je segment premalen da bi bio vidljiv pri zadanoj skali.</summary>
    public static bool IsSubPixel(ISegment segment, double scale)
    {
        ArgumentNullException.ThrowIfNull(segment);
        var b = segment.Bounds;
        var diagonalPixels = Math.Sqrt((b.Width * b.Width) + (b.Height * b.Height)) * scale;
        return diagonalPixels < SubPixelCullThreshold;
    }

    /// <summary>
    /// Odluka renderera: preskočiti li segment pri zadanoj skali. Sub-pixel cull vrijedi za sve vrste kontura OSIM
    /// <see cref="ContourKind.Unclassified"/>: CAD pregled crta svaki entitet kao jednu neklasificiranu konturu, a
    /// fino tesselirana elipsa (do 4096 kratkih segmenata) bi pri odzumiranju cijela nestala iako je kontura vidljivo velika.
    /// </summary>
    public static bool ShouldCull(ContourKind kind, ISegment segment, double scale)
        => kind != ContourKind.Unclassified && IsSubPixel(segment, scale);

    /// <summary>
    /// Točke luka za prikaz pri zadanoj skali; kesirano po (segment, bucket).
    /// Isti bucket vraća ISTU instancu (bez realokacija tijekom pan-a).
    /// </summary>
    public IReadOnlyList<Point2> GetArcPoints(int segmentId, ArcSeg arc, double scale)
    {
        ArgumentNullException.ThrowIfNull(arc);

        var tolerance = WorldChordTolerance(scale);
        var bucket = ToleranceBucket(tolerance);
        var key = (segmentId, bucket);

        // Zapis vrijedi samo za ISTI luk: ključ (Id, indeks) dijele sve konture umetnutog bloka (svi članovi imaju Id umetanja),
        // pa bi bez ove provjere svi lukovi bloka dobili točke prvog. Provjera: krajevi pamćenih točaka = krajevi luka.
        if (_arcCache.TryGetValue(key, out var cached) && cached.Count > 0 && Near(cached[0], arc.PointAt(0.0)) && Near(cached[^1], arc.PointAt(1.0)))
        {
            return cached;
        }

        // Tolerancija = donja granica bucketa → prikaz nikad grublji od ciljanih 0.5 px.
        var bucketTolerance = Math.Pow(2.0, bucket);
        var points = Tessellation.TessellateArc(arc, bucketTolerance);
        _arcCache[key] = points;
        return points;
    }

    public int CachedEntryCount => _arcCache.Count;
}
