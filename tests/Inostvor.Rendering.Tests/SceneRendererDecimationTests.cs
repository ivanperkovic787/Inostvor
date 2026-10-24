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
/// Izrez 7c: <see cref="SceneRenderer.DecimateSubPixel"/> — zadano iskljuceno (crtanje nepromijenjeno), a ukljuceno
/// prorjedjuje SAMO uzastopne sub-pixel segmente iste Unclassified konture.
/// </summary>
public sealed class SceneRendererDecimationTests
{
    private const byte Background = 0x1E;

    private static LineSeg[] Circle(double cx, double cy, double r, int n)
    {
        var pts = new Point2[n];
        for (var i = 0; i < n; i++)
        {
            var a = 2.0 * Math.PI * i / n;
            pts[i] = new Point2(cx + (r * Math.Cos(a)), cy + (r * Math.Sin(a)));
        }

        var segs = new LineSeg[n];
        for (var i = 0; i < n; i++)
        {
            segs[i] = new LineSeg(pts[i], pts[(i + 1) % n]);
        }

        return segs;
    }

    private static LineSeg[] Square(double x, double y, double s) =>
    [
        new(new Point2(x, y), new Point2(x + s, y)),
        new(new Point2(x + s, y), new Point2(x + s, y + s)),
        new(new Point2(x + s, y + s), new Point2(x, y + s)),
        new(new Point2(x, y + s), new Point2(x, y)),
    ];

    private static IReadOnlyList<Contour> Build(bool classify, params LineSeg[][] shapes)
    {
        var entities = shapes.Select(s => new ImportedEntity(s, "0", "TEST", null)).ToArray();
        var contours = new ContourBuilder().Build(entities, ContourBuildSettings.Default).Contours;
        return classify ? new ContourClassifier().Classify(contours) : contours;
    }

    private static (SKBitmap Bitmap, int Primitives, int Drawn) Render(RenderScene scene, bool? decimate, int size = 200)
    {
        var camera = new Camera2D();
        camera.SetViewportSize(size, size);
        camera.ZoomExtents(scene.Bounds);
        var bitmap = new SKBitmap(size, size);
        using var canvas = new SKCanvas(bitmap);
        using var renderer = new SceneRenderer();
        if (decimate is { } d)
        {
            renderer.DecimateSubPixel = d;
        }

        renderer.Draw(canvas, camera, scene, -1, null);
        return (bitmap, renderer.LastPrimitiveCount, renderer.LastDrawnCount);
    }

    private static bool Same(SKBitmap a, SKBitmap b)
    {
        for (var y = 0; y < a.Height; y++)
        {
            for (var x = 0; x < a.Width; x++)
            {
                if (a.GetPixel(x, y) != b.GetPixel(x, y))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Najveca razlika po kanalu izmedju dvije slike (redoslijed crtanja AA rubova moze dati +-1..2 na spoju linija).</summary>
    private static int MaxDiff(SKBitmap a, SKBitmap b)
    {
        var max = 0;
        for (var y = 0; y < a.Height; y++)
        {
            for (var x = 0; x < a.Width; x++)
            {
                var p = a.GetPixel(x, y);
                var q = b.GetPixel(x, y);
                max = Math.Max(max, Math.Max(Math.Abs(p.Red - q.Red), Math.Max(Math.Abs(p.Green - q.Green), Math.Abs(p.Blue - q.Blue))));
            }
        }

        return max;
    }

    private static int Inked(SKBitmap bitmap)
    {
        var n = 0;
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                var c = bitmap.GetPixel(x, y);
                if (Math.Abs(c.Red - Background) > 24 || Math.Abs(c.Green - Background) > 24 || Math.Abs(c.Blue - Background) > 24)
                {
                    n++;
                }
            }
        }

        return n;
    }

    [Fact]
    public void Zadano_JeIskljuceno()
    {
        using var renderer = new SceneRenderer();
        renderer.DecimateSubPixel.ShouldBeFalse();
    }

    [Fact]
    public void Iskljuceno_CrtaSvakiSegment_IIdenticnoJeEksplicitnomFalse()
    {
        var scene = new RenderScene(Build(false, Circle(0, 0, 10, 2000)), []);
        var (a, primA, drawnA) = Render(scene, null);
        var (b, primB, _) = Render(scene, false);
        using (a)
        using (b)
        {
            primA.ShouldBe(2000);
            primB.ShouldBe(2000);
            drawnA.ShouldBe(2000);
            Same(a, b).ShouldBeTrue();
        }
    }

    [Fact]
    public void Ukljuceno_SmanjujeBrojPrimitiva_AKonturaOstajeVidljiva()
    {
        var scene = new RenderScene(Build(false, Circle(0, 0, 10, 2000)), []);
        var (off, primOff, _) = Render(scene, false);
        var (on, primOn, drawnOn) = Render(scene, true);
        using (off)
        using (on)
        {
            primOff.ShouldBe(2000);
            primOn.ShouldBeLessThan(primOff / 2);
            primOn.ShouldBeGreaterThan(50);
            drawnOn.ShouldBe(2000); // brojac segmenata se ne mijenja

            var inkOff = Inked(off);
            var inkOn = Inked(on);
            inkOn.ShouldBeGreaterThan((int)(inkOff * 0.8));
            inkOn.ShouldBeLessThan((int)(inkOff * 1.25));
        }
    }

    [Fact]
    public void Ukljuceno_KruznicaOstajeZatvorena_NaSvimKutovima()
    {
        var scene = new RenderScene(Build(false, Circle(0, 0, 10, 2000)), []);
        var camera = new Camera2D();
        camera.SetViewportSize(200, 200);
        camera.ZoomExtents(scene.Bounds);
        var (on, _, _) = Render(scene, true);
        using (on)
        {
            for (var deg = 0; deg < 360; deg += 5)
            {
                var a = deg * Math.PI / 180.0;
                var p = camera.WorldToScreen(new Point2(10 * Math.Cos(a), 10 * Math.Sin(a)));
                var found = false;
                for (var dx = -1; dx <= 1 && !found; dx++)
                {
                    for (var dy = -1; dy <= 1 && !found; dy++)
                    {
                        var c = on.GetPixel((int)p.X + dx, (int)p.Y + dy);
                        found = Math.Abs(c.Red - Background) > 24 || Math.Abs(c.Green - Background) > 24;
                    }
                }

                found.ShouldBeTrue($"nema ispisa na kutu {deg} stupnjeva");
            }
        }
    }

    [Fact]
    public void Ukljuceno_NeSpajaSusjedneKonture()
    {
        // Dvije guste kruznice, odvojene razmakom; u razmaku izmedju njih NE smije biti ispisa.
        var scene = new RenderScene(Build(false, Circle(0, 0, 4, 1200), Circle(30, 0, 4, 1200)), []);
        var camera = new Camera2D();
        camera.SetViewportSize(400, 100);
        camera.ZoomExtents(scene.Bounds);
        var bitmap = new SKBitmap(400, 100);
        using (bitmap)
        using (var canvas = new SKCanvas(bitmap))
        using (var renderer = new SceneRenderer { DecimateSubPixel = true })
        {
            renderer.Draw(canvas, camera, scene, -1, null);

            var gap = camera.WorldToScreen(new Point2(15, 0));
            for (var dx = -3; dx <= 3; dx++)
            {
                var c = bitmap.GetPixel((int)gap.X + dx, (int)gap.Y);
                c.Red.ShouldBe(Background);
            }

            var left = camera.WorldToScreen(new Point2(4, 0));
            var right = camera.WorldToScreen(new Point2(26, 0));
            Inked(bitmap).ShouldBeGreaterThan(200);
            bitmap.GetPixel((int)left.X, (int)left.Y).Red.ShouldNotBe(Background);
            bitmap.GetPixel((int)right.X, (int)right.Y).Red.ShouldNotBe(Background);
        }
    }

    [Fact]
    public void Ukljuceno_GrubiSegmenti_SuIdenticniKaoIskljuceno()
    {
        // Nijedan segment nije sub-pixel: prorjedjivanje nema sto prorijediti, rezultat mora biti isti.
        var scene = new RenderScene(Build(false, Square(0, 0, 100)), []);
        var (off, primOff, _) = Render(scene, false);
        var (on, primOn, _) = Render(scene, true);
        using (off)
        using (on)
        {
            primOn.ShouldBe(primOff);
            Same(off, on).ShouldBeTrue();
        }
    }

    [Fact]
    public void Ukljuceno_KlasificiraneKonture_ostajuNepromijenjene()
    {
        // Outer/Hole se i dalje sub-pixel CULL-aju na stari nacin; zastavica se ne smije odraziti na njih.
        var scene = new RenderScene(Build(true, Square(0, 0, 100), Circle(50, 50, 20, 1500)), []);
        var (off, primOff, drawnOff) = Render(scene, false);
        var (on, primOn, drawnOn) = Render(scene, true);
        using (off)
        using (on)
        {
            primOn.ShouldBe(primOff);
            drawnOn.ShouldBe(drawnOff);
            MaxDiff(off, on).ShouldBeLessThanOrEqualTo(4); // isti primitivi; ukljuceno crta sortirano, pa AA spojevi mogu odstupiti za koji stupanj
        }
    }
}
