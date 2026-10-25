using System.Reflection;
using Inostvor.Cad;
using Inostvor.Cad.Dxf;
using Inostvor.Core.Abstractions;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Poništi / Ponovi brisanja u CAD pregledu: povratak entiteta i odabira, scena i gabarit, dostupnost (gesta, spremanje, odluka),
/// poruka „Spremljeno", otvaranje drugog crteža, zaštita nespremljenih izmjena, SPLINE netaknut te neuspjesi primjene.
/// </summary>
public sealed class CadUndoViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-cadundo-" + Guid.NewGuid().ToString("N"));

    public CadUndoViewModelTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string P(string name) => Path.Combine(_dir, name);

    /// <summary>n vodoravnih dužina (0,10i)-(50,10i); dokument je CIST (kao učitan).</summary>
    private static (CadDocument Doc, int[] Ids) Lines(int n)
    {
        var doc = new CadDocument();
        var ids = new int[n];
        for (var i = 0; i < n; i++)
        {
            ids[i] = doc.Add(new CadLine(0, "0", new CadPoint(0, i * 10), new CadPoint(50, i * 10))).Id;
        }

        doc.MarkSaved(doc.Revision);
        return (doc, ids);
    }

    private static CadViewerViewModel Open(
        CadDocument doc, ICadDocumentSaver? saver = null, IFileSaveService? picker = null, IMessageService? messages = null)
    {
        var vm = new CadViewerViewModel(new LeaveGuardKit.FuncLoader(_ => new CadLoadResult(doc, null)), saver, picker, messages);
        vm.Open("x.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        return vm;
    }

    private static void Click(CadViewerViewModel vm, Point2 at, bool ctrl = false)
    {
        vm.PointerPressed(at, ctrl, false);
        vm.PointerReleased(at);
    }

    private static void ClickLine(CadViewerViewModel vm, int index, bool ctrl = false) => Click(vm, new Point2(25, index * 10), ctrl);

    private static List<CadEntity> RawEntities(CadDocument doc)
        => (List<CadEntity>)typeof(CadDocument).GetField("_entities", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(doc)!;

    // ---- brisanje, Undo, Redo ---------------------------------------------------------------------------------------

    [Fact]
    public async Task Undo_VracaEntiteteNaIstaMjesta_IOdabireIh_Redo_UklanjaIBriseOdabir()
    {
        var (doc, ids) = Lines(5);
        var vm = Open(doc);
        ClickLine(vm, 1);
        ClickLine(vm, 3, ctrl: true);
        vm.DeleteRequested();
        doc.Entities.Select(e => e.Id).ShouldBe(new[] { ids[0], ids[2], ids[4] });
        vm.SelectedCount.ShouldBe(0);
        vm.CanUndo.ShouldBeTrue();
        vm.CanRedo.ShouldBeFalse();

        await vm.UndoRequestedAsync();

        doc.Entities.Select(e => e.Id).ShouldBe(ids);
        vm.SelectedIds.OrderBy(i => i).ShouldBe(new[] { ids[1], ids[3] });
        vm.SelectedCount.ShouldBe(2);
        vm.CanUndo.ShouldBeFalse();
        vm.CanRedo.ShouldBeTrue();

        await vm.RedoRequestedAsync();

        doc.Entities.Select(e => e.Id).ShouldBe(new[] { ids[0], ids[2], ids[4] });
        vm.SelectedCount.ShouldBe(0);
        vm.CanUndo.ShouldBeTrue();
        vm.CanRedo.ShouldBeFalse();
    }

    [Fact]
    public async Task Undo_VracaGabaritIScenu()
    {
        var (doc, ids) = Lines(5);
        var vm = Open(doc);
        var footprint = vm.HudFootprint;
        var contours = vm.Viewport.Scene.Contours.Count;
        ClickLine(vm, 4);
        vm.DeleteRequested();
        vm.HudFootprint.ShouldNotBe(footprint);
        vm.Viewport.Scene.Contours.Count.ShouldBe(contours - 1);

        await vm.UndoRequestedAsync();

        vm.HudFootprint.ShouldBe(footprint);
        vm.Viewport.Scene.Contours.Count.ShouldBe(contours);
        doc.FindEntity(ids[4]).ShouldNotBeNull();
    }

    [Fact]
    public async Task Undo_BezDokumentaIliPovijesti_NistaNeRadi_BezPoruke()
    {
        var messages = new LeaveGuardKit.FakeMessages();
        var empty = new CadViewerViewModel(new LeaveGuardKit.FuncLoader(_ => new CadLoadResult(null, "x")), null, null, messages);
        await empty.UndoRequestedAsync();
        await empty.RedoRequestedAsync();

        var (doc, _) = Lines(3);
        var vm = Open(doc, null, null, messages);
        await vm.UndoRequestedAsync();
        await vm.RedoRequestedAsync();

        messages.Shown.ShouldBeEmpty();
        doc.Revision.ShouldBe(3);
    }

    // ---- tooltipovi i obavijesti ------------------------------------------------------------------------------------

    [Fact]
    public async Task Tooltipovi_NoseOpisRadnje()
    {
        var (doc, ids) = Lines(4);
        var vm = Open(doc);
        vm.UndoTooltip.ShouldBe("Poništi (Ctrl+Z)");
        vm.RedoTooltip.ShouldBe("Ponovi (Ctrl+Y)");

        ClickLine(vm, 1);
        vm.DeleteRequested();
        vm.UndoTooltip.ShouldBe("Poništi: Brisanje: LINE #" + ids[1] + " (Ctrl+Z)");

        ClickLine(vm, 0);
        ClickLine(vm, 2, ctrl: true);
        vm.DeleteRequested();
        vm.UndoTooltip.ShouldBe("Poništi: Brisanje odabira (2) (Ctrl+Z)");

        await vm.UndoRequestedAsync();
        vm.RedoTooltip.ShouldBe("Ponovi: Brisanje odabira (2) (Ctrl+Y)");
        vm.UndoTooltip.ShouldBe("Poništi: Brisanje: LINE #" + ids[1] + " (Ctrl+Z)");
    }

    [Fact]
    public async Task ObavijestiOSvojstvima_CanUndoCanRedoITooltipovi()
    {
        var (doc, _) = Lines(3);
        var vm = Open(doc);
        var names = new List<string?>();
        vm.PropertyChanged += (_, e) => names.Add(e.PropertyName);

        ClickLine(vm, 1);
        vm.DeleteRequested();
        names.ShouldContain(nameof(CadViewerViewModel.CanUndo));
        names.ShouldContain(nameof(CadViewerViewModel.UndoTooltip));

        names.Clear();
        await vm.UndoRequestedAsync();
        names.ShouldContain(nameof(CadViewerViewModel.CanUndo));
        names.ShouldContain(nameof(CadViewerViewModel.CanRedo));
        names.ShouldContain(nameof(CadViewerViewModel.RedoTooltip));
    }

    // ---- dostupnost ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Gesta_BlokiraUndoDoOtpustanja()
    {
        var (doc, _) = Lines(3);
        var vm = Open(doc);
        ClickLine(vm, 1);
        vm.DeleteRequested();
        vm.CanUndo.ShouldBeTrue();

        vm.PointerPressed(new Point2(500, 500), false, false);
        vm.CanUndo.ShouldBeFalse();

        vm.PointerReleased(new Point2(500, 500));
        vm.CanUndo.ShouldBeTrue();
    }

    [Fact]
    public async Task Spremanje_BlokiraUndoDokTraje()
    {
        var (doc, _) = Lines(3);
        var observed = true;
        var saver = new LeaveGuardKit.ScriptedSaver(new CadSaveResult(true, null, [], "h"));
        var picker = new LeaveGuardKit.FakePicker { Next = P("blk.dxf") };
        var vm = Open(doc, saver, picker, new LeaveGuardKit.FakeMessages());
        saver.OnSave = () => observed = vm.CanUndo;
        ClickLine(vm, 1);
        vm.DeleteRequested();
        vm.CanUndo.ShouldBeTrue();

        (await vm.SaveAsAsync()).ShouldBeTrue();

        observed.ShouldBeFalse();
        vm.CanUndo.ShouldBeTrue();
    }

    [Fact]
    public async Task AktivnaOdlukaONespremljenim_BlokiraUndo()
    {
        var (doc, _) = Lines(3);
        var gate = new TaskCompletionSource<UnsavedChangesChoice>();
        var messages = new LeaveGuardKit.FakeMessages { Gate = gate };
        var vm = Open(doc, null, null, messages);
        ClickLine(vm, 1);
        vm.DeleteRequested();
        vm.CanUndo.ShouldBeTrue();

        var pending = vm.ConfirmDiscardAsync();
        vm.CanUndo.ShouldBeFalse();
        await vm.UndoRequestedAsync();
        doc.Entities.Count.ShouldBe(2);

        gate.SetResult(UnsavedChangesChoice.Cancel);
        (await pending).ShouldBeFalse();
        vm.CanUndo.ShouldBeTrue();
    }

    // ---- poruka „Spremljeno" ---------------------------------------------------------------------------------------

    [Fact]
    public async Task PorukaSpremljeno_NestajeKadDokumentPostaneIzmijenjen_INeVracaSeUndoom()
    {
        var (doc, _) = Lines(4);
        var picker = new LeaveGuardKit.FakePicker { Next = P("out.dxf") };
        var vm = Open(doc, new DxfCadDocumentSaver(), picker, new LeaveGuardKit.FakeMessages());
        ClickLine(vm, 0);
        vm.DeleteRequested();

        (await vm.SaveAsAsync()).ShouldBeTrue();
        vm.IsDirty.ShouldBeFalse();
        vm.HasSaveStatus.ShouldBeTrue();

        ClickLine(vm, 1);
        vm.DeleteRequested();
        vm.IsDirty.ShouldBeTrue();
        vm.SaveStatus.ShouldBeEmpty();

        await vm.UndoRequestedAsync();
        vm.IsDirty.ShouldBeFalse();
        vm.SaveStatus.ShouldBeEmpty();
    }

    [Fact]
    public async Task SpremanjeIzmeduUndoaIRedoa_CistoSamoUSpremljenomStanju()
    {
        var (doc, _) = Lines(4);
        var picker = new LeaveGuardKit.FakePicker { Next = P("a.dxf") };
        var vm = Open(doc, new DxfCadDocumentSaver(), picker, new LeaveGuardKit.FakeMessages());
        ClickLine(vm, 0);
        vm.DeleteRequested();
        (await vm.SaveAsAsync()).ShouldBeTrue();

        await vm.UndoRequestedAsync();
        vm.IsDirty.ShouldBeTrue();

        picker.Next = P("b.dxf");
        (await vm.SaveAsAsync()).ShouldBeTrue();
        vm.IsDirty.ShouldBeFalse();

        await vm.RedoRequestedAsync();
        vm.IsDirty.ShouldBeTrue();
    }

    // ---- zaštita nespremljenih izmjena (faza A) ---------------------------------------------------------------------

    [Fact]
    public async Task UndoDoSpremljenogStanja_NapustanjeBezDijaloga()
    {
        var (doc, _) = Lines(3);
        var messages = new LeaveGuardKit.FakeMessages();
        var vm = Open(doc, null, null, messages);
        ClickLine(vm, 1);
        vm.DeleteRequested();
        await vm.UndoRequestedAsync();
        vm.IsDirty.ShouldBeFalse();

        (await vm.ConfirmDiscardAsync()).ShouldBeTrue();

        messages.Asks.ShouldBe(0);
    }

    [Fact]
    public async Task NakonRedoa_DokumentJeIzmijenjen_NapustanjeTraziOdluku()
    {
        var (doc, _) = Lines(3);
        var messages = new LeaveGuardKit.FakeMessages { Choice = UnsavedChangesChoice.Cancel };
        var vm = Open(doc, null, null, messages);
        ClickLine(vm, 1);
        vm.DeleteRequested();
        await vm.UndoRequestedAsync();
        await vm.RedoRequestedAsync();

        (await vm.ConfirmDiscardAsync()).ShouldBeFalse();

        messages.Asks.ShouldBe(1);
    }

    // ---- životni ciklus dokumenta -----------------------------------------------------------------------------------

    [Fact]
    public void OtvaranjeDrugogCrtezaIZatvaranje_NemaPovijesti()
    {
        var (a, _) = Lines(3);
        var (b, _) = Lines(3);
        var vm = new CadViewerViewModel(
            new LeaveGuardKit.FuncLoader(path => new CadLoadResult(path.StartsWith('a') ? a : b, null)));
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        ClickLine(vm, 1);
        vm.DeleteRequested();
        vm.CanUndo.ShouldBeTrue();

        vm.Open("b.dxf");
        vm.CanUndo.ShouldBeFalse();
        vm.CanRedo.ShouldBeFalse();

        vm.Open("a.dxf");
        vm.Close();
        vm.CanUndo.ShouldBeFalse();
        vm.UndoTooltip.ShouldBe("Poništi (Ctrl+Z)");
    }

    // ---- SPLINE -------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Splajn_ZaostajeNetaknut_IzvozOstajeIstiNakonBrisanjaIUndoa()
    {
        var (doc, ids) = Lines(3);
        doc.MarkSaved(doc.Revision);
        var spline = doc.Add(new CadSpline(
            0, "0", 1, [0, 0, 1, 1], [new CadPoint(100, 100), new CadPoint(110, 100)], null, false,
            [new CadPoint(100, 100), new CadPoint(110, 100)], 0.001));
        doc.MarkSaved(doc.Revision);
        var saver = new DxfCadDocumentSaver();
        var before = saver.Assess(doc, P("s.dxf"));
        var vm = Open(doc, saver, new LeaveGuardKit.FakePicker(), new LeaveGuardKit.FakeMessages());
        ClickLine(vm, 1);
        vm.DeleteRequested();

        await vm.UndoRequestedAsync();

        doc.FindEntity(spline.Id).ShouldBeSameAs(spline);
        doc.FindEntity(ids[1]).ShouldNotBeNull();
        var after = saver.Assess(doc, P("s.dxf"));
        after.Allowed.ShouldBe(before.Allowed);
        after.RequiresAcknowledgement.ShouldBe(before.RequiresAcknowledgement);
    }

    // ---- neuspjesi ----------------------------------------------------------------------------------------------------

    [Fact]
    public async Task NeuspjehPonistavanja_PrikazujePorukuBezPromjene_KorakOstaje_BezAutomatskogPonavljanja()
    {
        var (doc, _) = Lines(3);
        var messages = new LeaveGuardKit.FakeMessages();
        var vm = Open(doc, null, null, messages);
        var target = doc.Entities[1];
        ClickLine(vm, 1);
        vm.DeleteRequested();
        RawEntities(doc).Add(target);
        var revision = doc.Revision;

        await vm.UndoRequestedAsync();

        messages.Shown.Count.ShouldBe(1);
        messages.Shown[0].ShouldStartWith("Poništavanje nije moguće|");
        doc.Revision.ShouldBe(revision);
        vm.CanUndo.ShouldBeTrue();
    }

    [Fact]
    public async Task NeuspjehPonavljanja_PrikazujePoruku_KorakOstaje()
    {
        var (doc, _) = Lines(3);
        var messages = new LeaveGuardKit.FakeMessages();
        var vm = Open(doc, null, null, messages);
        var target = doc.Entities[1];
        ClickLine(vm, 1);
        vm.DeleteRequested();
        await vm.UndoRequestedAsync();
        RawEntities(doc).Remove(target);

        await vm.RedoRequestedAsync();

        messages.Shown.Count.ShouldBe(1);
        messages.Shown[0].ShouldStartWith("Ponavljanje nije moguće|");
        vm.CanRedo.ShouldBeTrue();
    }

    [Fact]
    public async Task IznimkaRukovateljaDogadaja_PromjenaJePrimijenjena_SceneUskladena_KorisnikObavijesten()
    {
        var (doc, ids) = Lines(3);
        var messages = new LeaveGuardKit.FakeMessages();
        var vm = Open(doc, null, null, messages);
        ClickLine(vm, 1);
        vm.DeleteRequested();
        doc.StateChanged += (_, _) => throw new InvalidOperationException("obrada");

        await vm.UndoRequestedAsync();

        doc.Entities.Count.ShouldBe(3);
        vm.SelectedIds.ShouldBe(new[] { ids[1] });
        vm.CanRedo.ShouldBeTrue();
        messages.Shown.Count.ShouldBe(1);
        messages.Shown[0].ShouldStartWith("Poništeno uz grešku|");
    }
}
