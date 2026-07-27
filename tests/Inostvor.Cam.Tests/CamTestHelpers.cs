using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Geometry.Contours;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Cam.Tests;

internal static class CamTestHelpers
{
    private static readonly ContourBuilder Builder = new();
    private static readonly ContourClassifier Classifier = new();

    public static LineSeg L(double x1, double y1, double x2, double y2)
        => new(new Point2(x1, y1), new Point2(x2, y2));

    public static ISegment[] SquareLines(double x, double y, double size) =>
    [
        L(x, y, x + size, y),
        L(x + size, y, x + size, y + size),
        L(x + size, y + size, x, y + size),
        L(x, y + size, x, y),
    ];

    public static ISegment[] RectLines(double x, double y, double w, double h) =>
    [
        L(x, y, x + w, y),
        L(x + w, y, x + w, y + h),
        L(x + w, y + h, x, y + h),
        L(x, y + h, x, y),
    ];

    public static ArcSeg FullCircle(double cx, double cy, double r, bool ccw = true)
        => new(new Point2(cx, cy), r, 0.0, ccw ? Math.Tau : -Math.Tau);

    /// <summary>
    /// Kvadrat stranice <paramref name="size"/> centriran u (cx,cy), zarotiran za
    /// <paramref name="angleDeg"/>. Uglovi se računaju jednom pa dijele između susjednih
    /// segmenata (identične krajnje točke → builder ih spaja bez tolerancijskih rupa).
    /// Za regresiju rotacijske neovisnosti postavljanja leada.
    /// </summary>
    public static ISegment[] RotatedSquareLines(double cx, double cy, double size, double angleDeg)
    {
        var h = size / 2.0;
        var a = angleDeg * Math.PI / 180.0;
        var cos = Math.Cos(a);
        var sin = Math.Sin(a);

        Point2 Corner(double dx, double dy)
            => new(cx + (dx * cos) - (dy * sin), cy + (dx * sin) + (dy * cos));

        var p0 = Corner(-h, -h);
        var p1 = Corner(h, -h);
        var p2 = Corner(h, h);
        var p3 = Corner(-h, h);
        return [new LineSeg(p0, p1), new LineSeg(p1, p2), new LineSeg(p2, p3), new LineSeg(p3, p0)];
    }

    /// <summary>Konture kroz STVARNI M3 pipeline (builder + classifier) — CAM testira nad istim modelom.</summary>
    public static IReadOnlyList<Contour> Contours(params (string Layer, ISegment[] Segments)[] entities)
    {
        var imported = entities.Select(e => new ImportedEntity(e.Segments, e.Layer, "TEST", null)).ToList();
        return Classifier.Classify(Builder.Build(imported, ContourBuildSettings.Default).Contours);
    }

    public static double MinDistanceToPath(Point2 point, IReadOnlyList<ISegment> path)
        => path.Min(s => point.DistanceTo(s.ClosestPoint(point)));
}
