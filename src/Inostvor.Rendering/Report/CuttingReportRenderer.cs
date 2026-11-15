#pragma warning disable CS1591, RS0016 // izvještaj rezanja: javni API se ne bilježi u PublicAPI dok se ne stabilizira
using System.Globalization;
using Inostvor.Core.Model.Geometry;
using Inostvor.Kernel.Primitives;
using SkiaSharp;

namespace Inostvor.Rendering.Report;

/// <summary>
/// Crta <see cref="CuttingReport"/> na A4 (portret) u PDF. Raspored: zaglavlje (okvir za logotip, naslov, JOB, lim, ponavljanja,
/// datum i vrijeme ispisa sa sekundama), podaci o limu i stroju, vrijeme/probijanja/duljine, mase i iskoristivost, skica lima s
/// brojevima pozicija, pa tablica pozicija (nastavlja se na sljedeće stranice kad se ne stane).
/// </summary>
public static class CuttingReportRenderer
{
    public const float PageWidth = 595f;    // A4 u točkama (1/72")
    public const float PageHeight = 842f;
    private const float Margin = 28f;
    private const float Content = PageWidth - (2f * Margin);

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static void WritePdf(Stream stream, CuttingReport report)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(report);
        using var document = SKDocument.CreatePdf(stream, new SKDocumentPdfMetadata
        {
            Title = $"Izvještaj rezanja — {report.JobName} — {report.SheetLabel}",
            Producer = "Inostvor",
        });

        using var typeface = SKTypeface.FromFamilyName("Segoe UI") ?? SKTypeface.Default;
        using var bold = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold) ?? SKTypeface.Default;
        using var fontNormal = new SKFont(typeface, 9f);
        using var fontBold = new SKFont(bold, 9f);
        using var fontTitle = new SKFont(bold, 16f);
        using var fontSmall = new SKFont(typeface, 7.5f);
        using var fontLabel = new SKFont(bold, 8f);
        var fonts = new Fonts(fontNormal, fontBold, fontTitle, fontSmall, fontLabel);

        var canvas = document.BeginPage(PageWidth, PageHeight);
        canvas.Clear(SKColors.White);
        var y = DrawHeader(canvas, report, fonts);
        y = DrawInfo(canvas, report, fonts, y);
        y = DrawSketch(canvas, report, fonts, y);

        // Tablica pozicija: redovi se lome na nove stranice.
        const float RowHeight = 14f;
        var index = 0;
        var first = true;
        while (true)
        {
            y = DrawTableHeader(canvas, fonts, y + (first ? 6f : 0f));
            first = false;
            while (index < report.Parts.Count && y + RowHeight <= PageHeight - Margin - 12f)
            {
                DrawRow(canvas, fonts, report.Parts[index], y, index % 2 == 1);
                y += RowHeight;
                index++;
            }

            DrawFooter(canvas, report, fonts);
            document.EndPage();
            if (index >= report.Parts.Count)
            {
                break;
            }

            canvas = document.BeginPage(PageWidth, PageHeight);
            canvas.Clear(SKColors.White);
            using (var paint = Text(SKColors.Black))
            {
                canvas.DrawText(
                    $"{report.JobName} — {report.SheetLabel} — nastavak popisa pozicija", Margin, Margin + 10f, SKTextAlign.Left, fonts.Bold, paint);
            }

            y = Margin + 22f;
        }

        document.Close();
    }

    private sealed record Fonts(SKFont Normal, SKFont Bold, SKFont Title, SKFont Small, SKFont Label);

    private static SKPaint Text(SKColor color) => new() { IsAntialias = true, Color = color };

    private static SKPaint Stroke(SKColor color, float width) => new() { IsAntialias = true, Style = SKPaintStyle.Stroke, Color = color, StrokeWidth = width };

    private static string N(double v, string format = "0.#") => v.ToString(format, Inv);

    private static string Duration(double? seconds)
    {
        if (seconds is not { } s)
        {
            return "—";
        }

        var t = TimeSpan.FromSeconds(Math.Round(s));
        return $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}";
    }

    private static string Kg(double? v) => v is { } m ? N(m, "0.0") + " kg" : "—";

    private static float DrawHeader(SKCanvas canvas, CuttingReport r, Fonts f)
    {
        const float LogoW = 110f;
        const float LogoH = 52f;
        using var frame = Stroke(new SKColor(120, 120, 120), 0.8f);
        var logo = new SKRect(Margin, Margin, Margin + LogoW, Margin + LogoH);
        canvas.DrawRect(logo, frame);
        if (r.LogoImage is { Length: > 0 } bytes && SKImage.FromEncodedData(bytes) is { } image)
        {
            using (image)
            {
                canvas.DrawImage(image, SKRect.Inflate(logo, -3f, -3f));
            }
        }
        else
        {
            using var grey = Text(new SKColor(160, 160, 160));
            canvas.DrawText("LOGO", logo.MidX, logo.MidY + 3f, SKTextAlign.Center, f.Bold, grey);
        }

        var x = Margin + LogoW + 14f;
        using var black = Text(SKColors.Black);
        canvas.DrawText("IZVJEŠTAJ REZANJA", x, Margin + 17f, SKTextAlign.Left, f.Title, black);
        canvas.DrawText($"JOB: {r.JobName}", x, Margin + 34f, SKTextAlign.Left, f.Bold, black);
        canvas.DrawText(
            $"{r.SheetLabel}   ·   Broj ponavljanja: {r.RepeatCount.ToString(Inv)}", x, Margin + 48f, SKTextAlign.Left, f.Normal, black);

        var printed = r.PrintedAt.ToString("dd.MM.yyyy HH:mm:ss", Inv);
        canvas.DrawText("Ispis:", PageWidth - Margin, Margin + 34f, SKTextAlign.Right, f.Small, black);
        canvas.DrawText(printed, PageWidth - Margin, Margin + 47f, SKTextAlign.Right, f.Bold, black);

        var bottom = Margin + LogoH + 8f;
        using var line = Stroke(SKColors.Black, 1.2f);
        canvas.DrawLine(Margin, bottom, PageWidth - Margin, bottom, line);
        return bottom + 8f;
    }

    private static float DrawInfo(SKCanvas canvas, CuttingReport r, Fonts f, float y)
    {
        var left = new List<(string, string)>
        {
            ("Lim", $"{N(r.SheetWidthMm)} × {N(r.SheetHeightMm)} mm"),
            ("Materijal", $"{r.Material} · {N(r.ThicknessMm)} mm"),
            ("Stroj", r.Machine),
            ("Tehnologija", string.IsNullOrWhiteSpace(r.Technology) ? "—" : r.Technology),
            ("Pozicija na limu", r.Parts.Count.ToString(Inv)),
            ("Iskoristivost", N(r.UtilizationPercent) + " %"
                + (r.UtilizationWithoutRemnantPercent is { } net ? $" (bez ostatka {N(net)} %)" : string.Empty)),
        };

        var repeat = Math.Max(1, r.RepeatCount);
        var right = new List<(string, string)>
        {
            ("Vrijeme (1 lim)", Duration(r.TotalTimeSeconds)),
            ("Vrijeme (" + repeat.ToString(Inv) + "×)", Duration(r.TotalTimeSeconds is { } t ? t * repeat : null)),
            ("Probijanja", r.PierceCount.ToString(Inv) + (repeat > 1 ? $" ({(r.PierceCount * repeat).ToString(Inv)} ukupno)" : string.Empty)),
            ("Duljina reza", N(r.CutLengthMm / 1000.0, "0.00") + " m"),
            ("Prazan hod", N(r.EmptyTravelMm / 1000.0, "0.00") + " m (svi brzi hodovi " + N(r.RapidLengthMm / 1000.0, "0.00") + " m)"),
            ("Mase", $"pozicije {Kg(r.PartsMassKg)} · ostatak {Kg(r.RemnantMassKg)} · otpad {Kg(r.ScrapMassKg)} · lim {Kg(r.SheetMassKg)}"),
        };

        using var labelPaint = Text(new SKColor(90, 90, 90));
        using var valuePaint = Text(SKColors.Black);
        var colW = Content / 2f;
        for (var i = 0; i < left.Count; i++)
        {
            var rowY = y + 10f + (i * 13.5f);
            canvas.DrawText(left[i].Item1 + ":", Margin, rowY, SKTextAlign.Left, f.Normal, labelPaint);
            canvas.DrawText(Clip(left[i].Item2, f.Bold, colW - 96f), Margin + 86f, rowY, SKTextAlign.Left, f.Bold, valuePaint);
            canvas.DrawText(right[i].Item1 + ":", Margin + colW, rowY, SKTextAlign.Left, f.Normal, labelPaint);
            canvas.DrawText(Clip(right[i].Item2, f.Bold, colW - 100f), Margin + colW + 90f, rowY, SKTextAlign.Left, f.Bold, valuePaint);
        }

        return y + 10f + (left.Count * 13.5f) + 4f;
    }

    private static string Clip(string text, SKFont font, float maxWidth)
    {
        if (font.MeasureText(text) <= maxWidth)
        {
            return text;
        }

        while (text.Length > 1 && font.MeasureText(text + "…") > maxWidth)
        {
            text = text[..^1];
        }

        return text + "…";
    }

    private static float DrawSketch(SKCanvas canvas, CuttingReport r, Fonts f, float y)
    {
        const float MaxHeight = 330f;
        var area = new SKRect(Margin, y, PageWidth - Margin, y + MaxHeight);
        if (r.SheetWidthMm <= 0.0 || r.SheetHeightMm <= 0.0)
        {
            return y;
        }

        var scale = (float)Math.Min((area.Width - 2f) / r.SheetWidthMm, (area.Height - 2f) / r.SheetHeightMm);
        var w = (float)(r.SheetWidthMm * scale);
        var h = (float)(r.SheetHeightMm * scale);
        var originX = area.Left + ((area.Width - w) / 2f);
        var originY = area.Top + h;   // donji lijevi kut lima; Y raste prema gore

        SKPoint Map(double px, double py) => new((float)(originX + (px * scale)), (float)(originY - (py * scale)));

        using var sheetFill = new SKPaint { Style = SKPaintStyle.Fill, Color = new SKColor(245, 247, 250) };
        using var sheetFrame = Stroke(new SKColor(110, 110, 110), 0.8f);
        canvas.DrawRect(originX, originY - h, w, h, sheetFill);
        canvas.DrawRect(originX, originY - h, w, h, sheetFrame);

        foreach (var part in r.Parts)
        {
            using var path = new SKPath { FillType = SKPathFillType.EvenOdd };
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach (var contour in part.Contours)
            {
                AddContour(path, contour, Map);
                var b = contour.Bounds;
                minX = Math.Min(minX, b.MinX);
                minY = Math.Min(minY, b.MinY);
                maxX = Math.Max(maxX, b.MaxX);
                maxY = Math.Max(maxY, b.MaxY);
            }

            using var fill = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = new SKColor(190, 205, 225) };
            using var outline = Stroke(new SKColor(30, 50, 90), 0.6f);
            canvas.DrawPath(path, fill);
            canvas.DrawPath(path, outline);

            if (minX <= maxX)
            {
                var c = Map((minX + maxX) / 2.0, (minY + maxY) / 2.0);
                using var halo = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = new SKColor(255, 255, 255, 215) };
                var label = part.Number.ToString(Inv);
                var tw = f.Label.MeasureText(label);
                canvas.DrawRoundRect(c.X - (tw / 2f) - 2f, c.Y - 8f, tw + 4f, 11f, 2f, 2f, halo);
                using var red = Text(new SKColor(180, 30, 30));
                canvas.DrawText(label, c.X, c.Y + 1f, SKTextAlign.Center, f.Label, red);
            }
        }

        foreach (var line in r.RemnantLines)
        {
            if (line.Count < 2)
            {
                continue;
            }

            using var path = new SKPath();
            for (var i = 0; i < line.Count; i++)
            {
                var p = Map(line[i].X, line[i].Y);
                if (i == 0)
                {
                    path.MoveTo(p);
                }
                else
                {
                    path.LineTo(p);
                }
            }

            using var dash = SKPathEffect.CreateDash([5f, 3f], 0f);
            using var orange = Stroke(new SKColor(230, 120, 0), 1.2f);
            orange.PathEffect = dash;
            canvas.DrawPath(path, orange);
        }

        if (r.RemnantLines.Count > 0)
        {
            using var orangeText = Text(new SKColor(200, 100, 0));
            canvas.DrawText($"ostatak {N(r.RemnantAreaMm2 / 1.0e6, "0.00")} m²", originX + 3f, originY - h + 10f, SKTextAlign.Left, f.Small, orangeText);
        }

        return originY + 6f;
    }

    private static void AddContour(SKPath path, Contour contour, Func<double, double, SKPoint> map)
    {
        Point2? last = null;
        for (var i = 0; i < contour.Polyline.Count; i++)
        {
            var segment = contour.Polyline[i];
            var start = segment.StartPoint;
            if (last is not { } previous || Math.Abs(previous.X - start.X) > 1e-9 || Math.Abs(previous.Y - start.Y) > 1e-9)
            {
                path.MoveTo(map(start.X, start.Y));
            }

            if (segment is ArcSeg arc)
            {
                var count = (int)Math.Clamp(Math.Ceiling(Math.Abs(arc.SweepAngle) / (Math.PI / 24.0)), 2, 720);
                for (var k = 1; k <= count; k++)
                {
                    var angle = arc.StartAngle + (arc.SweepAngle * k / count);
                    path.LineTo(map(arc.Center.X + (arc.Radius * Math.Cos(angle)), arc.Center.Y + (arc.Radius * Math.Sin(angle))));
                }
            }
            else
            {
                path.LineTo(map(segment.EndPoint.X, segment.EndPoint.Y));
            }

            last = segment.EndPoint;
        }
    }

    private static readonly float[] ColumnX = [Margin, Margin + 34f, Margin + 270f, Margin + 360f, Margin + 450f];

    private static float DrawTableHeader(SKCanvas canvas, Fonts f, float y)
    {
        using var bg = new SKPaint { Style = SKPaintStyle.Fill, Color = new SKColor(225, 230, 238) };
        canvas.DrawRect(Margin, y, Content, 15f, bg);
        using var black = Text(SKColors.Black);
        canvas.DrawText("Br.", ColumnX[0] + 3f, y + 11f, SKTextAlign.Left, f.Bold, black);
        canvas.DrawText("Pozicija", ColumnX[1], y + 11f, SKTextAlign.Left, f.Bold, black);
        canvas.DrawText("Gabarit (mm)", ColumnX[2], y + 11f, SKTextAlign.Left, f.Bold, black);
        canvas.DrawText("Neto (cm²)", ColumnX[3] + 70f, y + 11f, SKTextAlign.Right, f.Bold, black);
        canvas.DrawText("Masa", ColumnX[4] + 70f, y + 11f, SKTextAlign.Right, f.Bold, black);
        return y + 15f;
    }

    private static void DrawRow(SKCanvas canvas, Fonts f, CuttingReportPart p, float y, bool shade)
    {
        if (shade)
        {
            using var bg = new SKPaint { Style = SKPaintStyle.Fill, Color = new SKColor(246, 248, 251) };
            canvas.DrawRect(Margin, y, Content, 14f, bg);
        }

        using var black = Text(SKColors.Black);
        canvas.DrawText(p.Number.ToString(Inv), ColumnX[0] + 3f, y + 10.5f, SKTextAlign.Left, f.Normal, black);
        canvas.DrawText(Clip(p.Name, f.Normal, ColumnX[2] - ColumnX[1] - 8f), ColumnX[1], y + 10.5f, SKTextAlign.Left, f.Normal, black);
        canvas.DrawText($"{N(p.WidthMm)} × {N(p.HeightMm)}", ColumnX[2], y + 10.5f, SKTextAlign.Left, f.Normal, black);
        canvas.DrawText(N(p.NetAreaMm2 / 100.0, "0.0"), ColumnX[3] + 70f, y + 10.5f, SKTextAlign.Right, f.Normal, black);
        canvas.DrawText(Kg(p.MassKg), ColumnX[4] + 70f, y + 10.5f, SKTextAlign.Right, f.Normal, black);
    }

    private static void DrawFooter(SKCanvas canvas, CuttingReport r, Fonts f)
    {
        using var grey = Text(new SKColor(120, 120, 120));
        canvas.DrawText(
            $"INOSTVOR · {r.JobName} · {r.SheetLabel} · ispis {r.PrintedAt.ToString("dd.MM.yyyy HH:mm:ss", Inv)}",
            Margin, PageHeight - 14f, SKTextAlign.Left, f.Small, grey);
    }
}
