using System.Runtime.InteropServices.WindowsRuntime;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Import;
using Inostvor.Kernel.Primitives;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;

namespace Inostvor.App.Controls;

/// <summary>
/// Shema oblika za dijalog predloška: obris tankom linijom + tehničke kote sa strelicama i oznakama parametara
/// (b, h, d1…), kao na listu iz Lanteka. Crta se u Skia bitmapu (isti put kao <see cref="ThumbnailRenderer"/>).
/// </summary>
internal static class TemplateSchematicRenderer
{
    private static readonly SKColor Background = new(0x1E, 0x1E, 0x1E);
    private static readonly SKColor Outline = new(0xD8, 0xD8, 0xD8);
    private static readonly SKColor DimColor = new(0xFF, 0xB0, 0x40);
    private static readonly SKColor LabelBack = new(0x1E, 0x1E, 0x1E, 0xE6);
    private static readonly SKTypeface LabelTypeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold) ?? SKTypeface.Default;

    public static WriteableBitmap Render(IReadOnlyList<ImportedEntity> entities, IReadOnlyList<ShapeDimension> dims, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(dims);

        using var surface = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(surface))
        {
            canvas.Clear(Background);
            Draw(canvas, entities, dims, width, height);
            canvas.Flush();
        }

        var bitmap = new WriteableBitmap(width, height);
        var pixels = surface.GetPixelSpan();
        using (var stream = bitmap.PixelBuffer.AsStream())
        {
            stream.Write(pixels);
        }

        bitmap.Invalidate();
        return bitmap;
    }

    private static void Draw(SKCanvas canvas, IReadOnlyList<ImportedEntity> entities, IReadOnlyList<ShapeDimension> dims, int width, int height)
    {
        var polylines = entities.SelectMany(e => e.Segments).Select(Sample).ToList();
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        void Grow(double x, double y)
        {
            minX = Math.Min(minX, x);
            minY = Math.Min(minY, y);
            maxX = Math.Max(maxX, x);
            maxY = Math.Max(maxY, y);
        }

        foreach (var pl in polylines)
        {
            foreach (var p in pl)
            {
                Grow(p.X, p.Y);
            }
        }

        if (minX > maxX)
        {
            return;
        }

        foreach (var d in dims)
        {
            foreach (var p in DimExtent(d))
            {
                Grow(p.X, p.Y);
            }
        }

        const float Margin = 34f;
        var w = Math.Max(maxX - minX, 1e-6);
        var h = Math.Max(maxY - minY, 1e-6);
        var scale = Math.Min((width - (2 * Margin)) / w, (height - (2 * Margin)) / h);
        var ox = (width - (w * scale)) / 2;
        var oy = (height - (h * scale)) / 2;
        SKPoint Px(double x, double y) => new((float)(ox + ((x - minX) * scale)), (float)(height - oy - ((y - minY) * scale)));

        using var outline = new SKPaint { Color = Outline, IsAntialias = true, StrokeWidth = 1.6f, Style = SKPaintStyle.Stroke };
        foreach (var pl in polylines)
        {
            using var path = new SKPath();
            path.MoveTo(Px(pl[0].X, pl[0].Y));
            for (var i = 1; i < pl.Count; i++)
            {
                path.LineTo(Px(pl[i].X, pl[i].Y));
            }

            canvas.DrawPath(path, outline);
        }

        using var dimPaint = new SKPaint { Color = DimColor, IsAntialias = true, StrokeWidth = 1.1f, Style = SKPaintStyle.Stroke };
        using var arrowPaint = new SKPaint { Color = DimColor, IsAntialias = true, Style = SKPaintStyle.Fill };
        using var textPaint = new SKPaint { Color = DimColor, IsAntialias = true };
        using var backPaint = new SKPaint { Color = LabelBack, IsAntialias = true, Style = SKPaintStyle.Fill };
        using var font = new SKFont(LabelTypeface, 14f);

        foreach (var d in dims)
        {
            var a = Px(d.X1, d.Y1);
            var b = Px(d.X2, d.Y2);
            switch (d.Kind)
            {
                case ShapeDimensionKind.Linear:
                    {
                        var len = Math.Sqrt(((d.X2 - d.X1) * (d.X2 - d.X1)) + ((d.Y2 - d.Y1) * (d.Y2 - d.Y1)));
                        if (len < 1e-9)
                        {
                            break;
                        }

                        double ux = (d.X2 - d.X1) / len, uy = (d.Y2 - d.Y1) / len;
                        double nx = -uy, ny = ux;
                        var q1 = Px(d.X1 + (nx * d.Offset), d.Y1 + (ny * d.Offset));
                        var q2 = Px(d.X2 + (nx * d.Offset), d.Y2 + (ny * d.Offset));
                        if (Math.Abs(d.Offset) > 1e-9)
                        {
                            var ext = Mul(Unit(q1 - a), 5f);
                            canvas.DrawLine(a + Mul(Unit(q1 - a), 3f), q1 + ext, dimPaint);
                            canvas.DrawLine(b + Mul(Unit(q2 - b), 3f), q2 + ext, dimPaint);
                        }

                        canvas.DrawLine(q1, q2, dimPaint);
                        Arrow(canvas, q2, q1, arrowPaint);
                        Arrow(canvas, q1, q2, arrowPaint);
                        Label(canvas, d.Label, new SKPoint((q1.X + q2.X) / 2, (q1.Y + q2.Y) / 2), font, textPaint, backPaint);
                        break;
                    }

                case ShapeDimensionKind.Diameter:
                    {
                        if (Distance(a, b) < 1f)
                        {
                            break;
                        }

                        var opposite = new SKPoint((2 * a.X) - b.X, (2 * a.Y) - b.Y);
                        canvas.DrawLine(opposite, b, dimPaint);
                        Arrow(canvas, opposite, b, arrowPaint);
                        Arrow(canvas, b, opposite, arrowPaint);
                        Label(canvas, "Ø" + d.Label, b + Mul(Unit(b - a), 16f), font, textPaint, backPaint);
                        break;
                    }

                case ShapeDimensionKind.Radius:
                    {
                        if (Distance(a, b) < 1f)
                        {
                            break;
                        }

                        canvas.DrawLine(a, b, dimPaint);
                        Arrow(canvas, a, b, arrowPaint);
                        Label(canvas, d.Label, new SKPoint((a.X + b.X) / 2, (a.Y + b.Y) / 2), font, textPaint, backPaint);
                        break;
                    }

                default:
                    Label(canvas, d.Label, a, font, textPaint, backPaint);
                    break;
            }
        }
    }

    private static IEnumerable<Point2> DimExtent(ShapeDimension d)
    {
        yield return new Point2(d.X1, d.Y1);
        yield return new Point2(d.X2, d.Y2);
        if (d.Kind == ShapeDimensionKind.Linear)
        {
            var len = Math.Sqrt(((d.X2 - d.X1) * (d.X2 - d.X1)) + ((d.Y2 - d.Y1) * (d.Y2 - d.Y1)));
            if (len > 1e-9)
            {
                double nx = -(d.Y2 - d.Y1) / len, ny = (d.X2 - d.X1) / len;
                yield return new Point2(d.X1 + (nx * d.Offset), d.Y1 + (ny * d.Offset));
                yield return new Point2(d.X2 + (nx * d.Offset), d.Y2 + (ny * d.Offset));
            }
        }
        else if (d.Kind == ShapeDimensionKind.Diameter)
        {
            yield return new Point2((2 * d.X1) - d.X2, (2 * d.Y1) - d.Y2);
        }
    }

    private static List<Point2> Sample(ISegment s)
    {
        if (s is ArcSeg arc)
        {
            var n = Math.Max(8, (int)Math.Ceiling(Math.Abs(arc.SweepAngle) / (Math.PI / 36)));
            var pts = new List<Point2>(n + 1);
            for (var i = 0; i <= n; i++)
            {
                var t = arc.StartAngle + (arc.SweepAngle * i / n);
                pts.Add(new Point2(arc.Center.X + (arc.Radius * Math.Cos(t)), arc.Center.Y + (arc.Radius * Math.Sin(t))));
            }

            return pts;
        }

        return [s.StartPoint, s.EndPoint];
    }

    private static float Distance(SKPoint a, SKPoint b) => (a - b).Length;

    private static SKPoint Mul(SKPoint v, float k) => new(v.X * k, v.Y * k);

    private static SKPoint Unit(SKPoint v)
    {
        var l = v.Length;
        return l < 1e-6f ? new SKPoint(0, 0) : new SKPoint(v.X / l, v.Y / l);
    }

    /// <summary>Strelica s vrhom u <paramref name="tip"/>, usmjerena od <paramref name="from"/>.</summary>
    private static void Arrow(SKCanvas canvas, SKPoint from, SKPoint tip, SKPaint paint)
    {
        var u = Unit(tip - from);
        if (u.X == 0 && u.Y == 0)
        {
            return;
        }

        var n = new SKPoint(-u.Y, u.X);
        const float L = 9f;
        const float W = 3.2f;
        using var path = new SKPath();
        path.MoveTo(tip);
        path.LineTo(tip - Mul(u, L) + Mul(n, W));
        path.LineTo(tip - Mul(u, L) - Mul(n, W));
        path.Close();
        canvas.DrawPath(path, paint);
    }

    private static void Label(SKCanvas canvas, string text, SKPoint at, SKFont font, SKPaint textPaint, SKPaint backPaint)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var w = font.MeasureText(text);
        var rect = new SKRect(at.X - (w / 2) - 4, at.Y - 10, at.X + (w / 2) + 4, at.Y + 9);
        canvas.DrawRoundRect(rect, 3, 3, backPaint);
        canvas.DrawText(text, at.X, at.Y + 5, SKTextAlign.Center, font, textPaint);
    }
}
