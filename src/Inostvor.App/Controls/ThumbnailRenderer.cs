using System.Runtime.InteropServices.WindowsRuntime;
using Inostvor.Rendering;
using Inostvor.Rendering.Scene;
using Inostvor.Rendering.Skia;
using Inostvor.Rendering.Viewport;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;

namespace Inostvor.App.Controls;

/// <summary>
/// Renderira <see cref="RenderScene"/> u kvadratnu sličicu (Skia → WriteableBitmap, isti put kao
/// <see cref="SkiaCanvas"/>). Koristi ga vizualni katalog (ADR-017) i galerija dijelova (ADR-019).
/// </summary>
public static class ThumbnailRenderer
{
    /// <param name="layers">
    /// Nesting N1: neobavezni slojevi. Zadano (null) = podrazumijevani skup `SceneRenderer`-a, pa se postojeći
    /// pozivatelji ne mijenjaju. Nesting ovime crta NEDEFINIRANE pozicije samo kao `Geometry` (bez `Fill`) —
    /// isti oblik, bez ispune, da se odmah vidi da poziciji nešto nedostaje. Nema drugog renderera.
    /// </param>
    /// <param name="background">
    /// Zamjena boje podloge. Zadano (null) = tamna podloga renderera, kao u galeriji. Nesting prosljeđuje
    /// PROZIRNU, jer pločice ondje stoje na svijetloj kartici — tamni kvadrat guta sitnu geometriju.
    /// </param>
    /// <param name="fill">
    /// Zamjena boje ispune. Zadano (null) = neutralni teal renderera. Nesting prosljeđuje
    /// <see cref="PartColor.For"/>, pa svaka pozicija ima svoju boju — istu koju će nositi i na limu.
    /// </param>
    public static WriteableBitmap Render(
        RenderScene scene, int size, ViewportLayers? layers = null, SKColor? background = null,
        SKColor? fill = null)
    {
        ArgumentNullException.ThrowIfNull(scene);

        using var surface = new SKBitmap(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(surface))
        using (var renderer = new SceneRenderer())
        {
            if (layers is { } value)
            {
                renderer.Layers = value;
            }

            renderer.BackgroundOverride = background;
            renderer.FillOverride = fill;

            var camera = new Camera2D();
            camera.SetViewportSize(size, size);
            camera.ZoomExtents(scene.Bounds, 0.12);
            renderer.Draw(canvas, camera, scene, -1, null);
            canvas.Flush();
        }

        var bitmap = new WriteableBitmap(size, size);
        var pixels = surface.GetPixelSpan();
        using (var stream = bitmap.PixelBuffer.AsStream())
        {
            stream.Write(pixels);
        }

        bitmap.Invalidate();
        return bitmap;
    }
}
