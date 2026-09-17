using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// Manufacturing Report (ADR-010 korak 4): zaseban builder agregira doprinose (sažetak +
/// upozorenja) po opsegu Job. Metrike su množene količinom dijela; status se izvodi iz
/// najteže severity. Proširivo — nova metrika = novi IReportContributor bez refaktora.
/// </summary>
public sealed class ManufacturingReportTests
{
    private static ManufacturingReportBuilder Builder()
        => new([new JobSummaryContributor(), new JobWarningsContributor()]);

    private static PartToolpath Toolpath(int pierces, double cut, double rapid, double timeSeconds)
        => new()
        {
            Program = new ToolpathProgram([], [], TechnologySettings.Default,
                new ToolpathStatistics(cut, rapid, timeSeconds, 0, 0, pierces)),
        };

    private static JobPartResult PartOf(int quantity, PartToolpath toolpath, IReadOnlyList<ManufacturingFinding> review, ValidationReport validation)
    {
        var part = new Part
        {
            Name = "P",
            Source = PartSource.FromShape("x", new Dictionary<string, double>()),
            Material = "S235",
            ThicknessMm = 3.0,
            Quantity = quantity,
        };
        var result = new PartResult { PartId = part.Id, Validation = validation, Review = review, Toolpaths = [toolpath] };
        return new JobPartResult { Part = part, Result = result };
    }

    private static ManufacturingReport Build(params JobPartResult[] parts)
        => Builder().Build(new ReportContext { Scope = ReportScope.Job, Job = new JobResult { Parts = parts } });

    [Fact]
    public void Job_AgregiraMetrikePoKolicini_IStatusUpozorenja()
    {
        var finding = new ManufacturingFinding(ValidationSeverity.Warning, "LEAD_OMITTED", "m", 0, null, []);
        var report = Build(PartOf(2, Toolpath(pierces: 3, cut: 1000, rapid: 200, timeSeconds: 90), [finding], new ValidationReport([])));

        report.Status.ShouldBe(ReadinessStatus.ReadyWithWarnings);

        var summary = report.Sections.Single(s => s.Title == "Sažetak posla");
        summary.Lines.Single(l => l.Label == "Pierces").Value.ShouldBe("6");         // 3 × 2
        summary.Lines.Single(l => l.Label == "Duljina reza").Value.ShouldBe("2000");  // 1000 × 2
        summary.Lines.Single(l => l.Label == "Procj. vrijeme").Value.ShouldBe("3 min 0 s"); // 90 × 2 = 180 s
        report.Warnings.ShouldContain(f => f.Code == "LEAD_OMITTED");
    }

    [Fact]
    public void Job_BezNalaza_StatusReady()
    {
        var report = Build(PartOf(1, Toolpath(1, 500, 100, 30), [], new ValidationReport([])));

        report.Status.ShouldBe(ReadinessStatus.Ready);
        report.Warnings.ShouldBeEmpty();
    }

    [Fact]
    public void Job_ValidacijskaGreska_StatusNotReady()
    {
        var invalid = new ValidationReport([new ValidationIssue(ValidationSeverity.Error, "OPEN_CONTOUR", "otvorena kontura")]);
        var report = Build(PartOf(1, Toolpath(1, 100, 50, 10), [], invalid));

        report.Status.ShouldBe(ReadinessStatus.NotReady);
        report.Warnings.ShouldContain(f => f.Code == "VALIDATION_ERRORS");
    }

    [Fact]
    public void PogresanOpseg_NemaDoprinosa()
    {
        var report = Builder().Build(new ReportContext { Scope = ReportScope.Sheet });

        report.Sections.ShouldBeEmpty();
        report.Status.ShouldBe(ReadinessStatus.Ready);
    }

    // PROMIJENJEN TEST (N2c, odluka A1): prije je lim nosio vlastiti Width/Height i test je slao samo raspored.
    // Sada je jedini autoritet za dimenzije ZALIHA, pa izvještaj mora dobiti i projekt — inače lim nema
    // razrješive dimenzije i namjerno se preskače (radije izostavljen nego uračunat po zastarjeloj brojci).
    [Fact]
    public void Nesting_Iskoristenost_OtpadIUnplaced_USekcijiIUpozorenju()
    {
        var stock = new SheetStock { Material = "S235", ThicknessMm = 5.0, Width = 100.0, Height = 100.0 };
        var layout = new NestingLayout
        {
            Sheets = [new NestedSheet { SheetStockId = stock.Id, Utilization = 0.42 }],
            Unplaced = [new UnplacedPart { PartId = Guid.NewGuid(), Quantity = 2 }],
        };
        var builder = new ManufacturingReportBuilder([new SheetUtilizationContributor()]);

        var report = builder.Build(new ReportContext
        {
            Scope = ReportScope.Job,
            Nesting = layout,
            Project = new ProjectDocument { Name = "Posao", Sheets = [stock] },
        });

        var section = report.Sections.Single(s => s.Title == "Nesting");
        section.Lines.Single(l => l.Label == "Limova").Value.ShouldBe("1");
        section.Lines.Single(l => l.Label == "Iskorištenost").Value.ShouldBe("42");
        section.Lines.Single(l => l.Label == "Otpad").Value.ShouldBe("58");
        section.Lines.Single(l => l.Label == "Neraspoređeno").Value.ShouldBe("2");

        report.Warnings.ShouldContain(f => f.Code == "NESTING_UNPLACED");
        report.Status.ShouldBe(ReadinessStatus.ReadyWithWarnings);
    }

    /// <summary>
    /// A1: izvještaj je zadnja kontrolna točka prije rezanja, pa prekoračena zaliha mora ovdje izaći kao
    /// upozorenje — i to iz ISTOG izračuna koji sučelje koristi u zaglavlju grupe.
    /// </summary>
    [Fact]
    public void Nesting_RasporedIznadZalihe_DajeUpozorenje()
    {
        var stock = new SheetStock { Material = "S235", ThicknessMm = 5.0, Width = 100.0, Height = 100.0, Quantity = 1 };
        var layout = new NestingLayout
        {
            Sheets =
            [
                new NestedSheet { SheetStockId = stock.Id, MachineId = Guid.NewGuid() },
                new NestedSheet { SheetStockId = stock.Id, MachineId = Guid.NewGuid() },
            ],
        };
        var builder = new ManufacturingReportBuilder([new SheetUtilizationContributor()]);

        var report = builder.Build(new ReportContext
        {
            Scope = ReportScope.Job,
            Nesting = layout,
            Project = new ProjectDocument { Name = "Posao", Sheets = [stock] },
        });

        report.Warnings.ShouldContain(f => f.Code == "NESTING_STOCK_OVER");
        report.Status.ShouldBe(ReadinessStatus.ReadyWithWarnings);
    }

    [Fact]
    public void Nesting_ZalihaJeDostatna_NemaUpozorenjaOZalihi()
    {
        var stock = new SheetStock { Material = "S235", ThicknessMm = 5.0, Width = 100.0, Height = 100.0, Quantity = 2 };
        var layout = new NestingLayout { Sheets = [new NestedSheet { SheetStockId = stock.Id }] };
        var builder = new ManufacturingReportBuilder([new SheetUtilizationContributor()]);

        var report = builder.Build(new ReportContext
        {
            Scope = ReportScope.Job,
            Nesting = layout,
            Project = new ProjectDocument { Name = "Posao", Sheets = [stock] },
        });

        report.Warnings.ShouldNotContain(f => f.Code == "NESTING_STOCK_OVER");
    }

    [Fact]
    public void Nesting_BezRasporeda_NemaSekcije()
    {
        var builder = new ManufacturingReportBuilder([new SheetUtilizationContributor()]);

        var report = builder.Build(new ReportContext { Scope = ReportScope.Job });

        report.Sections.ShouldBeEmpty();
        report.Status.ShouldBe(ReadinessStatus.Ready);
    }
}
