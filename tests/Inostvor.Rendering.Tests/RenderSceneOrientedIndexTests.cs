using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering.Scene;
using Shouldly;
using Xunit;

namespace Inostvor.Rendering.Tests;

/// <summary>
/// Dijeljeni orijentirani indeks (komad koji se pomiče): upit djelomično vidljivih kontura mora dati TOČNO isti niz segmenata kao
/// referentni put (svjetsko stablo nad istim svjetskim konturama), za svaku rotaciju, zrcaljenje, pomak i okno — i nikad izgubiti kandidata.
/// </summary>
public sealed class RenderSceneOrientedIndexTests
{
    private static List<Contour> Source(int seed, int contourCount, int segmentsPerContour)
    {
        var rnd = new Random(seed);
        double R(double lo, double hi) => lo + (rnd.NextDouble() * (hi - lo));
        var contours = new List<Contour>();
        for (var c = 0; c < contourCount; c++)
        {
            var segments = new List<ISegment>();
            if (c % 7 == 3)
            {
                // puni krug (jedan segment)
                segments.Add(new ArcSeg(new Point2(R(-100, 100), R(-100, 100)), R(3, 30), R(0, 6), Math.Tau));
            }
            else
            {
                var p = new Point2(R(-100, 100), R(-100, 100));
                for (var i = 0; i < segmentsPerContour; i++)
                {
                    if (i % 3 == 2)
                    {
                        var start = R(0, Math.Tau);
                        var sweep = R(0.3, 3.0) * (rnd.Next(2) == 0 ? 1 : -1);
                        var radius = R(2, 20);
                        var center = new Point2(p.X - (radius * Math.Cos(start)), p.Y - (radius * Math.Sin(start)));
                        var arc = new ArcSeg(center, radius, start, sweep);
                        segments.Add(arc);
                        p = arc.EndPoint;
                    }
                    else
                    {
                        var q = new Point2(p.X + R(-12, 12), p.Y + R(-12, 12));
                        if (p.DistanceTo(q) < 1e-2)
                        {
                            q = new Point2(p.X + 1, p.Y);
                        }

                        segments.Add(new LineSeg(p, q));
                        p = q;
                    }
                }
            }

            contours.Add(new Contour(c + 1, new Polyline2(segments), "0", ContourKind.Unclassified, closedByTolerance: false));
        }

        return contours;
    }

    private static Placement Base(double rotation, MirrorMode mirror) => new()
    {
        PartId = Guid.NewGuid(),
        SheetId = Guid.NewGuid(),
        RotationDegrees = rotation,
        Mirror = mirror,
    };

    private static List<Contour> Reference(Placement placement, IReadOnlyList<Contour> source)
    {
        var transform = new PlacementTransform(placement);
        return [.. source.Select(transform.Apply)];
    }

    private static List<(int Id, int Index)> Ordered(RenderScene scene, Aabb window)
    {
        var results = new List<SceneSegment>();
        scene.QueryVisibleOrdered(window, results, new RenderScene.OrderedQueryScratch());
        return [.. results.Select(s => (s.Contour.Id, s.SegmentIndex))];
    }

    /// <summary>Neuređeni upit (put kojim ide nesting canvas): isti SKUP kao referenca; poredak nije određen pa se uspoređuju sortirani skupovi.</summary>
    private static List<(int Id, int Index)> Unordered(RenderScene scene, Aabb window)
    {
        var results = new List<SceneSegment>();
        scene.QueryVisible(window, results);
        return [.. results.Select(s => (s.Contour.Id, s.SegmentIndex)).OrderBy(k => k)];
    }

    private static List<(int Id, int Index)> Brute(RenderScene scene, Aabb window)
        => [.. scene.Segments.Where(s => s.Segment.Bounds.Intersects(window)).Select(s => (s.Contour.Id, s.SegmentIndex))];

    private static IEnumerable<Aabb> Windows(RenderScene reference, int seed)
    {
        var rnd = new Random(seed);
        double R(double lo, double hi) => lo + (rnd.NextDouble() * (hi - lo));
        for (var t = 0; t < 25; t++)
        {
            var x = R(-220, 220);
            var y = R(-220, 220);
            yield return new Aabb(x, y, x + R(0.5, 140), y + R(0.5, 140));
        }

        yield return new Aabb(-1e6, -1e6, 1e6, 1e6); // sve unutra (put „cijela kontura")
        yield return new Aabb(1e5, 1e5, 1e5 + 1, 1e5 + 1); // ništa

        // dodiri i gotovo dodiri: rub okna točno na rubu okvira segmenta, te ±1e-9 / ±1e-7 / ±1e-6 / ±1e-5
        var segments = reference.Segments;
        for (var k = 0; k < 40 && segments.Count > 0; k++)
        {
            var b = segments[rnd.Next(segments.Count)].Segment.Bounds;
            foreach (var d in new[] { 0.0, 1e-9, -1e-9, 1e-7, -1e-7, 1e-6, -1e-6, 1e-5, -1e-5 })
            {
                yield return new Aabb(b.MaxX + d, b.MinY - 10, b.MaxX + d + 30, b.MaxY + 10);
                yield return new Aabb(b.MinX - 30 - d, b.MinY - 10, b.MinX - d, b.MaxY + 10);
                yield return new Aabb(b.MinX - 10, b.MaxY + d, b.MaxX + 10, b.MaxY + d + 30);
                yield return new Aabb(b.MinX - 10, b.MinY - 30 - d, b.MaxX + 10, b.MinY - d);
            }
        }
    }

    [Theory]
    [InlineData(0.0, MirrorMode.None)]
    [InlineData(90.0, MirrorMode.None)]
    [InlineData(180.0, MirrorMode.None)]
    [InlineData(270.0, MirrorMode.None)]
    [InlineData(37.5, MirrorMode.None)]
    [InlineData(-123.4, MirrorMode.None)]
    [InlineData(0.0, MirrorMode.Horizontal)]
    [InlineData(90.0, MirrorMode.Horizontal)]
    [InlineData(61.0, MirrorMode.Horizontal)]
    [InlineData(0.0, MirrorMode.Vertical)]
    [InlineData(45.0, MirrorMode.Vertical)]
    [InlineData(200.0, MirrorMode.Vertical)]
    public void OrientedQuery_equals_reference_for_drag_frames(double rotation, MirrorMode mirror)
    {
        var source = Source(7, 30, 24);
        var cache = new PlacedContourCache();
        var placement = Base(rotation, mirror);
        var usedOriented = false;

        for (var frame = 0; frame < 6; frame++)
        {
            var moved = placement with { Position = new Point2((frame * 13.37) - 40.0, 25.0 - (frame * 7.11)) };
            var placed = cache.Get(moved, source);
            var optimized = new RenderScene(placed, []);
            var reference = new RenderScene(Reference(moved, source), []);

            foreach (var window in Windows(reference, 1000 + frame))
            {
                var expected = Ordered(reference, window);
                Ordered(optimized, window).ShouldBe(expected);
                Unordered(optimized, window).ShouldBe(Unordered(reference, window));
                Unordered(optimized, window).ShouldBe(Brute(reference, window).OrderBy(k => k).ToList());

                // i referentni put je točan prema grubom prolazu po okvirima (nije samo „isto kao drugi put")
                expected.OrderBy(k => k).ShouldBe(Brute(reference, window).OrderBy(k => k).ToList());
            }

            foreach (var contour in placed)
            {
                PlacedContourOrigins.TryGet(contour, out var origin).ShouldBeTrue();
                usedOriented |= origin!.Local.TreeBuildCount > 0;
            }
        }

        usedOriented.ShouldBeTrue("optimizirani put se nije izvršio — test ne dokazuje ništa");
    }

    [Fact]
    public void Trees_are_built_once_per_orientation_across_many_drag_frames()
    {
        var source = Source(11, 120, 40); // veliki komad s mnogo kontura
        var cache = new PlacedContourCache();
        var placement = Base(30.0, MirrorMode.None);
        var window = new Aabb(-60, -60, 60, 60);

        OrientedContourIndex[]? firstLocals = null;
        for (var frame = 0; frame < 40; frame++)
        {
            var moved = placement with { Position = new Point2(frame * 2.5, -frame * 1.5) };
            var placed = cache.Get(moved, source);
            var scene = new RenderScene(placed, []);
            var referenceScene = new RenderScene(Reference(moved, source), []);
            Ordered(scene, window).ShouldBe(Ordered(referenceScene, window));
            Unordered(scene, window).ShouldBe(Unordered(referenceScene, window));

            var locals = placed.Select(c => PlacedContourOrigins.TryGet(c, out var o) ? o!.Local : null!).ToArray();
            firstLocals ??= locals;
            for (var i = 0; i < locals.Length; i++)
            {
                ReferenceEquals(locals[i], firstLocals[i]).ShouldBeTrue("orijentirani indeks mora ostati isti kroz okvire povlačenja");
            }
        }

        firstLocals!.Max(l => l.TreeBuildCount).ShouldBeLessThanOrEqualTo(1);
        firstLocals!.Sum(l => l.TreeBuildCount).ShouldBeGreaterThan(0);
    }

    [Fact]
    public void Changed_orientation_or_geometry_gets_new_index()
    {
        var source = Source(3, 10, 12);
        var cache = new PlacedContourCache();
        var p0 = Base(0, MirrorMode.None);

        OrientedContourIndex Local(Placement p, IReadOnlyList<Contour> s)
        {
            PlacedContourOrigins.TryGet(cache.Get(p, s)[0], out var o).ShouldBeTrue();
            return o!.Local;
        }

        var a = Local(p0, source);
        ReferenceEquals(a, Local(p0 with { Position = new Point2(5, 5) }, source)).ShouldBeTrue();
        ReferenceEquals(a, Local(p0 with { RotationDegrees = 10 }, source)).ShouldBeFalse();
        ReferenceEquals(a, Local(p0 with { Mirror = MirrorMode.Horizontal }, source)).ShouldBeFalse();

        var otherGeometry = Source(4, 10, 12); // nova lista kontura = promijenjena geometrija dijela
        var b = Local(p0, otherGeometry);
        ReferenceEquals(a, b).ShouldBeFalse();

        var scene = new RenderScene(cache.Get(p0, otherGeometry), []);
        var reference = new RenderScene(Reference(p0, otherGeometry), []);
        foreach (var window in Windows(reference, 5))
        {
            Ordered(scene, window).ShouldBe(Ordered(reference, window));
        }
    }

    [Fact]
    public void Wrong_registered_origin_falls_back_to_world_tree()
    {
        var source = Source(5, 8, 20);
        var placement = Base(20.0, MirrorMode.None) with { Position = new Point2(10, 10) };
        var world = Reference(placement, source);

        // Pogrešno podrijetlo: orijentirani indeks drugog dijela i netočan pomak → dokaz mora pasti, rezultat ostaje točan.
        var wrong = Source(6, 8, 20);
        for (var i = 0; i < world.Count; i++)
        {
            var other = new OrientedContourIndex(wrong[i], placement);
            PlacedContourOrigins.Register(world[i], new PlacedContourOrigin(other, new Point2(3, -4)));
        }

        var scene = new RenderScene(world, []);
        var reference = new RenderScene(Reference(placement, source), []);
        foreach (var window in Windows(reference, 9))
        {
            Ordered(scene, window).ShouldBe(Ordered(reference, window));
            Unordered(scene, window).ShouldBe(Unordered(reference, window));
        }
    }

    [Fact]
    public void Wrong_translation_only_falls_back_to_world_tree()
    {
        var source = Source(8, 8, 20);
        var placement = Base(0.0, MirrorMode.None) with { Position = new Point2(10, 10) };
        var world = Reference(placement, source);
        var oriented = source.Select(c => new OrientedContourIndex(c, placement)).ToArray();
        for (var i = 0; i < world.Count; i++)
        {
            // pomak razlikuje za 1e-3 mm: znatno iznad margine dokaza, pa se orijentirano stablo NE smije upotrijebiti
            PlacedContourOrigins.Register(world[i], new PlacedContourOrigin(oriented[i], new Point2(10.001, 10)));
        }

        var scene = new RenderScene(world, []);
        var reference = new RenderScene(Reference(placement, source), []);
        foreach (var window in Windows(reference, 13))
        {
            Ordered(scene, window).ShouldBe(Ordered(reference, window));
            Unordered(scene, window).ShouldBe(Unordered(reference, window));
        }

        oriented.Sum(o => o.TreeBuildCount).ShouldBe(0); // dokaz pao prije bilo kakvog upita stabla
    }
}
