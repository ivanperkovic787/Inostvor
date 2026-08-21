using System.Runtime.InteropServices.WindowsRuntime;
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
    public static WriteableBitmap Render(RenderScene scene, int size)
    {
        ArgumentNullException.ThrowIfNull(scene);

        using var surface = new SKBitmap(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(surface))
        using (var renderer = new SceneRenderer())
        {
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
