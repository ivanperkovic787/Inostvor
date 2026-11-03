#pragma warning disable CS1591, RS0016 // zajednički PLOT za cijeli Inostvor; javni API se ne bilježi u PublicAPI dok se ne stabilizira
using System.Text.Json;

namespace Inostvor.Rendering.Plot;

/// <summary>Pamti zadnje postavke ispisa između pokretanja (JSON u %AppData%\Inostvor). Područje Window se ne pamti (vezano je uz crtež).</summary>
public static class PlotSettingsStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Inostvor", "plot-settings.json");

    /// <summary>Učitava spremljene postavke u <paramref name="settings"/>; nepostojeća ili oštećena datoteka ne mijenja ništa.</summary>
    public static void Load(PlotSettings settings, PlotStyleLibrary library, string? path = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(library);
        try
        {
            var file = path ?? DefaultPath;
            if (!File.Exists(file) || JsonSerializer.Deserialize<Dto>(File.ReadAllText(file), Json) is not { } d)
            {
                return;
            }

            settings.Destination = Enum.IsDefined(d.Destination) ? d.Destination : settings.Destination;
            settings.PrinterName = d.PrinterName ?? settings.PrinterName;
            settings.PaperName = PlotPapers.Find(d.PaperName ?? settings.PaperName).Name;
            settings.Landscape = d.Landscape;
            settings.UpsideDown = d.UpsideDown;
            settings.Inches = d.Inches;
            settings.Area = Enum.IsDefined(d.Area) && d.Area != PlotArea.Window ? d.Area : PlotArea.Extents;
            settings.FitToPaper = d.FitToPaper;
            settings.ScalePaper = d.ScalePaper > 0 ? d.ScalePaper : settings.ScalePaper;
            settings.ScaleDrawing = d.ScaleDrawing > 0 ? d.ScaleDrawing : settings.ScaleDrawing;
            settings.CenterPlot = d.CenterPlot;
            settings.OffsetX = d.OffsetX;
            settings.OffsetY = d.OffsetY;
            settings.UsePlotStyles = d.UsePlotStyles;
            settings.StyleTable = library.Find(d.StyleTable) ?? settings.StyleTable;
            settings.UseLineweights = d.UseLineweights;
            settings.DefaultLineweightMm = d.DefaultLineweightMm is > 0 and <= 5 ? d.DefaultLineweightMm : settings.DefaultLineweightMm;
            settings.Copies = Math.Clamp(d.Copies, 1, 99);
        }
#pragma warning disable CA1031 // oštećene postavke se jednostavno ignoriraju
        catch (Exception)
#pragma warning restore CA1031
        {
        }
    }

    public static void Save(PlotSettings settings, string? path = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        try
        {
            var file = path ?? DefaultPath;
            var directory = Path.GetDirectoryName(file);
            if (!string.IsNullOrEmpty(directory))
            {
                _ = Directory.CreateDirectory(directory);
            }

            var dto = new Dto
            {
                Destination = settings.Destination,
                PrinterName = settings.PrinterName,
                PaperName = settings.PaperName,
                Landscape = settings.Landscape,
                UpsideDown = settings.UpsideDown,
                Inches = settings.Inches,
                Area = settings.Area,
                FitToPaper = settings.FitToPaper,
                ScalePaper = settings.ScalePaper,
                ScaleDrawing = settings.ScaleDrawing,
                CenterPlot = settings.CenterPlot,
                OffsetX = settings.OffsetX,
                OffsetY = settings.OffsetY,
                UsePlotStyles = settings.UsePlotStyles,
                StyleTable = settings.StyleTable.Name,
                UseLineweights = settings.UseLineweights,
                DefaultLineweightMm = settings.DefaultLineweightMm,
                Copies = settings.Copies,
            };
            File.WriteAllText(file, JsonSerializer.Serialize(dto, Json));
        }
#pragma warning disable CA1031 // nemogućnost pamćenja postavki ne smije smetati ispisu
        catch (Exception)
#pragma warning restore CA1031
        {
        }
    }

    private sealed class Dto
    {
        public PlotDestination Destination { get; set; }

        public string? PrinterName { get; set; }

        public string? PaperName { get; set; }

        public bool Landscape { get; set; } = true;

        public bool UpsideDown { get; set; }

        public bool Inches { get; set; }

        public PlotArea Area { get; set; } = PlotArea.Extents;

        public bool FitToPaper { get; set; } = true;

        public double ScalePaper { get; set; } = 1;

        public double ScaleDrawing { get; set; } = 1;

        public bool CenterPlot { get; set; } = true;

        public double OffsetX { get; set; }

        public double OffsetY { get; set; }

        public bool UsePlotStyles { get; set; } = true;

        public string? StyleTable { get; set; }

        public bool UseLineweights { get; set; } = true;

        public double DefaultLineweightMm { get; set; } = 0.25;

        public int Copies { get; set; } = 1;
    }
}
