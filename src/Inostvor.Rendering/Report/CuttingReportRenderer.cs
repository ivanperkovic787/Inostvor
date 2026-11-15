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

        using var fontSet = new FontSet();
        DrawSheetPages(document, report, fontSet.Fonts);
        document.Close();
    }

    /// <summary>
    /// Izvještaj cijelog JOB-a: prva stranica(e) = rekapitulacija (jesu li SVE pozicije složene, po stroju/materijalu/debljini,
    /// popis pozicija), a zatim stranice svakog lima redom.
    /// </summary>
    public static void WritePdf(Stream stream, JobReport job)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(job);
        using var document = SKDocument.CreatePdf(stream, new SKDocumentPdfMetadata
        {
            Title = $"Izvještaj rezanja — {job.JobName} — rekapitulacija",
            Producer = "Inostvor",
        });

        using var fontSet = new FontSet();
        DrawRecap(document, job, fontSet.Fonts);
        foreach (var sheet in job.Sheets)
        {
            DrawSheetPages(document, sheet, fontSet.Fonts);
        }

        document.Close();
    }

    private sealed class FontSet : IDisposable
    {
        private readonly SKTypeface _regular = SKTypeface.FromFamilyName("Segoe UI") ?? SKTypeface.Default;
        private readonly SKTypeface _bold = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold) ?? SKTypeface.Default;
        private readonly SKFont[] _fonts;

        public FontSet()
        {
            _fonts = [new SKFont(_regular, 9f), new SKFont(_bold, 9f), new SKFont(_bold, 16f), new SKFont(_regular, 7.5f), new SKFont(_bold, 8f)];
            Fonts = new Fonts(_fonts[0], _fonts[1], _fonts[2], _fonts[3], _fonts[4]);
        }

        public Fonts Fonts { get; }

        public void Dispose()
        {
            foreach (var font in _fonts)
            {
                font.Dispose();
            }

            _regular.Dispose();
            _bold.Dispose();
        }
    }

    private static void DrawSheetPages(SKDocument document, CuttingReport report, Fonts fonts)
    {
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
    }

    private static void DrawRecap(SKDocument document, JobReport job, Fonts f)
    {
        const float RowHeight = 14f;
        var canvas = document.BeginPage(PageWidth, PageHeight);
        canvas.Clear(SKColors.White);
        var y = DrawHeaderCore(
            canvas, f, "REKAPITULACIJA JOB-a", job.JobName,
            $"Limova: {job.Sheets.Count.ToString(Inv)}   ·   Pozicija: {job.Positions.Count.ToString(Inv)}", job.PrintedAt, job.LogoImage);

        // Odgovor na glavno pitanje: je li sve složeno.
        var ok = job.AllPlaced;
        var required = job.Positions.Sum(p => p.Required);
        var placed = job.Positions.Sum(p => Math.Min(p.Placed, p.Required));
        using (var fill = new SKPaint { Style = SKPaintStyle.Fill, Color = ok ? new SKColor(222, 241, 224) : new SKColor(251, 224, 224) })
        using (var frame = Stroke(ok ? new SKColor(60, 140, 70) : new SKColor(190, 40, 40), 1f))
        using (var text = Text(ok ? new SKColor(25, 95, 40) : new SKColor(160, 25, 25)))
        {
            var box = new SKRect(Margin, y, PageWidth - Margin, y + 36f);
            canvas.DrawRect(box, fill);
            canvas.DrawRect(box, frame);
            canvas.DrawText(
                ok
                    ? "SVE POZICIJE JOB-a SU SLOŽENE NA LIMOVE — nijedna ne ostaje nerezana."
                    : $"NISU SLOŽENE SVE POZICIJE — nedostaje {job.MissingPieces.ToString(Inv)} kom. (crveno u popisu pozicija).",
                Margin + 8f, y + 15f, SKTextAlign.Left, f.Bold, text);
            canvas.DrawText(
                $"Složeno {placed.ToString(Inv)} od {required.ToString(Inv)} traženih komada na {job.Sheets.Count.ToString(Inv)} limova.",
                Margin + 8f, y + 29f, SKTextAlign.Left, f.Normal, text);
        }

        y += 46f;
        y = DrawGroupsTable(canvas, job, f, y);

        // Popis pozicija, lomi se na nove stranice.
        var index = 0;
        var first = true;
        while (true)
        {
            y = DrawPositionsHeader(canvas, f, y + (first ? 8f : 0f));
            first = false;
            while (index < job.Positions.Count && y + RowHeight <= PageHeight - Margin - 12f)
            {
                DrawPositionRow(canvas, f, job.Positions[index], y, index % 2 == 1);
                y += RowHeight;
                index++;
            }

            DrawRecapFooter(canvas, job, f);
            document.EndPage();
            if (index >= job.Positions.Count)
            {
                break;
            }

            canvas = document.BeginPage(PageWidth, PageHeight);
            canvas.Clear(SKColors.White);
            using (var paint = Text(SKColors.Black))
            {
                canvas.DrawText($"{job.JobName} — rekapitulacija — nastavak popisa pozicija", Margin, Margin + 10f, SKTextAlign.Left, f.Bold, paint);
            }

            y = Margin + 22f;
        }
    }

    private static float DrawGroupsTable(SKCanvas canvas, JobReport job, Fonts f, float y)
    {
        float[] x = [Margin, Margin + 110f, Margin + 215f, Margin + 252f, Margin + 295f, Margin + 360f, Margin + 439f, Margin + 539f];
        using var bg = new SKPaint { Style = SKPaintStyle.Fill, Color = new SKColor(225, 230, 238) };
        using var black = Text(SKColors.Black);
        canvas.DrawRect(Margin, y, Content, 15f, bg);
        canvas.DrawText("Stroj", x[0] + 3f, y + 11f, SKTextAlign.Left, f.Bold, black);
        canvas.DrawText("Materijal", x[1], y + 11f, SKTextAlign.Left, f.Bold, black);
        canvas.DrawText("Deb.", x[2], y + 11f, SKTextAlign.Left, f.Bold, black);
        canvas.DrawText("Limova", x[3], y + 11f, SKTextAlign.Left, f.Bold, black);
        canvas.DrawText("Komada", x[4], y + 11f, SKTextAlign.Left, f.Bold, black);
        canvas.DrawText("Vrijeme", x[5] + 70f, y + 11f, SKTextAlign.Right, f.Bold, black);
        canvas.DrawText("Masa poz.", x[6] + 70f, y + 11f, SKTextAlign.Right, f.Bold, black);
        canvas.DrawText("Masa limova", x[7], y + 11f, SKTextAlign.Right, f.Bold, black);
        y += 15f;

        var i = 0;
        foreach (var g in job.Groups)
        {
            if (i % 2 == 1)
            {
                using var shade = new SKPaint { Style = SKPaintStyle.Fill, Color = new SKColor(246, 248, 251) };
                canvas.DrawRect(Margin, y, Content, 14f, shade);
            }

            var complete = g.PlacedPieces >= g.RequiredPieces;
            using var pieces = Text(complete ? SKColors.Black : new SKColor(180, 30, 30));
            canvas.DrawText(Clip(g.Machine, f.Normal, x[1] - x[0] - 6f), x[0] + 3f, y + 10.5f, SKTextAlign.Left, f.Normal, black);
            canvas.DrawText(Clip(g.Material, f.Normal, x[2] - x[1] - 6f), x[1], y + 10.5f, SKTextAlign.Left, f.Normal, black);
            canvas.DrawText(N(g.ThicknessMm), x[2], y + 10.5f, SKTextAlign.Left, f.Normal, black);
            canvas.DrawText(g.SheetCount.ToString(Inv), x[3], y + 10.5f, SKTextAlign.Left, f.Normal, black);
            canvas.DrawText($"{g.PlacedPieces.ToString(Inv)}/{g.RequiredPieces.ToString(Inv)}", x[4], y + 10.5f, SKTextAlign.Left, f.Bold, pieces);
            canvas.DrawText(Duration(g.TimeSeconds), x[5] + 70f, y + 10.5f, SKTextAlign.Right, f.Normal, black);
            canvas.DrawText(Kg(g.PartsMassKg), x[6] + 70f, y + 10.5f, SKTextAlign.Right, f.Normal, black);
            canvas.DrawText(Kg(g.SheetsMassKg), x[7], y + 10.5f, SKTextAlign.Right, f.Normal, black);
            y += 14f;
            i++;
        }

        return y;
    }

    private static readonly float[] PositionX = [Margin, Margin + 140f, Margin + 262f, Margin + 260f, Margin + 305f, Margin + 428f];

    private static float DrawPositionsHeader(SKCanvas canvas, Fonts f, float y)
    {
        using var bg = new SKPaint { Style = SKPaintStyle.Fill, Color = new SKColor(225, 230, 238) };
        canvas.DrawRect(Margin, y, Content, 15f, bg);
        using var black = Text(SKColors.Black);
        canvas.DrawText("Pozicija", PositionX[0] + 3f, y + 11f, SKTextAlign.Left, f.Bold, black);
        canvas.DrawText("Stroj · materijal · deb.", PositionX[1], y + 11f, SKTextAlign.Left, f.Bold, black);
        canvas.DrawText("Traženo", PositionX[3] + 40f, y + 11f, SKTextAlign.Right, f.Bold, black);
        canvas.DrawText("Složeno", PositionX[4] + 40f, y + 11f, SKTextAlign.Right, f.Bold, black);
        canvas.DrawText("Stanje", PositionX[4] + 48f, y + 11f, SKTextAlign.Left, f.Bold, black);
        canvas.DrawText("Limovi", PositionX[5], y + 11f, SKTextAlign.Left, f.Bold, black);
        return y + 15f;
    }

    private static void DrawPositionRow(SKCanvas canvas, Fonts f, JobReportPosition p, float y, bool shade)
    {
        if (shade)
        {
            using var bg = new SKPaint { Style = SKPaintStyle.Fill, Color = new SKColor(246, 248, 251) };
            canvas.DrawRect(Margin, y, Content, 14f, bg);
        }

        var missing = Math.Max(0, p.Required - p.Placed);
        using var black = Text(SKColors.Black);
        using var status = Text(missing > 0 ? new SKColor(180, 30, 30) : new SKColor(25, 110, 45));
        canvas.DrawText(Clip(p.Name, f.Normal, PositionX[1] - PositionX[0] - 6f), PositionX[0] + 3f, y + 10.5f, SKTextAlign.Left, f.Normal, black);
        var context = string.Join(" · ", new[] { p.Machine, p.Material, p.ThicknessMm > 0.0 ? N(p.ThicknessMm) : string.Empty }.Where(s => s.Length > 0));
        canvas.DrawText(
            Clip(context, f.Normal, PositionX[2] - PositionX[1] - 6f),
            PositionX[1], y + 10.5f, SKTextAlign.Left, f.Normal, black);
        canvas.DrawText(p.Required.ToString(Inv), PositionX[3] + 40f, y + 10.5f, SKTextAlign.Right, f.Normal, black);
        canvas.DrawText(p.Placed.ToString(Inv), PositionX[4] + 40f, y + 10.5f, SKTextAlign.Right, f.Normal, status);
        canvas.DrawText(
            missing > 0 ? $"NEDOSTAJE {missing.ToString(Inv)}" : "OK", PositionX[4] + 48f, y + 10.5f, SKTextAlign.Left, f.Bold, status);
        canvas.DrawText(Clip(p.SheetsText, f.Small, Margin + Content - PositionX[5]), PositionX[5], y + 10.5f, SKTextAlign.Left, f.Small, black);
    }

    private static void DrawRecapFooter(SKCanvas canvas, JobReport job, Fonts f)
    {
        using var grey = Text(new SKColor(120, 120, 120));
        canvas.DrawText(
            $"INOSTVOR · {job.JobName} · rekapitulacija · ispis {job.PrintedAt.ToString("dd.MM.yyyy HH:mm:ss", Inv)}",
            Margin, PageHeight - 14f, SKTextAlign.Left, f.Small, grey);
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
        => DrawHeaderCore(
            canvas, f, "IZVJEŠTAJ REZANJA", r.JobName,
            $"{r.SheetLabel}   ·   Broj ponavljanja: {r.RepeatCount.ToString(Inv)}", r.PrintedAt, r.LogoImage);

    private static float DrawHeaderCore(SKCanvas canvas, Fonts f, string title, string jobName, string subtitle, DateTime printedAt, byte[]? logoImage)
    {
        const float LogoW = 110f;
        const float LogoH = 52f;
        using var frame = Stroke(new SKColor(120, 120, 120), 0.8f);
        var logo = new SKRect(Margin, Margin, Margin + LogoW, Margin + LogoH);
        canvas.DrawRect(logo, frame);
        if (logoImage is { Length: > 0 } bytes && SKImage.FromEncodedData(bytes) is { } image)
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
        canvas.DrawText(title, x, Margin + 17f, SKTextAlign.Left, f.Title, black);
        canvas.DrawText($"JOB: {jobName}", x, Margin + 34f, SKTextAlign.Left, f.Bold, black);
        canvas.DrawText(subtitle, x, Margin + 48f, SKTextAlign.Left, f.Normal, black);

        var printed = printedAt.ToString("dd.MM.yyyy HH:mm:ss", Inv);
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
