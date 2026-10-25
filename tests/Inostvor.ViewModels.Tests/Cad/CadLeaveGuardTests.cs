using Inostvor.Cad;
using Inostvor.Cad.Dxf;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Sdk.Post;
using Inostvor.ViewModels.Cad;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>Zajednički lažni servisi i pomoćne metode za zaštitu nespremljenih CAD izmjena (faza A).</summary>
internal static class LeaveGuardKit
{
    internal sealed class FuncLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public int Calls { get; private set; }

        public CadLoadResult Load(string path)
        {
            Calls++;
            return load(path);
        }
    }

    internal sealed class FakePicker : IFileSaveService
    {
        public string? Next { get; set; }

        public int Calls { get; private set; }

        public Task<string?> SaveTextAsync(string suggestedFileName, string extension, string content) => throw new NotSupportedException();

        public Task<string?> PickSavePathAsync(string suggestedFileName, string extension)
        {
            Calls++;
            return Task.FromResult(Next);
        }
    }

    internal sealed class FakeMessages : IMessageService
    {
        public UnsavedChangesChoice Choice { get; set; } = UnsavedChangesChoice.Cancel;

        public TaskCompletionSource<UnsavedChangesChoice>? Gate { get; set; }

        public Exception? AskThrows { get; set; }

        public int Asks { get; private set; }

        public List<string> Shown { get; } = [];

        public Task<bool> ConfirmAsync(string title, string message) => Task.FromResult(true);

        public Task ShowAsync(string title, string message)
        {
            Shown.Add(title + "|" + message);
            return Task.CompletedTask;
        }

        public Task<UnsavedChangesChoice> AskUnsavedChangesAsync(string title, string message)
        {
            Asks++;
            if (AskThrows is not null)
            {
                throw AskThrows;
            }

            return Gate is not null ? Gate.Task : Task.FromResult(Choice);
        }
    }

    /// <summary>Saver s unaprijed zadanim ishodom; <see cref="OnSave"/> omogućuje simulaciju nuspojava.</summary>
    internal sealed class ScriptedSaver(CadSaveResult? result, Exception? throws = null) : ICadDocumentSaver
    {
        public Action? OnSave { get; set; }

        public int Saves { get; private set; }

        public CadExportAssessment Assess(CadDocument document, string destinationPath) => CadExportPolicy.Assess(document, destinationPath);

        public CadBoundFileState CheckBoundFile(CadDocument document) => CadBoundFile.Check(document);

        public CadSaveResult Save(CadDocument document, string destinationPath, CadSaveRequest request)
        {
            Saves++;
            OnSave?.Invoke();
            return throws is not null ? throw throws : result!;
        }
    }

    /// <summary>Dokument s tri dužine, CIST kao da je upravo otvoren.</summary>
    internal static CadDocument CleanDoc(string? source = null)
    {
        var doc = new CadDocument(source);
        for (var i = 0; i < 3; i++)
        {
            doc.Add(new CadLine(0, "0", new CadPoint(0, i * 10), new CadPoint(50, i * 10)));
        }

        doc.MarkSaved(doc.Revision);
        return doc;
    }

    /// <summary>Isti dokument nakon brisanja jedne dužine: izmijenjen (dirty).</summary>
    internal static CadDocument DirtyDoc(string? source = null)
    {
        var doc = CleanDoc(source);
        doc.Remove(doc.Entities[0].Id).ShouldBeTrue();
        doc.IsDirty.ShouldBeTrue();
        return doc;
    }

    internal static CadViewerViewModel OpenVm(
        Func<string, CadDocument> factory, ICadDocumentSaver? saver, IFileSaveService? picker, IMessageService? messages, out FuncLoader loader)
    {
        loader = new FuncLoader(path => new CadLoadResult(factory(path), null));
        var vm = new CadViewerViewModel(loader, saver, picker, messages);
        vm.Open("x.dxf");
        return vm;
    }
}

/// <summary>
/// Faza A: <see cref="CadViewerViewModel.ConfirmDiscardAsync"/> i <see cref="CadViewerViewModel.OpenGuardedAsync"/>. Odbacivanje dirty dokumenta
/// smije proći SAMO uz izričiti Odbaci ili stvarno uspjelo Spremi (rezultat true + isti dokument + !IsDirty); sve ostalo blokira.
/// NEMA Undo-a.
/// </summary>
public sealed class CadLeaveGuardTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-leave-" + Guid.NewGuid().ToString("N"));

    public CadLeaveGuardTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string P(string name) => Path.Combine(_dir, name);

    private static readonly CadSaveResult SuccessNoMark = new(true, null, [], "abc");

    private static readonly CadSaveResult WriteFailure = new(false, "Zapis nije uspio.", [], null);

    // ---- ConfirmDiscardAsync: bez dijaloga ----------------------------------------------------------------------------

    [Fact]
    public async Task CistDokument_Dopusta_BezDijaloga()
    {
        var messages = new LeaveGuardKit.FakeMessages();
        var vm = LeaveGuardKit.OpenVm(_ => LeaveGuardKit.CleanDoc(), new DxfCadDocumentSaver(), new LeaveGuardKit.FakePicker(), messages, out _);

        (await vm.ConfirmDiscardAsync()).ShouldBeTrue();

        messages.Asks.ShouldBe(0);
    }

    [Fact]
    public async Task BezDokumenta_Dopusta_BezDijaloga()
    {
        var messages = new LeaveGuardKit.FakeMessages();
        var vm = new CadViewerViewModel(new LeaveGuardKit.FuncLoader(_ => new CadLoadResult(null, "x")), new DxfCadDocumentSaver(), new LeaveGuardKit.FakePicker(), messages);

        (await vm.ConfirmDiscardAsync()).ShouldBeTrue();

        messages.Asks.ShouldBe(0);
    }

    // ---- ishodi dijaloga ----------------------------------------------------------------------------------------------

    [Fact]
    public async Task Odustani_Blokira_DokumentIzmijenjenINetaknut()
    {
        var messages = new LeaveGuardKit.FakeMessages { Choice = UnsavedChangesChoice.Cancel };
        var vm = LeaveGuardKit.OpenVm(_ => LeaveGuardKit.DirtyDoc(), new DxfCadDocumentSaver(), new LeaveGuardKit.FakePicker(), messages, out _);
        var doc = vm.Document;

        (await vm.ConfirmDiscardAsync()).ShouldBeFalse();

        messages.Asks.ShouldBe(1);
        vm.Document.ShouldBeSameAs(doc);
        vm.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public async Task Odbaci_Dopusta_ASamaOdlukaNeZatvaraDokument()
    {
        var messages = new LeaveGuardKit.FakeMessages { Choice = UnsavedChangesChoice.Discard };
        var vm = LeaveGuardKit.OpenVm(_ => LeaveGuardKit.DirtyDoc(), new DxfCadDocumentSaver(), new LeaveGuardKit.FakePicker(), messages, out _);

        (await vm.ConfirmDiscardAsync()).ShouldBeTrue();

        vm.Document.ShouldNotBeNull("zatvaranje je odgovornost pozivatelja (Close / OpenAsync)");
    }

    // ---- ishodi spremanja ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task Spremi_OdabirDatotekeOtkazan_Blokira()
    {
        var messages = new LeaveGuardKit.FakeMessages { Choice = UnsavedChangesChoice.Save };
        var picker = new LeaveGuardKit.FakePicker { Next = null };
        var vm = LeaveGuardKit.OpenVm(_ => LeaveGuardKit.DirtyDoc(), new DxfCadDocumentSaver(), picker, messages, out _);

        (await vm.ConfirmDiscardAsync()).ShouldBeFalse();

        picker.Calls.ShouldBe(1);
        vm.IsDirty.ShouldBeTrue();
        vm.FilePath.ShouldBeNull();
    }

    [Fact]
    public async Task Spremi_Uspjeh_Dopusta_DokumentCistIVezan()
    {
        var messages = new LeaveGuardKit.FakeMessages { Choice = UnsavedChangesChoice.Save };
        var picker = new LeaveGuardKit.FakePicker { Next = P("out.dxf") };
        var vm = LeaveGuardKit.OpenVm(_ => LeaveGuardKit.DirtyDoc(), new DxfCadDocumentSaver(), picker, messages, out _);

        (await vm.ConfirmDiscardAsync()).ShouldBeTrue();

        File.Exists(P("out.dxf")).ShouldBeTrue();
        vm.IsDirty.ShouldBeFalse();
        vm.FilePath.ShouldBe(P("out.dxf"));
    }

    [Fact]
    public async Task Spremi_ZastitaIzvora_Blokira_PorukaJednom()
    {
        var source = P("src.dxf");
        File.WriteAllText(source, "x");
        var messages = new LeaveGuardKit.FakeMessages { Choice = UnsavedChangesChoice.Save };
        var picker = new LeaveGuardKit.FakePicker { Next = source };
        var vm = LeaveGuardKit.OpenVm(_ => LeaveGuardKit.DirtyDoc(source), new DxfCadDocumentSaver(), picker, messages, out _);

        (await vm.ConfirmDiscardAsync()).ShouldBeFalse();

        messages.Shown.Count.ShouldBe(1);
        messages.Shown[0].ShouldStartWith("Spremanje nije moguće");
        File.ReadAllText(source).ShouldBe("x", "izvor se nikad ne prepisuje");
        vm.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public async Task Spremi_GreskaZapisa_Blokira_PorukaJednom()
    {
        var messages = new LeaveGuardKit.FakeMessages { Choice = UnsavedChangesChoice.Save };
        var saver = new LeaveGuardKit.ScriptedSaver(WriteFailure);
        var vm = LeaveGuardKit.OpenVm(_ => LeaveGuardKit.DirtyDoc(), saver, new LeaveGuardKit.FakePicker { Next = P("o.dxf") }, messages, out _);

        (await vm.ConfirmDiscardAsync()).ShouldBeFalse();

        saver.Saves.ShouldBe(1);
        messages.Shown.Count.ShouldBe(1);
        messages.Shown[0].ShouldStartWith("Spremanje nije uspjelo");
        vm.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public async Task Spremi_JavljaUspjehAliDokumentOstajeDirty_Blokira()
    {
        // Lažni saver: Success=true, ali MarkSavedTo nikad nije pozvan. Jedan indikator ne smije biti dovoljan.
        var messages = new LeaveGuardKit.FakeMessages { Choice = UnsavedChangesChoice.Save };
        var saver = new LeaveGuardKit.ScriptedSaver(SuccessNoMark);
        var vm = LeaveGuardKit.OpenVm(_ => LeaveGuardKit.DirtyDoc(), saver, new LeaveGuardKit.FakePicker { Next = P("o.dxf") }, messages, out _);

        (await vm.ConfirmDiscardAsync()).ShouldBeFalse();

        saver.Saves.ShouldBe(1);
        vm.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public async Task Spremi_JavljaUspjehAliDokumentJeZamijenjen_Blokira()
    {
        var messages = new LeaveGuardKit.FakeMessages { Choice = UnsavedChangesChoice.Save };
        var saver = new LeaveGuardKit.ScriptedSaver(SuccessNoMark);
        var vm = LeaveGuardKit.OpenVm(_ => LeaveGuardKit.DirtyDoc(), saver, new LeaveGuardKit.FakePicker { Next = P("o.dxf") }, messages, out _);
        saver.OnSave = () => vm.Open("drugi.dxf"); // dokument zamijenjen usred spremanja

        (await vm.ConfirmDiscardAsync()).ShouldBeFalse();
    }

    [Fact]
    public async Task Spremi_IznimkaSavera_Blokira_ZastavicaSeBrise()
    {
        var messages = new LeaveGuardKit.FakeMessages { Choice = UnsavedChangesChoice.Save };
        var saver = new LeaveGuardKit.ScriptedSaver(null, new IOException("disk"));
        var vm = LeaveGuardKit.OpenVm(_ => LeaveGuardKit.DirtyDoc(), saver, new LeaveGuardKit.FakePicker { Next = P("o.dxf") }, messages, out _);

        (await vm.ConfirmDiscardAsync()).ShouldBeFalse();
        (await vm.ConfirmDiscardAsync()).ShouldBeFalse();

        messages.Asks.ShouldBe(2, "nakon iznimke odluka nije ostala zaglavljena kao aktivna");
        vm.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public async Task IznimkaDijaloga_Blokira_ZastavicaSeBrise()
    {
        var messages = new LeaveGuardKit.FakeMessages { AskThrows = new InvalidOperationException("dijalog") };
        var vm = LeaveGuardKit.OpenVm(_ => LeaveGuardKit.DirtyDoc(), new DxfCadDocumentSaver(), new LeaveGuardKit.FakePicker(), messages, out _);

        (await vm.ConfirmDiscardAsync()).ShouldBeFalse();

        messages.AskThrows = null;
        messages.Choice = UnsavedChangesChoice.Discard;
        (await vm.ConfirmDiscardAsync()).ShouldBeTrue("zastavica odluke je obrisana pa se može ponovno pitati");
    }

    [Fact]
    public async Task BezUslugePoruka_DirtyDokumentSeNeSmijeOdbaciti()
    {
        var vm = LeaveGuardKit.OpenVm(_ => LeaveGuardKit.DirtyDoc(), null, null, null, out _);

        (await vm.ConfirmDiscardAsync()).ShouldBeFalse();
    }

    // ---- single-flight ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task SpremanjeUTijeku_Blokira_BezDijaloga()
    {
        var messages = new LeaveGuardKit.FakeMessages();
        var picker = new SavingProbePicker();
        var vm = LeaveGuardKit.OpenVm(_ => LeaveGuardKit.DirtyDoc(), new DxfCadDocumentSaver(), picker, messages, out _);
        picker.Probe = () => vm.ConfirmDiscardAsync();

        await vm.SaveAsAsync(); // picker vraća null; usput provjerava ConfirmDiscardAsync dok je IsSaving

        picker.ProbeResult.ShouldBe(false);
        messages.Asks.ShouldBe(0);
    }

    private sealed class SavingProbePicker : IFileSaveService
    {
        public Func<Task<bool>>? Probe { get; set; }

        public bool? ProbeResult { get; private set; }

        public Task<string?> SaveTextAsync(string suggestedFileName, string extension, string content) => throw new NotSupportedException();

        public async Task<string?> PickSavePathAsync(string suggestedFileName, string extension)
        {
            ProbeResult = await Probe!().ConfigureAwait(true);
            return null;
        }
    }

    [Fact]
    public async Task DrugiPoziv_DokJeOdlukaAktivna_NeOtvaraDrugiDijalog_NiNeZaobilazi()
    {
        var gate = new TaskCompletionSource<UnsavedChangesChoice>();
        var messages = new LeaveGuardKit.FakeMessages { Gate = gate };
        var vm = LeaveGuardKit.OpenVm(_ => LeaveGuardKit.DirtyDoc(), new DxfCadDocumentSaver(), new LeaveGuardKit.FakePicker(), messages, out _);

        var first = vm.ConfirmDiscardAsync();
        messages.Asks.ShouldBe(1);

        (await vm.ConfirmDiscardAsync()).ShouldBeFalse("aktivna odluka: drugi poziv je blok, ne propuštanje");
        (await vm.ConfirmDiscardAsync()).ShouldBeFalse();
        messages.Asks.ShouldBe(1, "nikakav drugi dijalog");

        gate.SetResult(UnsavedChangesChoice.Cancel);
        (await first).ShouldBeFalse();

        messages.Gate = null;
        messages.Choice = UnsavedChangesChoice.Discard;
        (await vm.ConfirmDiscardAsync()).ShouldBeTrue("nakon završetka odluke novi pokušaj je ponovno dopušten");
        messages.Asks.ShouldBe(2);
    }

    // ---- OpenGuardedAsync ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task Otvaranje_CistDokument_Otvara_BezDijaloga()
    {
        var messages = new LeaveGuardKit.FakeMessages();
        var vm = LeaveGuardKit.OpenVm(_ => LeaveGuardKit.CleanDoc(), new DxfCadDocumentSaver(), new LeaveGuardKit.FakePicker(), messages, out var loader);

        (await vm.OpenGuardedAsync("b.dxf")).ShouldBeTrue();

        messages.Asks.ShouldBe(0);
        loader.Calls.ShouldBe(2);
    }

    [Fact]
    public async Task Otvaranje_Odustani_NeDiraNistaINeUcitava()
    {
        var messages = new LeaveGuardKit.FakeMessages { Choice = UnsavedChangesChoice.Cancel };
        var vm = LeaveGuardKit.OpenVm(_ => LeaveGuardKit.DirtyDoc(), new DxfCadDocumentSaver(), new LeaveGuardKit.FakePicker(), messages, out var loader);
        var doc = vm.Document;

        (await vm.OpenGuardedAsync("b.dxf")).ShouldBeFalse();

        vm.Document.ShouldBeSameAs(doc);
        vm.IsDirty.ShouldBeTrue();
        loader.Calls.ShouldBe(1, "drugi crtež se nije ni pokušao učitati");
    }

    [Fact]
    public async Task Otvaranje_Odbaci_ZamjenjujeDokument()
    {
        var messages = new LeaveGuardKit.FakeMessages { Choice = UnsavedChangesChoice.Discard };
        var vm = LeaveGuardKit.OpenVm(p => p == "b.dxf" ? LeaveGuardKit.CleanDoc("b.dxf") : LeaveGuardKit.DirtyDoc(), new DxfCadDocumentSaver(), new LeaveGuardKit.FakePicker(), messages, out _);
        var old = vm.Document;

        (await vm.OpenGuardedAsync("b.dxf")).ShouldBeTrue();

        vm.Document.ShouldNotBeSameAs(old);
        vm.Document!.SourcePath.ShouldBe("b.dxf");
    }

    [Fact]
    public async Task Otvaranje_SpremiNeuspjelo_Blokira_StariDokumentOstaje()
    {
        var messages = new LeaveGuardKit.FakeMessages { Choice = UnsavedChangesChoice.Save };
        var saver = new LeaveGuardKit.ScriptedSaver(WriteFailure);
        var vm = LeaveGuardKit.OpenVm(_ => LeaveGuardKit.DirtyDoc(), saver, new LeaveGuardKit.FakePicker { Next = P("o.dxf") }, messages, out var loader);
        var doc = vm.Document;

        (await vm.OpenGuardedAsync("b.dxf")).ShouldBeFalse();

        vm.Document.ShouldBeSameAs(doc);
        vm.IsDirty.ShouldBeTrue();
        loader.Calls.ShouldBe(1);
    }

    [Fact]
    public async Task Otvaranje_DrugiPozivDokJeOdlukaAktivna_Blokira()
    {
        var gate = new TaskCompletionSource<UnsavedChangesChoice>();
        var messages = new LeaveGuardKit.FakeMessages { Gate = gate };
        var vm = LeaveGuardKit.OpenVm(_ => LeaveGuardKit.DirtyDoc(), new DxfCadDocumentSaver(), new LeaveGuardKit.FakePicker(), messages, out var loader);

        var first = vm.OpenGuardedAsync("b.dxf");
        (await vm.OpenGuardedAsync("c.dxf")).ShouldBeFalse();
        messages.Asks.ShouldBe(1);

        gate.SetResult(UnsavedChangesChoice.Cancel);
        (await first).ShouldBeFalse();
        loader.Calls.ShouldBe(1, "nijedan od dva pokušaja nije učitao drugi crtež");
    }
}

/// <summary>
/// Faza A: <see cref="MainViewModel.BackFromCadCommand"/>, <see cref="MainViewModel.ConfirmCloseAsync"/> i zaštita izlaza iz CAD moda.
/// Bez Undo-a; ručno se provjerava samo tanak App sloj (handler Closing, picker).
/// </summary>
public sealed class CadLeaveGuardMainViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-leave-main-" + Guid.NewGuid().ToString("N"));
    private ProjectSession _session = null!;

    public CadLeaveGuardMainViewModelTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        _session?.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private string P(string name) => Path.Combine(_dir, name);

    private (MainViewModel Vm, CadViewerViewModel Cad, LeaveGuardKit.FakeMessages Messages, LeaveGuardKit.FakePicker Picker) Create(
        bool cadDirty, ICadDocumentSaver? saver = null)
    {
        var messages = new LeaveGuardKit.FakeMessages();
        var picker = new LeaveGuardKit.FakePicker();
        var loader = new LeaveGuardKit.FuncLoader(_ => new CadLoadResult(cadDirty ? LeaveGuardKit.DirtyDoc() : LeaveGuardKit.CleanDoc(), null));
        var cad = new CadViewerViewModel(loader, saver ?? new DxfCadDocumentSaver(), picker, messages);

        var fileHash = Substitute.For<IFileHashService>();
        fileHash.HashFile(Arg.Any<string>()).Returns(ci => ci.Arg<string>());
        var jobProcessor = Substitute.For<IJobProcessor>();
        jobProcessor.Process(Arg.Any<ProjectDocument>()).Returns(new JobResult());
        var shapes = Substitute.For<IShapeTemplateCatalog>();
        shapes.Templates.Returns([]);
        var techRepo = Substitute.For<ITechnologyRepository>();
        techRepo.GetAll().Returns([]);
        var report = Substitute.For<IManufacturingReportBuilder>();
        report.Build(Arg.Any<ReportContext>()).Returns(new ManufacturingReport { Scope = ReportScope.Job });
        var job = new JobViewModel(jobProcessor, shapes, techRepo, report, fileHash, new Inostvor.Core.Services.PartStageResolver());

        _session = new ProjectSession(new ProjectDocument { Name = "Test" });
        var vm = new MainViewModel(
            Substitute.For<IUndoService>(), Substitute.For<IDxfImporter>(), Substitute.For<IFilePickerService>(),
            Substitute.For<IPostProcessorCatalog>(), Substitute.For<IFileSaveService>(),
            new ProjectViewModel(Substitute.For<IProjectStore>(), Substitute.For<IAutoSaveService>(), fileHash),
            job, _session, new SelectionService(), Substitute.For<IPartProcessor>(), messages,
            Substitute.For<IMarkerDxfExporter>(), NullLogger<MainViewModel>.Instance, cad);

        // isto kao MainWindow: izlaz iz CAD moda zatvara pregled
        vm.CadModeExited += (_, _) => cad.Close();
        vm.EnterCadModeCommand.Execute(null);
        cad.Open("x.dxf");
        return (vm, cad, messages, picker);
    }

    // ---- Natrag iz CAD-a ----------------------------------------------------------------------------------------------

    [Fact]
    public void Natrag_CistDokument_IzlaziSinkrono_BezDijaloga()
    {
        var (vm, cad, messages, _) = Create(cadDirty: false);

        vm.BackFromCadCommand.Execute(null);

        vm.IsJobMode.ShouldBeTrue();
        cad.Document.ShouldBeNull();
        messages.Asks.ShouldBe(0);
    }

    [Fact]
    public void Natrag_Odustani_OstajeUCadu_DokumentIzmijenjen()
    {
        var (vm, cad, messages, _) = Create(cadDirty: true);
        messages.Choice = UnsavedChangesChoice.Cancel;
        var doc = cad.Document;

        vm.BackFromCadCommand.Execute(null);

        vm.IsCadMode.ShouldBeTrue();
        cad.Document.ShouldBeSameAs(doc);
        cad.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public void Natrag_Odbaci_IzlaziIZatvaraDokument()
    {
        var (vm, cad, messages, _) = Create(cadDirty: true);
        messages.Choice = UnsavedChangesChoice.Discard;

        vm.BackFromCadCommand.Execute(null);

        vm.IsJobMode.ShouldBeTrue();
        cad.Document.ShouldBeNull();
    }

    [Fact]
    public async Task Natrag_SpremiUspjeh_Izlazi_DatotekaZapisana()
    {
        var (vm, cad, messages, picker) = Create(cadDirty: true);
        messages.Choice = UnsavedChangesChoice.Save;
        picker.Next = P("out.dxf");

        await vm.BackFromCadCommand.ExecuteAsync(null);

        File.Exists(P("out.dxf")).ShouldBeTrue();
        vm.IsJobMode.ShouldBeTrue();
        cad.Document.ShouldBeNull();
    }

    [Fact]
    public async Task Natrag_SpremiOtkazanoIliNeuspjelo_OstajeUCadu()
    {
        var (vm, cad, messages, picker) = Create(cadDirty: true);
        messages.Choice = UnsavedChangesChoice.Save;
        picker.Next = null; // Save As otkazan

        await vm.BackFromCadCommand.ExecuteAsync(null);

        vm.IsCadMode.ShouldBeTrue();
        cad.IsDirty.ShouldBeTrue();
        cad.Document.ShouldNotBeNull();
    }

    [Fact]
    public async Task Natrag_Ponovljen_DokJeDijalogOtvoren_JedanDijalog()
    {
        var (vm, cad, messages, _) = Create(cadDirty: true);
        var gate = new TaskCompletionSource<UnsavedChangesChoice>();
        messages.Gate = gate;

        vm.BackFromCadCommand.Execute(null);
        vm.BackFromCadCommand.Execute(null);
        vm.BackFromCadCommand.Execute(null);

        messages.Asks.ShouldBe(1);
        vm.IsCadMode.ShouldBeTrue();

        gate.SetResult(UnsavedChangesChoice.Cancel);
        await Task.Yield();

        vm.IsCadMode.ShouldBeTrue();
        cad.IsDirty.ShouldBeTrue();
    }

    // ---- zatvaranje prozora -------------------------------------------------------------------------------------------

    [Fact]
    public async Task Zatvaranje_BezIzmjena_Dopusta_BezDijaloga()
    {
        var (vm, _, messages, _) = Create(cadDirty: false);

        (await vm.ConfirmCloseAsync()).ShouldBeTrue();

        messages.Asks.ShouldBe(0);
    }

    [Fact]
    public async Task Zatvaranje_CadOdustani_Blokira_JobSeNePita()
    {
        var (vm, _, messages, _) = Create(cadDirty: true);
        _session.MarkDirty();
        messages.Choice = UnsavedChangesChoice.Cancel;

        (await vm.ConfirmCloseAsync()).ShouldBeFalse();

        messages.Asks.ShouldBe(1, "CAD odustajanje zaustavlja slijed prije JOB dijaloga");
    }

    [Fact]
    public async Task Zatvaranje_CadOdbaci_JobCist_Dopusta_JedanDijalog()
    {
        var (vm, _, messages, _) = Create(cadDirty: true);
        messages.Choice = UnsavedChangesChoice.Discard;

        (await vm.ConfirmCloseAsync()).ShouldBeTrue();

        messages.Asks.ShouldBe(1);
    }

    [Fact]
    public async Task Zatvaranje_CadIJobIzmijenjeni_DvaSlijednaDijaloga()
    {
        var (vm, _, messages, _) = Create(cadDirty: true);
        _session.MarkDirty();
        messages.Choice = UnsavedChangesChoice.Discard;

        (await vm.ConfirmCloseAsync()).ShouldBeTrue();

        messages.Asks.ShouldBe(2, "po jedan dijalog po objektu, slijedno");
    }

    [Fact]
    public async Task Zatvaranje_SamoJobIzmijenjen_PitaJednom_Odustani_Blokira()
    {
        var (vm, _, messages, _) = Create(cadDirty: false);
        _session.MarkDirty();
        messages.Choice = UnsavedChangesChoice.Cancel;

        (await vm.ConfirmCloseAsync()).ShouldBeFalse();

        messages.Asks.ShouldBe(1);
    }

    [Fact]
    public async Task Zatvaranje_Ponovljeno_DokJeDijalogOtvoren_NeOtvaraDrugi_PaPonovnoPitaNakonOdustani()
    {
        var (vm, _, messages, _) = Create(cadDirty: true);
        var gate = new TaskCompletionSource<UnsavedChangesChoice>();
        messages.Gate = gate;

        var first = vm.ConfirmCloseAsync();
        (await vm.ConfirmCloseAsync()).ShouldBeFalse();
        (await vm.ConfirmCloseAsync()).ShouldBeFalse();
        messages.Asks.ShouldBe(1);

        gate.SetResult(UnsavedChangesChoice.Cancel);
        (await first).ShouldBeFalse();

        messages.Gate = null;
        (await vm.ConfirmCloseAsync()).ShouldBeFalse();
        messages.Asks.ShouldBe(2, "neposredno ponovljen pokušaj NAKON Odustani smije ponovno pitati (slijedno, ne istodobno)");
    }

    [Fact]
    public async Task Zatvaranje_DokJeAktivnaOdlukaZaNatrag_Blokira_BezDrugogDijaloga()
    {
        var (vm, cad, messages, _) = Create(cadDirty: true);
        var gate = new TaskCompletionSource<UnsavedChangesChoice>();
        messages.Gate = gate;

        vm.BackFromCadCommand.Execute(null);

        (await vm.ConfirmCloseAsync()).ShouldBeFalse();
        messages.Asks.ShouldBe(1);

        gate.SetResult(UnsavedChangesChoice.Cancel);
        await Task.Yield();
        cad.IsDirty.ShouldBeTrue();
    }

    // ---- ostali izlazi iz CAD moda ------------------------------------------------------------------------------------

    [Fact]
    public async Task OstaleKomandeMode_UCadu_NeNapustajuCad_DokumentNetaknut()
    {
        var (vm, cad, _, _) = Create(cadDirty: true);
        var doc = cad.Document;

        vm.EnterSinglePartCommand.Execute(null);
        vm.BackToJobCommand.Execute(null);
        vm.BackFromSinglePartCommand.Execute(null);
        vm.EnterNestingModeCommand.Execute(null);
        await vm.EnterSinglePartModeCommand.ExecuteAsync(null);
        var part = new Part { Name = "P", Source = PartSource.FromDxf(Guid.NewGuid()) };
        vm.OpenSinglePartFor(part, fromSheet: false);
        vm.OpenSinglePartFor(part, fromSheet: true);

        vm.IsCadMode.ShouldBeTrue();
        cad.Document.ShouldBeSameAs(doc);
        cad.IsDirty.ShouldBeTrue();
    }
}
