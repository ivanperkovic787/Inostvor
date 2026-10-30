using Inostvor.Core.Model.Geometry;
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering.Scene;
using Inostvor.Rendering.Skia;
using Inostvor.Rendering.Viewport;
using Shouldly;
using SkiaSharp;
using Xunit;

namespace Inostvor.Rendering.Tests;

/// <summary>
/// CAD boja po sloju: bijeli pravokutnik (sloj 0) ne smije dobiti crvenu boju susjedne fino tesselirane crvene elipse (sloj 1),
/// čiji se sub-pixel segmenti crtaju kao niz — olovka je zajednička, pa se boja ne smije "prelijevati" između kontura.
/// </summary>
public sealed class SceneRendererLayerColorTests
{
    private static Contour Rect(int id, double x, double y, double w, double h, string layer)
    {
        ISegment[] segments =
        [
            new LineSeg(new Point2(x, y), new Point2(x + w, y)),
            new LineSeg(new Point2(x + w, y), new Point2(x + w, y + h)),
            new LineSeg(new Point2(x + w, y + h), new Point2(x, y + h)),
            new LineSeg(new Point2(x, y + h), new Point2(x, y)),
        ];
        return new Contour(id, new Polyline2(segments), layer, ContourKind.Unclassified, closedByTolerance: false);
    }

    private static Contour Ring(int id, double cx, double cy, double r, int n, string layer)
    {
        var segments = new ISegment[n];
        for (var i = 0; i < n; i++)
        {
            var a0 = 2.0 * Math.PI * i / n;
            var a1 = 2.0 * Math.PI * (i + 1) / n;
            segments[i] = new LineSeg(
                new Point2(cx + (r * Math.Cos(a0)), cy + (r * Math.Sin(a0))),
                new Point2(cx + (r * Math.Cos(a1)), cy + (r * Math.Sin(a1))));
        }

        return new Contour(id, new Polyline2(segments), layer, ContourKind.Unclassified, closedByTolerance: false);
    }

    private static int RedPixelsAroundRect(int rectId, int ringId, int ringCount)
    {
        var rect = Rect(rectId, 0, 0, 20, 30, "0");
        var ring = Ring(ringId, 120, 15, 40, ringCount, "1");
        var scene = new RenderScene([rect, ring], [])
        {
            LayerColors = new Dictionary<string, uint> { ["0"] = 0xFFFFFF, ["1"] = 0xFF0000 },
        };

        var camera = new Camera2D();
        camera.SetViewportSize(600, 400);
        camera.ZoomExtents(scene.Bounds);
        using var bitmap = new SKBitmap(600, 400);
        using var canvas = new SKCanvas(bitmap);
        using var renderer = new SceneRenderer { DecimateSubPixel = true };
        renderer.Draw(canvas, camera, scene, -1, null);

        var a = camera.WorldToScreen(new Point2(0, 0));
        var b = camera.WorldToScreen(new Point2(20, 30));
        var minX = (int)Math.Min(a.X, b.X) - 3;
        var maxX = (int)Math.Max(a.X, b.X) + 3;
        var minY = (int)Math.Min(a.Y, b.Y) - 3;
        var maxY = (int)Math.Max(a.Y, b.Y) + 3;
        var red = 0;
        for (var y = Math.Max(0, minY); y <= Math.Min(399, maxY); y++)
        {
            for (var x = Math.Max(0, minX); x <= Math.Min(599, maxX); x++)
            {
                var c = bitmap.GetPixel(x, y);
                if (c.Red > 150 && c.Green < 90 && c.Blue < 90)
                {
                    red++;
                }
            }
        }

        return red;
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    [InlineData(7, 8)]
    public void BijeliPravokutnik_NemaCrvenihPiksela_UzFinoTesseliranuCrvenuKonturu(int rectId, int ringId)
        => RedPixelsAroundRect(rectId, ringId, 6000).ShouldBe(0);
}
