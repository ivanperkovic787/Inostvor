using Inostvor.Cad;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>PLOT iz CAD-a: naredba i alias PRINT otvaraju dijalog; izvor ispisa nosi scenu i područja.</summary>
public sealed class CadPlotCommandTests
{
    private sealed class FuncLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

    private static CadViewerViewModel Open()
    {
        var doc = new CadDocument("a.dxf");
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(100, 50)));
        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)));
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        return vm;
    }

    [Theory]
    [InlineData("PLOT")]
    [InlineData("PRINT")]
    public void Plot_NaredbaIAlias_ZatrazujeDijalog(string input)
    {
        var vm = Open();
        var requested = 0;
        vm.PlotRequested += (_, _) => requested++;

        vm.EnterCoordinates(input).ShouldBeTrue();

        requested.ShouldBe(1);
        vm.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public void Plot_IzvorIspisa_ImaGranicePrikazIScenu()
    {
        var vm = Open();

        var source = vm.BuildPlotSource();

        source.ShouldNotBeNull();
        source.Scene.Contours.Count.ShouldBe(1);
        source.Extents!.Value.Width.ShouldBe(100, 1e-9);
        source.Display.ShouldNotBeNull();
        source.Limits.ShouldBeNull(); // nije bilo spremljenog pogleda
        source.NonPlotLayers.ShouldBeEmpty();
    }

    [Fact]
    public void Plot_BezCrteza_NemaIzvoraINijeNaredba()
    {
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(new CadDocument("a.dxf"), null)));

        vm.BuildPlotSource().ShouldBeNull();
    }
}
