using Inostvor.Cad;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>Jednokratno nadjačavanje snapa (Shift/Ctrl + desni klik): vrijedi za sljedeću točku, trajne postavke ostaju.</summary>
public sealed class CadOneShotSnapTests
{
    private sealed class FuncLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

    /// <summary>Dužina (0,0)-(100,0) i kružnica c(50,60) r5. Trajne vrste: END, MID, CEN, INT (QUA nije uključen).</summary>
    private static CadViewerViewModel Open(bool command = true)
    {
        var doc = new CadDocument("a.dxf");
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(100, 0)));
        doc.Add(new CadCircle(0, "0", new CadPoint(50, 60), 5));
        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)));
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        if (command)
        {
            vm.ToggleDistance();
        }

        return vm;
    }

    [Fact]
    public void Nadjacavanje_Kvadrant_HvataTockuKojuTrajneVrsteNeHvataju()
    {
        var vm = Open();
        vm.PointerHovered(new Point2(50, 55.1));
        vm.Viewport.Scene.SnapOverlay.ShouldNotBeNull().Kind.ShouldBe("CEN");

        vm.SetOneShotSnap(CadSnapKinds.Quadrant);
        vm.PointerHovered(new Point2(50, 55.1));

        var overlay = vm.Viewport.Scene.SnapOverlay.ShouldNotBeNull();
        overlay.Kind.ShouldBe("QUA");
        overlay.Marker.ShouldBe(new Point2(50, 55));
        vm.IsQuaSnapOn.ShouldBeFalse(); // trajna postavka se ne mijenja
        vm.CommandLineText.ShouldContain("<Jednokratni snap: QUA>");
    }

    [Fact]
    public void Nadjacavanje_TrosiSeNaPrvojTocki_ATrajneVrsteSeVracaju()
    {
        var vm = Open();
        vm.SetOneShotSnap(CadSnapKinds.Quadrant);

        vm.PointerPressed(new Point2(50, 55.1));

        vm.MeasureLine.ShouldNotBeNull().Start.ShouldBe(new Point2(50, 55));
        vm.OneShotSnap.ShouldBeNull();
        vm.PointerHovered(new Point2(50, 55.1));
        vm.Viewport.Scene.SnapOverlay.ShouldNotBeNull().Kind.ShouldBe("CEN");
    }

    [Fact]
    public void Nadjacavanje_Nista_SljedecaTockaBezSnapa()
    {
        var vm = Open();
        vm.SetOneShotSnap(CadSnapKinds.None);

        vm.PointerHovered(new Point2(99.5, 0.4));
        vm.Viewport.Scene.SnapOverlay.ShouldBeNull();
        vm.PointerPressed(new Point2(99.5, 0.4));

        vm.MeasureLine.ShouldNotBeNull().Start.ShouldBe(new Point2(99.5, 0.4));
        vm.OneShotSnap.ShouldBeNull();
    }

    [Fact]
    public void Nadjacavanje_RadiIKadaJeOsnapIskljucen()
    {
        var vm = Open();
        vm.IsOsnapOn = false;
        vm.PointerHovered(new Point2(99.5, 0.4));
        vm.Viewport.Scene.SnapOverlay.ShouldBeNull();

        vm.SetOneShotSnap(CadSnapKinds.Endpoint);
        vm.PointerHovered(new Point2(99.5, 0.4));

        var overlay = vm.Viewport.Scene.SnapOverlay.ShouldNotBeNull();
        overlay.Kind.ShouldBe("END");
        overlay.Marker.ShouldBe(new Point2(100, 0));
    }

    [Fact]
    public void Esc_PonistavaSamoNadjacavanje_ABezNaredbeGaNeMoguPostaviti()
    {
        var vm = Open();
        vm.SetOneShotSnap(CadSnapKinds.Quadrant);

        vm.CancelGesture().ShouldBeTrue();

        vm.OneShotSnap.ShouldBeNull();
        vm.IsDistanceActive.ShouldBeTrue(); // naredba je i dalje aktivna

        var idle = Open(command: false);
        idle.SetOneShotSnap(CadSnapKinds.Quadrant);
        idle.OneShotSnap.ShouldBeNull();
    }
}
