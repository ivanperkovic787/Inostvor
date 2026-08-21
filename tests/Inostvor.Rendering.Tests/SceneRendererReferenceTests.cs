using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Geometry.Contours;
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering;
using Inostvor.Rendering.Scene;
using Inostvor.Rendering.Skia;
using Inostvor.Rendering.Viewport;
using Shouldly;
using SkiaSharp;
using Xunit;

namespace Inostvor.Rendering.Tests;

/// <summary>
/// ADR-020: viewport referenca (footprint + origin križ + dimenzije). Origin (0,0) križ se crta u
/// svjetskoj nuli; prazna scena nema referencu.
/// </summary>
public sealed class SceneRendererReferenceTests
{
    private static RenderScene Square()
    {
        static LineSeg L(double x1, double y1, double x2, double y2) => new(new Point2(x1, y1), new Point2(x2, y2));
        var entities = new[]
        {
            new ImportedEntity([L(0, 0, 100, 0), L(100, 0, 100, 100), L(100, 100, 0, 100), L(0, 100, 0, 0)], "0", "TEST", null),
        };
        var contours = new ContourClassifier().Classify(
            new ContourBuilder().Build(entities, ContourBuildSettings.Default).Contours);
        return new RenderScene(contours, []);
    }

    [Fact]
    public void DrawReference_CrtaOriginKriz_UNuli()
    {
        var scene = Square();
        var camera = new Camera2D();
        camera.SetViewportSize(200, 200);
        camera.ZoomExtents(scene.Bounds);

        using var bitmap = new SKBitmap(200, 200);
        using (var canvas = new SKCanvas(bitmap))
        using (var renderer = new SceneRenderer())
        {
            renderer.Draw(canvas, camera, scene, -1, null);
            renderer.DrawReference(canvas, camera, scene);
        }

        var origin = camera.WorldToScreen(new Point2(0, 0));
        var pixel = bitmap.GetPixel((int)origin.X, (int)origin.Y);
        pixel.Red.ShouldBeGreaterThan(pixel.Green); // origin oznaka je crvenkasta (X+), ne teal geometrija
    }

    [Fact]
    public void ReferenceSloj_Iskljucen_NeCrtaReferencu()
    {
        // ADR-023: ista scena, ali Reference sloj isključen → origin oznaka se ne crta.
        var scene = Square();
        var camera = new Camera2D();
        camera.SetViewportSize(200, 200);
        camera.ZoomExtents(scene.Bounds);

        using var bitmap = new SKBitmap(200, 200);
        using (var canvas = new SKCanvas(bitmap))
        using (var renderer = new SceneRenderer())
        {
            renderer.Layers = ViewportLayers.Fill | ViewportLayers.Geometry | ViewportLayers.Toolpath
                | ViewportLayers.Leads | ViewportLayers.Markers | ViewportLayers.Selection; // bez Reference
            renderer.Draw(canvas, camera, scene, -1, null);
            renderer.DrawReference(canvas, camera, scene);
        }

        var origin = camera.WorldToScreen(new Point2(0, 0));
        var pixel = bitmap.GetPixel((int)origin.X, (int)origin.Y);
        pixel.Red.ShouldBeLessThanOrEqualTo(pixel.Green); // nema crvenkaste origin oznake
    }

    [Fact]
    public void FillSloj_Iskljucen_NemaIspune()
    {
        // ADR-023: Geometry ostaje, ali Fill isključen → sredina kvadrata je pozadina (bez teal ispune).
        var scene = Square();
        var camera = new Camera2D();
        camera.SetViewportSize(200, 200);
        camera.ZoomExtents(scene.Bounds);

        var background = new SKColor(0x1E, 0x1E, 0x1E);
        using var bitmap = new SKBitmap(200, 200);
        using (var canvas = new SKCanvas(bitmap))
        using (var renderer = new SceneRenderer())
        {
            renderer.Layers = ViewportLayers.Geometry | ViewportLayers.Toolpath | ViewportLayers.Leads
                | ViewportLayers.Markers | ViewportLayers.Reference | ViewportLayers.Selection; // bez Fill
            renderer.Draw(canvas, camera, scene, -1, null);
        }

        var center = camera.WorldToScreen(new Point2(50, 50));
        bitmap.GetPixel((int)center.X, (int)center.Y).ShouldBe(background); // nema poluprozirne ispune
    }

    private static ToolpathProgram ToolpathWithPierceAt(Point2 pierce)
    {
        var seq = new CutSequence(
            0, pierce,
            [new CutMove(new LineSeg(new Point2(10, 50), new Point2(90, 50)), MoveKind.Cut, 1000.0)]);
        return new ToolpathProgram([seq], [], TechnologySettings.Default, new ToolpathStatistics(0, 0, 0, 0, 0, 1));
    }

    [Fact]
    public void MarkersSloj_CrtaPierceMarker()
    {
        // ADR-023 Faza B: marker probijanja (narančast) na PiercePoint — projekcija ToolpathProgram-a.
        var scene = Square();
        var camera = new Camera2D();
        camera.SetViewportSize(200, 200);
        camera.ZoomExtents(scene.Bounds);
        var pierce = new Point2(50, 20);

        using var bitmap = new SKBitmap(200, 200);
        using (var canvas = new SKCanvas(bitmap))
        using (var renderer = new SceneRenderer())
        {
            renderer.Draw(canvas, camera, scene, -1, null, ToolpathWithPierceAt(pierce));
        }

        var p = camera.WorldToScreen(pierce);
        var pixel = bitmap.GetPixel((int)p.X, (int)p.Y);
        pixel.Red.ShouldBeGreaterThan(pixel.Blue); // narančasti pierce marker (R > B)
    }

    [Fact]
    public void MarkersSloj_Iskljucen_NemaPiercea()
    {
        var scene = Square();
        var camera = new Camera2D();
        camera.SetViewportSize(200, 200);
        camera.ZoomExtents(scene.Bounds);
        var pierce = new Point2(50, 20);

        using var bitmap = new SKBitmap(200, 200);
        using (var canvas = new SKCanvas(bitmap))
        using (var renderer = new SceneRenderer())
        {
            renderer.Layers = ViewportLayers.Fill | ViewportLayers.Geometry | ViewportLayers.Toolpath
                | ViewportLayers.Leads | ViewportLayers.Reference | ViewportLayers.Selection; // bez Markers
            renderer.Draw(canvas, camera, scene, -1, null, ToolpathWithPierceAt(pierce));
        }

        var p = camera.WorldToScreen(pierce);
        var pixel = bitmap.GetPixel((int)p.X, (int)p.Y);
        pixel.Red.ShouldBeLessThanOrEqualTo(pixel.Green); // bez pierce markera — ostaje teal ispuna/pozadina
    }

    [Fact]
    public void DrawReference_PraznaScena_NeCrtaNista()
    {
        var background = new SKColor(0x1E, 0x1E, 0x1E);
        var camera = new Camera2D();
        camera.SetViewportSize(64, 64);

        using var bitmap = new SKBitmap(64, 64);
        using (var canvas = new SKCanvas(bitmap))
        using (var renderer = new SceneRenderer())
        {
            canvas.Clear(background);
            renderer.DrawReference(canvas, camera, RenderScene.Empty);
        }

        bitmap.GetPixel(32, 32).ShouldBe(background);
    }
}
