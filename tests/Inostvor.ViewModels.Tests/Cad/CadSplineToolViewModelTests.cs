using Inostvor.Cad;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>SPLINE u pregledniku: točke, Enter za tangente, opcije C i U, jedan korak Undo-a.</summary>
public sealed class CadSplineToolViewModelTests
{
    private sealed class FuncLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

    private static CadViewerViewModel Open()
    {
        var doc = new CadDocument("a.dxf");
        doc.Add(new CadLine(0, "0", new CadPoint(0, -50), new CadPoint(100, -50))); // okvir pogleda
        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)));
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        return vm;
    }

    private static void Click(CadViewerViewModel vm, double x, double y) => vm.PointerPressed(new Point2(x, y), false, false).ShouldBeTrue();

    [Fact]
    public void Spline_TriTockeIEnterTriput_StvaraJedanSpline()
    {
        var vm = Open();
        vm.StartTool("SPLINE").ShouldBeTrue();
        Click(vm, 0, 0);
        Click(vm, 50, 40);
        Click(vm, 100, 0);

        vm.FinishTool(); // kraj točaka
        vm.FinishTool(); // zadana početna tangenta
        vm.FinishTool(); // zadana završna tangenta

        var spline = vm.Document!.Entities.OfType<CadSpline>().ShouldHaveSingleItem();
        spline.Degree.ShouldBe(3);
        spline.Closed.ShouldBeFalse();
        vm.IsToolActive.ShouldBeFalse();
    }

    [Fact]
    public void Spline_OpcijaC_ZatvaraKrivulju()
    {
        var vm = Open();
        vm.StartTool("SPLINE").ShouldBeTrue();
        Click(vm, 0, 0);
        Click(vm, 40, 0);
        Click(vm, 40, 40);
        Click(vm, 0, 40);

        vm.EnterCoordinates("C").ShouldBeTrue();
        vm.FinishTool(); // zadana tangenta

        vm.Document!.Entities.OfType<CadSpline>().ShouldHaveSingleItem().Closed.ShouldBeTrue();
    }

    [Fact]
    public void Spline_JednaTocka_EnterJavljaGreskuINaredbaOstajeAktivna()
    {
        var vm = Open();
        vm.StartTool("SPLINE").ShouldBeTrue();
        Click(vm, 10, 10);

        vm.FinishTool();

        vm.IsToolActive.ShouldBeTrue();
        vm.Document!.Entities.OfType<CadSpline>().ShouldBeEmpty();
    }
}
