using Inostvor.Core.Model.Geometry;
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering.Plot;
using Inostvor.Rendering.Scene;
using Shouldly;
using SkiaSharp;
using Xunit;

namespace Inostvor.Rendering.Tests;

/// <summary>Stilovi ispisa: tablica po boji (boja, debljina, tip linije, screening, sivo), ugrađene tablice i spremanje u JSON.</summary>
public sealed class PlotStyleTests
{
    private static RenderScene SceneWithRed() => new(
        [new Contour(1, new Polyline2([new LineSeg(new Point2(0, 25), new Point2(100, 25))]), "0", ContourKind.Unclassified, closedByTolerance: false)],
        [])
    {
        LayerColors = new Dictionary<string, uint>(StringComparer.Ordinal) { ["0"] = 0xFF0000 },
        LayerLineweights = new Dictionary<string, int>(StringComparer.Ordinal) { ["0"] = 100 },
    };

    private static SKBitmap Render(PlotStyleTable table)
    {
        var settings = new PlotSettings { StyleTable = table };
        var layout = PlotLayoutCalculator.Compute(settings, new Aabb(0, 0, 100, 50));
        return PlotRenderer.RenderBitmap(SceneWithRed(), layout, settings, [], 50, paperFrame: false);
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

    [Fact]
    public void Tablica_Resolve_BojaIliZadano()
    {
        var table = PlotStyleTables.TechnicalByColor;

        table.Resolve(0xFF0000).LineweightMm.ShouldBe(0.50);
        table.Resolve(0x00FFFF).LineweightMm.ShouldBe(0.18);
        table.Resolve(0x123456).LineweightMm.ShouldBe(0.25); // zadani redak
    }

    [Fact]
    public void Ugradjene_ImajuJedinstvenaImena()
    {
        PlotStyleTables.BuiltIn.Select(t => t.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count().ShouldBe(PlotStyleTables.BuiltIn.Count);
        PlotStyleTables.BuiltIn.ShouldAllBe(t => t.IsBuiltIn);
    }

    [Fact]
    public void Boja_Screening_MijesaSBijelim()
    {
        var c = PlotRenderer.ResolveColor(0xFF0000, new PlotStyleEntry(Screening: 50));

        c.Red.ShouldBe((byte)255);
        ((double)c.Green).ShouldBe(128, 1);
        ((double)c.Blue).ShouldBe(128, 1);
    }

    [Fact]
    public void Boja_Sivo_IzjednacujeKanale()
    {
        var c = PlotRenderer.ResolveColor(0xFF0000, new PlotStyleEntry(Grayscale: true));

        c.Red.ShouldBe(c.Green);
        c.Green.ShouldBe(c.Blue);
        ((double)c.Red).ShouldBe(76, 1); // 0,299 * 255
    }

    [Fact]
    public void Boja_BijelaBezStila_PostajeCrna_ZadanaBojaStilaImaPrednost()
    {
        PlotRenderer.ResolveColor(0xFFFFFF, new PlotStyleEntry()).ShouldBe(SKColors.Black);
        PlotRenderer.ResolveColor(0xFFFFFF, new PlotStyleEntry(Color: 0x0000FF)).Blue.ShouldBe((byte)255);
    }

    [Fact]
    public void Bitmapa_TablicaPoBoji_PrebojavaICrnoIzvlaciDebljinu()
    {
        var table = new PlotStyleTable(
            "t",
            string.Empty,
            new PlotStyleEntry(),
            new Dictionary<uint, PlotStyleEntry> { [0xFF0000] = new(Color: 0x0000FF, LineweightMm: 2.0) });

        using var bitmap = Render(table);

        Count(bitmap, c => c.Blue > 200 && c.Red < 80).ShouldBeGreaterThan(0);
        Count(bitmap, c => c.Red > 200 && c.Green < 80).ShouldBe(0);
    }

    [Fact]
    public void Bitmapa_DebljinaIzStila_DebljaLinijaImaViseTockica()
    {
        var thin = new PlotStyleTable("a", string.Empty, new PlotStyleEntry(LineweightMm: 0.1));
        var thick = new PlotStyleTable("b", string.Empty, new PlotStyleEntry(LineweightMm: 2.0));

        using var a = Render(thin);
        using var b = Render(thick);

        Count(b, c => c.Red > 150 && c.Green < 150).ShouldBeGreaterThan(Count(a, c => c.Red > 150 && c.Green < 150));
    }

    [Fact]
    public void Biblioteka_SpremaCitaIBrise()
    {
        var dir = Path.Combine(Path.GetTempPath(), "inostvor-plotstyles-" + Guid.NewGuid().ToString("N"));
        try
        {
            var library = new PlotStyleLibrary(dir);
            var table = new PlotStyleTable(
                "Moja tablica",
                "opis",
                new PlotStyleEntry(Color: 0x000000, LineweightMm: 0.3, Screening: 80),
                new Dictionary<uint, PlotStyleEntry> { [0x00FF00] = new(Grayscale: true, Linetype: "Dashed") });

            library.Save(table);
            var loaded = library.Find("moja tablica");

            loaded.ShouldNotBeNull();
            loaded.IsBuiltIn.ShouldBeFalse();
            loaded.Description.ShouldBe("opis");
            loaded.Default.LineweightMm.ShouldBe(0.3);
            loaded.Default.Screening.ShouldBe(80);
            loaded.Resolve(0x00FF00).Grayscale.ShouldBeTrue();
            loaded.Resolve(0x00FF00).Linetype.ShouldBe("Dashed");
            library.All().Count.ShouldBe(PlotStyleTables.BuiltIn.Count + 1);

            library.Delete("Moja tablica").ShouldBeTrue();
            library.Find("Moja tablica").ShouldBeNull();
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
    public void Biblioteka_ImeUgradjeneTablice_NijeDopusteno()
    {
        var library = new PlotStyleLibrary(Path.Combine(Path.GetTempPath(), "inostvor-plotstyles-x"));

        Should.Throw<InvalidOperationException>(() => library.Save(new PlotStyleTable("Crno-bijelo", string.Empty, new PlotStyleEntry())));
    }

    [Fact]
    public void Biblioteka_OstecenaDatoteka_SePreskace()
    {
        var dir = Path.Combine(Path.GetTempPath(), "inostvor-plotstyles-" + Guid.NewGuid().ToString("N"));
        try
        {
            _ = Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "kvar.json"), "{ ovo nije json");

            new PlotStyleLibrary(dir).All().Count.ShouldBe(PlotStyleTables.BuiltIn.Count);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
