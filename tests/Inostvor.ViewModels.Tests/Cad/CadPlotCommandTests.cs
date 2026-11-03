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
    public void Plot_OdabirProzora_DvaKutaPostavljajuWindowIPonovnoOtvarajuDijalog()
    {
        var vm = Open();
        var requested = 0;
        vm.PlotRequested += (_, _) => requested++;

        vm.StartPlotWindowPick().ShouldBeTrue();
        vm.ActiveToolName.ShouldBe("PLOTWINDOW");
        vm.EnterCoordinates("100,50");
        vm.EnterCoordinates("0,10");

        vm.PlotSettings.Area.ShouldBe(Inostvor.Rendering.Plot.PlotArea.Window);
        vm.PlotSettings.HasWindow.ShouldBeTrue();
        vm.PlotSettings.WindowMinX.ShouldBe(0, 1e-9);
        vm.PlotSettings.WindowMinY.ShouldBe(10, 1e-9);
        vm.PlotSettings.WindowMaxX.ShouldBe(100, 1e-9);
        vm.PlotSettings.WindowMaxY.ShouldBe(50, 1e-9);
        requested.ShouldBe(1);
        vm.ActiveToolName.ShouldBeNull();
        vm.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public void Plot_PoslijeOdabiraProzora_EnterPonavljaPlotDijalog()
    {
        var vm = Open();
        var requested = 0;
        vm.PlotRequested += (_, _) => requested++;
        vm.StartPlotWindowPick().ShouldBeTrue();
        vm.EnterCoordinates("0,0");
        vm.EnterCoordinates("10,10");
        requested.ShouldBe(1);

        vm.RepeatLastTool().ShouldBeTrue();

        requested.ShouldBe(2);
        vm.ActiveToolName.ShouldBeNull();
    }

    [Fact]
    public void Point_Naredba_StvaraSlojPointsITocku()
    {
        var vm = Open();
        var before = vm.BuildPlotSource()!.Scene.Contours.Count;

        vm.EnterCoordinates("POINT").ShouldBeTrue();
        vm.EnterCoordinates("5,5");

        var scene = vm.BuildPlotSource()!.Scene;
        scene.LayerColors.ContainsKey("POINTS").ShouldBeTrue();
        scene.Contours.Count.ShouldBeGreaterThan(before);
        scene.Contours.Any(c => c.Layer == "POINTS").ShouldBeTrue();
    }

    [Fact]
    public void Jedinice_PromjenaDeklaracije_OsvjezavaTekstIBezSkaliranja()
    {
        var vm = Open();

        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        vm.SetDrawingUnits(CadDrawingUnits.Meters).ShouldBeTrue();

        changed.ShouldContain("CanSave");
        vm.DrawingUnits.ShouldBe(CadDrawingUnits.Meters);
        vm.UnitsText.ShouldContain("m");
        vm.SetDrawingUnits(CadDrawingUnits.Meters).ShouldBeFalse();
        vm.BuildPlotSource()!.Extents!.Value.Width.ShouldBe(100, 1e-9);
    }

    [Fact]
    public void Move_IzravnaUdaljenost_OrthoPomicePoSmjeruPokazivaca()
    {
        var vm = Open();
        vm.IsOrthoOn = true;
        vm.EnterCoordinates("MOVE").ShouldBeTrue();
        vm.EnterCoordinates("ALL");
        vm.EnterCoordinates(string.Empty);
        vm.EnterCoordinates("0,0");

        vm.PointerHovered(new Inostvor.Kernel.Primitives.Point2(10, 3)); // ortho: smjer +X
        vm.EnterCoordinates("100").ShouldBeTrue();

        var extents = vm.BuildPlotSource()!.Extents!.Value;
        extents.MinX.ShouldBe(100, 1e-9);
        extents.MinY.ShouldBe(0, 1e-9);
    }

    [Fact]
    public void Plot_BezCrteza_NemaIzvoraINijeNaredba()
    {
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(new CadDocument("a.dxf"), null)));

        vm.BuildPlotSource().ShouldBeNull();
    }
}
