using Inostvor.Core.Model.Geometry;
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering.Scene;
using Shouldly;
using Xunit;

namespace Inostvor.Rendering.Tests;

/// <summary>Stablo segmenata konture gradi se tek pri prvom upitu; upit mora vraćati točno isti skup segmenata kao puni prolaz po okvirima.</summary>
public sealed class RenderSceneLazyTreeTests
{
    private static RenderScene Build(int seed, int contourCount, int segmentsPerContour)
    {
        var rnd = new Random(seed);
        double R(double lo, double hi) => lo + (rnd.NextDouble() * (hi - lo));
        var contours = new List<Contour>();
        for (var c = 0; c < contourCount; c++)
        {
            var segments = new List<ISegment>();
            var p = new Point2(R(-200, 200), R(-200, 200));
            for (var i = 0; i < segmentsPerContour; i++)
            {
                var q = new Point2(p.X + R(-15, 15), p.Y + R(-15, 15));
                if (p.DistanceTo(q) < 1e-3)
                {
                    q = new Point2(p.X + 1, p.Y);
                }

                segments.Add(new LineSeg(p, q));
                p = q;
            }

            contours.Add(new Contour(c + 1, new Polyline2(segments), "0", ContourKind.Unclassified, closedByTolerance: false));
        }

        return new RenderScene(contours, []);
    }

    [Theory]
    [InlineData(1, 40, 60)]
    [InlineData(2, 200, 8)]
    public void QueryVisible_equals_bounds_filter_for_random_windows(int seed, int contourCount, int segmentsPerContour)
    {
        var scene = Build(seed, contourCount, segmentsPerContour);
        var rnd = new Random(seed + 100);
        double R(double lo, double hi) => lo + (rnd.NextDouble() * (hi - lo));
        for (var t = 0; t < 60; t++)
        {
            var x = R(-250, 250);
            var y = R(-250, 250);
            var window = new Aabb(x, y, x + R(1, 150), y + R(1, 150));

            var results = new List<SceneSegment>();
            scene.QueryVisible(window, results);

            var expected = scene.Segments
                .Where(s => s.Segment.Bounds.Intersects(window))
                .Select(s => (s.Contour.Id, s.SegmentIndex))
                .OrderBy(k => k)
                .ToList();
            results.Select(s => (s.Contour.Id, s.SegmentIndex)).OrderBy(k => k).ToList().ShouldBe(expected);

            // Drugi upit istim stablom (već izgrađenim) daje isti skup.
            var again = new List<SceneSegment>();
            scene.QueryVisible(window, again);
            again.Count.ShouldBe(results.Count);
        }
    }
}
