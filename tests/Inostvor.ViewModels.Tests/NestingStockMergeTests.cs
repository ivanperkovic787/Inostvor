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
/// N2c correction: spajanje zaliha ne smije razbiti invarijantu rasporeda.
///
/// INVARIJANTA: par <c>(SheetStockId, MachineId)</c> je jedinstven među limovima, a svaki <c>SheetStockId</c>
/// postoji među zalihama.
///
/// IZMJERENI BUG koji je ovo pokrenuo (stvarni projekt, 13 limova): 2 duplicirana para i 4 lima bez zalihe.
/// Uzrok: merge je brisao zalihu A, a prespajao SAMO otvoreni lim — iako zalihu A koristi po jedan lim za
/// SVAKI stroj. Ostali su ostajali pokazivati na zapis kojeg više nema.
///
/// ZAKLJUČANO (Ivan): check-before-mutate; kod „oba puna" merge se odbija i stanje ostaje bit-identično;
/// zatečena šteta u starim projektima se NE migrira pri učitavanju.
/// </summary>
public sealed class NestingStockMergeTests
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
            Quantity = 4,
        };

    private static SheetStock Stock(double w, double h, int qty)
        => new() { Material = "Čelik", ThicknessMm = 5.0, Width = w, Height = h, Quantity = qty };

    private static (JobViewModel Job, NestingViewModel Nesting) Build(
        IReadOnlyList<SheetStock> stock, params Part[] parts)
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

        job.LoadDocument(new ProjectDocument { Name = "T", Parts = parts, Sheets = [.. stock] });
        return (job, new NestingViewModel(job));
    }

    private static NestingGroupViewModel Group(NestingViewModel nesting, MachineProfile machine)
        => nesting.Groups.Single(g => g.Key.MachineId == machine.Id);

    /// <summary>Provjera cijele invarijante — koristi se nakon svakog uspješnog mergea.</summary>
    private static void InvariantHolds(JobViewModel job)
    {
        var sheets = job.NestingLayout?.Sheets ?? [];
        var stockIds = job.Sheets.Select(s => s.Id).ToHashSet();

        sheets
            .Where(s => s.SheetStockId != Guid.Empty)
            .ShouldAllBe(s => stockIds.Contains(s.SheetStockId));   // nema siročadi

        sheets
            .GroupBy(s => (s.SheetStockId, s.MachineId))
            .ShouldAllBe(g => g.Count() == 1);                      // nema dupliciranih parova
    }

    // ---- 1. Zalihu A koristi VIŠE strojeva ----------------------------------------------------------

    /// <summary>
    /// TOČNO BUG KOJI JE PRONAĐEN: zaliha A ima po JEDAN lim za DVA RAZLIČITA stroja, B nijedan. Prijašnja
    /// izvedba prespajala je samo otvoreni lim, pa je drugi ostajao siroče. Oba moraju prijeći na B.
    /// </summary>
    [Fact]
    public void Merge_ZalihaSLimovimaDvajuStrojeva_PrespajaSve()
    {
        var a = Stock(500, 500, 2);
        var b = Stock(600, 400, 3);
        var (job, nesting) = Build([a, b], PartOf("p", Plazma), PartOf("l", Laser));

        nesting.OpenSheetFor(Group(nesting, Plazma), a);
        nesting.OpenSheetFor(Group(nesting, Laser), a);
        job.NestingLayout!.Sheets.Count.ShouldBe(2);
        job.NestingLayout.Sheets.Select(s => s.MachineId).Distinct().Count().ShouldBe(2);

        var outcome = nesting.ApplySheetProperties(new SheetDefinition { Width = 600, Height = 400, Quantity = 2 });

        outcome.ShouldBe(SheetPropertiesOutcome.Merged);
        job.Sheets.ShouldHaveSingleItem().Id.ShouldBe(b.Id);
        job.NestingLayout!.Sheets.Count.ShouldBe(2);                        // ni jedan lim nije izgubljen
        job.NestingLayout.Sheets.ShouldAllBe(s => s.SheetStockId == b.Id);  // OBA prespojena, ne samo otvoreni
        InvariantHolds(job);
    }

    // ---- 2-5. Par istog stroja na obje zalihe -------------------------------------------------------

    /// <summary>Par istog stroja: lim zalihe A je PRAZAN, lim zalihe B ima komade → prazni odlazi.</summary>
    [Fact]
    public void Merge_ParIstogStroja_AprazanBpun_UklanjaPrazan()
    {
        var a = Stock(500, 500, 2);
        var b = Stock(600, 400, 3);
        var (job, nesting) = Build([a, b], PartOf("p", Plazma));
        var group = Group(nesting, Plazma);

        nesting.OpenSheetFor(group, b);                       // lim na B dobiva komade
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        nesting.OpenSheetFor(group, a);                       // lim na A ostaje prazan, i otvoren je

        var outcome = nesting.ApplySheetProperties(new SheetDefinition { Width = 600, Height = 400, Quantity = 2 });

        outcome.ShouldBe(SheetPropertiesOutcome.Merged);
        var sheet = job.NestingLayout!.Sheets.ShouldHaveSingleItem();
        sheet.SheetStockId.ShouldBe(b.Id);
        sheet.Placements.Count.ShouldBe(2);                   // preživio je PUN lim
        InvariantHolds(job);
    }

    /// <summary>Par istog stroja: lim zalihe A ima komade, lim zalihe B je prazan → prazni B odlazi, A se prespaja.</summary>
    [Fact]
    public void Merge_ParIstogStroja_ApunBprazan_PrespajaPun()
    {
        var a = Stock(500, 500, 2);
        var b = Stock(600, 400, 3);
        var (job, nesting) = Build([a, b], PartOf("p", Plazma));
        var group = Group(nesting, Plazma);

        nesting.OpenSheetFor(group, b);                       // prazan lim na B
        nesting.OpenSheetFor(group, a);                       // lim na A dobiva komade
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);

        var outcome = nesting.ApplySheetProperties(new SheetDefinition { Width = 600, Height = 400, Quantity = 2 });

        outcome.ShouldBe(SheetPropertiesOutcome.Merged);
        var sheet = job.NestingLayout!.Sheets.ShouldHaveSingleItem();
        sheet.SheetStockId.ShouldBe(b.Id);
        sheet.Placements.Count.ShouldBe(3);                   // komadi su PREŽIVJELI prespajanje
        InvariantHolds(job);
    }

    /// <summary>
    /// JEZGRA točke 3: oba lima istog stroja imaju komade → merge se ODBIJA i stanje ostaje BIT-IDENTIČNO.
    /// Spajanje rasporeda bez odluke operatera stvorilo bi kolizije; dva lima s istim parom razbila bi
    /// invarijantu. Ni jedno se ne smije dogoditi samo od sebe.
    /// </summary>
    [Fact]
    public void Merge_ParIstogStroja_ObaPuna_OdbijaIliNistaNeMijenja()
    {
        var a = Stock(500, 500, 2);
        var b = Stock(600, 400, 3);
        var (job, nesting) = Build([a, b], PartOf("p", Plazma));
        var group = Group(nesting, Plazma);

        nesting.OpenSheetFor(group, b);
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        nesting.OpenSheetFor(group, a);
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);

        // Snimka stanja PRIJE pokušaja.
        var stockBefore = job.Sheets
            .Select(s => (s.Id, s.Width, s.Height, s.Quantity)).ToList();
        var sheetsBefore = job.NestingLayout!.Sheets
            .Select(s => (s.Id, s.SheetStockId, s.MachineId, Count: s.Placements.Count)).ToList();

        var outcome = nesting.ApplySheetProperties(new SheetDefinition { Width = 600, Height = 400, Quantity = 2 });

        outcome.ShouldBe(SheetPropertiesOutcome.RejectedSheetsInUse);
        job.Sheets.Select(s => (s.Id, s.Width, s.Height, s.Quantity)).ShouldBe(stockBefore);
        job.NestingLayout!.Sheets
            .Select(s => (s.Id, s.SheetStockId, s.MachineId, Count: s.Placements.Count))
            .ShouldBe(sheetsBefore);
    }

    /// <summary>Oba lima istog stroja prazna → jedan ostaje, invarijanta drži.</summary>
    [Fact]
    public void Merge_ParIstogStroja_ObaPrazna_OstajeJedan()
    {
        var a = Stock(500, 500, 2);
        var b = Stock(600, 400, 3);
        var (job, nesting) = Build([a, b], PartOf("p", Plazma));
        var group = Group(nesting, Plazma);

        nesting.OpenSheetFor(group, b);
        nesting.OpenSheetFor(group, a);

        var outcome = nesting.ApplySheetProperties(new SheetDefinition { Width = 600, Height = 400, Quantity = 2 });

        outcome.ShouldBe(SheetPropertiesOutcome.Merged);
        job.NestingLayout!.Sheets.ShouldHaveSingleItem().SheetStockId.ShouldBe(b.Id);
        InvariantHolds(job);
    }

    // ---- Bez spajanja + guard protiv migracije ------------------------------------------------------

    [Fact]
    public void Uredivanje_BezPodudarneZalihe_MijenjaNaMjestu()
    {
        var a = Stock(500, 500, 2);
        var (job, nesting) = Build([a], PartOf("p", Plazma));
        nesting.OpenSheetFor(Group(nesting, Plazma), a);

        var outcome = nesting.ApplySheetProperties(new SheetDefinition { Width = 700, Height = 700, Quantity = 4 });

        outcome.ShouldBe(SheetPropertiesOutcome.Applied);
        var stock = job.Sheets.ShouldHaveSingleItem();
        stock.Id.ShouldBe(a.Id);
        stock.Width.ShouldBe(700.0);
        stock.Quantity.ShouldBe(4);
        InvariantHolds(job);
    }

    /// <summary>
    /// GUARD (Ivan): zatečena šteta iz starih projekata se NE popravlja pri učitavanju. Raspored nosi
    /// korisničke odluke — tiho ga ne diramo, za razliku od `BoundingBox`-a u N2b-2, koji je bio čisto
    /// izvedena geometrija. Ovdje bi „popravak" mogao obrisati komade koje je operater sam postavio.
    /// </summary>
    [Fact]
    public void Ucitavanje_ZatecenaSirocadIDuplikati_OstajuNetaknuti()
    {
        var stock = Stock(500, 500, 2);
        var obrisana = Guid.NewGuid();   // zaliha koja u dokumentu NE postoji
        var stroj = Guid.NewGuid();

        var layout = new NestingLayout
        {
            Sheets =
            [
                new NestedSheet { SheetStockId = stock.Id, MachineId = stroj },
                new NestedSheet { SheetStockId = stock.Id, MachineId = stroj },   // duplikat
                new NestedSheet { SheetStockId = obrisana, MachineId = stroj },   // siroče
            ],
        };

        var (job, _) = Build([stock]);
        job.LoadDocument(new ProjectDocument { Name = "T", Sheets = [stock], NestingLayout = layout });

        job.NestingLayout!.Sheets.Count.ShouldBe(3);
        job.NestingLayout.Sheets.Count(s => s.SheetStockId == obrisana).ShouldBe(1);
        job.NestingLayout.Sheets.Count(s => s.SheetStockId == stock.Id).ShouldBe(2);
    }
}
