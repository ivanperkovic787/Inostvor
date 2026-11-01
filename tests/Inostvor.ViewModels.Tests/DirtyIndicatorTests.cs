using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Sdk.Post;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Nalaz 6.4: indikator nespremljenih promjena. Autoritet je i ostaje <see cref="ProjectSession.IsDirty"/> —
/// ovi testovi zaključavaju SAMO seam (<c>DirtyChanged</c>) i projekciju u tekst; nikakva nova logika
/// „prljavosti" ovdje se ne uvodi ni ne testira.
/// </summary>
public sealed class DirtySignalTests : IDisposable
{
    private readonly ProjectSession _session = new(new ProjectDocument { Name = "Test" });

    public void Dispose() => _session.Dispose();

    private int _emissions;

    private ProjectSession Watched()
    {
        _session.DirtyChanged += (_, _) => _emissions++;
        return _session;
    }

    [Fact]
    public void MarkDirty_NaCistojSesiji_EmitiraJednom()
    {
        var session = Watched();

        session.MarkDirty();

        session.IsDirty.ShouldBeTrue();
        _emissions.ShouldBe(1);
    }

    [Fact]
    public void PonovljeniMarkDirty_DokJeVecPrljavo_NeEmitiraDrugiPut()
    {
        // Update() se zove na SVAKU mutaciju dokumenta; bezuvjetna emisija bila bi šum na svakoj izmjeni.
        var session = Watched();

        session.MarkDirty();
        session.MarkDirty();
        session.MarkDirty();

        _emissions.ShouldBe(1);
    }

    [Fact]
    public void MarkClean_NaCistojSesiji_NeEmitira()
    {
        var session = Watched();

        session.MarkClean();

        _emissions.ShouldBe(0);
    }

    [Fact]
    public void DirtyCleanDirty_EmitiraTriPuta()
    {
        // Zaključava da „emitiraj samo pri promjeni" NIJE slučajno izvedeno kao „emitiraj samo prvi put".
        // Prijelazi: false → true → false → true, dakle tri stvarne promjene, tri emisije.
        var session = Watched();

        session.MarkDirty();
        session.MarkClean();
        session.MarkDirty();

        _emissions.ShouldBe(3);
        session.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public void Update_PrvaMutacija_Emitira_DaljnjeNe()
    {
        var session = Watched();

        session.Update(new ProjectDocument { Name = "A" });
        session.Update(new ProjectDocument { Name = "B" });

        _emissions.ShouldBe(1);
    }

    [Fact]
    public void StoreToolpath_ProglasavaPrljavim_IEmitira()
    {
        var session = Watched();

        session.StoreToolpath(new PartToolpathEntry(
            Guid.NewGuid(),
            "fp",
            new ToolpathProgram([], [], TechnologySettings.Default, new ToolpathStatistics(0, 0, 0, 0, 0, 0)),
            new SheetStatistics(0, 0, 0, 0, 0, 0, 0)));

        session.IsDirty.ShouldBeTrue();
        _emissions.ShouldBe(1);
    }
}

/// <summary>
/// Nalaz 6.4: projekcija sesijina stanja u naslov prozora i desni segment statusne trake.
/// MainViewModel ovdje NE odlučuje ništa — testovi zaključavaju da samo zrcali <c>ProjectSession.IsDirty</c>
/// i da <c>StatusText</c> (zadnja poruka) ostaje netaknut.
/// </summary>
public sealed class DirtyIndicatorProjectionTests : IDisposable
{
    private readonly IUndoService _undo = Substitute.For<IUndoService>();
    private readonly IDxfImporter _importer = Substitute.For<IDxfImporter>();
    private readonly IFilePickerService _picker = Substitute.For<IFilePickerService>();
    private readonly IPostProcessorCatalog _catalog = Substitute.For<IPostProcessorCatalog>();
    private readonly IFileSaveService _fileSave = Substitute.For<IFileSaveService>();
    private readonly IProjectStore _store = Substitute.For<IProjectStore>();
    private readonly IAutoSaveService _autoSave = Substitute.For<IAutoSaveService>();
    private readonly IFileHashService _fileHash = Substitute.For<IFileHashService>();
    private readonly SelectionService _selection = new();
    private readonly IPartProcessor _partProcessor = Substitute.For<IPartProcessor>();
    private readonly IMessageService _messages = Substitute.For<IMessageService>();
    private readonly IMarkerDxfExporter _markerExporter = Substitute.For<IMarkerDxfExporter>();
    private ProjectSession _session = null!;

    public void Dispose() => _session?.Dispose();

    private MainViewModel Create()
    {
        _fileHash.HashFile(Arg.Any<string>()).Returns(ci => ci.Arg<string>());
        var project = new ProjectViewModel(_store, _autoSave, _fileHash);

        var jobProcessor = Substitute.For<IJobProcessor>();
        jobProcessor.Process(Arg.Any<ProjectDocument>()).Returns(new JobResult());
        var shapes = Substitute.For<IShapeTemplateCatalog>();
        shapes.Templates.Returns([]);
        var techRepo = Substitute.For<ITechnologyRepository>();
        techRepo.GetAll().Returns([]);
        var report = Substitute.For<IManufacturingReportBuilder>();
        report.Build(Arg.Any<ReportContext>()).Returns(new ManufacturingReport { Scope = ReportScope.Job });
        var job = new JobViewModel(jobProcessor, shapes, techRepo, report, _fileHash, new Inostvor.Core.Services.PartStageResolver());

        _session = new ProjectSession(new ProjectDocument { Name = "Test" });
        return new MainViewModel(_undo, _importer, _picker, _catalog, _fileSave, project, job, _session,
            _selection, _partProcessor, _messages, _markerExporter, NullLogger<MainViewModel>.Instance,
            new Inostvor.ViewModels.Cad.CadViewerViewModel(Substitute.For<Inostvor.Cad.ICadDocumentLoader>()));
    }

    [Fact]
    public void Cisto_NemaZvjezdice_NiOznakeUStatusu()
    {
        var vm = Create();

        vm.HasUnsavedChanges.ShouldBeFalse();
        vm.WindowTitle.ShouldBe("Inostvor — Bez naziva");
        vm.ProjectStateText.ShouldBe("Bez naziva");
    }

    [Fact]
    public void Prljavo_DodajeZvjezdicu_IOznakuUStatusu()
    {
        var vm = Create();

        _session.MarkDirty();

        vm.HasUnsavedChanges.ShouldBeTrue();
        vm.WindowTitle.ShouldEndWith(" *");
        vm.ProjectStateText.ShouldBe("Bez naziva — nespremljene promjene");
    }

    [Fact]
    public async Task Spremanje_CistiIndikator_IPostavljaImeDatoteke()
    {
        var vm = Create();
        _fileSave.PickSavePathAsync(Arg.Any<string>(), Arg.Any<string>()).Returns("C:\\projekti\\ino1.ino");
        _session.MarkDirty();

        await vm.SaveProjectCommand.ExecuteAsync(null);

        vm.HasUnsavedChanges.ShouldBeFalse();
        vm.ProjectDisplayName.ShouldBe("ino1.ino");
        vm.WindowTitle.ShouldBe("Inostvor — ino1.ino");
        vm.ProjectStateText.ShouldBe("ino1.ino");
    }

    [Fact]
    public async Task Otvaranje_CistiIndikator_IPostavljaImeDatoteke()
    {
        var vm = Create();
        _store.LoadAsync(Arg.Any<string>()).Returns(new LoadedProject(new ProjectDocument { Name = "P" }, 1, null));
        _session.MarkDirty();

        await vm.OpenProjectAsync("C:\\projekti\\drugi.ino");

        vm.HasUnsavedChanges.ShouldBeFalse();
        vm.WindowTitle.ShouldBe("Inostvor — drugi.ino");
    }

    [Fact]
    public async Task NoviProjekt_CistiIndikator_IVracaBezNaziva()
    {
        var vm = Create();
        _store.LoadAsync(Arg.Any<string>()).Returns(new LoadedProject(new ProjectDocument { Name = "P" }, 1, null));
        await vm.OpenProjectAsync("C:\\projekti\\drugi.ino");
        _session.MarkDirty();

        // Guard 6.2 traži odgovor; „Odbaci" propušta radnju dalje.
        _messages.AskUnsavedChangesAsync(Arg.Any<string>(), Arg.Any<string>())
            .Returns(UnsavedChangesChoice.Discard);

        await vm.NewProjectCommand.ExecuteAsync(null);

        vm.HasUnsavedChanges.ShouldBeFalse();
        vm.ProjectDisplayName.ShouldBe("Bez naziva");
        vm.WindowTitle.ShouldBe("Inostvor — Bez naziva");
    }

    [Fact]
    public async Task PrikazanoIme_PratiPutanjuNaKojuJeStvarnoSpremljeno()
    {
        // NAPOMENA: zasebna komanda „Spremi kao" danas ne postoji — nakon prvog spremanja ProjectViewModel
        // zapamti FilePath i birač se više ne otvara. Ovaj test zato zaključava ono što JEST ugovor:
        // prikazano ime dolazi iz putanje na koju je spremanje doista otišlo, ne iz ProjectDocument.Name
        // (koji ostaje „Test"). Kad „Spremi kao" dođe, test se proširuje na drugu putanju.
        var vm = Create();
        _fileSave.PickSavePathAsync(Arg.Any<string>(), Arg.Any<string>()).Returns("C:\\a\\prvi.ino");

        await vm.SaveProjectCommand.ExecuteAsync(null);

        vm.ProjectDisplayName.ShouldBe("prvi.ino");
        vm.WindowTitle.ShouldBe("Inostvor — prvi.ino");
    }

    private Task Stored(string path)
        => _store.Received(1).SaveAsync(
            Arg.Any<ProjectDocument>(), path, Arg.Any<ToolpathCache?>(), Arg.Any<PartToolpathCache?>(), Arg.Any<BaseToolpathCacheSnapshot?>());

    [Fact]
    public async Task SpremiKao_UvijekPitaZaPutanju_IOriginalOstajeNetaknut()
    {
        var vm = Create();
        _fileSave.PickSavePathAsync(Arg.Any<string>(), Arg.Any<string>()).Returns("C:\\a\\prvi.ino", "C:\\a\\drugi.ino");
        await vm.SaveProjectCommand.ExecuteAsync(null);
        await vm.SaveProjectCommand.ExecuteAsync(null); // već ima ime: obično Spremi NE pita

        await _fileSave.Received(1).PickSavePathAsync(Arg.Any<string>(), Arg.Any<string>());

        await vm.SaveProjectAsCommand.ExecuteAsync(null);

        await _fileSave.Received(2).PickSavePathAsync(Arg.Any<string>(), Arg.Any<string>());
        await Stored("C:\\a\\drugi.ino");
        await _store.Received(2).SaveAsync(
            Arg.Any<ProjectDocument>(), "C:\\a\\prvi.ino", Arg.Any<ToolpathCache?>(), Arg.Any<PartToolpathCache?>(), Arg.Any<BaseToolpathCacheSnapshot?>());
        vm.ProjectDisplayName.ShouldBe("drugi.ino");
        vm.HasUnsavedChanges.ShouldBeFalse();
    }

    [Fact]
    public async Task SpremiKao_OdustajanjeOdDijaloga_NistaNeSprema()
    {
        var vm = Create();
        _fileSave.PickSavePathAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(Task.FromResult<string?>(null));
        _session.MarkDirty();

        await vm.SaveProjectAsCommand.ExecuteAsync(null);

        await _store.DidNotReceiveWithAnyArgs().SaveAsync(default!, default!, default, default, default);
        vm.HasUnsavedChanges.ShouldBeTrue();
        vm.ProjectDisplayName.ShouldBe("Bez naziva");
    }

    [Fact]
    public async Task SpremiKao_PrijedlogImenaJeTrenutnoImeBeznastavka()
    {
        var vm = Create();
        _fileSave.PickSavePathAsync(Arg.Any<string>(), Arg.Any<string>()).Returns("C:\\a\\prvi.ino", "C:\\a\\kopija.ino");
        await vm.SaveProjectCommand.ExecuteAsync(null);

        await vm.SaveProjectAsCommand.ExecuteAsync(null);

        await _fileSave.Received(1).PickSavePathAsync("prvi", ".ino");
    }

    [Fact]
    public void PromjenaPrljavosti_NeDiraStatusText()
    {
        // Ključna razlika prema prvotnoj ideji „zalijepi na StatusText": poruka o zadnjoj radnji ostaje.
        var vm = Create();
        vm.StatusText = "Poništeno";

        _session.MarkDirty();

        vm.StatusText.ShouldBe("Poništeno");
        vm.ProjectStateText.ShouldBe("Bez naziva — nespremljene promjene");
    }
}
