#pragma warning disable CS1591, RS0016 // zajednički PLOT za cijeli Inostvor; javni API se ne bilježi u PublicAPI dok se ne stabilizira
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering.Scene;

namespace Inostvor.Rendering.Plot;

/// <summary>Područje ispisa (kao u AutoCAD-u).</summary>
public enum PlotArea
{
    Display,
    Extents,
    Limits,
    Window,
}

public enum PlotDestination
{
    Pdf,
    Printer,
}

public sealed record PlotPaper(string Name, double WidthMm, double HeightMm)
{
    public override string ToString() => Name;
}

public static class PlotPapers
{
    public static IReadOnlyList<PlotPaper> All { get; } =
    [
        new("A0", 841, 1189),
        new("A1", 594, 841),
        new("A2", 420, 594),
        new("A3", 297, 420),
        new("A4", 210, 297),
        new("A5", 148, 210),
        new("Letter", 215.9, 279.4),
        new("Legal", 215.9, 355.6),
        new("Tabloid (11x17)", 279.4, 431.8),
    ];

    public static PlotPaper Find(string name) => All.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) ?? All[4];
}

/// <summary>Što modul (CAD, JOB, nesting…) može ponuditi plot dijalogu: scena i područja. Nedostupna područja su <c>null</c> (opcija se onemogući).</summary>
public sealed class PlotSource
{
    public required RenderScene Scene { get; init; }

    public required string Title { get; init; }

    public Aabb? Extents { get; init; }

    public Aabb? Display { get; init; }

    public Aabb? Limits { get; init; }

    /// <summary>Slojevi s isključenim ispisom (Plot = false).</summary>
    public IReadOnlyCollection<string> NonPlotLayers { get; init; } = [];

    /// <summary>Modul ima debljine linija po objektu/sloju.</summary>
    public bool SupportsLineweights { get; init; } = true;
}

/// <summary>Postavke plot dijaloga (promjenjive, dijalog ih veže izravno).</summary>
public sealed class PlotSettings
{
    public PlotDestination Destination { get; set; } = PlotDestination.Pdf;

    public string? PrinterName { get; set; }

    public string PaperName { get; set; } = "A4";

    public bool Landscape { get; set; } = true;

    public bool UpsideDown { get; set; }

    /// <summary>Jedinice papira: mm (false) ili inch (true).</summary>
    public bool Inches { get; set; }

    public PlotArea Area { get; set; } = PlotArea.Extents;

    public double WindowMinX { get; set; }

    public double WindowMinY { get; set; }

    public double WindowMaxX { get; set; } = 100;

    public double WindowMaxY { get; set; } = 100;

    /// <summary>Je li prozor (Window) ikad označen na crtežu; do tada je područje Window nedostupno.</summary>
    public bool HasWindow { get; set; }

    public bool FitToPaper { get; set; } = true;

    /// <summary>Mjerilo: <see cref="ScalePaper"/> jedinica papira = <see cref="ScaleDrawing"/> jedinica crteža.</summary>
    public double ScalePaper { get; set; } = 1;

    public double ScaleDrawing { get; set; } = 1;

    public bool CenterPlot { get; set; } = true;

    public double OffsetX { get; set; }

    public double OffsetY { get; set; }

    public bool UsePlotStyles { get; set; } = true;

    /// <summary>Tablica stilova ispisa; vrijedi samo kad je <see cref="UsePlotStyles"/> uključeno.</summary>
    public PlotStyleTable StyleTable { get; set; } = PlotStyleTables.Color;

    public bool UseLineweights { get; set; } = true;

    /// <summary>Debljina za objekte bez zadane debljine (mm).</summary>
    public double DefaultLineweightMm { get; set; } = 0.25;

    public int Copies { get; set; } = 1;

    public PlotStyleTable EffectiveStyleTable => UsePlotStyles ? StyleTable : PlotStyleTables.Color;
}

/// <summary>Izračunat raspored: papir (mm), prozor crteža, mjerilo (mm papira po jedinici crteža) i pomak prozora na papiru (mm).</summary>
public readonly record struct PlotLayout(
    double PaperWidthMm,
    double PaperHeightMm,
    double MinX,
    double MinY,
    double MaxX,
    double MaxY,
    double Scale,
    double OffsetXMm,
    double OffsetYMm,
    bool UpsideDown,
    bool Valid)
{
    public double PlottedWidthMm => (MaxX - MinX) * Scale;

    public double PlottedHeightMm => (MaxY - MinY) * Scale;

    /// <summary>Crtež ne stane na papir pri zadanom mjerilu/pomaku.</summary>
    public bool Overflows =>
        OffsetXMm < -1e-6 || OffsetYMm < -1e-6
        || OffsetXMm + PlottedWidthMm > PaperWidthMm + 1e-6
        || OffsetYMm + PlottedHeightMm > PaperHeightMm + 1e-6;
}

public static class PlotLayoutCalculator
{
    /// <summary>Nepisivi rub papira (mm); „Fit" i centriranje računaju unutar njega.</summary>
    public const double PrintableMarginMm = 5.0;

    private const double MmPerInch = 25.4;

    /// <summary>Područje u svjetskim koordinatama za postavke; <c>null</c> kad je područje nedostupno ili degenerirano.</summary>
    public static Aabb? ResolveArea(PlotSettings settings, PlotSource source)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(source);
        Aabb? area = settings.Area switch
        {
            PlotArea.Display => source.Display,
            PlotArea.Extents => source.Extents,
            PlotArea.Limits => source.Limits,
            _ => new Aabb(
                Math.Min(settings.WindowMinX, settings.WindowMaxX),
                Math.Min(settings.WindowMinY, settings.WindowMaxY),
                Math.Max(settings.WindowMinX, settings.WindowMaxX),
                Math.Max(settings.WindowMinY, settings.WindowMaxY)),
        };
        return area is { } a && a.Width > 1e-9 && a.Height > 1e-9 && double.IsFinite(a.Width) && double.IsFinite(a.Height) ? a : null;
    }

    public static PlotLayout Compute(PlotSettings settings, Aabb area)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var paper = PlotPapers.Find(settings.PaperName);
        var pw = settings.Landscape ? Math.Max(paper.WidthMm, paper.HeightMm) : Math.Min(paper.WidthMm, paper.HeightMm);
        var ph = settings.Landscape ? Math.Min(paper.WidthMm, paper.HeightMm) : Math.Max(paper.WidthMm, paper.HeightMm);
        var unit = settings.Inches ? MmPerInch : 1.0;

        double scale;
        if (settings.FitToPaper)
        {
            scale = Math.Min((pw - (2 * PrintableMarginMm)) / area.Width, (ph - (2 * PrintableMarginMm)) / area.Height);
        }
        else
        {
            scale = settings.ScaleDrawing > 0 ? settings.ScalePaper * unit / settings.ScaleDrawing : 0;
        }

        if (!(scale > 0) || !double.IsFinite(scale))
        {
            return new PlotLayout(pw, ph, area.MinX, area.MinY, area.MaxX, area.MaxY, 0, 0, 0, settings.UpsideDown, false);
        }

        var w = area.Width * scale;
        var h = area.Height * scale;
        var ox = settings.CenterPlot ? (pw - w) / 2.0 : PrintableMarginMm + (settings.OffsetX * unit);
        var oy = settings.CenterPlot ? (ph - h) / 2.0 : PrintableMarginMm + (settings.OffsetY * unit);
        return new PlotLayout(pw, ph, area.MinX, area.MinY, area.MaxX, area.MaxY, scale, ox, oy, settings.UpsideDown, true);
    }
}
