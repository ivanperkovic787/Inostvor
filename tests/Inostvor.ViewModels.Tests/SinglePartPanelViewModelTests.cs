using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Inostvor.Sdk.Post;
using Inostvor.ViewModels;
using Inostvor.ViewModels.Workspace;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// ADR-032 „Single Part" tab: selection-driven panel koji za odabranu poziciju gradi svjež
/// <see cref="SinglePartViewModel"/> preko tvornice (sibling Propertiesu/Validationu, ne template).
/// Testira se GLUE (odabir → tok / prazno stanje); ponašanje toka pokrivaju SinglePartViewModelTests.
/// </summary>
public sealed class SinglePartPanelViewModelTests
{
    private const string RingId = "inostvor.shape.ring";

    [Fact]
    public void OdabirPozicije_GradiTok_HasPart()
    {
        var panel = Build(out var job, out var selection);
        var item = job.AddShapePart(RingId);

        panel.Current.ShouldBeNull(); // ništa nije odabrano
        panel.HasPart.ShouldBeFalse();

        selection.SelectItem(item.Part);

        panel.Current.ShouldNotBeNull();
        panel.HasPart.ShouldBeTrue();
        panel.Current!.PartName.ShouldBe("Prsten");
    }

    [Fact]
    public void OdabirOcisti_TokPada_NazadNaPrazno()
    {
        var panel = Build(out var job, out var selection);
        var item = job.AddShapePart(RingId);
        selection.SelectItem(item.Part);
        panel.HasPart.ShouldBeTrue();

        selection.Clear();

        panel.Current.ShouldBeNull();
        panel.HasPart.ShouldBeFalse();
    }

    [Fact] // ADR-035 (2·C-3b1e): highlight sidra živi na panelu i PREŽIVI reprocess iste pozicije; reset ga čisti.
    public void PickOriginAnchor_HighlightPreziviReprocess_ResetCisti()
    {
        var panel = Build(out var job, out var selection);
        var item = job.AddShapePart(RingId);
        selection.SelectItem(item.Part);

        panel.SelectedOriginAnchor.ShouldBeNull();

        panel.PickOriginAnchorCommand.Execute("TopRight"); // pomiče nul-točku → reprocess → panel.Rebuild
        panel.SelectedOriginAnchor.ShouldBe(OriginAnchor.TopRight); // preživio reprocess

        panel.ResetOriginCommand.Execute(null);
        panel.SelectedOriginAnchor.ShouldBeNull(); // reset čisti highlight
    }

    [Fact]
    public void Factory_SastaviTok_ZaZadaniPart()
    {
        var factory = new SinglePartViewModelFactory(
            FakePartProcessor(), new PartFingerprintService(),
            new SheetProgramComposer(new ToolpathTransformService()),
            Substitute.For<IPostProcessorCatalog>(), Substitute.For<IFileSaveService>());

        var part = new Part { Name = "P01", Source = PartSource.FromShape("x", new Dictionary<string, double>()) };

        var vm = factory.Create(part, [], () => [], jobName: "Posao");

        vm.ShouldNotBeNull();
        vm.PartName.ShouldBe("P01");
        vm.GeometryOk.ShouldBeTrue();
    }

    // ---- Grafičko izostavljanje kontura ----

    private static Contour Hole(int id, double x0)
        => new(id, new Polyline2(
        [
            new LineSeg(new Point2(x0, 2), new Point2(x0 + 2, 2)),
            new LineSeg(new Point2(x0 + 2, 2), new Point2(x0 + 2, 4)),
            new LineSeg(new Point2(x0 + 2, 4), new Point2(x0, 4)),
            new LineSeg(new Point2(x0, 4), new Point2(x0, 2)),
        ]), "0", ContourKind.Hole, false);

    private static (SinglePartPanelViewModel Panel, JobViewModel Job, PartItemViewModel Item) PanelSRupama()
    {
        var panel = Build(out var job, out var selection);
        var item = job.AddShapePart(RingId);
        selection.SelectItem(item.Part);
        panel.ContourSelection.SetContours([Square(), Hole(1, 2), Hole(2, 6)]);
        return (panel, job, item);
    }

    [Fact]
    public void Izostavi_ViseKontura_JednaObrada_OdabirPrezivi()
    {
        var (panel, job, item) = PanelSRupama();
        panel.ContourSelection.Press(new Point2(-1, -1), false, 10);
        panel.ContourSelection.Release(new Point2(11, 11));   // Window preko obje rupe
        panel.ContourSelection.SelectedIds.ShouldBe([1, 2], ignoreOrder: true);
        panel.ExcludableSelectedCount.ShouldBe(2);
        panel.IncludableSelectedCount.ShouldBe(0);

        var obrada = 0;
        job.Reprocessed += (_, _) => obrada++;

        panel.ExcludeSelectedContours();

        obrada.ShouldBe(1, "jedna izmjena dijela = jedna obrada = jedan Undo korak");
        item.IsContourExcluded(1).ShouldBeTrue();
        item.IsContourExcluded(2).ShouldBeTrue();
        panel.ContourSelection.SelectedIds.ShouldBe([1, 2], ignoreOrder: true, "odabir preživi reobradu iste pozicije");
        panel.ExcludableSelectedCount.ShouldBe(0);
        panel.IncludableSelectedCount.ShouldBe(2);
    }

    [Fact]
    public void Vrati_ViseKontura_JednaObrada()
    {
        var (panel, job, item) = PanelSRupama();
        item.ExcludeContours([1, 2]);
        panel.ContourSelection.Press(new Point2(-1, -1), false, 10);
        panel.ContourSelection.Release(new Point2(11, 11));

        var obrada = 0;
        job.Reprocessed += (_, _) => obrada++;

        panel.IncludeSelectedContours();

        obrada.ShouldBe(1);
        item.IsContourExcluded(1).ShouldBeFalse();
        item.IsContourExcluded(2).ShouldBeFalse();
    }

    [Fact]
    public void MijesaniOdabir_IzostaviDjelujeSamoNaAktivne_JednaObrada()
    {
        var (panel, job, item) = PanelSRupama();
        item.ExcludeContour(1);
        panel.ContourSelection.Press(new Point2(-1, -1), false, 10);
        panel.ContourSelection.Release(new Point2(11, 11));
        panel.ExcludableSelectedCount.ShouldBe(1);
        panel.IncludableSelectedCount.ShouldBe(1);

        var obrada = 0;
        job.Reprocessed += (_, _) => obrada++;
        panel.ExcludeSelectedContours();

        obrada.ShouldBe(1);
        item.Part.ExcludedContourIds.Select(c => c.Value).ShouldBe([1, 2], ignoreOrder: true);
    }

    [Fact]
    public void Odabir_NeMijenjaDokument_NemaObrade()
    {
        var (panel, job, item) = PanelSRupama();
        var obrada = 0;
        job.Reprocessed += (_, _) => obrada++;
        var prije = item.Part;

        panel.ContourSelection.Press(new Point2(3, 3), false, 10);
        panel.ContourSelection.Release(new Point2(3, 3));
        panel.ContourSelection.Press(new Point2(7, 3), true, 10);
        panel.ContourSelection.Release(new Point2(7, 3));
        panel.ClearContourSelection();

        obrada.ShouldBe(0);
        item.Part.ShouldBeSameAs(prije);
    }

    [Fact]
    public void PromjenaPozicije_BriseOdabir()
    {
        var panel = Build(out var job, out var selection);
        var a = job.AddShapePart(RingId);
        var b = job.AddShapePart(RingId);
        selection.SelectItem(a.Part);
        panel.ContourSelection.SetContours([Square(), Hole(1, 2)]);
        panel.ContourSelection.Press(new Point2(3, 3), false, 10);
        panel.ContourSelection.Release(new Point2(3, 3));
        panel.ContourSelection.Count.ShouldBe(1);

        selection.SelectItem(b.Part);

        panel.ContourSelection.Count.ShouldBe(0);
    }

    // ---- harness ----

    private static SinglePartPanelViewModel Build(out JobViewModel job, out SelectionService selection)
    {
        var jobProcessor = Substitute.For<IJobProcessor>();
        jobProcessor.Process(Arg.Any<ProjectDocument>()).Returns(ci =>
        {
            var doc = ci.Arg<ProjectDocument>();
            return new JobResult
            {
                Parts = doc.Parts.Select(p => new JobPartResult { Part = p, Result = Clean(p.Id) }).ToList(),
            };
        });

        var ring = Substitute.For<IShapeTemplate>();
        ring.Id.Returns(RingId);
        ring.DisplayName.Returns("Prsten");
        ring.Parameters.Returns(new ShapeParameterDefinition[]
        {
            new() { Key = "outer", DisplayName = "Vanjski", Unit = "mm", Default = 100, Min = 10, Max = 500 },
            new() { Key = "inner", DisplayName = "Unutarnji", Unit = "mm", Default = 50, Min = 5, Max = 400 },
        });
        var catalog = Substitute.For<IShapeTemplateCatalog>();
        catalog.Templates.Returns(new[] { ring });
        catalog.Find(Arg.Any<string>()).Returns(ci => ci.Arg<string>() == RingId ? ring : null);

        var techRepo = Substitute.For<ITechnologyRepository>();
        techRepo.GetAll().Returns([]);
        var report = Substitute.For<IManufacturingReportBuilder>();
        report.Build(Arg.Any<ReportContext>()).Returns(new ManufacturingReport { Scope = ReportScope.Job });
        var hash = Substitute.For<IFileHashService>();
        hash.HashFile(Arg.Any<string>()).Returns(ci => ci.Arg<string>());

        job = new JobViewModel(jobProcessor, catalog, techRepo, report, hash, new PartStageResolver());
        selection = new SelectionService();
        var session = new ProjectSession(new ProjectDocument { Name = "Posao" });
        var factory = new SinglePartViewModelFactory(
            FakePartProcessor(), new PartFingerprintService(),
            new SheetProgramComposer(new ToolpathTransformService()),
            Substitute.For<IPostProcessorCatalog>(), Substitute.For<IFileSaveService>());

        return new SinglePartPanelViewModel(selection, job, session, factory, Substitute.For<IOperatorPauseState>());
    }

    private static IPartProcessor FakePartProcessor()
    {
        var processor = Substitute.For<IPartProcessor>();
        processor.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>()).Returns(ci =>
            new PartResult
            {
                PartId = ci.Arg<Part>().Id,
                Validation = new ValidationReport([]),
                Contours = [Square()],
                Review = [],
                Toolpaths = [],
                HasToolpath = false,
            });
        return processor;
    }

    private static PartResult Clean(Guid id) => new()
    {
        PartId = id,
        Validation = new ValidationReport([]),
        Review = [],
        Toolpaths = [],
    };

    private static Contour Square()
    {
        var poly = new Polyline2(
        [
            new LineSeg(new Point2(0, 0), new Point2(10, 0)),
            new LineSeg(new Point2(10, 0), new Point2(10, 10)),
            new LineSeg(new Point2(10, 10), new Point2(0, 10)),
            new LineSeg(new Point2(0, 10), new Point2(0, 0)),
        ]);
        return new Contour(0, poly, "0", ContourKind.Outer, false);
    }
}
