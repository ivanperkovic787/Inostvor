using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.Core;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Rendering.Scene;
using Inostvor.Sdk.Post;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

public sealed class MainViewModelTests
{
    private readonly IUndoService _undo = Substitute.For<IUndoService>();
    private readonly IDxfImporter _importer = Substitute.For<IDxfImporter>();
    private readonly IFilePickerService _picker = Substitute.For<IFilePickerService>();
    private readonly IGeometryPipeline _pipeline = Substitute.For<IGeometryPipeline>();
    private readonly IToolpathGenerator _toolpath = Substitute.For<IToolpathGenerator>();
    private readonly IPostProcessorCatalog _catalog = Substitute.For<IPostProcessorCatalog>();
    private readonly IFileSaveService _fileSave = Substitute.For<IFileSaveService>();
    private readonly IProjectStore _store = Substitute.For<IProjectStore>();
    private readonly IAutoSaveService _autoSave = Substitute.For<IAutoSaveService>();
    private readonly IFileHashService _fileHash = Substitute.For<IFileHashService>();
    private readonly IManufacturingReviewer _reviewer = Substitute.For<IManufacturingReviewer>();
    private readonly ILeadDiagnostics _leadDiagnostics = Substitute.For<ILeadDiagnostics>();
    private readonly SelectionService _selection = new();
    private readonly IPartProcessor _partProcessor = Substitute.For<IPartProcessor>();

    private ProjectViewModel _project = null!;

    private MainViewModel Create()
    {
        // Svjež pipeline objekt po pozivu (kao u stvarnosti) — ista instanca ne bi
        // okinula OnLastPipelineChanged pri sljedećem otvaranju (CommunityToolkit
        // uspoređuje reference), pa se UI ne bi osvježio.
        _pipeline.Process(Arg.Any<IReadOnlyList<ImportedEntity>>(), Arg.Any<Core.Model.Geometry.ContourBuildSettings>())
            .Returns(_ => new GeometryPipelineResult([], [], new ValidationReport([])));
        _toolpath.Generate(Arg.Any<IReadOnlyList<Core.Model.Geometry.Contour>>(), Arg.Any<TechnologySettings>())
            .Returns(ToolpathProgram.Empty);
        _reviewer.Review(Arg.Any<IReadOnlyList<Core.Model.Geometry.Contour>>(), Arg.Any<TechnologySettings>())
            .Returns([]);
        _leadDiagnostics.Analyze(Arg.Any<ToolpathProgram>(), Arg.Any<TechnologySettings>(), Arg.Any<IReadOnlyList<Core.Model.Geometry.Contour>>())
            .Returns([]);
        _fileHash.HashFile(Arg.Any<string>()).Returns("deadbeef");
        // Undo servis u testu STVARNO izvršava komande (kao pravi UndoRedoService).
        _undo.When(x => x.Execute(Arg.Any<IUndoableCommand>()))
            .Do(ci => ci.Arg<IUndoableCommand>().Execute());
        _project = new ProjectViewModel(_store, _autoSave, _fileHash);
        var job = CreateJob();
        var session = new ProjectSession(new ProjectDocument { Name = "Test" });
        return new MainViewModel(_undo, _importer, _picker, _pipeline, _toolpath, _reviewer, _leadDiagnostics, _catalog, _fileSave, _project, job, session, _selection, _partProcessor, NullLogger<MainViewModel>.Instance);
    }

    [Fact]
    public void OdabirDijela_PrikazePartNaCanvasu_IzRezultata()
    {
        var vm = Create();
        var program = new ToolpathProgram([], [], TechnologySettings.Default, new ToolpathStatistics(0, 0, 0, 0, 0, 0));
        var part = new Part { Name = "P", Source = PartSource.FromShape("s", new Dictionary<string, double>()) };
        _partProcessor.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>())
            .Returns(new PartResult
            {
                PartId = part.Id,
                Validation = new ValidationReport([]),
                Contours = [],
                Review = [],
                Toolpaths = [new PartToolpath { Program = program }],
            });

        _selection.SelectItem(part);

        vm.LastToolpath.ShouldBe(program);
    }

    [Fact]
    public void PraznaSelekcija_CistiCanvas()
    {
        var vm = Create();

        _selection.SelectItem(null);

        vm.LastToolpath.ShouldBeNull();
        vm.Viewport.Scene.ShouldBe(RenderScene.Empty);
    }

    private JobViewModel CreateJob()
    {
        var jobProcessor = Substitute.For<IJobProcessor>();
        jobProcessor.Process(Arg.Any<ProjectDocument>()).Returns(new JobResult());
        var catalog = Substitute.For<IShapeTemplateCatalog>();
        catalog.Templates.Returns([]);
        var techRepo = Substitute.For<ITechnologyRepository>();
        techRepo.GetAll().Returns([]);
        var report = Substitute.For<IManufacturingReportBuilder>();
        report.Build(Arg.Any<ReportContext>()).Returns(new ManufacturingReport { Scope = ReportScope.Job });
        return new JobViewModel(jobProcessor, catalog, techRepo, report, _fileHash);
    }

    /// <summary>Stvarne konture (M3 builder+classifier): vanjski kvadrat 100 + rupa 20 na (40,40).</summary>
    private static IReadOnlyList<Core.Model.Geometry.Contour> RealContours()
    {
        static Kernel.Primitives.LineSeg L(double x1, double y1, double x2, double y2)
            => new(new Kernel.Primitives.Point2(x1, y1), new Kernel.Primitives.Point2(x2, y2));
        static Kernel.Primitives.ISegment[] Square(double x, double y, double s) =>
            [L(x, y, x + s, y), L(x + s, y, x + s, y + s), L(x + s, y + s, x, y + s), L(x, y + s, x, y)];

        var entities = new[]
        {
            new ImportedEntity(Square(0, 0, 100), "0", "TEST", null),
            new ImportedEntity(Square(40, 40, 20), "0", "TEST", null),
        };
        var built = new Geometry.Contours.ContourBuilder().Build(entities, Core.Model.Geometry.ContourBuildSettings.Default);
        return new Geometry.Contours.ContourClassifier().Classify(built.Contours);
    }

    [Fact]
    public async Task OpenDxf_KorisnikOdustao_ImporterSeNePoziva()
    {
        _picker.PickOpenFileAsync(Arg.Any<IReadOnlyList<string>>()).Returns(Task.FromResult<string?>(null));
        var vm = Create();

        await vm.OpenDxfCommand.ExecuteAsync(null);

        _importer.DidNotReceive().Import(Arg.Any<string>());
        vm.LastImport.ShouldBeNull();
        vm.StatusText.ShouldBe("Spremno");
    }

    [Fact]
    public async Task OpenDxf_ImportNeuspjesan_LastImportOstajeNull()
    {
        _picker.PickOpenFileAsync(Arg.Any<IReadOnlyList<string>>()).Returns(Task.FromResult<string?>("C:\\test\\bad.dxf"));
        _importer.Name.Returns("test");
        _importer.Import("C:\\test\\bad.dxf").Returns(ImportResult.Fail("pokvarena datoteka"));
        var vm = Create();

        await vm.OpenDxfCommand.ExecuteAsync(null);

        vm.LastImport.ShouldBeNull();
        vm.LastPipeline.ShouldBeNull();
        _pipeline.DidNotReceive().Process(Arg.Any<IReadOnlyList<ImportedEntity>>(), Arg.Any<Core.Model.Geometry.ContourBuildSettings>());
        vm.StatusText.ShouldContain("neuspješan");

        // REGRESIJA: neuspješan import NE SMIJE ostaviti fantomski izvor u projektu
        // (ranije se AddDxf zvao PRIJE importa, pa se pokvarena datoteka spremala u .ino).
        _project.DxfSources.ShouldBeEmpty();
        _project.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public async Task OpenDxf_Uspjeh_LastImportPostavljen_StatusSazetak()
    {
        var ok = ImportResult.Ok(
            entities:
            [
                new ImportedEntity(
                    [new Kernel.Primitives.LineSeg(new Kernel.Primitives.Point2(0, 0), new Kernel.Primitives.Point2(10, 0))],
                    "0", "LINE", "A1"),
            ],
            warnings: [new ImportWarning(ImportWarningCodes.UnitlessAssumedMm, "test upozorenje")],
            sourceUnits: "Millimeters",
            unitScaleToMm: 1.0,
            layers: ["0"]);

        _picker.PickOpenFileAsync(Arg.Any<IReadOnlyList<string>>()).Returns(Task.FromResult<string?>("C:\\test\\dobar.dxf"));
        _importer.Import("C:\\test\\dobar.dxf").Returns(ok);
        var vm = Create();

        await vm.OpenDxfCommand.ExecuteAsync(null);

        vm.LastImport.ShouldBeSameAs(ok);
        vm.LastPipeline.ShouldNotBeNull();
        vm.LastToolpath.ShouldNotBeNull();
        _pipeline.Received(1).Process(ok.Entities, Arg.Any<Core.Model.Geometry.ContourBuildSettings>());
        vm.StatusText.ShouldContain("dobar.dxf");
        vm.StatusText.ShouldContain("kontura");

        // Uspješan import dodaje izvor u projekt, s hashom kroz IFileHashService seam.
        _project.DxfSources.ShouldHaveSingleItem();
        _project.DxfSources[0].FileName.ShouldBe("dobar.dxf");
        _project.DxfSources[0].Sha256.ShouldBe("deadbeef");
        _project.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public async Task ManufacturingReview_NalaziSeSpajajuUIssues_SPrijedlozima()
    {
        // ADR-007: review nalaz ulazi u ISTI panel kao validacija, s prijedlozima.
        var vm = Create();
        var finding = new Core.Model.Review.ManufacturingFinding(
            ValidationSeverity.Warning, "KERF_SPLITS_CONTOUR", "Kerf razdvaja konturu #5 na 2 reza.",
            5, new Kernel.Primitives.Point2(30, 30),
            [new Core.Model.Review.GeometryRepairSuggestion(Core.Model.Review.RepairKind.BridgeIslands, "Spoji otoke jednim rezom.")]);
        _reviewer.Review(Arg.Any<IReadOnlyList<Core.Model.Geometry.Contour>>(), Arg.Any<TechnologySettings>())
            .Returns([finding]);

        var ok = ImportResult.Ok(
            entities:
            [
                new ImportedEntity(
                    [new Kernel.Primitives.LineSeg(new Kernel.Primitives.Point2(0, 0), new Kernel.Primitives.Point2(10, 0))],
                    "0", "LINE", "A1"),
            ],
            warnings: [], sourceUnits: "Millimeters", unitScaleToMm: 1.0, layers: ["0"]);
        _picker.PickOpenFileAsync(Arg.Any<IReadOnlyList<string>>()).Returns(Task.FromResult<string?>("C:\\test\\dobar.dxf"));
        _importer.Import("C:\\test\\dobar.dxf").Returns(ok);

        await vm.OpenDxfCommand.ExecuteAsync(null);

        var issue = vm.Issues.ShouldHaveSingleItem();
        issue.Issue.Code.ShouldBe("KERF_SPLITS_CONTOUR");
        issue.Issue.ContourId.ShouldBe(5);
        issue.HasSuggestions.ShouldBeTrue();
        issue.Suggestions.ShouldHaveSingleItem().Kind.ShouldBe(Core.Model.Review.RepairKind.BridgeIslands);
    }

    [Fact]
    public async Task OtvorenaKontura_NalazNosiPrijedlogIskljucivanjaIzReza()
    {
        // Pomoćne linije (savijanje, oznake) uvoze se kao otvorene konture i u V1
        // se REŽU po središnjici — nalaz mora ponuditi izlaz (RC1: prikaz, V2: Apply).
        var vm = Create();
        _pipeline.Process(Arg.Any<IReadOnlyList<ImportedEntity>>(), Arg.Any<Core.Model.Geometry.ContourBuildSettings>())
            .Returns(new GeometryPipelineResult([], [], new ValidationReport(
                [new ValidationIssue(ValidationSeverity.Warning, "OPEN_CONTOUR", "Otvorena kontura #3.", 3)])));

        var ok = ImportResult.Ok(
            entities:
            [
                new ImportedEntity(
                    [new Kernel.Primitives.LineSeg(new Kernel.Primitives.Point2(0, 0), new Kernel.Primitives.Point2(10, 0))],
                    "0", "LINE", "A1"),
            ],
            warnings: [], sourceUnits: "Millimeters", unitScaleToMm: 1.0, layers: ["0"]);
        _picker.PickOpenFileAsync(Arg.Any<IReadOnlyList<string>>()).Returns(Task.FromResult<string?>("C:\\test\\dobar.dxf"));
        _importer.Import("C:\\test\\dobar.dxf").Returns(ok);

        await vm.OpenDxfCommand.ExecuteAsync(null);

        var issue = vm.Issues.ShouldHaveSingleItem();
        issue.Issue.Code.ShouldBe("OPEN_CONTOUR");
        issue.HasSuggestions.ShouldBeTrue();
        issue.Suggestions.ShouldHaveSingleItem().Kind.ShouldBe(Core.Model.Review.RepairKind.ExcludeFromCutting);
        issue.Suggestions[0].Description.ShouldContain("središnjici");
    }

    [Fact]
    public async Task NoviDxf_BrisiOdabraniNalazStarogDokumenta()
    {
        // REGRESIJA (UI): nakon otvaranja NOVOG DXF-a, Properties panel je i dalje
        // prikazivao nalaz STAROG dokumenta. Odabir se mora očistiti, a
        // HasSelectedIssue (vidljivost panela) mora pasti na false.
        var vm = Create();
        var finding = new Core.Model.Review.ManufacturingFinding(
            ValidationSeverity.Warning, "KERF_SPLITS_CONTOUR", "poruka", 1, null,
            [new Core.Model.Review.GeometryRepairSuggestion(Core.Model.Review.RepairKind.BridgeIslands, "opis")]);
        _reviewer.Review(Arg.Any<IReadOnlyList<Core.Model.Geometry.Contour>>(), Arg.Any<TechnologySettings>())
            .Returns([finding]);

        var ok = ImportResult.Ok(
            entities:
            [
                new ImportedEntity(
                    [new Kernel.Primitives.LineSeg(new Kernel.Primitives.Point2(0, 0), new Kernel.Primitives.Point2(10, 0))],
                    "0", "LINE", "A1"),
            ],
            warnings: [], sourceUnits: "Millimeters", unitScaleToMm: 1.0, layers: ["0"]);
        _picker.PickOpenFileAsync(Arg.Any<IReadOnlyList<string>>()).Returns(Task.FromResult<string?>("C:\\test\\prvi.dxf"));
        _importer.Import(Arg.Any<string>()).Returns(ok);

        await vm.OpenDxfCommand.ExecuteAsync(null);
        vm.SelectedIssue = vm.Issues[0];
        vm.HasSelectedIssue.ShouldBeTrue();

        // Drugi dokument BEZ nalaza — panel se mora očistiti.
        _reviewer.Review(Arg.Any<IReadOnlyList<Core.Model.Geometry.Contour>>(), Arg.Any<TechnologySettings>())
            .Returns([]);
        _picker.PickOpenFileAsync(Arg.Any<IReadOnlyList<string>>()).Returns(Task.FromResult<string?>("C:\\test\\drugi.dxf"));
        await vm.OpenDxfCommand.ExecuteAsync(null);

        vm.SelectedIssue.ShouldBeNull();
        vm.HasSelectedIssue.ShouldBeFalse();
        vm.Issues.ShouldBeEmpty();
    }

    [Fact]
    public async Task NeReziKonturu_PutanjaBezNje_UndoVraca_SpremaSeUProjekt()
    {
        // REZATI/NE REZATI (RC1): pomoćne linije ostaju u DXF-u, operater odlučuje
        // sudbinu na stolu. Odluka je undoable (pravilo #5) i putuje s projektom.
        var vm = Create();
        var contours = RealContours();
        var holeId = contours.Single(c => c.Kind == Core.Model.Geometry.ContourKind.Hole).Id;
        _pipeline.Process(Arg.Any<IReadOnlyList<ImportedEntity>>(), Arg.Any<Core.Model.Geometry.ContourBuildSettings>())
            .Returns(new GeometryPipelineResult(contours, [], new ValidationReport(
                [new ValidationIssue(ValidationSeverity.Warning, "OPEN_CONTOUR", "test", holeId)])));

        var ok = ImportResult.Ok(
            entities:
            [
                new ImportedEntity(
                    [new Kernel.Primitives.LineSeg(new Kernel.Primitives.Point2(0, 0), new Kernel.Primitives.Point2(10, 0))],
                    "0", "LINE", "A1"),
            ],
            warnings: [], sourceUnits: "Millimeters", unitScaleToMm: 1.0, layers: ["0"]);
        _picker.PickOpenFileAsync(Arg.Any<IReadOnlyList<string>>()).Returns(Task.FromResult<string?>("C:\\test\\dobar.dxf"));
        _importer.Import("C:\\test\\dobar.dxf").Returns(ok);
        await vm.OpenDxfCommand.ExecuteAsync(null);

        // 1) Isključi: putanja se regenerira BEZ isključene konture.
        vm.SelectedIssue = vm.Issues.Single(i => i.Issue.ContourId == holeId);
        vm.CanToggleCutExclusion.ShouldBeTrue();
        vm.ToggleCutExclusionCommand.Execute(null);
        await vm.CutExclusionRegeneration;

        _toolpath.Received().Generate(
            Arg.Is<IReadOnlyList<Core.Model.Geometry.Contour>>(list => list.Count == 1 && list.All(c => c.Id != holeId)),
            Arg.Any<TechnologySettings>());
        vm.ToggleCutExclusionLabel.ShouldContain("Vrati");
        vm.Project.IsDirty.ShouldBeTrue();

        // 2) Spremanje: odluka ide u Extensions kanal projekta (ADR-005).
        _fileSave.PickSavePathAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(Task.FromResult<string?>("C:\\test\\p.ino"));
        Core.Model.Project.ProjectDocument? saved = null;
        _store.SaveAsync(
                Arg.Do<Core.Model.Project.ProjectDocument>(d => saved = d),
                Arg.Any<string>(),
                Arg.Any<Core.Model.Project.ToolpathCache?>())
            .Returns(Task.CompletedTask);
        await vm.SaveProjectCommand.ExecuteAsync(null);

        saved.ShouldNotBeNull();
        saved.Extensions.ContainsKey("inostvor.cutExclusions").ShouldBeTrue();
        saved.Extensions["inostvor.cutExclusions"].EnumerateArray().Select(e => e.GetInt32()).ShouldBe([holeId]);

        // 3) Undo (kroz komandu koju je undo servis dobio): kontura se vraća u rez.
        var command = (IUndoableCommand)_undo.ReceivedCalls()
            .First(c => c.GetMethodInfo().Name == nameof(IUndoService.Execute)).GetArguments()[0]!;
        command.Undo();
        await vm.CutExclusionRegeneration;

        _toolpath.Received().Generate(
            Arg.Is<IReadOnlyList<Core.Model.Geometry.Contour>>(list => list.Count == 2),
            Arg.Any<TechnologySettings>());
        vm.ToggleCutExclusionLabel.ShouldContain("Ne reži");
    }

    [Fact]
    public void DefaultProfil_JeUc300EthUccncFloatingHead()
    {
        // Ivanov stroj: UC300ETH + UCCNC, floating head. Mach3 dijalekt + M31 touch-off
        // makro prije svakog probijanja. Promjena defaulta je svjesna odluka, ne slučajnost.
        var vm = Create();

        vm.ActiveMachine.ShouldBeSameAs(Inostvor.Post.BuiltInMachineProfiles.Uc300EthPlasma);
        vm.ActiveMachine.ProbeMacro.ShouldBe("M31");
        vm.ActiveMachine.PostProcessorId.ShouldBe("inostvor.post.mach3");
    }

    [Fact]
    public void ReportRecoveryFailure_ProgutaIznimku_PostaviStatus()
    {
        // REGRESIJA: aplikacija se rušila na startu jer je oporavak autosavea (async
        // void event handler) puštao iznimku iz OpenProjectAsync. ReportRecoveryFailure
        // MORA proći bez bacanja — inače proces tvrdo pada prije prikaza prozora.
        var vm = Create();

        Should.NotThrow(() => vm.ReportRecoveryFailure(new InvalidOperationException("oštećen autosave")));

        vm.StatusText.ShouldContain("Oporavak nije uspio");
    }

    [Fact]
    public async Task OpenProjectAsync_StoreBaci_IznimkaSePropagira()
    {
        // Dokumentira zašto pozivatelj (recovery) MORA imati try/catch: OpenProjectAsync
        // namjerno propagira grešku učitavanja umjesto da je tiho proguta.
        _store.LoadAsync(Arg.Any<string>())
            .Returns(Task.FromException<Core.Model.Project.LoadedProject>(new IOException("nečitljiv .ino")));
        var vm = Create();

        await Should.ThrowAsync<IOException>(() => vm.OpenProjectAsync("C:\\test\\autosave.ino"));
    }
}
