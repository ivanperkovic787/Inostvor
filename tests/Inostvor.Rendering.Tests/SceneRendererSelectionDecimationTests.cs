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
/// Izrez 7d: s ukljucenim <see cref="SceneRenderer.DecimateSubPixel"/> odabrane konture crta SAMO overlay odabira
/// (prorijedjeno), a prvi prolaz ih preskace. Iskljuceno = ponasanje kao prije.
/// </summary>
public sealed class SceneRendererSelectionDecimationTests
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

    private static IReadOnlyList<Contour> Build(params LineSeg[][] shapes)
    {
        var entities = shapes.Select(s => new ImportedEntity(s, "0", "TEST", null)).ToArray();
        return new ContourBuilder().Build(entities, ContourBuildSettings.Default).Contours;
    }

    private sealed record Frame(SKBitmap Bitmap, Camera2D Camera, int Primitives, int Drawn) : IDisposable
    {
        public void Dispose() => Bitmap.Dispose();
    }

    private static Frame Render(
        RenderScene scene, bool decimate, ViewportLayers? layers = null, int width = 200, int height = 200)
    {
        var camera = new Camera2D();
        camera.SetViewportSize(width, height);
        camera.ZoomExtents(scene.Bounds);
        var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        using var renderer = new SceneRenderer { DecimateSubPixel = decimate };
        if (layers is { } l)
        {
            renderer.Layers = l;
        }

        renderer.Draw(canvas, camera, scene, -1, null);
        return new Frame(bitmap, camera, renderer.LastPrimitiveCount, renderer.LastDrawnCount);
    }

    /// <summary>
    /// "Zuckasto": isticanje je zuto (255,215,0), a sve ostalo je sivo (R=G=B) ili podloga. Crtanje stotina sub-pixel tetiva
    /// s djelomicnim AA pokrivanjem daje piksel koji nije savrseno neproziran, pa se trazi dominacija zute, ne tocna boja.
    /// </summary>
    private static bool IsHighlight(SKColor c) => c.Red - c.Blue > 80 && c.Green - c.Blue > 60;

    /// <summary>Neprozirno isticanje (jedan niz/putanja preko cijele sirine): tocna boja isticanja.</summary>
    private static bool IsOpaqueHighlight(SKColor c) => c.Red > 230 && c.Green > 190 && c.Blue < 60;

    private static bool IsInk(SKColor c) =>
        Math.Abs(c.Red - Background) > 24 || Math.Abs(c.Green - Background) > 24 || Math.Abs(c.Blue - Background) > 24;

    /// <summary>Ima li oko tocke (+-2 px) piksel koji zadovoljava uvjet.</summary>
    private static bool Near(Frame f, Point2 world, Func<SKColor, bool> predicate)
    {
        var p = f.Camera.WorldToScreen(world);
        for (var dx = -2; dx <= 2; dx++)
        {
            for (var dy = -2; dy <= 2; dy++)
            {
                if (predicate(f.Bitmap.GetPixel((int)p.X + dx, (int)p.Y + dy)))
                {
                    return true;
                }
            }
        }

        return false;
    }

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

    [Fact]
    public void Iskljuceno_OdabirSeCrtaDvaput_KaoPrije()
    {
        var contours = Build(Circle(0, 0, 10, 2000));
        var scene = new RenderScene(contours, []).WithSelection([contours[0].Id], null);
        using var f = Render(scene, decimate: false);

        f.Primitives.ShouldBe(4000); // 2000 u prvom prolazu + 2000 u overlayu odabira
        f.Drawn.ShouldBe(2000);
        Near(f, new Point2(10, 0), IsHighlight).ShouldBeTrue();
    }

    [Fact]
    public void Ukljuceno_OdabranaKonturaSeCrtaJednom_IProrijedjena_IsticanjeVidljivo()
    {
        var contours = Build(Circle(0, 0, 10, 2000));
        var scene = new RenderScene(contours, []).WithSelection([contours[0].Id], null);
        using var off = Render(scene, decimate: false);
        using var on = Render(scene, decimate: true);

        on.Drawn.ShouldBe(off.Drawn); // brojac segmenata se ne mijenja
        on.Primitives.ShouldBe(off.Primitives / 2); // ne dvaput; svaki segment tocno jednom (bez prorjedjivanja)

        for (var deg = 0; deg < 360; deg += 10)
        {
            var a = deg * Math.PI / 180.0;
            Near(on, new Point2(10 * Math.Cos(a), 10 * Math.Sin(a)), IsHighlight).ShouldBeTrue($"nema isticanja na {deg} stupnjeva");
        }
    }

    [Fact]
    public void Ukljuceno_NeodabranaKonturaOstajeSiva_OdabranaZuta()
    {
        var contours = Build(Circle(0, 0, 4, 1500), Circle(30, 0, 4, 1500));
        var selectedId = contours.First(c => c.Bounds.Center.X < 15).Id;
        var scene = new RenderScene(contours, []).WithSelection([selectedId], null);
        using var f = Render(scene, decimate: true, width: 400, height: 100);

        Near(f, new Point2(4, 0), IsHighlight).ShouldBeTrue();      // odabrana (lijeva)
        Near(f, new Point2(34, 0), c => IsInk(c) && !IsHighlight(c)).ShouldBeTrue(); // neodabrana (desna)

        // razmak izmedju kontura ostaje prazan (konture se ne spajaju)
        var gap = f.Camera.WorldToScreen(new Point2(17, 0));
        for (var dx = -3; dx <= 3; dx++)
        {
            f.Bitmap.GetPixel((int)gap.X + dx, (int)gap.Y).Red.ShouldBe(Background);
        }
    }

    [Fact]
    public void Ukljuceno_ZajednickoSjeciste_OdabranoOstajeIznadNeodabranog()
    {
        // Dvije kruznice koje se sijeku u (5, +-8.66). A je odabrana, B nije; u sjecistu mora pobijediti isticanje.
        var contours = Build(Circle(0, 0, 10, 2000), Circle(10, 0, 10, 2000));
        var a = contours.First(c => c.Bounds.Center.X < 5);
        var scene = new RenderScene(contours, []).WithSelection([a.Id], null);
        using var f = Render(scene, decimate: true, width: 300, height: 300);

        var p = f.Camera.WorldToScreen(new Point2(5, Math.Sqrt(75)));
        // Segmenti se crtaju egzaktno (tanke AA linije), pa piksel sjecista nije nuzno potpuno pokriven: trazi se zuta dominacija.
        var c = f.Bitmap.GetPixel((int)p.X, (int)p.Y);
        IsHighlight(c).ShouldBeTrue($"u sjecistu je {c}");
    }

    [Fact]
    public void Ukljuceno_GrubiSegmentiOdabrani_IsteSlikeKaoIskljuceno()
    {
        var contours = Build(Square(0, 0, 100));
        var scene = new RenderScene(contours, []).WithSelection([contours[0].Id], null);
        using var off = Render(scene, decimate: false);
        using var on = Render(scene, decimate: true);

        off.Primitives.ShouldBe(8);          // prvi prolaz (4) + overlay (4)
        on.Primitives.ShouldBe(4);           // samo overlay: odabrano se vise ne crta dvaput
        on.Drawn.ShouldBe(off.Drawn);
        MaxDiff(off.Bitmap, on.Bitmap).ShouldBeLessThanOrEqualTo(16); // nema sive linije ispod zute; AA rubovi
    }

    [Fact]
    public void Ukljuceno_BezSlojaSelection_GeometrijaSeNePreskace()
    {
        // Overlay se ne crta bez sloja Selection, pa prvi prolaz NE smije preskociti odabrane konture.
        var contours = Build(Circle(0, 0, 10, 2000));
        var scene = new RenderScene(contours, []).WithSelection([contours[0].Id], null);
        using var f = Render(scene, decimate: true, layers: ViewportLayers.Geometry);

        f.Primitives.ShouldBe(2000);
        Near(f, new Point2(10, 0), c => IsInk(c) && !IsHighlight(c)).ShouldBeTrue();
    }

    [Fact]
    public void Ukljuceno_SamoSlojSelection_CrtaOdabrano()
    {
        var contours = Build(Circle(0, 0, 10, 2000));
        var scene = new RenderScene(contours, []).WithSelection([contours[0].Id], null);
        using var f = Render(scene, decimate: true, layers: ViewportLayers.Selection);

        f.Primitives.ShouldBe(2000);
        Near(f, new Point2(10, 0), IsHighlight).ShouldBeTrue();
    }

    [Fact]
    public void Ukljuceno_BezOdabira_IstoKao7c()
    {
        var contours = Build(Circle(0, 0, 10, 2000));
        var scene = new RenderScene(contours, []);
        using var f = Render(scene, decimate: true);

        f.Drawn.ShouldBe(2000);
        f.Primitives.ShouldBe(2000); // geometrijski vjerno: primitiva koliko i segmenata
    }
}
