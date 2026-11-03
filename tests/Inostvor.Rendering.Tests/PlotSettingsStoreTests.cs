using Inostvor.Rendering.Plot;
using Shouldly;
using Xunit;

namespace Inostvor.Rendering.Tests;

/// <summary>Plot pamti zadnje postavke ispisa između pokretanja.</summary>
public sealed class PlotSettingsStoreTests
{
    [Fact]
    public void Postavke_SpremiIUcitaj_VracajuIsto()
    {
        var dir = Path.Combine(Path.GetTempPath(), "inostvor-plotsettings-" + Guid.NewGuid().ToString("N"));
        var file = Path.Combine(dir, "s.json");
        try
        {
            var library = new PlotStyleLibrary(Path.Combine(dir, "styles"));
            var saved = new PlotSettings
            {
                Destination = PlotDestination.Printer,
                PrinterName = "EPSON",
                PaperName = "A3",
                Landscape = false,
                UpsideDown = true,
                Inches = true,
                Area = PlotArea.Display,
                FitToPaper = false,
                ScalePaper = 2,
                ScaleDrawing = 5,
                CenterPlot = false,
                OffsetX = 3,
                OffsetY = 4,
                StyleTable = PlotStyleTables.Monochrome,
                UseLineweights = false,
                DefaultLineweightMm = 0.35,
                Copies = 3,
            };

            PlotSettingsStore.Save(saved, file);
            var loaded = new PlotSettings();
            PlotSettingsStore.Load(loaded, library, file);

            loaded.Destination.ShouldBe(PlotDestination.Printer);
            loaded.PrinterName.ShouldBe("EPSON");
            loaded.PaperName.ShouldBe("A3");
            loaded.Landscape.ShouldBeFalse();
            loaded.UpsideDown.ShouldBeTrue();
            loaded.Inches.ShouldBeTrue();
            loaded.Area.ShouldBe(PlotArea.Display);
            loaded.FitToPaper.ShouldBeFalse();
            loaded.ScalePaper.ShouldBe(2);
            loaded.ScaleDrawing.ShouldBe(5);
            loaded.CenterPlot.ShouldBeFalse();
            loaded.OffsetX.ShouldBe(3);
            loaded.StyleTable.Name.ShouldBe(PlotStyleTables.Monochrome.Name);
            loaded.UseLineweights.ShouldBeFalse();
            loaded.DefaultLineweightMm.ShouldBe(0.35);
            loaded.Copies.ShouldBe(3);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public void Postavke_OstecenaDatoteka_ZadrzavaZadano()
    {
        var file = Path.Combine(Path.GetTempPath(), "inostvor-plotsettings-bad-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(file, "{ ovo nije json");
            var settings = new PlotSettings();

            PlotSettingsStore.Load(settings, new PlotStyleLibrary(Path.GetTempPath()), file);

            settings.PaperName.ShouldBe("A4");
            settings.FitToPaper.ShouldBeTrue();
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void Postavke_AreaWindow_SeNePamti()
    {
        var file = Path.Combine(Path.GetTempPath(), "inostvor-plotsettings-w-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            PlotSettingsStore.Save(new PlotSettings { Area = PlotArea.Window }, file);
            var loaded = new PlotSettings();

            PlotSettingsStore.Load(loaded, new PlotStyleLibrary(Path.GetTempPath()), file);

            loaded.Area.ShouldBe(PlotArea.Display);
        }
        finally
        {
            File.Delete(file);
        }
    }
}
