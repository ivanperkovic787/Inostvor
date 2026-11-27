using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>Blok istih pravokutnih komada prije NFP-a (nalaz s probe: isti kvadrati rasuti među ostalim komadima).</summary>
public sealed class RectangularBlocksTests
{
    private static readonly double[] Rotations = [0.0, 90.0];

    private static Contour Outer(params Point2[] pts)
    {
        var segments = new List<ISegment>();
        for (var i = 0; i < pts.Length; i++)
        {
            segments.Add(new LineSeg(pts[i], pts[(i + 1) % pts.Length]));
        }

        return new Contour(0, new Polyline2(segments), "0", ContourKind.Outer, false);
    }

    private static Contour Rect(double w, double h) => Outer(new(0, 0), new(w, 0), new(w, h), new(0, h));

    private static Dictionary<(Guid, double), Aabb> Bounds(Guid id, double w, double h) => new()
    {
        [(id, 0.0)] = new Aabb(0, 0, w, h),
        [(id, 90.0)] = new Aabb(-h, 0, 0, w),
    };

    [Fact]
    public void IstiPravokutnici_SlazuSeURedoveUzDonjiRub_SRazmakom()
    {
        var id = Guid.NewGuid();
        var usable = new Aabb(10, 10, 510, 1010);
        var placements = RectangularBlocks.Build(
            Guid.NewGuid(), usable, 5.0, [new RemainingPart(id, 10)],
            new Dictionary<Guid, IReadOnlyList<Contour>> { [id] = [Rect(100, 100)] },
            Bounds(id, 100, 100), Rotations);

        placements.Count.ShouldBe(10);
        var boxes = placements.Select(p => p.BoundingBox).ToList();
        boxes.ShouldAllBe(b => b.MinX >= usable.MinX - 1e-9 && b.MaxX <= usable.MaxX + 1e-9 && b.MinY >= usable.MinY - 1e-9);
        boxes.Select(b => b.MinY).Distinct().Count().ShouldBe(3); // 4 + 4 + 2 (500 mm širine stane 4 × 105)
        boxes.Min(b => b.MinY).ShouldBe(usable.MinY, 1e-9);
        for (var i = 0; i < boxes.Count; i++)
        {
            for (var j = i + 1; j < boxes.Count; j++)
            {
                var gapX = Math.Max(boxes[j].MinX - boxes[i].MaxX, boxes[i].MinX - boxes[j].MaxX);
                var gapY = Math.Max(boxes[j].MinY - boxes[i].MaxY, boxes[i].MinY - boxes[j].MaxY);
                Math.Max(gapX, gapY).ShouldBeGreaterThanOrEqualTo(5.0 - 1e-9);
            }
        }
    }

    [Fact]
    public void Kruznica_IliPremaloKomada_NemaBloka()
    {
        var kvadrat = Guid.NewGuid();
        var trokut = Guid.NewGuid();
        var contours = new Dictionary<Guid, IReadOnlyList<Contour>>
        {
            [kvadrat] = [Rect(50, 50)],
            [trokut] = [Outer(new(0, 0), new(50, 0), new(0, 50))],
        };
        var bounds = Bounds(kvadrat, 50, 50);
        foreach (var kv in Bounds(trokut, 50, 50))
        {
            bounds[kv.Key] = kv.Value;
        }

        var placements = RectangularBlocks.Build(
            Guid.NewGuid(), new Aabb(0, 0, 1000, 1000), 2.0,
            [new RemainingPart(kvadrat, 3), new RemainingPart(trokut, 20)],
            contours, bounds, Rotations);

        placements.ShouldBeEmpty();
    }
}
