using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Inostvor.Geometry.Contours;
using Inostvor.Kernel.Primitives;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// A1 u sučelju: prekoračena zaliha se VIDI dok operater radi nesting, a ništa se ne blokira ni ne popravlja.
///
/// Zaključane granice (Ivan): otvaranje lima iznad zalihe ostaje dopušteno; nijedan <c>NestedSheet</c> se ne
/// briše; nema tihog fallbacka „nema zalihe, napravi još jedan". Prekoračenje je izvedeni nalaz.
/// </summary>
public sealed class NestingStockWarningTests
{
    private static readonly MachineProfile Plazma =
        new() { Name = "Plazma", PostProcessorId = "inostvor.post.mach3" };

    private static readonly MachineProfile Laser =
        new() { Name = "Laser", PostProcessorId = "inostvor.post.mach3" };

    private static IReadOnlyList<Contour> Square()
    {
        var entities = new[]
        {
            new ImportedEntity(
            [
                new LineSeg(new Point2(0, 0), new Point2(100, 0)),
                new LineSeg(new Point2(100, 0), new Point2(100, 100)),
                new LineSeg(new Point2(100, 100), new Point2(0, 100)),
                new LineSeg(new Point2(0, 100), new Point2(0, 0)),
            ], "0", "TEST", null),
        };

        return new ContourClassifier().Classify(
            new ContourBuilder().Build(entities, ContourBuildSettings.Default).Contours);
    }

    private static Part PartOf(string name, MachineProfile machine)
        => new()
        {
            Name = name,
            Source = PartSource.FromDxf(Guid.NewGuid()),
            Machine = machine,
            Material = "Čelik",
            ThicknessMm = 5.0,
            Quantity = 2,
        };

    private static (JobViewModel Job, NestingViewModel Nesting) Build(SheetStock stock, params Part[] parts)
    {
        var processor = Substitute.For<IJobProcessor>();
        processor.Process(Arg.Any<ProjectDocument>()).Returns(ci => new JobResult
        {
            Parts = ci.Arg<ProjectDocument>().Parts
                .Select(p => new JobPartResult
                {
                    Part = p,
                    Result = new PartResult
                    {
                        PartId = p.Id,
                        Validation = new ValidationReport([]),
                        Contours = Square(),
                        Review = [],
                        Toolpaths = [],
                    },
                })
                .ToList(),
        });

        var catalog = Substitute.For<IShapeTemplateCatalog>();
        catalog.Templates.Returns([]);
        var technologies = Substitute.For<ITechnologyRepository>();
        technologies.GetAll().Returns([]);
        var report = Substitute.For<IManufacturingReportBuilder>();
        report.Build(Arg.Any<ReportContext>()).Returns(new ManufacturingReport { Scope = ReportScope.Job });

        var job = new JobViewModel(
            processor, catalog, technologies, report,
            Substitute.For<IFileHashService>(), new PartStageResolver());

        job.LoadDocument(new ProjectDocument { Name = "T", Parts = parts, Sheets = [stock] });

        return (job, new NestingViewModel(job));
    }

    private static SheetStock Stock(int quantity)
        => new() { Material = "Čelik", ThicknessMm = 5.0, Width = 2000, Height = 1000, Quantity = quantity };

    /// <summary>
    /// JEZGRA: ista zaliha `Quantity = 1` otvorena iz dvije strojne grupe. Oba lima se OTVARAJU — ne blokira se
    /// ništa — ali obje grupe nose upozorenje, jer zalihu dijele.
    /// </summary>
    [Fact]
    public void DvijeGrupe_IstaZalihaOdJednog_ObaLimaSeOtvore_IGrupeUpozoravaju()
    {
        var stock = Stock(1);
        var (job, nesting) = Build(stock, PartOf("a", Plazma), PartOf("b", Laser));
        nesting.Groups.Count.ShouldBe(2);

        nesting.OpenSheetFor(nesting.Groups[0], stock);
        nesting.OpenSheetFor(nesting.Groups[1], stock);

        job.NestingLayout!.Sheets.Count.ShouldBe(2);          // materijalizacija NIJE blokirana
        nesting.Groups.ShouldAllBe(g => g.HasStockWarning);   // ali se vidi u obje grupe
        nesting.Groups[0].StockWarning.ShouldBe("Raspored traži 2 lima, na zalihi 1");
    }

    /// <summary>Zaliha je dostatna → nijedno upozorenje. Mreža protiv lažne uzbune.</summary>
    [Fact]
    public void DvijeGrupe_ZalihaOdDva_NemaUpozorenja()
    {
        var stock = Stock(2);
        var (job, nesting) = Build(stock, PartOf("a", Plazma), PartOf("b", Laser));

        nesting.OpenSheetFor(nesting.Groups[0], stock);
        nesting.OpenSheetFor(nesting.Groups[1], stock);

        job.NestingLayout!.Sheets.Count.ShouldBe(2);
        nesting.Groups.ShouldAllBe(g => !g.HasStockWarning);
        nesting.Groups[0].StockWarning.ShouldBe("");
    }

    /// <summary>
    /// Smanjenje zalihe ispod već materijaliziranog broja: komadi i limovi OSTAJU, upozorenje se pojavi odmah.
    /// Ne popravljamo nesting zato što se promijenio ulazni podatak — izvedemo posljedicu i pokažemo je.
    /// </summary>
    [Fact]
    public void SmanjenaZaliha_LimoviOstaju_UpozorenjeOdmah()
    {
        var stock = Stock(2);
        var (job, nesting) = Build(stock, PartOf("a", Plazma), PartOf("b", Laser));
        nesting.OpenSheetFor(nesting.Groups[0], stock);
        nesting.OpenSheetFor(nesting.Groups[1], stock);
        nesting.Groups.ShouldAllBe(g => !g.HasStockWarning);

        job.Sheets[0] = job.Sheets[0] with { Quantity = 1 };

        job.NestingLayout!.Sheets.Count.ShouldBe(2);          // ništa nije obrisano
        nesting.Groups.ShouldAllBe(g => g.HasStockWarning);
    }

    /// <summary>Dodavanje limova u zalihu gasi upozorenje bez ijedne druge radnje.</summary>
    [Fact]
    public void PovecanaZaliha_UpozorenjeNestaje()
    {
        var stock = Stock(1);
        var (job, nesting) = Build(stock, PartOf("a", Plazma), PartOf("b", Laser));
        nesting.OpenSheetFor(nesting.Groups[0], stock);
        nesting.OpenSheetFor(nesting.Groups[1], stock);
        nesting.Groups.ShouldAllBe(g => g.HasStockWarning);

        job.Sheets[0] = job.Sheets[0] with { Quantity = 5 };

        nesting.Groups.ShouldAllBe(g => !g.HasStockWarning);
    }

    /// <summary><c>Quantity = 0</c> je NEOGRANIČENO, ne „nema zalihe" — koliko god limova, nema upozorenja.</summary>
    [Fact]
    public void NeogranicenaZaliha_NemaUpozorenja()
    {
        var stock = Stock(0);
        var (_, nesting) = Build(stock, PartOf("a", Plazma), PartOf("b", Laser));

        nesting.OpenSheetFor(nesting.Groups[0], stock);
        nesting.OpenSheetFor(nesting.Groups[1], stock);

        nesting.Groups.ShouldAllBe(g => !g.HasStockWarning);
    }

    /// <summary>
    /// GUARD: Single Part radi s virtualnim okvirom ili s limom izvan `NestingLayout` posla — ne smije trošiti
    /// zalihu. Provjerava se kroz sam izračun, jer je to jedino mjesto koje o potrošnji odlučuje.
    /// </summary>
    [Fact]
    public void SinglePart_VirtualniOkvir_NeTrosiZalihu()
    {
        var stock = Stock(1);
        var layout = SinglePartLayoutFactory.Create(
            Guid.NewGuid(), new Aabb(0, 0, 100, 50), rotationDegrees: 0, marginMm: 10, sheet: null);

        var usage = StockConsumption.Evaluate(layout, [stock]).ShouldHaveSingleItem();

        usage.Materialized.ShouldBe(0);
        usage.IsOverConsumed.ShouldBeFalse();
    }
}
