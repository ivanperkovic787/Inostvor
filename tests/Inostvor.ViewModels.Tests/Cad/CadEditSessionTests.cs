using Inostvor.Cad;
using Inostvor.Cad.Dxf;
using Inostvor.Core.Abstractions;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// „Uredi u CAD-u": CAD radi na privremenoj kopiji vezanoj uz <c>Part.Id</c>; izvorna datoteka se ne mijenja; spremanje nudi tri izbora
/// (prepiši poziciju, nova pozicija, crtež u mapu); izlazak pita želi li korisnik promjene spremiti u JOB.
/// </summary>
public sealed class CadEditSessionTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-editsession-" + Guid.NewGuid().ToString("N"));

    public CadEditSessionTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Source()
    {
        var path = Path.Combine(_dir, "Nosac.dxf");
        File.WriteAllText(path, "ORIGINAL");
        return path;
    }

    private static CadViewerViewModel CreateVm(LeaveGuardKit.FakeMessages messages, LeaveGuardKit.FakePicker? picker = null)
    {
        var loader = new LeaveGuardKit.FuncLoader(path => new CadLoadResult(LeaveGuardKit.CleanDoc(path), null));
        return new CadViewerViewModel(loader, new DxfCadDocumentSaver(), picker ?? new LeaveGuardKit.FakePicker(), messages);
    }

    private async Task<(CadViewerViewModel Vm, Guid PartId, string Source)> OpenEditAsync(
        LeaveGuardKit.FakeMessages messages, LeaveGuardKit.FakePicker? picker = null)
    {
        var vm = CreateVm(messages, picker);
        var id = Guid.NewGuid();
        var source = Source();
        (await vm.OpenPartForEditAsync(id, "Nosac", source, null, convertsShape: false)).ShouldBeTrue();
        return (vm, id, source);
    }

    private static void MakeDirty(CadViewerViewModel vm)
    {
        var document = vm.Document!;
        document.Remove(document.Entities[0].Id).ShouldBeTrue();
        document.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public async Task Otvaranje_RadiNaPrivremenojKopiji_IzvornikNetaknut_ZatvaranjeBrisePrivremenu()
    {
        var (vm, _, source) = await OpenEditAsync(new LeaveGuardKit.FakeMessages { Choice = UnsavedChangesChoice.Discard });
        var temp = vm.ActiveTab!.DisplayPath;

        temp.ShouldNotBe(source);
        File.ReadAllText(temp).ShouldBe("ORIGINAL");

        MakeDirty(vm);
        (await vm.ConfirmDiscardAsync()).ShouldBeTrue();
        vm.Close();

        File.Exists(temp).ShouldBeFalse();
        File.ReadAllText(source).ShouldBe("ORIGINAL");
    }

    [Fact]
    public async Task IstaPozicijaDvaput_JednaKartica()
    {
        var (vm, id, source) = await OpenEditAsync(new LeaveGuardKit.FakeMessages());

        (await vm.OpenPartForEditAsync(id, "Nosac", source, null, convertsShape: false)).ShouldBeTrue();

        vm.Tabs.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Spremi_PrepisiPoziciju_PredajeIdIDatotekuHandleru_ZatvaraKarticu()
    {
        var (vm, id, _) = await OpenEditAsync(new LeaveGuardKit.FakeMessages());
        MakeDirty(vm);
        Guid? gotId = null;
        CadEditSaveChoice? gotChoice = null;
        string? gotName = null;
        var fileExisted = false;
        vm.EditSavePrompt = (_, _, _) => Task.FromResult(new CadEditSaveDecision(CadEditSaveChoice.OverwritePosition));
        vm.EditCommitHandler = (partId, choice, path, name) =>
        {
            gotId = partId;
            gotChoice = choice;
            gotName = name;
            fileExisted = File.Exists(path) && path.EndsWith("Nosac.dxf", StringComparison.Ordinal);
            return Task.FromResult(true);
        };

        (await vm.SaveAsync()).ShouldBeTrue();

        gotId.ShouldBe(id);
        gotChoice.ShouldBe(CadEditSaveChoice.OverwritePosition);
        gotName.ShouldBe("Nosac");
        fileExisted.ShouldBeTrue();
        vm.Tabs.Count.ShouldBe(0);
    }

    [Fact]
    public async Task Spremi_Odustani_NistaSeNeMijenja()
    {
        var (vm, _, _) = await OpenEditAsync(new LeaveGuardKit.FakeMessages());
        MakeDirty(vm);
        var committed = false;
        vm.EditSavePrompt = (_, _, _) => Task.FromResult(new CadEditSaveDecision(CadEditSaveChoice.Cancel));
        vm.EditCommitHandler = (_, _, _, _) =>
        {
            committed = true;
            return Task.FromResult(true);
        };

        (await vm.SaveAsync()).ShouldBeFalse();

        committed.ShouldBeFalse();
        vm.Tabs.Count.ShouldBe(1);
        vm.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public async Task Spremi_JobOdbijeIzmjenu_KarticaOstaje()
    {
        var (vm, _, _) = await OpenEditAsync(new LeaveGuardKit.FakeMessages());
        MakeDirty(vm);
        vm.EditSavePrompt = (_, _, _) => Task.FromResult(new CadEditSaveDecision(CadEditSaveChoice.OverwritePosition));
        vm.EditCommitHandler = (_, _, _, _) => Task.FromResult(false);

        (await vm.SaveAsync()).ShouldBeFalse();

        vm.Tabs.Count.ShouldBe(1);
        vm.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public async Task SpremiKaoNovu_PrenosiNovNaziv()
    {
        var (vm, _, _) = await OpenEditAsync(new LeaveGuardKit.FakeMessages());
        MakeDirty(vm);
        CadEditSaveChoice? gotChoice = null;
        string? gotName = null;
        string? gotFile = null;
        vm.EditSavePrompt = (_, _, _) => Task.FromResult(new CadEditSaveDecision(CadEditSaveChoice.SaveAsNewPosition, "  Nova pozicija "));
        vm.EditCommitHandler = (_, choice, path, name) =>
        {
            gotChoice = choice;
            gotName = name;
            gotFile = Path.GetFileName(path);
            return Task.FromResult(true);
        };

        (await vm.SaveAsync()).ShouldBeTrue();

        gotChoice.ShouldBe(CadEditSaveChoice.SaveAsNewPosition);
        gotName.ShouldBe("Nova pozicija");
        gotFile.ShouldBe("Nova pozicija.dxf");
    }

    [Fact]
    public async Task SpremiKaoNovu_PrazanNaziv_NeDiraJob()
    {
        var (vm, _, _) = await OpenEditAsync(new LeaveGuardKit.FakeMessages());
        MakeDirty(vm);
        var committed = false;
        vm.EditSavePrompt = (_, _, _) => Task.FromResult(new CadEditSaveDecision(CadEditSaveChoice.SaveAsNewPosition, "   "));
        vm.EditCommitHandler = (_, _, _, _) =>
        {
            committed = true;
            return Task.FromResult(true);
        };

        (await vm.SaveAsync()).ShouldBeFalse();

        committed.ShouldBeFalse();
        vm.Tabs.Count.ShouldBe(1);
    }

    [Fact]
    public async Task SpremiKaoCrtez_BezPovratkaUJob_BezPitanjaZaJob_IzvornikNetaknut()
    {
        var target = Path.Combine(_dir, "kopija.dxf");
        var picker = new LeaveGuardKit.FakePicker { Next = target };
        var (vm, _, source) = await OpenEditAsync(new LeaveGuardKit.FakeMessages(), picker);
        MakeDirty(vm);
        var committed = false;
        var askedAddToJob = false;
        vm.EditSavePrompt = (_, _, _) => Task.FromResult(new CadEditSaveDecision(CadEditSaveChoice.SaveAsDrawing));
        vm.EditCommitHandler = (_, _, _, _) =>
        {
            committed = true;
            return Task.FromResult(true);
        };
        vm.AddToJobPrompt = _ =>
        {
            askedAddToJob = true;
            return Task.FromResult(true);
        };

        (await vm.SaveAsync()).ShouldBeTrue();

        File.Exists(target).ShouldBeTrue();
        committed.ShouldBeFalse();
        askedAddToJob.ShouldBeFalse();
        vm.Tabs.Count.ShouldBe(1);
        vm.Document!.FilePath.ShouldBe(target);
        File.ReadAllText(source).ShouldBe("ORIGINAL");
    }

    [Fact]
    public async Task ZatvaranjeKartice_Spremi_PrimijeniNaJob_Dopusta()
    {
        var messages = new LeaveGuardKit.FakeMessages { Choice = UnsavedChangesChoice.Save };
        var (vm, _, _) = await OpenEditAsync(messages);
        MakeDirty(vm);
        vm.EditSavePrompt = (_, _, _) => Task.FromResult(new CadEditSaveDecision(CadEditSaveChoice.OverwritePosition));
        vm.EditCommitHandler = (_, _, _, _) => Task.FromResult(true);

        (await vm.ConfirmDiscardAsync()).ShouldBeTrue();
    }

    [Fact]
    public async Task Izlaz_NeSpremaj_JobOstajeIKarticaParkirana()
    {
        var messages = new LeaveGuardKit.FakeMessages { Choice = UnsavedChangesChoice.Discard };
        var (vm, _, _) = await OpenEditAsync(messages);
        MakeDirty(vm);
        var committed = false;
        vm.EditCommitHandler = (_, _, _, _) =>
        {
            committed = true;
            return Task.FromResult(true);
        };

        (await vm.OfferSaveEditSessionsAsync()).ShouldBeTrue();

        messages.Asks.ShouldBe(1);
        committed.ShouldBeFalse();
        vm.Tabs.Count.ShouldBe(1);
        vm.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public async Task Izlaz_Odustani_ZadrzavaUCadu()
    {
        var messages = new LeaveGuardKit.FakeMessages { Choice = UnsavedChangesChoice.Cancel };
        var (vm, _, _) = await OpenEditAsync(messages);
        MakeDirty(vm);

        (await vm.OfferSaveEditSessionsAsync()).ShouldBeFalse();
    }

    [Fact]
    public async Task Izlaz_Spremi_PrimjenjujeIzmjenu()
    {
        var messages = new LeaveGuardKit.FakeMessages { Choice = UnsavedChangesChoice.Save };
        var (vm, id, _) = await OpenEditAsync(messages);
        MakeDirty(vm);
        Guid? gotId = null;
        vm.EditSavePrompt = (_, _, _) => Task.FromResult(new CadEditSaveDecision(CadEditSaveChoice.OverwritePosition));
        vm.EditCommitHandler = (partId, _, _, _) =>
        {
            gotId = partId;
            return Task.FromResult(true);
        };

        (await vm.OfferSaveEditSessionsAsync()).ShouldBeTrue();

        gotId.ShouldBe(id);
        vm.Tabs.Count.ShouldBe(0);
    }

    [Fact]
    public async Task Izlaz_BezIzmjena_IliSamoPromjenaPogleda_NePita()
    {
        var messages = new LeaveGuardKit.FakeMessages();
        var (vm, _, _) = await OpenEditAsync(messages);

        (await vm.OfferSaveEditSessionsAsync()).ShouldBeTrue();

        vm.Document!.ViewChanged = true;
        vm.HasDirtyEditSessions.ShouldBeFalse();
        (await vm.OfferSaveEditSessionsAsync()).ShouldBeTrue();
        (await vm.ConfirmDiscardAsync()).ShouldBeTrue();
        messages.Asks.ShouldBe(0);
    }

    [Fact]
    public async Task DodajCrtezUJob_PredajeIzvezenuKopiju_DokumentNeVezan_IzvornikNetaknut()
    {
        var messages = new LeaveGuardKit.FakeMessages();
        var vm = CreateVm(messages);
        vm.Open(Source());
        string? path = null;
        var existedDuringCall = false;
        vm.AddDrawingToJobHandler = p =>
        {
            path = p;
            existedDuringCall = File.Exists(p);
            return Task.CompletedTask;
        };
        var dirtyBefore = vm.IsDirty;

        (await vm.AddDrawingToJobAsync()).ShouldBeTrue();

        existedDuringCall.ShouldBeTrue();
        Path.GetFileName(path).ShouldBe("Nosac.dxf");
        File.Exists(path!).ShouldBeFalse("privremena kopija se briše nakon preuzimanja");
        vm.Document!.FilePath.ShouldBeNull();
        vm.IsDirty.ShouldBe(dirtyBefore);
        File.ReadAllText(Path.Combine(_dir, "Nosac.dxf")).ShouldBe("ORIGINAL");
    }

    [Fact]
    public async Task DodajCrtezUJob_UredivaniCrtez_NazivSaSufiksomIzmjena()
    {
        var (vm, _, _) = await OpenEditAsync(new LeaveGuardKit.FakeMessages());
        string? name = null;
        vm.AddDrawingToJobHandler = p =>
        {
            name = Path.GetFileName(p);
            return Task.CompletedTask;
        };

        (await vm.AddDrawingToJobAsync()).ShouldBeTrue();

        name.ShouldBe("Nosac (izmjena).dxf");
        vm.Tabs.Count.ShouldBe(1);
    }

    [Fact]
    public async Task DodajCrtezUJob_PrazanCrtez_PorukaINistaSeNePredaje()
    {
        var messages = new LeaveGuardKit.FakeMessages();
        var vm = CreateVm(messages);
        vm.NewDrawingInNewTab().ShouldBeTrue();
        var called = false;
        vm.AddDrawingToJobHandler = _ =>
        {
            called = true;
            return Task.CompletedTask;
        };

        (await vm.AddDrawingToJobAsync()).ShouldBeFalse();

        called.ShouldBeFalse();
        messages.Shown.ShouldContain(s => s.StartsWith("Dodaj crtež u JOB", StringComparison.Ordinal));
    }
}
