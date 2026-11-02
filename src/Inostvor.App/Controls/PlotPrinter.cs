using System.Drawing;
using System.Drawing.Printing;

namespace Inostvor.App.Controls;

/// <summary>Ispis na Windows pisač (System.Drawing.Printing): stranica je gotova bitmapa cijelog papira iz zajedničkog plot renderera.</summary>
internal static class PlotPrinter
{
    public static IReadOnlyList<string> Printers() => [.. PrinterSettings.InstalledPrinters.Cast<string>()];

    public static string? DefaultPrinter()
    {
        using var settings = new PrinterSettings();
        return settings.IsValid ? settings.PrinterName : null;
    }

    /// <summary>Šalje PNG stranice na pisač; <paramref name="paperWidthMm"/>/<paramref name="paperHeightMm"/> su mjere u orijentaciji ispisa.</summary>
    public static void Print(string printer, byte[] png, double paperWidthMm, double paperHeightMm, int copies, string title)
    {
        using var stream = new MemoryStream(png);
        using var image = Image.FromStream(stream);
        using var document = new PrintDocument { DocumentName = title };
        document.PrinterSettings.PrinterName = printer;
        document.PrinterSettings.Copies = (short)Math.Clamp(copies, 1, 99);
        if (!document.PrinterSettings.IsValid)
        {
            throw new InvalidOperationException("Pisač nije dostupan: " + printer);
        }

        document.DefaultPageSettings.Landscape = paperWidthMm > paperHeightMm;
        var shortSide = Math.Min(paperWidthMm, paperHeightMm) / 25.4 * 100.0;
        var longSide = Math.Max(paperWidthMm, paperHeightMm) / 25.4 * 100.0;
        PaperSize? best = null;
        var bestDistance = double.MaxValue;
        foreach (PaperSize candidate in document.PrinterSettings.PaperSizes)
        {
            var distance = Math.Abs(candidate.Width - shortSide) + Math.Abs(candidate.Height - longSide);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = candidate;
            }
        }

        if (best is not null && bestDistance < 60.0)
        {
            document.DefaultPageSettings.PaperSize = best;
        }

        document.PrintPage += (_, e) =>
        {
            if (e.Graphics is null)
            {
                return;
            }

            var hardX = e.PageSettings.HardMarginX;
            var hardY = e.PageSettings.HardMarginY;
            e.Graphics.DrawImage(image, -hardX, -hardY, e.PageBounds.Width, e.PageBounds.Height);
            e.HasMorePages = false;
        };
        document.Print();
    }
}
