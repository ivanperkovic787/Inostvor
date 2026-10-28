using Inostvor.Cad;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>OSNAP (F3), OTRACK (F11), zahvaćene točke i tragovi nad viewmodelom. Samo prikaz: dokument se ne mijenja.</summary>
public sealed class CadSnapViewModelTests
{
    private sealed class FuncLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

    private sealed class FakeClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>Dužina (0,0)-(100,0) i kružnica c(50,60) r5: okvir 100×65, pa je tolerancija snapa nekoliko jedinica.</summary>
    private static (CadViewerViewModel Vm, FakeClock Clock, CadDocument Doc) Open(bool command = true)
    {
        var doc = new CadDocument("a.dxf");
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(100, 0)));
        doc.Add(new CadCircle(0, "0", new CadPoint(50, 60), 5));
        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)));
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        var clock = new FakeClock();
        vm.Clock = clock;
        if (command)
        {
            vm.ToggleDistance(); // snap radi samo dok naredba traži točku
        }

        return (vm, clock, doc);
    }

    [Fact]
    public void Zadano_OsnapIOtrackUkljuceni_END_MID_CEN_INT()
    {
        var (vm, _, _) = Open();

        vm.IsOsnapOn.ShouldBeTrue();
        vm.IsOtrackOn.ShouldBeTrue();
        vm.IsEndSnapOn.ShouldBeTrue();
        vm.IsMidSnapOn.ShouldBeTrue();
        vm.IsCenSnapOn.ShouldBeTrue();
        vm.IsIntSnapOn.ShouldBeTrue();
        vm.IsQuaSnapOn.ShouldBeFalse();
        vm.IsNeaSnapOn.ShouldBeFalse();
        vm.IsExtSnapOn.ShouldBeFalse();
    }

    [Fact]
    public void Hover_NaKrajuDuzine_PokazujeMarkerIKoordinateSnapaneTocke()
    {
        var (vm, _, _) = Open();

        vm.PointerHovered(new Point2(99.5, 0.4));

        var overlay = vm.Viewport.Scene.SnapOverlay.ShouldNotBeNull();
        overlay.Kind.ShouldBe("END");
        overlay.Marker.ShouldBe(new Point2(100, 0));
        vm.CursorText.ShouldStartWith("X 100  Y 0");

        vm.PointerHovered(new Point2(70, 30));

        vm.Viewport.Scene.SnapOverlay.ShouldBeNull();
    }

    [Fact]
    public void F3_IskljucujeOsnap_ZapisujeUNaredbeniRedak_IBrisePokazivac()
    {
        var (vm, _, _) = Open();
        vm.PointerHovered(new Point2(99.5, 0.4));

        vm.ToggleOsnap();

        vm.IsOsnapOn.ShouldBeFalse();
        vm.CommandLineText.ShouldContain("<Osnap isključen>");
        vm.Viewport.Scene.SnapOverlay.ShouldBeNull();
        vm.PointerHovered(new Point2(99.5, 0.4));
        vm.Viewport.Scene.SnapOverlay.ShouldBeNull();
        vm.CursorText.ShouldStartWith("X 99.5  Y 0.4");
    }

    [Fact]
    public void Dist_PrvaTockaSeHvata_UzIskljucenOsnapJeTocnoZadana()
    {
        var (vm, _, doc) = Open();
        var revision = doc.Revision;

        vm.PointerPressed(new Point2(99.5, 0.4));
        vm.MeasureLine.ShouldNotBeNull().Start.ShouldBe(new Point2(100, 0));
        vm.PointerPressed(new Point2(70, 40));
        vm.MeasureLine.ShouldBe(new Inostvor.Rendering.Scene.SceneMeasureLine(new Point2(100, 0), new Point2(70, 40)));

        vm.IsOsnapOn = false;
        vm.PointerPressed(new Point2(99.5, 0.4));
        vm.MeasureLine.ShouldNotBeNull().Start.ShouldBe(new Point2(99.5, 0.4));
        doc.Revision.ShouldBe(revision);
        doc.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public void Vrste_UkljucenjeNearest_HvataNajblizuTockuNaDuzini()
    {
        var (vm, _, _) = Open();
        vm.PointerHovered(new Point2(30, 0.3));
        vm.Viewport.Scene.SnapOverlay.ShouldBeNull();

        vm.ToggleSnapKind(CadSnapKinds.Nearest);
        vm.PointerHovered(new Point2(30, 0.3));

        vm.IsNeaSnapOn.ShouldBeTrue();
        var overlay = vm.Viewport.Scene.SnapOverlay.ShouldNotBeNull();
        overlay.Kind.ShouldBe("NEA");
        overlay.Marker.ShouldBe(new Point2(30, 0));

        vm.SetAllSnapKinds(false);
        vm.IsEndSnapOn.ShouldBeFalse();
        vm.IsNeaSnapOn.ShouldBeFalse();
    }

    [Fact]
    public void Otrack_ZadrzavanjeNaTocki_ZahvacaJe_ITragVodiPokazivac()
    {
        var (vm, clock, _) = Open();

        vm.PointerHovered(new Point2(99.5, 0.4));
        clock.Now += TimeSpan.FromMilliseconds(400);
        vm.PointerHovered(new Point2(70, 30));

        vm.Viewport.Scene.SnapOverlay.ShouldNotBeNull().Acquired.ShouldBe(new[] { new Point2(100, 0) });

        vm.PointerHovered(new Point2(100.3, 30)); // okomit trag kroz zahvaćenu točku
        var overlay = vm.Viewport.Scene.SnapOverlay.ShouldNotBeNull();
        overlay.Kind.ShouldBe("TRK");
        overlay.Marker.ShouldBe(new Point2(100, 30));
        overlay.Tracks.Count.ShouldBe(1);

        vm.PointerHovered(new Point2(40, 0.3)); // vodoravni trag
        vm.Viewport.Scene.SnapOverlay.ShouldNotBeNull().Marker.ShouldBe(new Point2(40, 0));
    }

    [Fact]
    public void Otrack_PrekratkoZadrzavanje_NeZahvaca_IIskljucenOtrackNiti()
    {
        var (vm, clock, _) = Open();
        vm.PointerHovered(new Point2(99.5, 0.4));
        clock.Now += TimeSpan.FromMilliseconds(50);
        vm.PointerHovered(new Point2(70, 30));
        vm.Viewport.Scene.SnapOverlay.ShouldBeNull();

        vm.ToggleOtrack();
        vm.IsOtrackOn.ShouldBeFalse();
        vm.CommandLineText.ShouldContain("<Praćenje osnapa isključeno>");
        vm.PointerHovered(new Point2(99.5, 0.4));
        clock.Now += TimeSpan.FromMilliseconds(400);
        vm.PointerHovered(new Point2(70, 30));

        vm.Viewport.Scene.SnapOverlay.ShouldBeNull();
    }

    [Fact]
    public void Esc_BriseZahvaceneTocke_AFaliIgnoriraPrazno()
    {
        var (vm, clock, _) = Open();
        vm.PointerHovered(new Point2(99.5, 0.4));
        clock.Now += TimeSpan.FromMilliseconds(400);
        vm.PointerHovered(new Point2(70, 30));
        vm.Viewport.Scene.SnapOverlay.ShouldNotBeNull();

        vm.CancelGesture().ShouldBeTrue();

        vm.Viewport.Scene.SnapOverlay.ShouldBeNull();
        vm.CancelGesture().ShouldBeFalse();
    }

    [Fact]
    public void PonovnoZadrzavanje_NaZahvacenojTocki_Otpusta_Je()
    {
        var (vm, clock, _) = Open();
        vm.PointerHovered(new Point2(99.5, 0.4));
        clock.Now += TimeSpan.FromMilliseconds(400);
        vm.PointerHovered(new Point2(70, 30));
        vm.Viewport.Scene.SnapOverlay.ShouldNotBeNull().Acquired.Count.ShouldBe(1);

        vm.PointerHovered(new Point2(99.5, 0.4));
        clock.Now += TimeSpan.FromMilliseconds(400);
        vm.PointerHovered(new Point2(70, 30));

        vm.Viewport.Scene.SnapOverlay.ShouldBeNull();
    }

    [Fact]
    public void BezNaredbe_PokazivacSeNeHvata_NiMarkeraNiSnapaneTocke()
    {
        var (vm, _, _) = Open(command: false);

        vm.PointerHovered(new Point2(99.5, 0.4));

        vm.Viewport.Scene.SnapOverlay.ShouldBeNull();
        vm.CursorText.ShouldStartWith("X 99.5  Y 0.4");
    }
}
