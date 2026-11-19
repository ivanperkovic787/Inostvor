using Inostvor.Cad;
using Inostvor.Cad.Dxf;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Inostvor.Data.Project;
using Inostvor.ViewModels.Cad;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// JOB ↔ CAD kroz <see cref="MainViewModel"/>: „Uredi u CAD-u" (privremena kopija, Part.Id, tri izbora spremanja, izlaz iz CAD-a) i
/// „Dodaj crtež u JOB" nad POTPUNO PRAZNIM JOB-om. Radno spremište i CAD spremanje su stvarni; CAM obrada je zamijenjena.
/// </summary>
public sealed class MainViewModelCadEditTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("inostvor_mvcad_").FullName;
    private readonly DxfWorkingCopyStore _store;
    private readonly IUndoService _undo = Substitute.For<IUndoService>();
    private readonly IDxfImporter _importer = Substitute.For<IDxfImporter>();
    private readonly IProjectStore _projectStore = Substitute.For<IProjectStore>();
    private readonly IPartProcessor _partProcessor = Substitute.For<IPartProcessor>();
    private readonly IMessageService _messages = Substitute.For<IMessageService>();
    private readonly SelectionService _selection = new();
    private readonly LeaveGuardKit.FakeMessages _cadMessages = new();
    private readonly LeaveGuardKit.FakePicker _picker = new();
    private readonly CadViewerViewModel _cad;
    private readonly JobViewModel _job;
    private readonly ProjectSession _session;
    private readonly MainViewModel _vm;

    public MainViewModelCadEditTests()
    {
        _store = new DxfWorkingCopyStore(Path.Combine(_root, "radno"));
        var hash = Substitute.For<IFileHashService>();
        hash.HashFile(Arg.Any<string>()).Returns(ci => CacheKey.HashFile(ci.Arg<string>()));
        _undo.When(x => x.Execute(Arg.Any<IUndoableCommand>())).Do(ci => ci.Arg<IUndoableCommand>().Execute());
        _messages.ConfirmAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(true);
        _partProcessor.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>())
            .Returns(ci => new PartResult
            {
                PartId = ci.Arg<Part>().Id,
                Validation = new ValidationReport([]),
                Contours = [],
                Review = [],
            });
        _importer.Import(Arg.Any<string>()).Returns(ImportResult.Ok(
            entities:
            [
                new ImportedEntity(
                    [new Kernel.Primitives.LineSeg(new Kernel.Primitives.Point2(0, 0), new Kernel.Primitives.Point2(10, 0))],
                    "0", "LINE", "A1"),
            ],
            warnings: [], sourceUnits: "Millimeters", unitScaleToMm: 1.0, layers: ["0"]));

        var jobProcessor = Substitute.For<IJobProcessor>();
        jobProcessor.Process(Arg.Any<ProjectDocument>()).Returns(new JobResult());
        var catalog = Substitute.For<IShapeTemplateCatalog>();
        catalog.Templates.Returns([]);
        var technologies = Substitute.For<ITechnologyRepository>();
        technologies.GetAll().Returns([]);
        var report = Substitute.For<IManufacturingReportBuilder>();
        report.Build(Arg.Any<ReportContext>()).Returns(new ManufacturingReport { Scope = ReportScope.Job });
        _job = new JobViewModel(
            jobProcessor, catalog, technologies, report, hash, new PartStageResolver(), machines: null, workingCopies: _store);

        var project = new ProjectViewModel(_projectStore, Substitute.For<IAutoSaveService>(), hash);
        _session = new ProjectSession(new ProjectDocument { Name = "Test" });
        var loader = new LeaveGuardKit.FuncLoader(path => new CadLoadResult(LeaveGuardKit.CleanDoc(path), null));
        _cad = new CadViewerViewModel(loader, new DxfCadDocumentSaver(), _picker, _cadMessages);
        _vm = new MainViewModel(
            _undo, _importer, Substitute.For<IFilePickerService>(), Substitute.For<Inostvor.Sdk.Post.IPostProcessorCatalog>(),
            Substitute.For<IFileSaveService>(), project, _job, _session, _selection, _partProcessor, _messages,
            Substitute.For<IMarkerDxfExporter>(), NullLogger<MainViewModel>.Instance, _cad,
            singlePartPicker: Substitute.For<ISinglePartPicker>());
    }

    public void Dispose()
    {
        _session.Dispose();
        _store.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private string WriteDxf(string name, string content)
    {
        var dir = Directory.CreateDirectory(Path.Combine(_root, "izvor", Guid.NewGuid().ToString("N")[..8])).FullName;
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, content);
        return path;
    }

    /// <summary>JOB s jednom DXF pozicijom (količina 3). Vraća njezin Id i putanju IZVORNE datoteke.</summary>
    private (Guid Id, string Original) LoadDxfPart()
    {
        var original = WriteDxf("Nosac.dxf", "ORIGINAL");
        var copy = _store.CopyIn(original);
        var source = ProjectDxfSource.Create("Nosac.dxf", copy, CacheKey.HashFile(copy));
        var part = new Part
        {
            Name = "Nosac",
            Source = PartSource.FromDxf(source.Id),
            Material = "Čelik",
            ThicknessMm = 5.0,
            Quantity = 3,
        };
        _job.LoadDocument(new ProjectDocument { Name = "Test", DxfSources = [source], Parts = [part] });
        return (part.Id, original);
    }

    private static void MakeDirty(CadViewerViewModel cad)
    {
        var document = cad.Document!;
        document.Remove(document.Entities[0].Id).ShouldBeTrue();
    }

    [Fact]
    public async Task UrediUCadu_OtvaraPrivremenuKopijuUCadModu_IzvornikINjegovaKopijaNetaknuti()
    {
        var (id, original) = LoadDxfPart();
        var sourceBefore = _job.Parts.Single().Part.Source.DxfSourceId;

        (await _vm.EditPartInCadAsync(id)).ShouldBeTrue();

        _vm.WorkspaceMode.ShouldBe(WorkspaceMode.Cad);
        _cad.Tabs.Count.ShouldBe(1);
        var temp = _cad.ActiveTab!.DisplayPath;
        temp.ShouldNotBe(original);
        temp.ShouldNotBe(_job.DxfSources.Single().SourcePath);
        File.ReadAllText(temp).ShouldBe("ORIGINAL");

        MakeDirty(_cad);
        File.ReadAllText(original).ShouldBe("ORIGINAL");
        File.ReadAllText(_job.DxfSources.Single().SourcePath).ShouldBe("ORIGINAL");
        _job.Parts.Single().Part.Source.DxfSourceId.ShouldBe(sourceBefore);
    }

    [Fact]
    public async Task UrediUCadu_NepoznatId_NeRadiNista()
    {
        LoadDxfPart();

        (await _vm.EditPartInCadAsync(Guid.NewGuid())).ShouldBeFalse();

        _vm.WorkspaceMode.ShouldBe(WorkspaceMode.Job);
        _cad.Tabs.Count.ShouldBe(0);
    }

    [Fact]
    public async Task UrediUCadu_ParametarskaPozicija_OdbijenoUpozorenje_NeOtvaraCad()
    {
        var shape = new Part
        {
            Name = "Prsten",
            Source = PartSource.FromShape("inostvor.shape.ring", new Dictionary<string, double> { ["a"] = 1.0 }),
        };
        _job.LoadDocument(new ProjectDocument { Name = "Test", Parts = [shape] });
        _messages.ConfirmAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(false);

        (await _vm.EditPartInCadAsync(shape.Id)).ShouldBeFalse();

        _vm.WorkspaceMode.ShouldBe(WorkspaceMode.Job);
        _cad.Tabs.Count.ShouldBe(0);
        _job.Parts.Single().Part.Source.Kind.ShouldBe(PartSourceKind.Shape);
    }

    [Fact]
    public async Task Spremi_PrepisiPoziciju_ZamjenjujeGeometrijuIstogId_VracaUJob()
    {
        var (id, original) = LoadDxfPart();
        var oldSource = _job.DxfSources.Single();
        await _vm.EditPartInCadAsync(id);
        MakeDirty(_cad);
        _cad.EditSavePrompt = (_, _, _) => Task.FromResult(new CadEditSaveDecision(CadEditSaveChoice.OverwritePosition));

        (await _cad.SaveAsync()).ShouldBeTrue();

        _vm.WorkspaceMode.ShouldBe(WorkspaceMode.Job);
        _cad.Tabs.Count.ShouldBe(0);
        var item = _job.Parts.Single();
        item.Part.Id.ShouldBe(id);
        item.Part.Quantity.ShouldBe(3);
        item.Part.Material.ShouldBe("Čelik");
        var newSource = _job.DxfSources.Single();
        newSource.Id.ShouldNotBe(oldSource.Id);
        File.ReadAllText(newSource.SourcePath).ShouldNotBe("ORIGINAL");
        File.ReadAllText(original).ShouldBe("ORIGINAL");
        File.ReadAllText(oldSource.SourcePath).ShouldBe("ORIGINAL");
    }

    [Fact]
    public async Task Spremi_KaoNovaPozicija_PreuzimaKlasifikaciju_IzvornaNetaknuta_VracaUJob()
    {
        var (id, _) = LoadDxfPart();
        var oldSource = _job.Parts.Single().Part.Source.DxfSourceId;
        await _vm.EditPartInCadAsync(id);
        MakeDirty(_cad);
        _cad.EditSavePrompt = (_, _, _) => Task.FromResult(new CadEditSaveDecision(CadEditSaveChoice.SaveAsNewPosition, "Nosac B"));

        (await _cad.SaveAsync()).ShouldBeTrue();

        _vm.WorkspaceMode.ShouldBe(WorkspaceMode.Job);
        _job.Parts.Count.ShouldBe(2);
        var original = _job.Parts.Single(p => p.Part.Id == id);
        original.Part.Source.DxfSourceId.ShouldBe(oldSource);
        original.Name.ShouldBe("Nosac");
        var added = _job.Parts.Single(p => p.Part.Id != id);
        added.Name.ShouldBe("Nosac B");
        added.Part.Quantity.ShouldBe(3);
        added.Part.Material.ShouldBe("Čelik");
        added.Part.ThicknessMm.ShouldBe(5.0);
        added.Part.Provenance.ShouldBeNull();
    }

    [Fact]
    public async Task Spremi_KaoCrtezUMapu_JobNetaknut_OstajeUCadu()
    {
        var (id, _) = LoadDxfPart();
        var sourceBefore = _job.Parts.Single().Part.Source.DxfSourceId;
        await _vm.EditPartInCadAsync(id);
        MakeDirty(_cad);
        var target = Path.Combine(_root, "van-joba.dxf");
        _picker.Next = target;
        _cad.EditSavePrompt = (_, _, _) => Task.FromResult(new CadEditSaveDecision(CadEditSaveChoice.SaveAsDrawing));

        (await _cad.SaveAsync()).ShouldBeTrue();

        File.Exists(target).ShouldBeTrue();
        _vm.WorkspaceMode.ShouldBe(WorkspaceMode.Cad);
        _job.Parts.Count.ShouldBe(1);
        _job.Parts.Single().Part.Source.DxfSourceId.ShouldBe(sourceBefore);
        _cad.Tabs.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Natrag_NeSpremaj_JobOstajeCrtezParkiran_Odustani_OstajeUCadu()
    {
        var (id, _) = LoadDxfPart();
        var sourceBefore = _job.Parts.Single().Part.Source.DxfSourceId;
        await _vm.EditPartInCadAsync(id);
        MakeDirty(_cad);

        _cadMessages.Choice = UnsavedChangesChoice.Cancel;
        await _vm.BackFromCadCommand.ExecuteAsync(null);
        _vm.WorkspaceMode.ShouldBe(WorkspaceMode.Cad);

        _cadMessages.Choice = UnsavedChangesChoice.Discard;
        await _vm.BackFromCadCommand.ExecuteAsync(null);

        _vm.WorkspaceMode.ShouldBe(WorkspaceMode.Job);
        _job.Parts.Single().Part.Source.DxfSourceId.ShouldBe(sourceBefore);
        _cad.Tabs.Count.ShouldBe(1);
        _cad.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public async Task Natrag_Spremi_PrimjenjujeIzmjenuNaJob()
    {
        var (id, _) = LoadDxfPart();
        var sourceBefore = _job.Parts.Single().Part.Source.DxfSourceId;
        await _vm.EditPartInCadAsync(id);
        MakeDirty(_cad);
        _cadMessages.Choice = UnsavedChangesChoice.Save;
        _cad.EditSavePrompt = (_, _, _) => Task.FromResult(new CadEditSaveDecision(CadEditSaveChoice.OverwritePosition));

        await _vm.BackFromCadCommand.ExecuteAsync(null);

        _vm.WorkspaceMode.ShouldBe(WorkspaceMode.Job);
        _job.Parts.Single().Part.Source.DxfSourceId.ShouldNotBe(sourceBefore);
        _cad.Tabs.Count.ShouldBe(0);
    }

    [Fact]
    public async Task DodajCrtezUJob_PotpunoPrazanJob_StvaraPoziciju_BezPodrijetla()
    {
        _job.Parts.Count.ShouldBe(0);
        _cad.Open(WriteDxf("Novi.dxf", "NOVI"));
        _cad.IsDirty.ShouldBeFalse();

        (await _cad.AddDrawingToJobAsync()).ShouldBeTrue();

        _job.Parts.Count.ShouldBe(1);
        var part = _job.Parts.Single().Part;
        part.Name.ShouldBe("Novi");
        part.Provenance.ShouldBeNull();
        File.Exists(_job.DxfSources.Single().SourcePath).ShouldBeTrue();
        _vm.HasParts.ShouldBeTrue();
        _cad.Document!.FilePath.ShouldBeNull();
    }

    [Fact]
    public async Task DodajCrtezUJob_JobVecImaPozicije_DodajeNovu_PostojeceNetaknute()
    {
        var (id, _) = LoadDxfPart();
        var sourceBefore = _job.Parts.Single().Part.Source.DxfSourceId;
        _cad.Open(WriteDxf("Drugi.dxf", "DRUGI"));

        (await _cad.AddDrawingToJobAsync()).ShouldBeTrue();

        _job.Parts.Count.ShouldBe(2);
        _job.Parts.Single(p => p.Part.Id == id).Part.Source.DxfSourceId.ShouldBe(sourceBefore);
    }
}
