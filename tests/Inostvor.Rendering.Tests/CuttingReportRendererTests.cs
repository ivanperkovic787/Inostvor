using System.Text;
using Inostvor.Rendering.Report;
using Shouldly;
using Xunit;

namespace Inostvor.Rendering.Tests;

/// <summary>A4 izvještaj rezanja: izlaz je valjan PDF, i s malo i s puno pozicija (više stranica), i bez logotipa/masa.</summary>
public sealed class CuttingReportRendererTests
{
    private static CuttingReport Report(int parts, bool masses = true) => new()
    {
        JobName = "Test posao",
        SheetLabel = "Lim 1 od 2",
        RepeatCount = 3,
        SheetWidthMm = 3000,
        SheetHeightMm = 1500,
        Material = "Čelik",
        ThicknessMm = 5,
        Machine = "Plazma 1",
        Technology = "Čelik 5",
        PrintedAt = new DateTime(2026, 11, 14, 9, 8, 7),
        Parts = [.. Enumerable.Range(1, parts).Select(i =>
            new CuttingReportPart(i, $"Pozicija {i}", 100 + i, 50, 4500, masses ? 0.18 : null, []))],
        TotalTimeSeconds = 125.5,
        PierceCount = parts,
        CutLengthMm = 12345,
        RapidLengthMm = 6789,
        EmptyTravelMm = 1200,
        PartsMassKg = masses ? 1.2 : null,
        RemnantMassKg = masses ? 3.4 : null,
        ScrapMassKg = masses ? 0.5 : null,
        SheetMassKg = masses ? 5.1 : null,
        UtilizationPercent = 61.5,
        UtilizationWithoutRemnantPercent = 78.2,
        RemnantAreaMm2 = 500000,
    };

    private static byte[] Pdf(CuttingReport report)
    {
        using var stream = new MemoryStream();
        CuttingReportRenderer.WritePdf(stream, report);
        return stream.ToArray();
    }

    [Fact]
    public void MaloPozicija_DajeValjanPdf()
    {
        var bytes = Pdf(Report(3));

        bytes.Length.ShouldBeGreaterThan(500);
        Encoding.ASCII.GetString(bytes, 0, 5).ShouldBe("%PDF-");
    }

    [Fact]
    public void PunoPozicija_DajeViseStranica()
    {
        var one = Pdf(Report(3));
        var many = Pdf(Report(200));

        many.Length.ShouldBeGreaterThan(one.Length);
        Encoding.ASCII.GetString(many, 0, 5).ShouldBe("%PDF-");
    }

    [Fact]
    public void BezMasaIBezPozicija_NePuca()
    {
        Pdf(Report(0, masses: false)).Length.ShouldBeGreaterThan(500);
        Pdf(Report(2, masses: false)).Length.ShouldBeGreaterThan(500);
    }
}
