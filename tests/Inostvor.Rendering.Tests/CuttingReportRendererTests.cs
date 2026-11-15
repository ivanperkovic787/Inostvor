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

    private static JobReport Job(int positions, int missing, int sheets) => new()
    {
        JobName = "Test posao",
        PrintedAt = new DateTime(2026, 11, 14, 9, 8, 7),
        Groups =
        [
            new JobReportGroup("Plazma 1", "Čelik", 5, sheets, positions * 4, (positions * 4) - missing, 600, 12.5, 40.0),
            new JobReportGroup("Plazma 1", "Inox", 3, 1, 4, 4, null, null, null),
        ],
        Positions =
        [
            .. Enumerable.Range(1, positions).Select(i => new JobReportPosition(
                $"Pozicija {i}", "Plazma 1", "Čelik", 5, 4, i <= missing ? 3 : 4, "Lim 1 od 2: 3 · Lim 2 od 2: 1")),
            new JobReportPosition("Neklaširano", "nije klasificirano", string.Empty, 0, 2, 0, "—"),
        ],
        Sheets = [.. Enumerable.Range(0, sheets).Select(_ => Report(3))],
    };

    [Fact]
    public void Job_SvePozicijeSlozene_StatusJeOk()
    {
        var job = Job(5, missing: 0, sheets: 1) with { Positions = [.. Job(5, 0, 1).Positions.Take(5)] };

        job.AllPlaced.ShouldBeTrue();
        job.MissingPieces.ShouldBe(0);
    }

    [Fact]
    public void Job_NedostajuKomadi_ZbrajaNedostajuce()
    {
        var job = Job(5, missing: 2, sheets: 1);

        job.AllPlaced.ShouldBeFalse();
        job.MissingPieces.ShouldBe(2 + 2);   // 2 pozicije fale po 1 + neklasificirana 2
    }

    [Fact]
    public void Job_PdfImaRekapitulacijuIStraniceLimova()
    {
        var oneSheet = Pdf(Job(5, 0, 1));
        var threeSheets = Pdf(Job(5, 0, 3));

        Encoding.ASCII.GetString(oneSheet, 0, 5).ShouldBe("%PDF-");
        threeSheets.Length.ShouldBeGreaterThan(oneSheet.Length);
    }

    [Fact]
    public void Job_PunoPozicijaLomiRekapitulacijuNaViseStranica()
    {
        var few = Pdf(Job(3, 0, 1));
        var many = Pdf(Job(300, 5, 1));

        many.Length.ShouldBeGreaterThan(few.Length);
    }

    [Fact]
    public void Job_BezLimovaIBezPozicija_NePuca()
    {
        var empty = new JobReport { JobName = "Prazno", PrintedAt = DateTime.Now };
        using var stream = new MemoryStream();

        Should.NotThrow(() => CuttingReportRenderer.WritePdf(stream, empty));
        stream.Length.ShouldBeGreaterThan(300);
        empty.AllPlaced.ShouldBeTrue();
    }

    private static byte[] Pdf(JobReport job)
    {
        using var stream = new MemoryStream();
        CuttingReportRenderer.WritePdf(stream, job);
        return stream.ToArray();
    }

    [Fact]
    public void BezMasaIBezPozicija_NePuca()
    {
        Pdf(Report(0, masses: false)).Length.ShouldBeGreaterThan(500);
        Pdf(Report(2, masses: false)).Length.ShouldBeGreaterThan(500);
    }
}
