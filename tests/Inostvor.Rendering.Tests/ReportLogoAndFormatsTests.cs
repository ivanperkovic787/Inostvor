using Inostvor.Rendering.Report;
using Shouldly;
using SkiaSharp;
using Xunit;

namespace Inostvor.Rendering.Tests;

/// <summary>Obrezivanje praznog ruba logotipa i sažetak dimenzija potrebnih limova u rekapitulaciji.</summary>
public sealed class ReportLogoAndFormatsTests
{
    private static SKImage Padded(int width, int height, SKRectI motif, SKColor background)
    {
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        surface.Canvas.Clear(background);
        using var paint = new SKPaint { Color = SKColors.DarkRed, Style = SKPaintStyle.Fill };
        surface.Canvas.DrawRect(motif, paint);
        return surface.Snapshot();
    }

    [Fact]
    public void ProzirniRub_SeOdrezeDoMotiva()
    {
        using var image = Padded(2000, 667, new SKRectI(800, 200, 1200, 450), SKColors.Transparent);

        using var trimmed = CuttingReportRenderer.TrimmedToContent(image);

        trimmed.ShouldNotBeNull();
        trimmed.Width.ShouldBeInRange(400, 460);
        trimmed.Height.ShouldBeInRange(250, 290);
    }

    [Fact]
    public void BijeliRub_SeOdrezeDoMotiva()
    {
        using var image = Padded(1000, 500, new SKRectI(400, 150, 600, 350), SKColors.White);

        using var trimmed = CuttingReportRenderer.TrimmedToContent(image);

        trimmed.ShouldNotBeNull();
        trimmed.Width.ShouldBeLessThan(260);
        trimmed.Height.ShouldBeLessThan(260);
    }

    [Fact]
    public void SlikaBezRuba_VracaNull()
    {
        using var image = Padded(100, 100, new SKRectI(0, 0, 100, 100), SKColors.White);

        CuttingReportRenderer.TrimmedToContent(image).ShouldBeNull();
    }

    [Fact]
    public void SlikaSamoOdPrazninog_VracaNull()
    {
        using var surface = SKSurface.Create(new SKImageInfo(50, 50));
        surface.Canvas.Clear(SKColors.Transparent);
        using var image = surface.Snapshot();

        CuttingReportRenderer.TrimmedToContent(image).ShouldBeNull();
    }

    private static CuttingReport Sheet(double w, double h, double t, int repeat = 1)
        => new() { SheetWidthMm = w, SheetHeightMm = h, ThicknessMm = t, RepeatCount = repeat };

    [Fact]
    public void DimenzijeLimova_GrupiraSeSlovimaIBrojemKomada()
    {
        var job = new JobReport
        {
            Sheets = [Sheet(600, 900, 2), Sheet(600, 900, 2), Sheet(1000, 2000, 2), Sheet(600, 900, 2, repeat: 2)],
        };

        var lines = CuttingReportRenderer.SheetFormats(job);

        lines.Count.ShouldBe(2);
        lines[0].ShouldBe("A) 600x900x2   4 kom");
        lines[1].ShouldBe("B) 1000x2000x2   1 kom");
    }

    [Fact]
    public void DimenzijeLimova_RazlicitaDebljinaJeZasebanFormat()
    {
        var job = new JobReport { Sheets = [Sheet(600, 900, 2), Sheet(600, 900, 3)] };

        CuttingReportRenderer.SheetFormats(job).Count.ShouldBe(2);
    }

    [Fact]
    public void DimenzijeLimova_BezLimova_JePrazno()
        => CuttingReportRenderer.SheetFormats(new JobReport()).ShouldBeEmpty();
}
