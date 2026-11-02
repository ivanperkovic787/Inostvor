#pragma warning disable CS1591, RS0016 // zajednički PLOT za cijeli Inostvor; javni API se ne bilježi u PublicAPI dok se ne stabilizira
using Inostvor.Core.Model.Geometry;
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering.Scene;
using SkiaSharp;

namespace Inostvor.Rendering.Plot;

/// <summary>
/// Ispis scene (isti za CAD i ostale module): crta na Skia platno u milimetrima papira (ishodište gore lijevo). Izlaz je PDF
/// (vektorski) ili bitmapa (pregled, pisač). Boje, debljine i tipovi linija dolaze iz scene; stil ispisa (boja/crno-bijelo/sivo)
/// i debljine su postavke ispisa. Lukovi se tesseliraju na 0,02 mm papira.
/// </summary>
public static class PlotRenderer
{
    private const double MmToPoints = 72.0 / 25.4;
    private const double ArcToleranceMm = 0.02;
    private const double HairlineMm = 0.05;

    // Uzorci u jedinicama crteža (kao u prikazu): crta, razmak, ...
    private static readonly Dictionary<string, float[]> Patterns = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Dashed"] = [12f, 6f],
        ["Center"] = [32f, 6f, 6f, 6f],
        ["DashDot"] = [12f, 6f, 0.5f, 6f],
        ["Dot"] = [0.5f, 6f],
    };

    /// <summary>Crta stranicu na platno u mm (širina i visina papira iz <paramref name="layout"/>).</summary>
    public static void DrawPage(SKCanvas canvas, RenderScene scene, PlotLayout layout, PlotSettings settings, IReadOnlyCollection<string> nonPlotLayers)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(nonPlotLayers);
        if (!layout.Valid)
        {
            return;
        }

        var skip = new HashSet<string>(nonPlotLayers, StringComparer.Ordinal);
        var style = settings.EffectiveStyle;
        var a = Map(layout, layout.MinX, layout.MinY);
        var b = Map(layout, layout.MaxX, layout.MaxY);
        canvas.Save();
        canvas.ClipRect(new SKRect(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y)));

        using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
        foreach (var contour in scene.Contours)
        {
            if (skip.Contains(contour.Layer) || contour.Polyline.Count == 0)
            {
                continue;
            }

            using var path = BuildPath(contour, layout);
            paint.Color = ResolveColor(scene, contour, style);
            paint.StrokeWidth = (float)ResolveWidthMm(scene, contour, settings);
            paint.PathEffect = null;
            SKPathEffect? effect = null;
            if (TryPattern(scene, contour, layout.Scale, out var intervals))
            {
                effect = SKPathEffect.CreateDash(intervals, 0f);
                paint.PathEffect = effect;
            }

            canvas.DrawPath(path, paint);
            effect?.Dispose();
        }

        canvas.Restore();
    }

    public static void WritePdf(Stream stream, RenderScene scene, PlotLayout layout, PlotSettings settings, IReadOnlyCollection<string> nonPlotLayers, string title)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var document = SKDocument.CreatePdf(stream, new SKDocumentPdfMetadata { Title = title, Producer = "Inostvor" });
        var canvas = document.BeginPage((float)(layout.PaperWidthMm * MmToPoints), (float)(layout.PaperHeightMm * MmToPoints));
        canvas.Scale((float)MmToPoints);
        canvas.Clear(SKColors.White);
        DrawPage(canvas, scene, layout, settings, nonPlotLayers);
        document.EndPage();
        document.Close();
    }

    /// <summary>Bitmapa cijelog papira. <paramref name="paperFrame"/> = siva crta ruba papira (samo za pregled).</summary>
    public static SKBitmap RenderBitmap(RenderScene scene, PlotLayout layout, PlotSettings settings, IReadOnlyCollection<string> nonPlotLayers, double dpi, bool paperFrame)
    {
        var maxMm = Math.Max(layout.PaperWidthMm, layout.PaperHeightMm);
        var effectiveDpi = Math.Min(dpi, 12000.0 / (maxMm / 25.4));
        var pxPerMm = effectiveDpi / 25.4;
        var bitmap = new SKBitmap(Math.Max(1, (int)Math.Ceiling(layout.PaperWidthMm * pxPerMm)), Math.Max(1, (int)Math.Ceiling(layout.PaperHeightMm * pxPerMm)));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        canvas.Scale((float)pxPerMm);
        DrawPage(canvas, scene, layout, settings, nonPlotLayers);
        if (paperFrame)
        {
            using var frame = new SKPaint { Style = SKPaintStyle.Stroke, Color = new SKColor(150, 150, 150), StrokeWidth = (float)(1.0 / pxPerMm) };
            canvas.DrawRect(0, 0, (float)layout.PaperWidthMm, (float)layout.PaperHeightMm, frame);
        }

        return bitmap;
    }

    public static byte[] RenderPng(RenderScene scene, PlotLayout layout, PlotSettings settings, IReadOnlyCollection<string> nonPlotLayers, double dpi, bool paperFrame = true)
    {
        using var bitmap = RenderBitmap(scene, layout, settings, nonPlotLayers, dpi, paperFrame);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 90);
        return data.ToArray();
    }

    private static SKPoint Map(PlotLayout layout, double x, double y)
    {
        var px = layout.OffsetXMm + ((x - layout.MinX) * layout.Scale);
        var py = layout.OffsetYMm + ((y - layout.MinY) * layout.Scale);
        if (layout.UpsideDown)
        {
            px = layout.PaperWidthMm - px;
            py = layout.PaperHeightMm - py;
        }

        return new SKPoint((float)px, (float)(layout.PaperHeightMm - py));
    }

    private static SKPath BuildPath(Contour contour, PlotLayout layout)
    {
        var path = new SKPath();
        Point2? last = null;
        for (var i = 0; i < contour.Polyline.Count; i++)
        {
            var segment = contour.Polyline[i];
            var start = segment.StartPoint;
            if (last is not { } previous || Math.Abs(previous.X - start.X) > 1e-9 || Math.Abs(previous.Y - start.Y) > 1e-9)
            {
                var s = Map(layout, start.X, start.Y);
                path.MoveTo(s);
            }

            if (segment is ArcSeg arc)
            {
                var radiusMm = arc.Radius * layout.Scale;
                var step = radiusMm > ArcToleranceMm ? 2.0 * Math.Acos(1.0 - (ArcToleranceMm / radiusMm)) : Math.PI / 2.0;
                var count = (int)Math.Clamp(Math.Ceiling(Math.Abs(arc.SweepAngle) / Math.Max(step, 1e-3)), 4, 4000);
                for (var k = 1; k <= count; k++)
                {
                    var angle = arc.StartAngle + (arc.SweepAngle * k / count);
                    var p = Map(layout, arc.Center.X + (arc.Radius * Math.Cos(angle)), arc.Center.Y + (arc.Radius * Math.Sin(angle)));
                    path.LineTo(p);
                }
            }
            else
            {
                var e = Map(layout, segment.EndPoint.X, segment.EndPoint.Y);
                path.LineTo(e);
            }

            last = segment.EndPoint;
        }

        return path;
    }

    private static SKColor ResolveColor(RenderScene scene, Contour contour, PlotStyleMode style)
    {
        var rgb = 0u;
        if (scene.ContourColors.TryGetValue(contour.Id, out var own) || scene.LayerColors.TryGetValue(contour.Layer, out own))
        {
            rgb = own;
        }

        var r = (byte)(rgb >> 16);
        var g = (byte)(rgb >> 8);
        var b = (byte)rgb;
        switch (style)
        {
            case PlotStyleMode.Monochrome:
                return SKColors.Black;
            case PlotStyleMode.Grayscale:
                var luma = (byte)Math.Round((0.299 * r) + (0.587 * g) + (0.114 * b));
                return luma > 230 ? SKColors.Black : new SKColor(luma, luma, luma);
            default:
                return r > 240 && g > 240 && b > 240 ? SKColors.Black : new SKColor(r, g, b); // bijela na papiru = crna (AutoCAD ACI 7)
        }
    }

    private static double ResolveWidthMm(RenderScene scene, Contour contour, PlotSettings settings)
    {
        if (!settings.UseLineweights)
        {
            return Math.Max(settings.DefaultLineweightMm, HairlineMm);
        }

        var found = scene.ContourLineweights.TryGetValue(contour.Id, out var hundredths) || scene.LayerLineweights.TryGetValue(contour.Layer, out hundredths);
        if (!found || hundredths < 0)
        {
            return Math.Max(settings.DefaultLineweightMm, HairlineMm);
        }

        return Math.Max(hundredths / 100.0, HairlineMm);
    }

    private static bool TryPattern(RenderScene scene, Contour contour, double scale, out float[] intervals)
    {
        intervals = [];
        if (!(scene.ContourLinetypes.TryGetValue(contour.Id, out var name) || scene.LayerLinetypes.TryGetValue(contour.Layer, out name))
            || !Patterns.TryGetValue(name, out var pattern))
        {
            return false;
        }

        var ltScale = scene.ContourLinetypeScales.TryGetValue(contour.Id, out var s) && s > 0 ? s : 1.0;
        var factor = (float)(ltScale * scale);
        if (factor <= 0f)
        {
            return false;
        }

        intervals = [.. pattern.Select(p => Math.Max(p * factor, 0.02f))];
        return true;
    }
}
