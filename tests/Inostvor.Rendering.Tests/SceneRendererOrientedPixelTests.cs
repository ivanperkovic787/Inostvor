using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering.Scene;
using Inostvor.Rendering.Skia;
using Inostvor.Rendering.Viewport;
using Shouldly;
using SkiaSharp;
using Xunit;

namespace Inostvor.Rendering.Tests;

/// <summary>
/// Dokaz na razini PIKSELA: scena s više komada (ista izvorna geometrija na više pozicija, s preklapanjima, rotacijama, zrcaljenjem i
/// djelomično vidljivim konturama) crta se kroz put s dijeljenim orijentiranim indeksom (konture iz <see cref="PlacedContourCache"/>) i kroz
/// referentni put (iste konture bez podrijetla → svjetska stabla). Slike moraju biti BAJT-ZA-BAJT jednake — i kroz više uzastopnih okvira
/// povlačenja i rotacija, s istom instancom renderera kao u aplikaciji.
/// </summary>
public sealed class SceneRendererOrientedPixelTests
{
    private const int Width = 480;
    private const int Height = 360;

    private static List<Contour> Source(int seed)
    {
        var rnd = new Random(seed);
        double R(double lo, double hi) => lo + (rnd.NextDouble() * (hi - lo));
        var contours = new List<Contour>();
        var id = 1;

        for (var k = 0; k < 14; k++)
        {
            var cx = R(-90, 90);
            var cy = R(-60, 60);
            if (k % 2 == 0)
            {
                // utor: dvije dužine + dva polukružna luka
                var len = R(14, 40);
                var r = R(5, 12);
                var a = new Point2(cx - (len / 2), cy + r);
                var b = new Point2(cx + (len / 2), cy + r);
                var c = new Point2(cx + (len / 2), cy - r);
                var d = new Point2(cx - (len / 2), cy - r);
                ISegment[] slot =
                [
                    new LineSeg(a, b),
                    new ArcSeg(new Point2(cx + (len / 2), cy), r, Math.PI / 2, -Math.PI),
                    new LineSeg(c, d),
                    new ArcSeg(new Point2(cx - (len / 2), cy), r, -Math.PI / 2, -Math.PI),
                ];
                contours.Add(new Contour(id++, new Polyline2(slot), "0", ContourKind.Outer, closedByTolerance: false));
            }
            else
            {
                // mnogokut
                var n = rnd.Next(5, 12);
                var pts = new List<Point2>();
                for (var i = 0; i < n; i++)
                {
                    var ang = i * Math.Tau / n;
                    var rad = R(8, 22);
                    pts.Add(new Point2(cx + (rad * Math.Cos(ang)), cy + (rad * Math.Sin(ang))));
                }

                var segs = new List<ISegment>();
                for (var i = 0; i < n; i++)
                {
                    segs.Add(new LineSeg(pts[i], pts[(i + 1) % n]));
                }

                contours.Add(new Contour(id++, new Polyline2(segs), "0", ContourKind.Outer, closedByTolerance: false));
            }

            // rupa: puni krug u sredini
            contours.Add(new Contour(id++, new Polyline2(new ISegment[] { new ArcSeg(new Point2(cx, cy), 2.5, R(0, 6), Math.Tau) }), "0", ContourKind.Hole, closedByTolerance: false));
        }

        return contours;
    }

    private sealed record Piece(Placement Placement, SKColor Color);

    private static (RenderScene Scene, List<List<Contour>> PerPlacement) BuildScene(
        IReadOnlyList<Piece> pieces, IReadOnlyList<Contour> source, PlacedContourCache? cache)
    {
        var all = new List<Contour>();
        var groups = new List<SceneFillGroup>();
        var per = new List<List<Contour>>();
        foreach (var piece in pieces)
        {
            List<Contour> placed;
            if (cache is not null)
            {
                placed = [.. cache.Get(piece.Placement, source)];
            }
            else
            {
                var transform = new PlacementTransform(piece.Placement);
                placed = [.. source.Select(transform.Apply)];
            }

            per.Add(placed);
            all.AddRange(placed);
            groups.Add(new SceneFillGroup(placed, piece.Color));
        }

        return (new RenderScene(all, []) { FillGroups = groups }, per);
    }

    private static byte[] Render(SceneRenderer renderer, RenderScene scene, Aabb view)
    {
        var camera = new Camera2D();
        camera.SetViewportSize(Width, Height);
        camera.ZoomExtents(view);
        using var bitmap = new SKBitmap(Width, Height);
        using (var canvas = new SKCanvas(bitmap))
        {
            renderer.Draw(canvas, camera, scene, -1, null);
        }

        return bitmap.GetPixelSpan().ToArray();
    }

    private static void ShouldBeIdentical(byte[] actual, byte[] expected, string what)
    {
        actual.Length.ShouldBe(expected.Length);
        var different = 0;
        for (var i = 0; i < actual.Length; i += 4)
        {
            if (actual[i] != expected[i] || actual[i + 1] != expected[i + 1] || actual[i + 2] != expected[i + 2] || actual[i + 3] != expected[i + 3])
            {
                different++;
            }
        }

        different.ShouldBe(0, $"{what}: {different} piksela se razlikuje");
    }

    private static readonly SKColor[] Colors =
    [
        new(0x40, 0x90, 0x40, 0x80), new(0x90, 0x40, 0x40, 0x80), new(0x40, 0x40, 0x90, 0x80), new(0x90, 0x90, 0x40, 0x80),
    ];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Drag_and_rotate_frames_render_identically_to_reference(bool decimateSubPixel)
    {
        var source = Source(21);
        var cache = new PlacedContourCache();
        using var optimizedRenderer = new SceneRenderer { DecimateSubPixel = decimateSubPixel };

        // tri komada iste geometrije se preklapaju (isti Id-evi kontura na više pozicija); četvrti se povlači
        var fixedPieces = new[]
        {
            new Piece(NewPlacement(0, MirrorMode.None, new Point2(0, 0)), Colors[0]),
            new Piece(NewPlacement(33.0, MirrorMode.None, new Point2(35, 10)), Colors[1]),
            new Piece(NewPlacement(0, MirrorMode.Horizontal, new Point2(-30, -25)), Colors[2]),
        };

        var dragged = NewPlacement(0, MirrorMode.None, new Point2(60, 40));
        var views = new[]
        {
            new Aabb(-120, -90, 120, 90), // sve
            new Aabb(-40, -30, 50, 40), // djelomično vidljive konture
        };

        var frames = 0;
        foreach (var (rotation, mirror) in new[] { (0.0, MirrorMode.None), (90.0, MirrorMode.None), (37.5, MirrorMode.None), (37.5, MirrorMode.Vertical), (-120.0, MirrorMode.Horizontal) })
        {
            for (var step = 0; step < 4; step++)
            {
                var moved = dragged with
                {
                    RotationDegrees = rotation,
                    Mirror = mirror,
                    Position = new Point2(60 - (step * 29.3), 40 - (step * 17.9)),
                };
                var pieces = fixedPieces.Append(new Piece(moved, Colors[3])).ToList();

                var optimized = BuildScene(pieces, source, cache).Scene;
                var reference = BuildScene(pieces, source, cache: null).Scene;
                using var referenceRenderer = new SceneRenderer { DecimateSubPixel = decimateSubPixel };

                foreach (var view in views)
                {
                    ShouldBeIdentical(
                        Render(optimizedRenderer, optimized, view),
                        Render(referenceRenderer, reference, view),
                        $"rot={rotation} mirror={mirror} korak={step} pogled={view}");
                    frames++;
                }

                cache.Prune();
            }
        }

        frames.ShouldBe(40);
    }

    private static readonly Guid PartId = Guid.NewGuid();
    private static readonly Guid SheetId = Guid.NewGuid();

    private static int _placementSeed;

    private static Placement NewPlacement(double rotation, MirrorMode mirror, Point2 position) => new()
    {
        Id = new Guid(Interlocked.Increment(ref _placementSeed), 0, 0, [0, 0, 0, 0, 0, 0, 0, 1]),
        PartId = PartId,
        SheetId = SheetId,
        RotationDegrees = rotation,
        Mirror = mirror,
        Position = position,
    };
}
