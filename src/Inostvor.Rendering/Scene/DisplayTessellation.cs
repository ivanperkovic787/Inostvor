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

    /// <summary>
    /// Najveći broj zapisa koje renderer zadržava preko promjene scene; veća predmemorija se odbacuje (ograničeno zadržavanje:
    /// pomaknuti komadi svaki put dobiju nove konture, pa stari zapisi nikad više ne bi bili pogođeni).
    /// </summary>
    public const int MaxRetainedEntries = 20_000;

    private readonly Dictionary<(int SegmentId, int Bucket), (ArcSeg Arc, IReadOnlyList<Point2> Points)> _arcCache = [];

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
        //
        // Predmemorija sad može preživjeti promjenu scene (stabilne konture komada koji se nisu pomaknuli), pa zapis pamti i LUK:
        // ista instanca luka = isti luk; inače se uz krajeve traži i isti središte i smjer (jači uvjet od prijašnjeg).
        if (_arcCache.TryGetValue(key, out var cached) && cached.Points.Count > 0
            && (ReferenceEquals(cached.Arc, arc)
                || (Near(cached.Points[0], arc.PointAt(0.0)) && Near(cached.Points[^1], arc.PointAt(1.0))
                    && Near(cached.Arc.Center, arc.Center) && cached.Arc.IsCcw == arc.IsCcw)))
        {
            return cached.Points;
        }

        // Tolerancija = donja granica bucketa → prikaz nikad grublji od ciljanih 0.5 px.
        var bucketTolerance = Math.Pow(2.0, bucket);
        var points = Tessellation.TessellateArc(arc, bucketTolerance);
        _arcCache[key] = (arc, points);
        return points;
    }

    public int CachedEntryCount => _arcCache.Count;
}
