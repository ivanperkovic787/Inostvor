using Inostvor.Cad;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>SNAP/ORTHO/GRID/LWT/OSNAP/OTRACK i vrste snapa vraćaju se kroz Undo/Redo, a crtež zbog njih nije „izmijenjen“.</summary>
public sealed class CadSettingsUndoTests
{
    private sealed class FuncLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

    private static CadViewerViewModel Open()
    {
        var doc = new CadDocument("a.dxf");
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(100, 0)));
        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)));
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        return vm;
    }

    [Fact]
    public async Task Ortho_UndoRedo()
    {
        var vm = Open();
        vm.Document!.CanUndo.ShouldBeFalse();

        vm.ToggleOrtho();
        vm.IsOrthoOn.ShouldBeTrue();
        vm.CanUndo.ShouldBeTrue();
        vm.IsDirty.ShouldBeFalse();

        await vm.UndoRequestedAsync();
        vm.IsOrthoOn.ShouldBeFalse();
        vm.CanRedo.ShouldBeTrue();

        await vm.RedoRequestedAsync();
        vm.IsOrthoOn.ShouldBeTrue();
        vm.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public async Task GridLwtOsnapOtrack_SvakiToggleJeJedanKorak()
    {
        var vm = Open();
        var grid = vm.IsGridOn;
        var lwt = vm.IsLwtOn;
        var osnap = vm.IsOsnapOn;
        var otrack = vm.IsOtrackOn;

        vm.ToggleGrid();
        vm.ToggleLwt();
        vm.ToggleOsnap();
        vm.ToggleOtrack();

        for (var i = 0; i < 4; i++)
        {
            await vm.UndoRequestedAsync();
        }

        vm.IsGridOn.ShouldBe(grid);
        vm.IsLwtOn.ShouldBe(lwt);
        vm.IsOsnapOn.ShouldBe(osnap);
        vm.IsOtrackOn.ShouldBe(otrack);
        vm.CanUndo.ShouldBeFalse();
    }

    [Fact]
    public async Task VrsteSnapa_UndoVracaPrijasnje()
    {
        var vm = Open();
        var before = vm.SnapKinds;

        vm.SetAllSnapKinds(true);
        vm.SnapKinds.ShouldNotBe(before);

        await vm.UndoRequestedAsync();
        vm.SnapKinds.ShouldBe(before);
    }

    [Fact]
    public async Task ApplySnapSettings_JeJedanKorak()
    {
        var vm = Open();
        var osnap = vm.IsOsnapOn;
        var otrack = vm.IsOtrackOn;
        var kinds = vm.SnapKinds;

        vm.ApplySnapSettings(!osnap, !otrack, CadSnapKinds.All);
        await vm.UndoRequestedAsync();

        vm.IsOsnapOn.ShouldBe(osnap);
        vm.IsOtrackOn.ShouldBe(otrack);
        vm.SnapKinds.ShouldBe(kinds);
        vm.CanUndo.ShouldBeFalse();
    }

    [Fact]
    public void Otvaranje_NeStvaraKorakePovijesti()
    {
        var vm = Open();

        vm.Document!.CanUndo.ShouldBeFalse();
        vm.IsDirty.ShouldBeFalse();
    }
}
