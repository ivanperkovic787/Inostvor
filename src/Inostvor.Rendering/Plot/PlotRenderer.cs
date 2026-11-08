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
    private static IReadOnlyDictionary<string, float[]> Patterns => Scene.LinetypePatternLibrary.Patterns;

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
        var table = settings.EffectiveStyleTable;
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
            var rgb = ObjectRgb(scene, contour);
            var entry = table.Resolve(rgb);
            paint.Color = ResolveColor(rgb, entry);
            paint.StrokeWidth = (float)ResolveWidthMm(scene, contour, settings, entry);
            paint.PathEffect = null;
            SKPathEffect? effect = null;
            if (TryPattern(scene, contour, layout.Scale, entry.Linetype, out var intervals))
            {
                effect = SKPathEffect.CreateDash(intervals, 0f);
                paint.PathEffect = effect;
            }

            if (scene.ContourFillPolygons.TryGetValue(contour.Id, out var widthFill))
            {
                // Širina polilinije (PLINE W/H) je geometrija: puni oblik u istoj boji ispisa, neovisno o debljini linije.
                using var fillPaint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = paint.Color };
                using var fillPath = new SKPath { FillType = widthFill.EvenOdd ? SKPathFillType.EvenOdd : SKPathFillType.Winding };
                foreach (var polygon in widthFill.Polygons)
                {
                    if (polygon.Count < 3)
                    {
                        continue;
                    }

                    fillPath.MoveTo(Map(layout, polygon[0].X, polygon[0].Y));
                    for (var k = 1; k < polygon.Count; k++)
                    {
                        fillPath.LineTo(Map(layout, polygon[k].X, polygon[k].Y));
                    }

                    fillPath.Close();
                }

                canvas.DrawPath(fillPath, fillPaint);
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

    private static uint ObjectRgb(RenderScene scene, Contour contour)
        => scene.ContourColors.TryGetValue(contour.Id, out var own) || scene.LayerColors.TryGetValue(contour.Layer, out own) ? own & 0xFFFFFF : 0u;

    /// <summary>Boja ispisa: stil po boji objekta (zadana boja ili boja objekta), bijela = crna, sivo, pa screening prema bijelom papiru.</summary>
    public static SKColor ResolveColor(uint objectRgb, PlotStyleEntry entry)
    {
        var rgb = entry.Color ?? objectRgb;
        double r = (byte)(rgb >> 16);
        double g = (byte)(rgb >> 8);
        double b = (byte)rgb;
        if (entry.Color is null && r > 240 && g > 240 && b > 240)
        {
            r = g = b = 0; // bijela na papiru = crna (AutoCAD ACI 7)
        }

        if (entry.Grayscale)
        {
            r = g = b = (0.299 * r) + (0.587 * g) + (0.114 * b);
        }

        var k = Math.Clamp(entry.Screening, 0, 100) / 100.0;
        if (k < 1.0)
        {
            r = 255.0 - ((255.0 - r) * k);
            g = 255.0 - ((255.0 - g) * k);
            b = 255.0 - ((255.0 - b) * k);
        }

        return new SKColor((byte)Math.Round(r), (byte)Math.Round(g), (byte)Math.Round(b));
    }

    private static double ResolveWidthMm(RenderScene scene, Contour contour, PlotSettings settings, PlotStyleEntry entry)
    {
        if (entry.LineweightMm is { } styled)
        {
            return Math.Max(styled, HairlineMm); // stil ima prednost pred debljinom objekta
        }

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

    private static bool TryPattern(RenderScene scene, Contour contour, double scale, string? styleLinetype, out float[] intervals)
    {
        intervals = [];
        var name = styleLinetype;
        if ((name is null && !(scene.ContourLinetypes.TryGetValue(contour.Id, out name) || scene.LayerLinetypes.TryGetValue(contour.Layer, out name)))
            || !Patterns.TryGetValue(name!, out var pattern))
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
