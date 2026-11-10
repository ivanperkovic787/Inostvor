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
/// Ravni cache koordinata po konturi + grupirano sortiranje: skup i broj crtanih segmenata, geometrija i izgled moraju biti
/// jednaki kao bez cachea, a cache se ne smije "ukočiti" nakon promjene geometrije, sloja ili pomaka kamere.
/// </summary>
public sealed class SceneRendererFlatCacheTests
{
    private const int Size = 300;

    private static Contour Ring(int id, double cx, double cy, double r, int n, string layer = "0")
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

    private static Camera2D Fit(RenderScene scene)
    {
        var camera = new Camera2D();
        camera.SetViewportSize(Size, Size);
        camera.ZoomExtents(scene.Bounds);
        return camera;
    }

    private static (SKBitmap Bitmap, int Visible, int Drawn, int Primitives) Draw(SceneRenderer renderer, Camera2D camera, RenderScene scene)
    {
        var bitmap = new SKBitmap(Size, Size);
        using var canvas = new SKCanvas(bitmap);
        renderer.Draw(canvas, camera, scene, -1, null);
        return (bitmap, renderer.LastVisibleCount, renderer.LastDrawnCount, renderer.LastPrimitiveCount);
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

    [Fact]
    public void KontureIstogEntiteta_SviSegmentiSuVidljiviINacrtani_BezIzostavljanja()
    {
        // Dijelovi jednog INSERT-a dijele Id: 3 gusta prstena s Id 7 + jedan s Id 8.
        var scene = new RenderScene([Ring(7, 0, 0, 10, 4000), Ring(7, 30, 0, 10, 4000), Ring(7, 60, 0, 10, 4000), Ring(8, 30, 30, 10, 4000)], []);
        using var renderer = new SceneRenderer { DecimateSubPixel = true };
        var (bitmap, visible, drawn, _) = Draw(renderer, Fit(scene), scene);
        using (bitmap)
        {
            scene.SegmentCount.ShouldBe(16000);
            visible.ShouldBe(16000);
            drawn.ShouldBe(16000);
        }
    }

    [Fact]
    public void KonturaSIstimIdom_DajeIsteNizoveKaoSRazlicitimIdom()
    {
        // Prije: jednaki ključevi (Id, indeks) su isprepleli konture pa se svaki segment crtao zasebno. Sada broj primitiva ne ovisi o Id-u.
        var shared = new RenderScene([Ring(7, 0, 0, 10, 4000), Ring(7, 30, 0, 10, 4000)], []);
        var distinct = new RenderScene([Ring(1, 0, 0, 10, 4000), Ring(2, 30, 0, 10, 4000)], []);
        using var rendererA = new SceneRenderer { DecimateSubPixel = true };
        using var rendererB = new SceneRenderer { DecimateSubPixel = true };
        var (a, _, drawnA, primA) = Draw(rendererA, Fit(shared), shared);
        var (b, _, drawnB, primB) = Draw(rendererB, Fit(distinct), distinct);
        using (a)
        using (b)
        {
            drawnA.ShouldBe(8000);
            drawnB.ShouldBe(8000);
            primA.ShouldBe(primB);
            primA.ShouldBe(8000); // nijedna tocka se ne izostavlja: primitiva koliko i segmenata
        }
    }

    [Fact]
    public void PanIZoom_PonovnoKoristenjeCachea_DajeIstuSlikuKaoSvjezRenderer()
    {
        var scene = new RenderScene([Ring(1, 0, 0, 10, 3000), Ring(1, 25, 5, 8, 3000), Ring(2, -20, 0, 6, 3000)], []);
        using var reused = new SceneRenderer { DecimateSubPixel = true };
        var cameras = new List<Camera2D>();
        var fit = Fit(scene);
        cameras.Add(fit);
        var zoomed = Fit(scene);
        zoomed.ZoomAt(new Point2(Size / 2.0, Size / 2.0), 3.0);
        cameras.Add(zoomed);
        var panned = Fit(scene);
        panned.PanScreen(40, -25);
        cameras.Add(panned);
        cameras.Add(fit);

        foreach (var camera in cameras)
        {
            using var fresh = new SceneRenderer { DecimateSubPixel = true };
            var (r, visR, drawnR, primR) = Draw(reused, camera, scene);
            var (f, visF, drawnF, primF) = Draw(fresh, camera, scene);
            using (r)
            using (f)
            {
                visR.ShouldBe(visF);
                drawnR.ShouldBe(drawnF);
                primR.ShouldBe(primF);
                drawnR.ShouldBe(visR); // Unclassified: ništa se ne izostavlja
                Same(r, f).ShouldBeTrue();
            }
        }
    }

    [Fact]
    public void PromjenaGeometrije_NovaKontura_NemaZastarjelogCachea()
    {
        var before = Ring(1, 0, 0, 10, 3000);
        var after = Ring(1, 3, 0, 10, 3000); // isti Id, pomaknuta geometrija (npr. MOVE / undo / redo daju novu konturu)
        var both = new RenderScene([before, after], []);
        var camera = Fit(both);
        var sceneBefore = new RenderScene([before], []);
        var sceneAfter = new RenderScene([after], []);

        using var reused = new SceneRenderer { DecimateSubPixel = true };
        var (a, _, _, _) = Draw(reused, camera, sceneBefore);
        var (b, _, _, _) = Draw(reused, camera, sceneAfter);
        using var fresh = new SceneRenderer { DecimateSubPixel = true };
        var (expected, _, _, _) = Draw(fresh, camera, sceneAfter);
        using (a)
        using (b)
        using (expected)
        {
            Same(b, expected).ShouldBeTrue();
            Same(a, b).ShouldBeFalse();

            // Undo: vraćanje STARE konture opet daje staru sliku.
            var (undone, _, _, _) = Draw(reused, camera, sceneBefore);
            using (undone)
            {
                Same(undone, a).ShouldBeTrue();
            }
        }
    }

    [Fact]
    public void PromjenaSloja_BojaIzScene_NeIzCachea()
    {
        var contour = Ring(1, 0, 0, 10, 3000, "A");
        var white = new RenderScene([contour], []) { LayerColors = new Dictionary<string, uint> { ["A"] = 0xFFFFFF } };
        var red = new RenderScene([contour], []) { LayerColors = new Dictionary<string, uint> { ["A"] = 0xFF0000 } };
        var camera = Fit(white);
        using var renderer = new SceneRenderer { DecimateSubPixel = true };
        var (w, _, _, _) = Draw(renderer, camera, white);
        var (r, _, _, _) = Draw(renderer, camera, red);
        using (w)
        using (r)
        {
            var redPixels = 0;
            var bluePixels = 0;
            for (var y = 0; y < Size; y++)
            {
                for (var x = 0; x < Size; x++)
                {
                    var c = r.GetPixel(x, y);
                    if (c.Red > 150 && c.Green < 90 && c.Blue < 90)
                    {
                        redPixels++;
                    }

                    var c2 = w.GetPixel(x, y);
                    if (c2.Red > 150 && c2.Green > 150 && c2.Blue > 150)
                    {
                        bluePixels++; // bijeli
                    }
                }
            }

            redPixels.ShouldBeGreaterThan(100);
            bluePixels.ShouldBeGreaterThan(100);
            Same(w, r).ShouldBeFalse();
        }
    }

    [Fact]
    public void PreklapanjeKontura_IstiId_RazliciteBoje_RedoslijedISlikaStabilni()
    {
        // Dijelovi istog entiteta (isti Id), preklopljeni, razlicitih boja po sloju: slika mora biti ista u oba nacina
        // crtanja i ponovljiva, a svi segmenti nacrtani tocno jednom.
        var a = Ring(5, 0, 0, 10, 3000, "A");
        var b = Ring(5, 4, 0, 10, 3000, "B");
        var scene = new RenderScene([a, b], [])
        {
            LayerColors = new Dictionary<string, uint> { ["A"] = 0xFF0000, ["B"] = 0x00FF00 },
        };
        var camera = Fit(scene);
        using var fast = new SceneRenderer { DecimateSubPixel = true };
        using var plain = new SceneRenderer();
        var (f1, _, drawnF, primF) = Draw(fast, camera, scene);
        var (f2, _, _, _) = Draw(fast, camera, scene);
        var (p, _, drawnP, primP) = Draw(plain, camera, scene);
        using (f1)
        using (f2)
        using (p)
        {
            drawnF.ShouldBe(6000);
            drawnP.ShouldBe(6000);
            primF.ShouldBe(primP);
            Same(f1, f2).ShouldBeTrue();
            var max = 0;
            for (var y = 0; y < Size; y++)
            {
                for (var x = 0; x < Size; x++)
                {
                    var c = f1.GetPixel(x, y);
                    var d = p.GetPixel(x, y);
                    max = Math.Max(max, Math.Max(Math.Abs(c.Red - d.Red), Math.Max(Math.Abs(c.Green - d.Green), Math.Abs(c.Blue - d.Blue))));
                }
            }

            max.ShouldBeLessThanOrEqualTo(8);
        }
    }

    [Fact]
    public void SaIskljucenimDecimiranjem_SlikaIBrojeviSuNepromijenjeni()
    {
        var scene = new RenderScene([Ring(7, 0, 0, 10, 1500), Ring(7, 30, 0, 10, 1500)], []);
        using var plain = new SceneRenderer();
        var (a, visible, drawn, primitives) = Draw(plain, Fit(scene), scene);
        using (a)
        {
            visible.ShouldBe(3000);
            drawn.ShouldBe(3000);
            primitives.ShouldBe(3000); // bez prorjeđivanja svaki segment je jedan primitiv
        }
    }
}
