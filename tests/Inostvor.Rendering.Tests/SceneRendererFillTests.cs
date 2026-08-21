using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Geometry.Contours;
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering.Scene;
using Inostvor.Rendering.Skia;
using Inostvor.Rendering.Viewport;
using Shouldly;
using SkiaSharp;
using Xunit;

namespace Inostvor.Rendering.Tests;

/// <summary>
/// ADR-016: sirovi dio se prikazuje kao ISPUNJENA zatvorena kontura s izrezanim rupama (even-odd).
/// Pixel-test: interijer vanjske konture je ispunjen, središte rupe ostaje prozirno (pozadina).
/// </summary>
public sealed class SceneRendererFillTests
{
    private static RenderScene SquareWithHole()
    {
        static LineSeg[] Square(double x, double y, double s) =>
        [
            new(new Point2(x, y), new Point2(x + s, y)),
            new(new Point2(x + s, y), new Point2(x + s, y + s)),
            new(new Point2(x + s, y + s), new Point2(x, y + s)),
            new(new Point2(x, y + s), new Point2(x, y)),
        ];

        var entities = new[]
        {
            new ImportedEntity(Square(0, 0, 100), "0", "TEST", null),
            new ImportedEntity(Square(30, 30, 40), "0", "TEST", null),
        };
        var contours = new ContourClassifier().Classify(
            new ContourBuilder().Build(entities, ContourBuildSettings.Default).Contours);
        return new RenderScene(contours, []);
    }

    [Fact]
    public void Fill_VanjskaIspunjena_RupaProzirna()
    {
        var scene = SquareWithHole();
        var camera = new Camera2D();
        camera.SetViewportSize(200, 200);
        camera.ZoomExtents(scene.Bounds);

        using var bitmap = new SKBitmap(200, 200);
        using (var canvas = new SKCanvas(bitmap))
        using (var renderer = new SceneRenderer())
        {
            renderer.Draw(canvas, camera, scene, -1, null);
        }

        // Interijer (unutar vanjske, izvan rupe) → ispunjeno (zeleni kanal osjetno iznad pozadine 0x1E).
        Sample(bitmap, camera, new Point2(10, 50)).Green.ShouldBeGreaterThan((byte)0x30);
        // Središte rupe → prozirno (pozadina).
        Sample(bitmap, camera, new Point2(50, 50)).Green.ShouldBeLessThan((byte)0x28);
    }

    private static SKColor Sample(SKBitmap bitmap, Camera2D camera, Point2 world)
    {
        var s = camera.WorldToScreen(world);
        return bitmap.GetPixel((int)s.X, (int)s.Y);
    }
}
