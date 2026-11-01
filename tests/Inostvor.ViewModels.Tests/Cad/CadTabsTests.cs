using Inostvor.Cad;
using Inostvor.Core.Abstractions;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Više istovremeno otvorenih CAD crteža (kartice): svaki ima vlastiti dokument, Undo/Redo, Dirty, pogled i odabir; prebacivanje
/// čuva stanje, Undo/Redo/Spremi djeluju samo na aktivnu karticu, zatvaranje jedne ne dira ostale.
/// </summary>
public sealed class CadTabsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-tabs-" + Guid.NewGuid().ToString("N"));

    public CadTabsTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string P(string name) => Path.Combine(_dir, name);

    private static CadDocument Clean(string source, int lines = 3)
    {
        var doc = new CadDocument(source);
        for (var i = 0; i < lines; i++)
        {
            doc.Add(new CadLine(0, "0", new CadPoint(0, i * 10), new CadPoint(100, i * 10)));
        }

        doc.MarkSaved(doc.Revision);
        return doc;
    }

    private static CadDocument Dirty(string source)
    {
        var doc = Clean(source);
        doc.Remove(doc.Entities[0].Id).ShouldBeTrue();
        return doc;
    }

    private static CadViewerViewModel Vm(
        Dictionary<string, CadDocument> docs,
        ICadDocumentSaver? saver = null,
        IFileSaveService? picker = null,
        IMessageService? messages = null,
        LeaveGuardKit.FuncLoader? loaderOut = null)
    {
        var loader = loaderOut ?? new LeaveGuardKit.FuncLoader(path =>
            docs.TryGetValue(Path.GetFileName(path), out var doc) ? new CadLoadResult(doc, null) : new CadLoadResult(null, "Datoteka ne postoji."));
        var vm = new CadViewerViewModel(loader, saver, picker, messages);
        vm.Viewport.SetViewportSize(1000, 1000);
        return vm;
    }

    private static Dictionary<string, CadDocument> Docs(params CadDocument[] docs)
        => docs.ToDictionary(d => Path.GetFileName(d.SourcePath!), d => d);

    private static void Click(CadViewerViewModel vm, double x, double y) => vm.PointerPressed(new Point2(x, y)).ShouldBeTrue();

    private static void DrawLine(CadViewerViewModel vm, double x1, double y1, double x2, double y2)
    {
        vm.StartTool("LINE").ShouldBeTrue();
        Click(vm, x1, y1);
        Click(vm, x2, y2);
        vm.FinishTool();
    }

    // ------------------------------------------------------------------------------------------ otvaranje

    [Fact]
    public void OpenInNewTab_DodajeKarticuIAktivira_PrethodnaOstaje()
    {
        var a = Clean("a.dxf");
        var b = Clean("b.dxf", 5);
        var vm = Vm(Docs(a, b));

        vm.OpenInNewTab("a.dxf").ShouldBeTrue();
        vm.OpenInNewTab("b.dxf").ShouldBeTrue();

        vm.Tabs.Count.ShouldBe(2);
        vm.Tabs[0].Document.ShouldBeSameAs(a);
        vm.Tabs[1].Document.ShouldBeSameAs(b);
        vm.ActiveTab.ShouldBeSameAs(vm.Tabs[1]);
        vm.Document.ShouldBeSameAs(b);
        vm.HasTabs.ShouldBeTrue();
    }

    [Fact]
    public void Open_Zamjenjuje_AktivnuKarticu_NeDodajeNovu()
    {
        var a = Clean("a.dxf");
        var b = Clean("b.dxf");
        var vm = Vm(Docs(a, b));

        vm.Open("a.dxf");
        vm.Open("b.dxf");

        vm.Tabs.Count.ShouldBe(1);
        vm.Tabs[0].Document.ShouldBeSameAs(b);
        vm.Document.ShouldBeSameAs(b);
    }

    [Fact]
    public void Open_BezKartica_StvaraPrvu()
    {
        var vm = Vm(Docs(Clean("a.dxf")));

        vm.HasTabs.ShouldBeFalse();
        vm.Open("a.dxf");

        vm.Tabs.Count.ShouldBe(1);
        vm.ActiveTab.ShouldBeSameAs(vm.Tabs[0]);
    }

    [Fact]
    public void OpenInNewTab_IstiCrtezDvaput_SamoAktivira_BezPonovnogUcitavanja()
    {
        var loader = new LeaveGuardKit.FuncLoader(path => new CadLoadResult(Path.GetFileName(path) == "a.dxf" ? Clean("a.dxf") : Clean("b.dxf"), null));
        var vm = Vm(new Dictionary<string, CadDocument>(), loaderOut: loader);
        vm.OpenInNewTab("a.dxf");
        vm.OpenInNewTab("b.dxf");

        vm.OpenInNewTab("a.dxf").ShouldBeTrue();

        vm.Tabs.Count.ShouldBe(2);
        vm.ActiveTab.ShouldBeSameAs(vm.Tabs[0]);
        loader.Calls.ShouldBe(2);
    }

    [Fact]
    public void OpenInNewTab_Neuspjeh_NeDiraOtvoreneCrteze()
    {
        var a = Clean("a.dxf");
        var vm = Vm(Docs(a));
        vm.OpenInNewTab("a.dxf");

        vm.OpenInNewTab("nema.dxf").ShouldBeFalse();

        vm.Tabs.Count.ShouldBe(1);
        vm.Document.ShouldBeSameAs(a);
        vm.HasError.ShouldBeTrue();
    }

    [Fact]
    public async Task OpenInNewTabAsync_RadiKaoSinkronaInacica()
    {
        var a = Clean("a.dxf");
        var b = Clean("b.dxf");
        var vm = Vm(Docs(a, b));

        (await vm.OpenInNewTabAsync("a.dxf")).ShouldBeTrue();
        (await vm.OpenInNewTabAsync("b.dxf")).ShouldBeTrue();

        vm.Tabs.Count.ShouldBe(2);
        vm.Document.ShouldBeSameAs(b);
        vm.IsLoading.ShouldBeFalse();
    }

    [Fact]
    public void NewDrawingInNewTab_DodajeBeznazivnuKarticu_PrethodnaOstaje()
    {
        var a = Clean("a.dxf");
        var vm = Vm(Docs(a));
        vm.OpenInNewTab("a.dxf");

        vm.NewDrawingInNewTab().ShouldBeTrue();

        vm.Tabs.Count.ShouldBe(2);
        vm.Tabs[0].Document.ShouldBeSameAs(a);
        vm.ActiveTab!.Title.ShouldBe("Bez naziva");
        vm.IsDirty.ShouldBeFalse();
    }

    // ----------------------------------------------------------------------- Undo/Redo i Dirty po crtežu

    [Fact]
    public async Task UndoRedo_DjelujeSamoNaAktivnomCrtezu_PovijestiSuIzolirane()
    {
        var a = Clean("a.dxf");
        var b = Clean("b.dxf");
        var vm = Vm(Docs(a, b));
        vm.OpenInNewTab("a.dxf");
        vm.OpenInNewTab("b.dxf");
        vm.ActivateTab(vm.Tabs[0]).ShouldBeTrue();
        DrawLine(vm, 10, 10, 20, 20);
        var countA = a.Entities.Count;
        countA.ShouldBe(4);

        // B nema povijesti: Undo na njemu ne smije dirati A
        vm.ActivateTab(vm.Tabs[1]).ShouldBeTrue();
        vm.CanUndo.ShouldBeFalse();
        await vm.UndoRequestedAsync();
        a.Entities.Count.ShouldBe(countA);
        b.Entities.Count.ShouldBe(3);

        // natrag na A: povijest je sačuvana
        vm.ActivateTab(vm.Tabs[0]).ShouldBeTrue();
        vm.CanUndo.ShouldBeTrue();
        await vm.UndoRequestedAsync();
        a.Entities.Count.ShouldBe(3);
        b.Entities.Count.ShouldBe(3);
        vm.CanRedo.ShouldBeTrue();

        // Redo na B ne vraća ništa A-u
        vm.ActivateTab(vm.Tabs[1]).ShouldBeTrue();
        vm.CanRedo.ShouldBeFalse();
        vm.ActivateTab(vm.Tabs[0]).ShouldBeTrue();
        await vm.RedoRequestedAsync();
        a.Entities.Count.ShouldBe(4);
    }

    [Fact]
    public void Dirty_JeSvojstvoSvakeKartice()
    {
        var a = Clean("a.dxf");
        var b = Clean("b.dxf");
        var vm = Vm(Docs(a, b));
        vm.OpenInNewTab("a.dxf");
        vm.OpenInNewTab("b.dxf");
        vm.ActivateTab(vm.Tabs[0]);

        DrawLine(vm, 10, 10, 20, 20);

        vm.Tabs[0].IsDirty.ShouldBeTrue();
        vm.Tabs[1].IsDirty.ShouldBeFalse();
        vm.IsDirty.ShouldBeTrue();
        vm.ActivateTab(vm.Tabs[1]);
        vm.IsDirty.ShouldBeFalse();
        vm.Tabs[0].IsDirty.ShouldBeTrue();
    }

    [Fact]
    public void KarticaJavljaPromjenuNaslovaIDirtyStatusa()
    {
        var a = Clean("a.dxf");
        var vm = Vm(Docs(a));
        vm.OpenInNewTab("a.dxf");
        var changed = new List<string>();
        vm.Tabs[0].PropertyChanged += (_, e) => changed.Add(e.PropertyName!);

        DrawLine(vm, 10, 10, 20, 20);

        changed.ShouldContain(nameof(CadDrawingTab.IsDirty));
    }

    // ---------------------------------------------------------------------- prebacivanje čuva stanje

    [Fact]
    public void Prebacivanje_CuvaOdabirPogledIPovijestPogleda()
    {
        var a = Clean("a.dxf");
        var b = Clean("b.dxf", 1);
        var vm = Vm(Docs(a, b));
        vm.OpenInNewTab("a.dxf");
        Click(vm, 50, 0); // odabir dužine u A
        vm.PointerReleased(new Point2(50, 0)); // tipka miša je pritisnuta dok se ne otpusti; bez toga StartTool odbija
        var selected = vm.SelectedIds.OrderBy(i => i).ToArray();
        selected.Length.ShouldBe(1);
        vm.StartTool("ZOOM");
        vm.EnterCoordinates("2");
        var scale = vm.Viewport.Camera.Scale;
        var center = vm.Viewport.Camera.Center;

        vm.OpenInNewTab("b.dxf");
        vm.SelectedIds.Count.ShouldBe(0);

        vm.ActivateTab(vm.Tabs[0]).ShouldBeTrue();

        vm.SelectedIds.OrderBy(i => i).ShouldBe(selected);
        vm.Viewport.Camera.Scale.ShouldBe(scale, scale * 1e-9);
        vm.Viewport.Camera.Center.X.ShouldBe(center.X, 1e-9);
        vm.Viewport.Camera.Center.Y.ShouldBe(center.Y, 1e-9);

        // povijest pogleda je vraćena: ZOOM Previous vraća prije-zoom pogled A (ne B-a)
        vm.StartTool("ZOOM");
        vm.EnterCoordinates("P");
        vm.Viewport.Camera.Scale.ShouldBe(scale / 2, scale * 1e-9);
    }

    [Fact]
    public void Prebacivanje_CuvaVrsteSnapaINaredbeniLog()
    {
        var vm = Vm(Docs(Clean("a.dxf"), Clean("b.dxf")));
        vm.OpenInNewTab("a.dxf");
        vm.SetAllSnapKinds(false);
        vm.SnapKinds.ShouldBe(CadSnapKinds.None);
        vm.CommandLineText.ShouldContain("a.dxf");

        vm.OpenInNewTab("b.dxf");

        vm.SnapKinds.ShouldNotBe(CadSnapKinds.None);
        vm.CommandLineText.ShouldContain("b.dxf");
        vm.CommandLineText.ShouldNotContain("a.dxf");

        vm.ActivateTab(vm.Tabs[0]);

        vm.SnapKinds.ShouldBe(CadSnapKinds.None);
        vm.CommandLineText.ShouldContain("a.dxf");
    }

    [Fact]
    public void Prebacivanje_CuvaAktivniSlojSvakogCrteza()
    {
        var a = Clean("a.dxf");
        a.AddLayer(new CadLayer("ALFA"));
        var b = Clean("b.dxf");
        var vm = Vm(Docs(a, b));
        vm.OpenInNewTab("a.dxf");
        vm.ActiveLayerName = "ALFA";
        vm.OpenInNewTab("b.dxf");
        vm.ActiveLayerName.ShouldNotBe("ALFA");

        vm.ActivateTab(vm.Tabs[0]);

        vm.ActiveLayerName.ShouldBe("ALFA");
    }

    [Fact]
    public void Prebacivanje_PrekidaAktivnuNaredbu_BezPromjeneDokumenta()
    {
        var a = Clean("a.dxf");
        var b = Clean("b.dxf");
        var vm = Vm(Docs(a, b));
        vm.OpenInNewTab("a.dxf");
        vm.OpenInNewTab("b.dxf");
        vm.ActivateTab(vm.Tabs[0]);
        vm.StartTool("LINE").ShouldBeTrue();
        Click(vm, 10, 10);
        vm.IsToolActive.ShouldBeTrue();

        vm.ActivateTab(vm.Tabs[1]).ShouldBeTrue();

        vm.IsToolActive.ShouldBeFalse();
        a.Entities.Count.ShouldBe(3);
        vm.ActivateTab(vm.Tabs[0]);
        vm.IsToolActive.ShouldBeFalse();
        vm.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public async Task ActivateTab_NepoznataKartica_Odbija()
    {
        var vm = Vm(Docs(Clean("a.dxf"), Clean("b.dxf")));
        vm.OpenInNewTab("a.dxf");
        vm.OpenInNewTab("b.dxf");
        var closed = vm.Tabs[0];
        (await vm.CloseTabAsync(closed)).ShouldBeTrue();

        vm.ActivateTab(closed).ShouldBeFalse();
    }

    // -------------------------------------------------------------------------------- zatvaranje kartice

    [Fact]
    public async Task CloseTab_Cista_ZatvaraSamoNju_SusjednaPostajeAktivna()
    {
        var a = Clean("a.dxf");
        var b = Clean("b.dxf");
        var c = Clean("c.dxf");
        var vm = Vm(Docs(a, b, c));
        vm.OpenInNewTab("a.dxf");
        vm.OpenInNewTab("b.dxf");
        vm.OpenInNewTab("c.dxf");
        vm.ActivateTab(vm.Tabs[1]);

        (await vm.CloseTabAsync(vm.Tabs[1])).ShouldBeTrue();

        vm.Tabs.Count.ShouldBe(2);
        vm.Tabs[0].Document.ShouldBeSameAs(a);
        vm.Tabs[1].Document.ShouldBeSameAs(c);
        vm.Document.ShouldBeSameAs(c);
        a.Entities.Count.ShouldBe(3);
        c.Entities.Count.ShouldBe(3);
    }

    [Fact]
    public async Task CloseTab_NeaktivnaKartica_AktivnaOstajeAktivnaSNetaknutimStanjem()
    {
        var vm = Vm(Docs(Clean("a.dxf"), Clean("b.dxf")));
        vm.OpenInNewTab("a.dxf");
        vm.OpenInNewTab("b.dxf");
        Click(vm, 50, 0);
        var selected = vm.SelectedIds.OrderBy(i => i).ToArray();

        (await vm.CloseTabAsync(vm.Tabs[0])).ShouldBeTrue();

        vm.Tabs.Count.ShouldBe(1);
        vm.ActiveTab.ShouldBeSameAs(vm.Tabs[0]);
        vm.SelectedIds.OrderBy(i => i).ShouldBe(selected);
    }

    [Fact]
    public async Task CloseTab_ZadnjaKartica_PrazniPregledac()
    {
        var vm = Vm(Docs(Clean("a.dxf")));
        vm.OpenInNewTab("a.dxf");

        (await vm.CloseTabAsync(vm.Tabs[0])).ShouldBeTrue();

        vm.Tabs.Count.ShouldBe(0);
        vm.ActiveTab.ShouldBeNull();
        vm.HasDocument.ShouldBeFalse();
        vm.HasTabs.ShouldBeFalse();
    }

    [Fact]
    public async Task CloseTab_Nespremljen_Odustani_KarticaOstaje()
    {
        var messages = new LeaveGuardKit.FakeMessages { Choice = UnsavedChangesChoice.Cancel };
        var a = Dirty("a.dxf");
        var b = Clean("b.dxf");
        var vm = Vm(Docs(a, b), messages: messages);
        vm.OpenInNewTab("a.dxf");
        vm.OpenInNewTab("b.dxf");

        (await vm.CloseTabAsync(vm.Tabs[0])).ShouldBeFalse();

        vm.Tabs.Count.ShouldBe(2);
        messages.Asks.ShouldBe(1);
        a.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public async Task CloseTab_Nespremljen_NeSpremaj_ZatvaraSamoTuKarticu()
    {
        var messages = new LeaveGuardKit.FakeMessages { Choice = UnsavedChangesChoice.Discard };
        var a = Dirty("a.dxf");
        var b = Dirty("b.dxf");
        var vm = Vm(Docs(a, b), messages: messages);
        vm.OpenInNewTab("a.dxf");
        vm.OpenInNewTab("b.dxf");

        (await vm.CloseTabAsync(vm.Tabs[0])).ShouldBeTrue();

        vm.Tabs.Count.ShouldBe(1);
        vm.Tabs[0].Document.ShouldBeSameAs(b);
        b.IsDirty.ShouldBeTrue(); // drugi crtež ostaje nespremljen i netaknut
        messages.Asks.ShouldBe(1);
    }

    [Fact]
    public async Task CloseTab_Nespremljen_Spremi_SpremaTocnoTajCrtez_ZatimZatvara()
    {
        var messages = new LeaveGuardKit.FakeMessages { Choice = UnsavedChangesChoice.Save };
        var picker = new LeaveGuardKit.FakePicker { Next = P("o.dxf") };
        var saver = new LeaveGuardKit.ScriptedSaver(new CadSaveResult(true, null, [], "abc"));
        CadDocument? savedDoc = null;
        CadViewerViewModel vm = null!;
        saver.OnSave = () =>
        {
            savedDoc = vm.Document;
            vm.Document!.MarkSavedTo(P("o.dxf"), vm.Document.Revision, new string('a', 64));
        };
        var a = Dirty("a.dwg");
        var b = Clean("b.dwg");
        vm = Vm(Docs(a, b), saver, picker, messages);
        vm.OpenInNewTab("a.dwg");
        vm.OpenInNewTab("b.dwg");

        (await vm.CloseTabAsync(vm.Tabs[0])).ShouldBeTrue();

        savedDoc.ShouldBeSameAs(a);
        saver.Saves.ShouldBe(1);
        vm.Tabs.Count.ShouldBe(1);
        vm.Tabs[0].Document.ShouldBeSameAs(b);
    }

    [Fact]
    public void Close_ZatvaraSveKartice()
    {
        var vm = Vm(Docs(Clean("a.dxf"), Clean("b.dxf")));
        vm.OpenInNewTab("a.dxf");
        vm.OpenInNewTab("b.dxf");

        vm.Close();

        vm.Tabs.Count.ShouldBe(0);
        vm.HasDocument.ShouldBeFalse();
    }

    // ------------------------------------------------------------------ zatvaranje aplikacije / napuštanje

    [Fact]
    public async Task ConfirmDiscard_ViseKartica_PitaZaSvakuNespremljenu()
    {
        var messages = new LeaveGuardKit.FakeMessages { Choice = UnsavedChangesChoice.Discard };
        var vm = Vm(Docs(Dirty("a.dxf"), Clean("b.dxf"), Dirty("c.dxf")), messages: messages);
        vm.OpenInNewTab("a.dxf");
        vm.OpenInNewTab("b.dxf");
        vm.OpenInNewTab("c.dxf");

        (await vm.ConfirmDiscardAsync()).ShouldBeTrue();

        messages.Asks.ShouldBe(2); // a i c; čisti b se ne pita
    }

    [Fact]
    public async Task ConfirmDiscard_ViseKartica_OdustaniZaustavljaSve()
    {
        var messages = new LeaveGuardKit.FakeMessages { Choice = UnsavedChangesChoice.Cancel };
        var vm = Vm(Docs(Dirty("a.dxf"), Dirty("b.dxf")), messages: messages);
        vm.OpenInNewTab("a.dxf");
        vm.OpenInNewTab("b.dxf");

        (await vm.ConfirmDiscardAsync()).ShouldBeFalse();

        messages.Asks.ShouldBe(1);
        vm.Tabs.Count.ShouldBe(2);
    }

    [Fact]
    public async Task ConfirmDiscard_ViseKartica_SpremiSvakuNespremljenu()
    {
        var messages = new LeaveGuardKit.FakeMessages { Choice = UnsavedChangesChoice.Save };
        var picker = new LeaveGuardKit.FakePicker { Next = P("o.dxf") };
        var saver = new LeaveGuardKit.ScriptedSaver(new CadSaveResult(true, null, [], "abc"));
        CadViewerViewModel vm = null!;
        saver.OnSave = () => vm.Document!.MarkSavedTo(P("o.dxf"), vm.Document.Revision, new string('a', 64));
        var a = Dirty("a.dwg");
        var b = Dirty("b.dwg");
        vm = Vm(Docs(a, b), saver, picker, messages);
        vm.OpenInNewTab("a.dwg");
        vm.OpenInNewTab("b.dwg");

        (await vm.ConfirmDiscardAsync()).ShouldBeTrue();

        saver.Saves.ShouldBe(2);
        a.IsDirty.ShouldBeFalse();
        b.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public async Task OpenGuarded_PitaSamoZaAktivniCrtez_ZamjenjujeSamoNjega()
    {
        var messages = new LeaveGuardKit.FakeMessages { Choice = UnsavedChangesChoice.Discard };
        var a = Dirty("a.dxf");
        var b = Dirty("b.dxf");
        var c = Clean("c.dxf");
        var vm = Vm(Docs(a, b, c), messages: messages);
        vm.OpenInNewTab("a.dxf");
        vm.OpenInNewTab("b.dxf");

        (await vm.OpenGuardedAsync("c.dxf")).ShouldBeTrue();

        messages.Asks.ShouldBe(1);
        vm.Tabs.Count.ShouldBe(2);
        vm.Tabs[0].Document.ShouldBeSameAs(a);
        vm.Tabs[1].Document.ShouldBeSameAs(c);
        vm.Document.ShouldBeSameAs(c);
    }

    // ------------------------------------------------------------------------------ Spremi / Spremi kao

    [Fact]
    public async Task SpremiKao_RadiNaAktivnojKartici_IMijenjaNjezinNaslov()
    {
        var picker = new LeaveGuardKit.FakePicker { Next = P("novo.dxf") };
        var saver = new LeaveGuardKit.ScriptedSaver(new CadSaveResult(true, null, [], "abc"));
        CadViewerViewModel vm = null!;
        CadDocument? savedDoc = null;
        saver.OnSave = () =>
        {
            savedDoc = vm.Document;
            vm.Document!.MarkSavedTo(P("novo.dxf"), vm.Document.Revision, new string('a', 64));
        };
        var a = Dirty("a.dwg");
        var b = Dirty("b.dwg");
        vm = Vm(Docs(a, b), saver, picker, new LeaveGuardKit.FakeMessages());
        vm.OpenInNewTab("a.dwg");
        vm.OpenInNewTab("b.dwg");
        vm.ActivateTab(vm.Tabs[0]);

        (await vm.SaveAsAsync()).ShouldBeTrue();

        savedDoc.ShouldBeSameAs(a);
        vm.Tabs[0].Title.ShouldBe("novo.dxf");
        vm.Tabs[0].IsDirty.ShouldBeFalse();
        vm.Tabs[1].Title.ShouldBe("b.dwg");
        vm.Tabs[1].IsDirty.ShouldBeTrue();
    }

    [Fact]
    public async Task Spremi_NaDrugojKartici_NeDiraPrvu()
    {
        var picker = new LeaveGuardKit.FakePicker { Next = P("drugi.dxf") };
        var saver = new LeaveGuardKit.ScriptedSaver(new CadSaveResult(true, null, [], "abc"));
        CadViewerViewModel vm = null!;
        CadDocument? savedDoc = null;
        saver.OnSave = () =>
        {
            savedDoc = vm.Document;
            vm.Document!.MarkSavedTo(P("drugi.dxf"), vm.Document.Revision, new string('a', 64));
        };
        var a = Dirty("a.dwg");
        var b = Dirty("b.dwg");
        vm = Vm(Docs(a, b), saver, picker, new LeaveGuardKit.FakeMessages());
        vm.OpenInNewTab("a.dwg");
        vm.OpenInNewTab("b.dwg"); // aktivna je B

        (await vm.SaveAsync()).ShouldBeTrue();

        savedDoc.ShouldBeSameAs(b);
        a.IsDirty.ShouldBeTrue();
        b.IsDirty.ShouldBeFalse();
    }
}
