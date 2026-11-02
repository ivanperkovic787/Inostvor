using Inostvor.Core.Model.Geometry;
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering.Plot;
using Inostvor.Rendering.Scene;
using Shouldly;
using SkiaSharp;
using Xunit;

namespace Inostvor.Rendering.Tests;

/// <summary>Zajednički PLOT: izračun rasporeda (papir, mjerilo, centriranje, pomak) i renderer (PDF, bitmapa, slojevi, stil).</summary>
public sealed class PlotTests
{
    private static Contour Line(int id, string layer, double x1, double y1, double x2, double y2)
        => new(id, new Polyline2([new LineSeg(new Point2(x1, y1), new Point2(x2, y2))]), layer, ContourKind.Unclassified, closedByTolerance: false);

    private static RenderScene Scene(params Contour[] contours) => new(contours, [])
    {
        LayerColors = new Dictionary<string, uint>(StringComparer.Ordinal) { ["0"] = 0xFF0000, ["HID"] = 0x00FF00 },
        LayerLineweights = new Dictionary<string, int>(StringComparer.Ordinal) { ["0"] = 100, ["HID"] = 100 },
    };

    private static PlotSource Source(RenderScene scene) => new()
    {
        Scene = scene,
        Title = "t",
        Extents = new Aabb(0, 0, 100, 50),
        Display = new Aabb(0, 0, 200, 100),
    };

    [Fact]
    public void Raspored_Fit_A4Landscape_UklapaUnutarRubova()
    {
        var settings = new PlotSettings { PaperName = "A4", Landscape = true, FitToPaper = true };

        var layout = PlotLayoutCalculator.Compute(settings, new Aabb(0, 0, 100, 50));

        layout.Valid.ShouldBeTrue();
        layout.PaperWidthMm.ShouldBe(297, 1e-9);
        layout.PaperHeightMm.ShouldBe(210, 1e-9);
        layout.Scale.ShouldBe(2.87, 1e-9); // (297 - 10) / 100
        layout.Overflows.ShouldBeFalse();
    }

    [Fact]
    public void Raspored_Portrait_ZamjenjujeStranice()
    {
        var layout = PlotLayoutCalculator.Compute(new PlotSettings { PaperName = "A3", Landscape = false }, new Aabb(0, 0, 10, 10));

        layout.PaperWidthMm.ShouldBe(297, 1e-9);
        layout.PaperHeightMm.ShouldBe(420, 1e-9);
    }

    [Fact]
    public void Raspored_MjeriloIPomak_InchPretvaraUMilimetre()
    {
        var settings = new PlotSettings { FitToPaper = false, ScalePaper = 1, ScaleDrawing = 2, CenterPlot = false, OffsetX = 1, OffsetY = 0.5, Inches = true };

        var layout = PlotLayoutCalculator.Compute(settings, new Aabb(0, 0, 100, 50));

        layout.Scale.ShouldBe(12.7, 1e-9); // 1 inch = 25,4 mm za 2 jedinice
        layout.OffsetXMm.ShouldBe(PlotLayoutCalculator.PrintableMarginMm + 25.4, 1e-9);
        layout.OffsetYMm.ShouldBe(PlotLayoutCalculator.PrintableMarginMm + 12.7, 1e-9);
        layout.Overflows.ShouldBeTrue(); // 1270 mm ne stane na A4
    }

    [Fact]
    public void Raspored_Centriranje_StavljaIspisNaSredinuPapira()
    {
        var settings = new PlotSettings { FitToPaper = false, ScalePaper = 1, ScaleDrawing = 1, CenterPlot = true };

        var layout = PlotLayoutCalculator.Compute(settings, new Aabb(0, 0, 100, 50));

        layout.OffsetXMm.ShouldBe((297 - 100) / 2.0, 1e-9);
        layout.OffsetYMm.ShouldBe((210 - 50) / 2.0, 1e-9);
    }

    [Fact]
    public void Raspored_NevaljanoMjerilo_NijeValjan()
    {
        var layout = PlotLayoutCalculator.Compute(new PlotSettings { FitToPaper = false, ScaleDrawing = 0 }, new Aabb(0, 0, 10, 10));

        layout.Valid.ShouldBeFalse();
    }

    [Fact]
    public void Podrucje_NedostupnoIliPrazno_JeNull()
    {
        var source = Source(Scene());
        PlotLayoutCalculator.ResolveArea(new PlotSettings { Area = PlotArea.Limits }, source).ShouldBeNull();
        PlotLayoutCalculator.ResolveArea(new PlotSettings { Area = PlotArea.Window, WindowMinX = 5, WindowMaxX = 5, WindowMinY = 0, WindowMaxY = 9 }, source).ShouldBeNull();
        PlotLayoutCalculator.ResolveArea(new PlotSettings { Area = PlotArea.Extents }, source)!.Value.Width.ShouldBe(100, 1e-9);
        PlotLayoutCalculator.ResolveArea(new PlotSettings { Area = PlotArea.Display }, source)!.Value.Width.ShouldBe(200, 1e-9);
    }

    [Fact]
    public void Podrucje_Window_NormaliziraRedoslijedKutova()
    {
        var area = PlotLayoutCalculator.ResolveArea(
            new PlotSettings { Area = PlotArea.Window, WindowMinX = 10, WindowMinY = 20, WindowMaxX = 0, WindowMaxY = 0 },
            Source(Scene()));

        area!.Value.MinX.ShouldBe(0);
        area!.Value.MaxY.ShouldBe(20);
    }

    [Fact]
    public void Pdf_ImaPotpisIStranicu()
    {
        var scene = Scene(Line(1, "0", 0, 0, 100, 50));
        var settings = new PlotSettings();
        var layout = PlotLayoutCalculator.Compute(settings, new Aabb(0, 0, 100, 50));
        using var stream = new MemoryStream();

        PlotRenderer.WritePdf(stream, scene, layout, settings, [], "naslov");

        var bytes = stream.ToArray();
        bytes.Length.ShouldBeGreaterThan(200);
        System.Text.Encoding.ASCII.GetString(bytes, 0, 5).ShouldBe("%PDF-");
    }

    [Fact]
    public void Bitmapa_CrtaLiniju_SlojBezIspisaSePreskace()
    {
        var scene = Scene(Line(1, "0", 0, 25, 100, 25), Line(2, "HID", 0, 10, 100, 10));
        var settings = new PlotSettings { StyleTable = PlotStyleTables.Color };
        var layout = PlotLayoutCalculator.Compute(settings, new Aabb(0, 0, 100, 50));

        using var all = PlotRenderer.RenderBitmap(scene, layout, settings, [], 50, paperFrame: false);
        using var withoutHid = PlotRenderer.RenderBitmap(scene, layout, settings, ["HID"], 50, paperFrame: false);

        Count(all, c => c.Green > 200 && c.Red < 80).ShouldBeGreaterThan(0);
        Count(withoutHid, c => c.Green > 200 && c.Red < 80).ShouldBe(0);
        Count(withoutHid, c => c.Red > 200 && c.Green < 80).ShouldBeGreaterThan(0);
    }

    [Fact]
    public void Bitmapa_CrnoBijeliStil_SveJeCrno()
    {
        var scene = Scene(Line(1, "0", 0, 25, 100, 25));
        var settings = new PlotSettings { UsePlotStyles = true, StyleTable = PlotStyleTables.Monochrome };
        var layout = PlotLayoutCalculator.Compute(settings, new Aabb(0, 0, 100, 50));

        using var bitmap = PlotRenderer.RenderBitmap(scene, layout, settings, [], 50, paperFrame: false);

        Count(bitmap, c => c.Red > 200 && c.Green < 80).ShouldBe(0);
        Count(bitmap, c => c.Red < 40 && c.Green < 40 && c.Blue < 40).ShouldBeGreaterThan(0);
    }

    [Fact]
    public void Bitmapa_StilIsklucen_ZadrzavaBojeObjekata()
    {
        var scene = Scene(Line(1, "0", 0, 25, 100, 25));
        var settings = new PlotSettings { UsePlotStyles = false, StyleTable = PlotStyleTables.Monochrome };
        var layout = PlotLayoutCalculator.Compute(settings, new Aabb(0, 0, 100, 50));

        using var bitmap = PlotRenderer.RenderBitmap(scene, layout, settings, [], 50, paperFrame: false);

        Count(bitmap, c => c.Red > 200 && c.Green < 80).ShouldBeGreaterThan(0);
    }

    [Fact]
    public void Bitmapa_Okrenuto_PremjestaLinijuNaSuprotnuStranu()
    {
        var scene = Scene(Line(1, "0", 0, 1, 100, 1)); // pri dnu prozora
        var normal = new PlotSettings { CenterPlot = false, FitToPaper = false, ScalePaper = 1, ScaleDrawing = 1 };
        var flipped = new PlotSettings { CenterPlot = false, FitToPaper = false, ScalePaper = 1, ScaleDrawing = 1, UpsideDown = true };
        var area = new Aabb(0, 0, 100, 50);

        using var a = PlotRenderer.RenderBitmap(scene, PlotLayoutCalculator.Compute(normal, area), normal, [], 50, paperFrame: false);
        using var b = PlotRenderer.RenderBitmap(scene, PlotLayoutCalculator.Compute(flipped, area), flipped, [], 50, paperFrame: false);

        // normalno: linija je pri dnu papira (donja polovica bitmape); okrenuto: pri vrhu
        CountRows(a, 0, a.Height / 2).ShouldBe(0);
        CountRows(a, a.Height / 2, a.Height).ShouldBeGreaterThan(0);
        CountRows(b, 0, b.Height / 2).ShouldBeGreaterThan(0);
        CountRows(b, b.Height / 2, b.Height).ShouldBe(0);
    }

    [Fact]
    public void Png_JeValjanaSlika()
    {
        var settings = new PlotSettings();
        var layout = PlotLayoutCalculator.Compute(settings, new Aabb(0, 0, 100, 50));

        var png = PlotRenderer.RenderPng(Scene(Line(1, "0", 0, 0, 100, 50)), layout, settings, [], 40);

        using var decoded = SKBitmap.Decode(png);
        decoded.Width.ShouldBeGreaterThan(100);
    }

    private static int Count(SKBitmap bitmap, Func<SKColor, bool> predicate)
    {
        var count = 0;
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                if (predicate(bitmap.GetPixel(x, y)))
                {
                    count++;
                }
            }
        }

        return count;
    }

    private static int CountRows(SKBitmap bitmap, int fromY, int toY)
    {
        var count = 0;
        for (var y = fromY; y < toY; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                if (bitmap.GetPixel(x, y).Red > 100 && bitmap.GetPixel(x, y).Green < 100)
                {
                    count++;
                }
            }
        }

        return count;
    }
}
