using Inostvor.Cad;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>MATCHPROP: izvor klikom (istaknut), odredišta klikom ili okvirom (oba smjera); pokazivač samo pickbox pri odabiru.</summary>
public sealed class CadMatchPropSelectionTests
{
    private sealed class FuncLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

    private static (CadViewerViewModel Vm, CadDocument Doc) Open()
    {
        var doc = new CadDocument("a.dxf");
        doc.AddLayer(new CadLayer("A"));
        doc.Add(new CadLine(0, "A", new CadPoint(0, 0), new CadPoint(100, 0)));
        doc.Add(new CadLine(0, "0", new CadPoint(0, 50), new CadPoint(100, 50)));
        doc.Add(new CadLine(0, "0", new CadPoint(0, 80), new CadPoint(100, 80)));
        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)));
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        return (vm, doc);
    }

    private static void Click(CadViewerViewModel vm, double x, double y)
    {
        var p = new Point2(x, y);
        vm.PointerPressed(p, false, false);
        vm.PointerReleased(p);
    }

    private static void Drag(CadViewerViewModel vm, Point2 from, Point2 to)
    {
        vm.PointerPressed(from, false, false);
        vm.PointerMoved(to);
        vm.PointerReleased(to);
    }

    private static int OnLayerA(CadDocument doc) => doc.Entities.Count(e => e.Layer == "A");

    [Fact]
    public void Izvor_Klikom_JeIstaknut_IPokazivacJeSamoPickbox()
    {
        var (vm, _) = Open();
        vm.EnterCoordinates("MATCHPROP");
        vm.IsPickingObjects.ShouldBeTrue();

        Click(vm, 50, 0);

        vm.ActiveToolName.ShouldBe("MATCHPROP");
        vm.IsPickingObjects.ShouldBeTrue();
    }

    [Fact]
    public void Odredista_Klikom_PrenoseSloj()
    {
        var (vm, doc) = Open();
        vm.EnterCoordinates("MATCHPROP");
        Click(vm, 50, 0);

        Click(vm, 50, 50);

        OnLayerA(doc).ShouldBe(2);
    }

    [Fact]
    public void Odredista_OkvirSLijevaUdesno_PrenoseSvaSvojstva()
    {
        var (vm, doc) = Open();
        vm.EnterCoordinates("MATCHPROP");
        Click(vm, 50, 0);

        Drag(vm, new Point2(-10, 40), new Point2(110, 90));

        OnLayerA(doc).ShouldBe(3);
    }

    [Fact]
    public void Odredista_OkvirSDesnaUlijevo_PrenoseSvaSvojstva()
    {
        var (vm, doc) = Open();
        vm.EnterCoordinates("MATCHPROP");
        Click(vm, 50, 0);

        Drag(vm, new Point2(110, 90), new Point2(-10, 40));

        OnLayerA(doc).ShouldBe(3);
    }

    [Fact]
    public void Move_CekaOdabir_ALL_OdabireSve()
    {
        var (vm, _) = Open();
        vm.EnterCoordinates("MOVE").ShouldBeTrue();

        vm.EnterCoordinates("ALL").ShouldBeTrue();

        vm.ActiveToolName.ShouldBe("MOVE");
        vm.SelectedCount.ShouldBe(3);
    }

    [Fact]
    public void Matchprop_ALL_PrenosiSvojstvaNaSveOstale()
    {
        var (vm, doc) = Open();
        vm.EnterCoordinates("MATCHPROP");
        Click(vm, 50, 0);

        vm.EnterCoordinates("ALL").ShouldBeTrue();

        OnLayerA(doc).ShouldBe(3);
    }

    [Fact]
    public async Task Prijenos_KlikIOkvir_JednaSkupinaUndo()
    {
        var (vm, doc) = Open();
        vm.EnterCoordinates("MATCHPROP");
        Click(vm, 50, 0);
        Click(vm, 50, 50);
        Drag(vm, new Point2(110, 90), new Point2(-10, 70));
        OnLayerA(doc).ShouldBe(3);
        vm.EnterCoordinates(string.Empty); // Enter = kraj

        await vm.UndoRequestedAsync();

        OnLayerA(doc).ShouldBe(1);
    }
}
