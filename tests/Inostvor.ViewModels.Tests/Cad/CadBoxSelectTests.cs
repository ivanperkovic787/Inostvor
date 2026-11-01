using Inostvor.Cad;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// C1 izrez 5: okvir (Window / Crossing), Shift = dodaj, Ctrl = prebaci, Ctrl+A, Esc. Svjetske koordinate; pritisak je
/// uvijek na PRAZNOM mjestu osim gdje test kaze drukcije (tolerancija klika je 6 px, tj. oko 0,7 mm).
/// </summary>
public sealed class CadBoxSelectTests
{
    private sealed class FakeLoader(CadDocument doc) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => new(doc, null);
    }

    private sealed record Scene(CadViewerViewModel Vm, int A, int B, int C);

    /// <summary>A: (10,10)-(20,10) unutar prozora [0,30]²; B: (20,20)-(60,20) prelazi rub x=30; C: (100,100)-(110,100) daleko.</summary>
    private static Scene Open()
    {
        var doc = new CadDocument("x.dxf");
        var a = doc.Add(new CadLine(0, "0", new CadPoint(10, 10), new CadPoint(20, 10)));
        var b = doc.Add(new CadLine(0, "0", new CadPoint(20, 20), new CadPoint(60, 20)));
        var c = doc.Add(new CadLine(0, "0", new CadPoint(100, 100), new CadPoint(110, 100)));
        return new Scene(OpenDoc(doc), a.Id, b.Id, c.Id);
    }

    private static CadViewerViewModel OpenDoc(CadDocument doc)
    {
        var vm = new CadViewerViewModel(new FakeLoader(doc));
        vm.Open("x.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        return vm;
    }

    private static void Drag(CadViewerViewModel vm, Point2 from, Point2 to, bool ctrl = false, bool shift = false)
    {
        vm.PointerPressed(from, ctrl, shift);
        vm.PointerMoved(to);
        vm.PointerReleased(to);
    }

    private static void Click(CadViewerViewModel vm, Point2 at, bool ctrl = false)
    {
        vm.PointerPressed(at, ctrl, shift: false);
        vm.PointerReleased(at);
    }

    private static int[] Sorted(CadViewerViewModel vm) => [.. vm.SelectedIds.OrderBy(x => x)];

    [Fact]
    public void Window_LijevoNaDesno_OdabireSamoCijeleUnutra()
    {
        var s = Open();

        Drag(s.Vm, new Point2(0, 0), new Point2(30, 30));

        Sorted(s.Vm).ShouldBe(new[] { s.A });
        s.Vm.Viewport.Scene.SelectedContourIds.ShouldBe(new[] { s.A });
        s.Vm.HasActiveBand.ShouldBeFalse();
        s.Vm.Viewport.Scene.SelectionRect.ShouldBeNull();
    }

    [Fact]
    public void Crossing_DesnoNaLijevo_OdabireUnutarISijece()
    {
        var s = Open();

        Drag(s.Vm, new Point2(30, 30), new Point2(0, 0));

        Sorted(s.Vm).ShouldBe(new[] { s.A, s.B }.OrderBy(x => x).ToArray());
    }

    [Fact]
    public void Okvir_PrijeOtpustanja_PrikazujePrethodniOdabir_PoOtpustanjuGaZamjenjuje()
    {
        var s = Open();
        Click(s.Vm, new Point2(105, 100)); // odabrana C
        Sorted(s.Vm).ShouldBe(new[] { s.C });

        s.Vm.PointerPressed(new Point2(0, 0), ctrl: false, shift: false);
        s.Vm.PointerMoved(new Point2(30, 30));

        s.Vm.HasActiveBand.ShouldBeTrue();
        Sorted(s.Vm).ShouldBe(new[] { s.C }, "tijekom povlacenja vidi se odabir od prije pritiska");
        var band = s.Vm.Viewport.Scene.SelectionRect;
        band.ShouldNotBeNull();
        band.IsCrossing.ShouldBeFalse();

        s.Vm.PointerReleased(new Point2(30, 30));

        Sorted(s.Vm).ShouldBe(new[] { s.A }, "obicni okvir ZAMJENJUJE odabir");
        s.Vm.HasActiveBand.ShouldBeFalse();
    }

    [Fact]
    public void ObicniOkvir_UPraznoMjesto_PonistavaOdabir()
    {
        var s = Open();
        Click(s.Vm, new Point2(105, 100));

        Drag(s.Vm, new Point2(200, 200), new Point2(300, 300));

        s.Vm.SelectedCount.ShouldBe(0);
    }

    [Fact]
    public void Shift_Okvir_DodajeOdabiru_BezUklanjanja()
    {
        var s = Open();
        Click(s.Vm, new Point2(105, 100)); // C

        Drag(s.Vm, new Point2(0, 0), new Point2(30, 30), shift: true);

        Sorted(s.Vm).ShouldBe(new[] { s.A, s.C }.OrderBy(x => x).ToArray());
    }

    [Fact]
    public void Ctrl_Okvir_PrebacujeKaoCtrlKlik_UklanjaOdabraneIDodajeNeodabrane()
    {
        var s = Open();
        Click(s.Vm, new Point2(15, 10));                 // A
        Click(s.Vm, new Point2(105, 100), ctrl: true);   // + C
        Sorted(s.Vm).ShouldBe(new[] { s.A, s.C }.OrderBy(x => x).ToArray());

        // Crossing obuhvaca A i B: A (odabran) se uklanja, B (neodabran) se dodaje, C ostaje.
        Drag(s.Vm, new Point2(30, 30), new Point2(0, 0), ctrl: true);

        Sorted(s.Vm).ShouldBe(new[] { s.B, s.C }.OrderBy(x => x).ToArray());
    }

    [Fact]
    public void Ctrl_PritisakNaEntitetu_PaOkvir_NeprebacujeDvaput()
    {
        var s = Open();

        // Pritisak NA liniji A (Ctrl prebacuje A pri pritisku), zatim povlacenje ulijevo = Crossing koji obuhvaca A.
        Drag(s.Vm, new Point2(15, 10), new Point2(0, 0), ctrl: true);

        Sorted(s.Vm).ShouldBe(new[] { s.A }, "A je prebacen JEDNOM (okvir), ne i pri pritisku pa opet okvirom");
    }

    [Fact]
    public void Esc_OtkazujeOkvir_VracaOdabirPrijePritiska_ISljedeceOtpustanjeNeDira()
    {
        var s = Open();
        Click(s.Vm, new Point2(105, 100)); // C

        s.Vm.PointerPressed(new Point2(0, 0), ctrl: false, shift: false); // prazno: odabir se ponisti pri pritisku
        s.Vm.PointerMoved(new Point2(30, 30));
        s.Vm.HasActiveBand.ShouldBeTrue();

        s.Vm.CancelGesture().ShouldBeTrue();

        Sorted(s.Vm).ShouldBe(new[] { s.C });
        s.Vm.HasActiveBand.ShouldBeFalse();
        s.Vm.Viewport.Scene.SelectionRect.ShouldBeNull();

        s.Vm.PointerMoved(new Point2(40, 40));
        s.Vm.PointerReleased(new Point2(40, 40)); // tipka se otpusti nakon Esc
        Sorted(s.Vm).ShouldBe(new[] { s.C });
        s.Vm.HasActiveBand.ShouldBeFalse();
    }

    [Fact]
    public void Esc_BezAktivneGeste_PonistavaOdabir()
    {
        var s = Open();
        Click(s.Vm, new Point2(105, 100));
        Sorted(s.Vm).ShouldBe(new[] { s.C });

        s.Vm.CancelGesture().ShouldBeTrue(); // kao u AutoCAD-u: Esc skida odabir
        s.Vm.SelectedCount.ShouldBe(0);

        s.Vm.CancelGesture().ShouldBeFalse(); // nema više što poništiti

        s.Vm.SelectAll();
        s.Vm.SelectedCount.ShouldBe(3);
        s.Vm.CancelGesture().ShouldBeTrue();
        s.Vm.SelectedCount.ShouldBe(0);
    }

    [Fact]
    public void PomakIspodPraga_JeKlik_NeOkvir()
    {
        var s = Open();
        Click(s.Vm, new Point2(105, 100)); // C
        var twoPx = 2.0 / s.Vm.Viewport.Camera.Scale;

        s.Vm.PointerPressed(new Point2(0, 0), ctrl: false, shift: false);
        s.Vm.PointerMoved(new Point2(twoPx, twoPx));
        s.Vm.HasActiveBand.ShouldBeFalse();
        s.Vm.PointerReleased(new Point2(twoPx, twoPx));

        s.Vm.SelectedCount.ShouldBe(0, "klik u prazno poništava odabir, kao i prije");
    }

    [Theory]
    [InlineData(400)]
    [InlineData(1000)]
    [InlineData(2500)]
    public void PragOkvira_JeUPikselima_NezavisnoOZoomu(int size)
    {
        var s = Open();
        s.Vm.Viewport.SetViewportSize(size, size);
        s.Vm.Fit();
        var scale = s.Vm.Viewport.Camera.Scale;

        s.Vm.PointerPressed(new Point2(0, 0), ctrl: false, shift: false);
        s.Vm.PointerMoved(new Point2(3.0 / scale, 0));
        s.Vm.HasActiveBand.ShouldBeFalse("3 px je jos klik");
        s.Vm.PointerMoved(new Point2(6.0 / scale, 0));
        s.Vm.HasActiveBand.ShouldBeTrue("6 px je okvir");
        s.Vm.CancelGesture();
    }

    [Fact]
    public void SelectAll_BiraSamoOdabirljive_SkrivenZamrznutIZakljucanSeIzostavljaju()
    {
        var doc = new CadDocument("x.dxf");
        doc.AddLayer(new CadLayer("HID", Visible: false));
        doc.AddLayer(new CadLayer("FRZ", Frozen: true));
        doc.AddLayer(new CadLayer("LOCK", Locked: true));
        var a = doc.Add(new CadLine(0, "0", new CadPoint(10, 10), new CadPoint(20, 10)));
        var b = doc.Add(new CadCircle(0, "0", new CadPoint(50, 50), 5));
        doc.Add(new CadLine(0, "HID", new CadPoint(0, 0), new CadPoint(5, 0)));
        doc.Add(new CadLine(0, "FRZ", new CadPoint(0, 5), new CadPoint(5, 5)));
        doc.Add(new CadLine(0, "LOCK", new CadPoint(0, 10), new CadPoint(5, 10)));
        var vm = OpenDoc(doc);

        vm.SelectAll();

        Sorted(vm).ShouldBe(new[] { a.Id, b.Id }.OrderBy(x => x).ToArray());
        vm.Viewport.Scene.SelectedContourIds.OrderBy(x => x).ToArray().ShouldBe(Sorted(vm));
        vm.SelectionText.ShouldBe("Odabrano: 2");
    }

    [Fact]
    public void Okvir_NeObuhvaca_SkrivenZamrznutIZakljucan()
    {
        var doc = new CadDocument("x.dxf");
        doc.AddLayer(new CadLayer("HID", Visible: false));
        doc.AddLayer(new CadLayer("FRZ", Frozen: true));
        doc.AddLayer(new CadLayer("LOCK", Locked: true));
        var a = doc.Add(new CadLine(0, "0", new CadPoint(10, 10), new CadPoint(20, 10)));
        doc.Add(new CadLine(0, "HID", new CadPoint(11, 11), new CadPoint(19, 11)));
        doc.Add(new CadLine(0, "FRZ", new CadPoint(11, 12), new CadPoint(19, 12)));
        doc.Add(new CadLine(0, "LOCK", new CadPoint(11, 13), new CadPoint(19, 13)));
        var vm = OpenDoc(doc);

        Drag(vm, new Point2(0, 0), new Point2(40, 40));                // Window
        Sorted(vm).ShouldBe(new[] { a.Id });

        Drag(vm, new Point2(40, 40), new Point2(0, 0));                // Crossing
        Sorted(vm).ShouldBe(new[] { a.Id });
    }

    [Fact]
    public void SelectAll_BezDokumenta_NeRadiNista()
    {
        var vm = new CadViewerViewModel(new FakeLoader(new CadDocument()));

        vm.SelectAll();

        vm.SelectedCount.ShouldBe(0);
        vm.CancelGesture().ShouldBeFalse();
    }

    [Fact]
    public void Close_UTijekuGeste_PonistavaGestu()
    {
        var s = Open();
        s.Vm.PointerPressed(new Point2(0, 0), ctrl: false, shift: false);
        s.Vm.PointerMoved(new Point2(30, 30));

        s.Vm.Close();

        s.Vm.HasActiveBand.ShouldBeFalse();
        s.Vm.CancelGesture().ShouldBeFalse();
        s.Vm.PointerReleased(new Point2(30, 30)); // ne smije baciti ni nesto odabrati
        s.Vm.SelectedCount.ShouldBe(0);
    }
}
