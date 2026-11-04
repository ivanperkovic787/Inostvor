using Inostvor.Cad;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Naredbe crtanja i izmjene u pregledniku: ulaz klikom i tipkanjem, aktivni OSNAP, jedan korak Undo/Redo po naredbi,
/// Esc bez ostataka u dokumentu, F3 usred naredbe, pregled na sceni.
/// </summary>
public sealed class CadToolsViewModelTests
{
    private const double Tol = 1e-6;

    private sealed class FuncLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

    /// <summary>Dužina (0,0)-(100,0); po želji i okomita (50,-20)-(50,20). Pogled uklopljen u 1000×1000 px.</summary>
    private static CadViewerViewModel Open(bool vertical = false)
    {
        var doc = new CadDocument("a.dxf");
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(100, 0)));
        if (vertical)
        {
            doc.Add(new CadLine(0, "0", new CadPoint(50, -20), new CadPoint(50, 20)));
        }

        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)));
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        return vm;
    }

    private static void Type(CadViewerViewModel vm, string text) => vm.EnterCoordinates(text).ShouldBeTrue();

    private static void Click(CadViewerViewModel vm, double x, double y) => vm.PointerPressed(new Point2(x, y)).ShouldBeTrue();

    private static IReadOnlyList<CadEntity> Entities(CadViewerViewModel vm) => vm.Document!.Entities;

    [Fact]
    public async Task Line_DvijeTocke_JedanKorakPovijesti()
    {
        var vm = Open();
        vm.StartTool("LINE").ShouldBeTrue();
        Click(vm, 10, 10);
        Click(vm, 50, 30);
        Entities(vm).Count.ShouldBe(2); // segment je u crtežu čim je zadana krajnja točka

        vm.FinishTool().ShouldBeTrue();

        vm.IsToolActive.ShouldBeFalse();
        Entities(vm).Count.ShouldBe(2);
        var line = Entities(vm)[1].ShouldBeOfType<CadLine>();
        line.Start.ShouldBe(new CadPoint(10, 10));
        line.End.ShouldBe(new CadPoint(50, 30));
        vm.IsDirty.ShouldBeTrue();

        await vm.UndoRequestedAsync();
        Entities(vm).Count.ShouldBe(1);
        vm.IsDirty.ShouldBeFalse();

        await vm.RedoRequestedAsync();
        Entities(vm).Count.ShouldBe(2);
    }

    [Fact]
    public async Task Line_ViseSegmenata_JedanUndoVracaSve()
    {
        var vm = Open();
        vm.StartTool("LINE");
        Click(vm, 10, 10);
        Click(vm, 60, 10);
        Click(vm, 30, 50);

        vm.FinishTool();

        Entities(vm).Count.ShouldBe(3); // izvorna + dva segmenta
        await vm.UndoRequestedAsync();
        Entities(vm).Count.ShouldBe(1);
        vm.Document!.CanUndo.ShouldBeFalse();
    }

    [Fact]
    public void Line_C_ZatvaraKonturuZavrsnimSegmentom()
    {
        var vm = Open();
        vm.StartTool("LINE");
        Click(vm, 10, 10);
        Click(vm, 60, 10);
        Click(vm, 30, 50);

        Type(vm, "C");

        Entities(vm).Count.ShouldBe(4);
        var closing = Entities(vm)[3].ShouldBeOfType<CadLine>();
        closing.Start.ShouldBe(new CadPoint(30, 50));
        closing.End.ShouldBe(new CadPoint(10, 10));
        vm.IsToolActive.ShouldBeFalse();
    }

    [Fact]
    public async Task Pline_C_JednaZatvorenaPolilinijaJedanUndo()
    {
        var vm = Open();
        vm.StartTool("PLINE");
        Click(vm, 10, 10);
        Click(vm, 60, 10);
        Click(vm, 30, 50);

        Type(vm, "C");

        Entities(vm).Count.ShouldBe(2);
        var poly = Entities(vm)[1].ShouldBeOfType<CadPolyline>();
        poly.Closed.ShouldBeTrue();
        poly.Vertices.Count.ShouldBe(3);
        await vm.UndoRequestedAsync();
        Entities(vm).Count.ShouldBe(1);
    }

    [Fact]
    public async Task Esc_ZadrzavaVecNacrtaneSegmenteIJedanUndoIhVraca()
    {
        var vm = Open();
        vm.StartTool("LINE");
        Click(vm, 10, 10);
        Click(vm, 60, 10);
        Click(vm, 30, 50);

        vm.CancelGesture().ShouldBeTrue();

        vm.IsToolActive.ShouldBeFalse();
        Entities(vm).Count.ShouldBe(3);
        vm.IsDirty.ShouldBeTrue();
        await vm.UndoRequestedAsync();
        Entities(vm).Count.ShouldBe(1);
        vm.Document!.CanUndo.ShouldBeFalse();
    }

    [Fact]
    public async Task Line_U_PonistavaZadnjiSegmentUIstomKorakuPovijesti()
    {
        var vm = Open();
        vm.StartTool("LINE");
        Type(vm, "10,10");
        Type(vm, "60,10");
        Type(vm, "60,50");

        Type(vm, "U");

        Entities(vm).Count.ShouldBe(2);
        vm.IsToolActive.ShouldBeTrue();
        Type(vm, "30,50");
        vm.FinishTool();
        Entities(vm).Count.ShouldBe(3);
        Entities(vm)[2].ShouldBeOfType<CadLine>().Start.ShouldBe(new CadPoint(60, 10));
        await vm.UndoRequestedAsync();
        Entities(vm).Count.ShouldBe(1);
    }

    [Fact]
    public void Line_EnterNaPrvomUpitu_NastavljaOdZadnjeTocke()
    {
        var vm = Open();
        vm.StartTool("LINE");
        Type(vm, "10,10");
        Type(vm, "60,10");
        vm.FinishTool();
        vm.StartTool("LINE");

        vm.FinishTool().ShouldBeTrue();

        vm.IsToolActive.ShouldBeTrue();
        Type(vm, "60,40");
        var line = Entities(vm)[^1].ShouldBeOfType<CadLine>();
        line.Start.ShouldBe(new CadPoint(60, 10));
        line.End.ShouldBe(new CadPoint(60, 40));
    }

    [Fact]
    public async Task Pline_SegmentJeOdmahStvaran_UndoUNaredbiVracaSamoZadnjiSegment_PoslijeCijeluNaredbu()
    {
        var vm = Open();
        vm.StartTool("PLINE");
        Click(vm, 10, 10);
        Click(vm, 60, 10);
        Click(vm, 60, 40);

        Entities(vm).Count.ShouldBe(2); // polilinija je odmah u crtežu
        await vm.UndoRequestedAsync(); // usred naredbe: samo zadnji segment
        Entities(vm)[1].ShouldBeOfType<CadPolyline>().Vertices.Count.ShouldBe(2);
        vm.IsToolActive.ShouldBeTrue();

        Click(vm, 90, 40);
        vm.FinishTool();
        Entities(vm)[1].ShouldBeOfType<CadPolyline>().Vertices.Count.ShouldBe(3);

        await vm.UndoRequestedAsync(); // izvan naredbe: cijela naredba
        Entities(vm).Count.ShouldBe(1);
    }

    private static CadViewerViewModel OpenWithSecondLayer(bool targetLocked)
    {
        var doc = new CadDocument("a.dxf");
        doc.AddLayer(new CadLayer("1", Locked: targetLocked));
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(100, 0)));
        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)));
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        vm.PointerPressed(new Point2(50, 0), false, false);
        vm.PointerReleased(new Point2(50, 0));
        return vm;
    }

    [Fact]
    public async Task SlojOdabira_PremjestaObjekteJednimKorakomUndo()
    {
        var vm = OpenWithSecondLayer(targetLocked: false);
        vm.SelectedCount.ShouldBe(1);
        vm.SelectionLayerName.ShouldBe("0");

        vm.ChangeSelectionLayer("1").ShouldBeTrue();

        Entities(vm).ShouldHaveSingleItem().Layer.ShouldBe("1");
        vm.SelectionLayerName.ShouldBe("1");
        vm.SelectedCount.ShouldBe(1);

        await vm.UndoRequestedAsync();
        Entities(vm).ShouldHaveSingleItem().Layer.ShouldBe("0");
    }

    [Fact]
    public void SlojOdabira_ZakljucaniOdredisniSlojJeOdbijen()
    {
        var vm = OpenWithSecondLayer(targetLocked: true);

        vm.ChangeSelectionLayer("1").ShouldBeFalse();

        Entities(vm).ShouldHaveSingleItem().Layer.ShouldBe("0");
    }

    [Fact]
    public void Rect_ZaobljenjeF_DajeZaobljenuPoliliniju()
    {
        var vm = Open();
        vm.StartTool("RECT");
        Type(vm, "F");
        Type(vm, "5");
        Click(vm, 10, 10);
        Click(vm, 60, 50);

        var poly = Entities(vm)[1].ShouldBeOfType<CadPolyline>();
        poly.Closed.ShouldBeTrue();
        poly.Vertices.Count.ShouldBe(8);
        poly.Vertices.Count(v => Math.Abs(v.Bulge) > 1e-9).ShouldBe(4);
        vm.IsToolActive.ShouldBeFalse();
    }

    [Fact]
    public void Pline_LukA_StvaraTangentniSegmentSBulgeom()
    {
        var vm = Open();
        vm.StartTool("PLINE");
        Click(vm, 20, 30);
        Type(vm, "A");
        Click(vm, 40, 50); // prva tangenta 0°, tetiva 45° → bulge = tan(22,5°)

        var poly = Entities(vm)[1].ShouldBeOfType<CadPolyline>();
        poly.Vertices.Count.ShouldBe(2);
        poly.Vertices[0].Bulge.ShouldBe(Math.Tan(Math.PI / 8), Tol);
    }

    [Fact]
    public void Trim_ShiftKlik_ProduzujeLinijuDoRuba()
    {
        var doc = new CadDocument("a.dxf");
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(30, 0)));
        doc.Add(new CadLine(0, "0", new CadPoint(50, -20), new CadPoint(50, 20)));
        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)));
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        vm.StartTool("TRIM");
        vm.FinishTool();

        vm.PointerPressed(new Point2(28, 0), false, true);

        Entities(vm).OfType<CadLine>().Any(l => Math.Abs(l.Start.X) < Tol && Math.Abs(l.End.X - 50) < Tol).ShouldBeTrue();
    }

    [Fact]
    public void Trim_ShiftProzor_ProduzujeSveKrajeUProzoru()
    {
        var doc = new CadDocument("a.dxf");
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(30, 0)));
        doc.Add(new CadLine(0, "0", new CadPoint(0, 5), new CadPoint(30, 5)));
        doc.Add(new CadLine(0, "0", new CadPoint(50, -20), new CadPoint(50, 20)));
        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)));
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        vm.StartTool("TRIM");
        vm.FinishTool();

        vm.PointerPressed(new Point2(25, 12), false, true); // prazno + Shift: prozor koji produžuje
        vm.PointerPressed(new Point2(36, -8), false, true);

        Entities(vm).OfType<CadLine>().Count(l => Math.Abs(l.End.X - 50) < Tol && Math.Abs(l.Start.X) < Tol).ShouldBe(2);
    }

    [Fact]
    public void Trim_ShiftProzor_ProduzujeObaKrajaUJednomProlazu()
    {
        var doc = new CadDocument("a.dxf");
        doc.Add(new CadLine(0, "0", new CadPoint(20, 0), new CadPoint(30, 0)));
        doc.Add(new CadLine(0, "0", new CadPoint(10, -20), new CadPoint(10, 20)));
        doc.Add(new CadLine(0, "0", new CadPoint(50, -20), new CadPoint(50, 20)));
        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)));
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        vm.StartTool("TRIM");
        vm.FinishTool();

        vm.PointerPressed(new Point2(15, 12), false, true);
        vm.PointerPressed(new Point2(35, -8), false, true);

        Entities(vm).OfType<CadLine>().Any(l => Math.Abs(l.Start.X - 10) < Tol && Math.Abs(l.End.X - 50) < Tol && Math.Abs(l.Start.Y) < Tol).ShouldBeTrue();
    }

    [Fact]
    public void Trim_ShiftProzor_ProduzujeIKadaNijedanKrajNijeUProzoru()
    {
        var doc = new CadDocument("a.dxf");
        doc.Add(new CadLine(0, "0", new CadPoint(20, 0), new CadPoint(30, 0)));
        doc.Add(new CadLine(0, "0", new CadPoint(50, -20), new CadPoint(50, 20)));
        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)));
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        vm.StartTool("TRIM");
        vm.FinishTool();

        vm.PointerPressed(new Point2(26, 6), false, true); // prozor bliže desnom kraju, bez ijednog kraja unutra
        vm.PointerPressed(new Point2(28, -6), false, true);

        Entities(vm).OfType<CadLine>().Any(l => Math.Abs(l.Start.X - 20) < Tol && Math.Abs(l.End.X - 50) < Tol).ShouldBeTrue();
    }

    [Fact]
    public void Trim_V_SkracujeSveVanjskoOdOdabraneKonture()
    {
        var doc = new CadDocument("a.dxf");
        doc.Add(new CadPolyline(0, "0", [new CadVertex(20, -10, 0), new CadVertex(60, -10, 0), new CadVertex(60, 30, 0), new CadVertex(20, 30, 0)], true));
        doc.Add(new CadLine(0, "0", new CadPoint(0, 10), new CadPoint(100, 10)));
        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)));
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        vm.StartTool("TRIM"); // kao u AutoCAD-u: rubovi se biraju NAKON pokretanja naredbe
        vm.PointerPressed(new Point2(40, -10), false, false); // odabir konture (klik na stranicu)
        vm.PointerReleased(new Point2(40, -10));
        vm.FinishTool();

        Type(vm, "V");

        Entities(vm).OfType<CadLine>().Any(l => Math.Abs(l.Start.X - 20) < Tol && Math.Abs(l.End.X - 60) < Tol).ShouldBeTrue();
    }

    [Fact]
    public void Esc_UNaredbiIzmjene_BriseOdabir()
    {
        var vm = Open();
        vm.PointerPressed(new Point2(50, 0), false, false);
        vm.PointerReleased(new Point2(50, 0));
        vm.SelectedCount.ShouldBe(1);
        vm.StartTool("MOVE");

        vm.CancelGesture().ShouldBeTrue();

        vm.IsToolActive.ShouldBeFalse();
        vm.SelectedCount.ShouldBe(0);
    }

    [Fact]
    public async Task Erase_BezOdabira_TraziOdabirIBriseNaEnterJednimKorakomUndo()
    {
        var vm = Open();
        var before = Entities(vm).Count;

        vm.StartTool("ERASE").ShouldBeTrue();
        vm.IsToolActive.ShouldBeTrue();
        vm.PointerPressed(new Point2(50, 0), false, false);
        vm.PointerReleased(new Point2(50, 0));
        vm.FinishTool().ShouldBeTrue();

        vm.IsToolActive.ShouldBeFalse();
        Entities(vm).Count.ShouldBe(before - 1);
        vm.SelectedCount.ShouldBe(0);

        await vm.UndoRequestedAsync();
        Entities(vm).Count.ShouldBe(before);
    }

    [Theory]
    [InlineData("L", "LINE")]
    [InlineData("line", "LINE")]
    [InlineData("pl", "PLINE")]
    [InlineData("REC", "RECT")]
    [InlineData("c", "CIRCLE")]
    public void NaredbeniRedak_AliasIliNaziv_PokrecuNaredbu(string typed, string tool)
    {
        var vm = Open();

        vm.EnterCoordinates(typed).ShouldBeTrue();

        vm.IsToolActive.ShouldBeTrue();
        vm.CommandLineText.ShouldContain("Naredba: " + tool);
    }

    [Fact]
    public void NaredbeniRedak_U_PonistavaZadnjuNaredbu()
    {
        var vm = Open();
        var before = Entities(vm).Count;
        vm.EnterCoordinates("E").ShouldBeTrue();
        vm.PointerPressed(new Point2(50, 0), false, false);
        vm.PointerReleased(new Point2(50, 0));
        vm.FinishTool().ShouldBeTrue();
        Entities(vm).Count.ShouldBe(before - 1);

        vm.EnterCoordinates("U").ShouldBeTrue();

        Entities(vm).Count.ShouldBe(before);
    }

    [Fact]
    public void NaredbeniRedak_EnterNakonU_PonavljaUndoANeStaruNaredbu()
    {
        var vm = Open(vertical: true);
        var before = Entities(vm).Count;
        foreach (var x in new[] { 50.0, 10.0 })
        {
            vm.EnterCoordinates("E").ShouldBeTrue();
            vm.PointerPressed(new Point2(x, 0), false, false);
            vm.PointerReleased(new Point2(x, 0));
            vm.FinishTool().ShouldBeTrue();
        }

        Entities(vm).Count.ShouldBe(before - 2);
        vm.EnterCoordinates("U").ShouldBeTrue();
        Entities(vm).Count.ShouldBe(before - 1);

        vm.EnterCoordinates(string.Empty).ShouldBeTrue();

        vm.IsToolActive.ShouldBeFalse();
        Entities(vm).Count.ShouldBe(before);
    }

    [Fact]
    public void ZadaneVrsteSnapa_PrimjenjujuSePriOtvaranjuCrteza_AneOdmah()
    {
        var vm = Open();
        var before = vm.SnapKinds;
        var chosen = CadSnapKinds.Perpendicular | CadSnapKinds.Quadrant;

        vm.UseDefaultSnapKinds(chosen);

        vm.DefaultSnapKinds.ShouldBe(chosen);
        vm.SnapKinds.ShouldBe(before); // tekuće trajne vrste se ne diraju

        vm.Close();
        vm.Open("a.dxf"); // novi crtež počinje sa zadanim vrstama

        vm.SnapKinds.ShouldBe(chosen);
    }

    [Fact]
    public void NaredbeniRedak_NepoznataNaredba_JavljaIJeNePokrece()
    {
        var vm = Open();

        vm.EnterCoordinates("QQ").ShouldBeFalse();

        vm.IsToolActive.ShouldBeFalse();
        vm.CommandLineText.ShouldContain("Nepoznata naredba: QQ");
    }

    [Fact]
    public void NaredbeniRedak_PrazanUnos_PonavljaZadnjuNaredbu()
    {
        var vm = Open();
        vm.EnterCoordinates("L").ShouldBeTrue();
        vm.CancelGesture();
        vm.CancelGesture();
        vm.IsToolActive.ShouldBeFalse();

        vm.EnterCoordinates(string.Empty).ShouldBeTrue();

        vm.IsToolActive.ShouldBeTrue();
    }

    [Fact]
    public void NaredbeniRedak_KorisnickiAlias_Radi()
    {
        var vm = Open();
        vm.UseAliases(CadAliasTable.WithUser(new Dictionary<string, string> { ["KR"] = "CIRCLE" }));

        vm.EnterCoordinates("kr").ShouldBeTrue();

        vm.CommandLineText.ShouldContain("Naredba: CIRCLE");
    }

    [Fact]
    public void Erase_SVecOdabranim_BriseOdmahBezNaredbe()
    {
        var vm = Open();
        var before = Entities(vm).Count;
        vm.PointerPressed(new Point2(50, 0), false, false);
        vm.PointerReleased(new Point2(50, 0));
        vm.SelectedCount.ShouldBe(1);

        vm.StartTool("ERASE").ShouldBeTrue();

        vm.IsToolActive.ShouldBeFalse();
        Entities(vm).Count.ShouldBe(before - 1);
        vm.SelectedCount.ShouldBe(0);
    }

    [Fact]
    public void Pline_Esc_ZadrzavaPolilinijuAkoImaBarenDvijeTocke()
    {
        var vm = Open();
        vm.StartTool("PLINE");
        Type(vm, "10,10");
        vm.CancelGesture();
        Entities(vm).Count.ShouldBe(1); // jedna točka nije polilinija

        vm.StartTool("PLINE");
        Type(vm, "10,10");
        Type(vm, "60,10");
        Type(vm, "60,40");
        vm.CancelGesture();

        Entities(vm).Count.ShouldBe(2);
        Entities(vm)[1].ShouldBeOfType<CadPolyline>().Vertices.Count.ShouldBe(3);
    }

    [Fact]
    public void Circle_SredisteIUpisaniPolumjer()
    {
        var vm = Open();
        vm.StartTool("CIRCLE");
        Click(vm, 50, 50);

        Type(vm, "12");

        var circle = Entities(vm)[1].ShouldBeOfType<CadCircle>();
        circle.Center.ShouldBe(new CadPoint(50, 50));
        circle.Radius.ShouldBe(12, Tol);
        vm.IsToolActive.ShouldBeFalse();
    }

    [Fact]
    public void Rect_RelativniKut_StvaraZatvorenuPoliliniju()
    {
        var vm = Open();
        vm.StartTool("RECT");
        Click(vm, 10, 10);

        Type(vm, "@20,30");

        var poly = Entities(vm)[1].ShouldBeOfType<CadPolyline>();
        poly.Closed.ShouldBeTrue();
        poly.Vertices.Count.ShouldBe(4);
        poly.Vertices[2].X.ShouldBe(30, Tol);
        poly.Vertices[2].Y.ShouldBe(40, Tol);
    }

    [Fact]
    public void Arc_TriTocke_SuprotnoOdKazaljkeKadSrednjaTockaTakoOdredi()
    {
        var vm = Open();
        vm.StartTool("ARC");
        Type(vm, "30,10");
        Type(vm, "20,20");
        Type(vm, "10,10");

        var arc = Entities(vm)[1].ShouldBeOfType<CadArc>();
        arc.Center.X.ShouldBe(20, Tol);
        arc.Center.Y.ShouldBe(10, Tol);
        arc.Radius.ShouldBe(10, Tol);
        arc.StartAngle.ShouldBe(0, Tol);
        arc.EndAngle.ShouldBe(180, Tol);
    }

    [Fact]
    public void Ellipse_OsIPolovicaDrugeOsiBrojem()
    {
        var vm = Open();
        vm.StartTool("ELLIPSE");
        Type(vm, "10,50");
        Type(vm, "50,50");

        Type(vm, "8");

        var ellipse = Entities(vm)[1].ShouldBeOfType<CadEllipse>();
        ellipse.Center.X.ShouldBe(30, Tol);
        ellipse.MajorRadius.ShouldBe(20, Tol);
        ellipse.Ratio.ShouldBe(0.4, Tol);
    }

    [Fact]
    public async Task Move_PreuzimaOdabir_IstiIdJedanUndo()
    {
        var vm = Open();
        var original = (CadLine)Entities(vm)[0];
        vm.SelectAll();
        vm.StartTool("MOVE");
        Type(vm, "0,0");

        Type(vm, "@10,5");

        vm.IsToolActive.ShouldBeFalse();
        var moved = Entities(vm).ShouldHaveSingleItem().ShouldBeOfType<CadLine>();
        moved.Id.ShouldBe(original.Id);
        moved.Start.ShouldBe(new CadPoint(10, 5));
        moved.End.ShouldBe(new CadPoint(110, 5));
        await vm.UndoRequestedAsync();
        Entities(vm).ShouldHaveSingleItem().ShouldBe(original);
    }

    [Fact]
    public void Move_BezOdabira_TrebaOdabirINeMijenjaNista()
    {
        var vm = Open();
        vm.StartTool("MOVE");

        vm.FinishTool().ShouldBeTrue();

        vm.IsToolActive.ShouldBeTrue(); // naredba čeka odabir
        vm.CommandLineText.ShouldContain("odaberite");
        vm.CancelGesture();
        vm.IsToolActive.ShouldBeFalse();
        vm.Document!.CanUndo.ShouldBeFalse();
    }

    [Fact]
    public async Task Copy_ViseOdredista_SvakaKopijaJedanKorak()
    {
        var vm = Open();
        vm.SelectAll();
        vm.StartTool("COPY");
        Type(vm, "M");
        Type(vm, "0,0");
        Type(vm, "@0,10");
        Type(vm, "@0,20");

        vm.FinishTool();

        Entities(vm).Count.ShouldBe(3);
        await vm.UndoRequestedAsync();
        Entities(vm).Count.ShouldBe(2);
        await vm.UndoRequestedAsync();
        Entities(vm).Count.ShouldBe(1);
    }

    [Fact]
    public void Rotate_UpisaniStupnjevi_OkoBaznojTocke()
    {
        var vm = Open();
        vm.SelectAll();
        vm.StartTool("ROTATE");
        Type(vm, "0,0");

        Type(vm, "90");

        var rotated = Entities(vm).ShouldHaveSingleItem().ShouldBeOfType<CadLine>();
        rotated.End.X.ShouldBe(0, Tol);
        rotated.End.Y.ShouldBe(100, Tol);
    }

    [Fact]
    public void Rotate_OpcijaC_ZadrzavaIzvornikIDodajeRotiranuKopiju()
    {
        var vm = Open();
        vm.SelectAll();
        vm.StartTool("ROTATE");
        Type(vm, "0,0");
        Type(vm, "C");

        Type(vm, "90");

        Entities(vm).Count.ShouldBe(2);
        Entities(vm)[0].ShouldBeOfType<CadLine>().End.X.ShouldBe(100, Tol);
        var copy = Entities(vm)[1].ShouldBeOfType<CadLine>();
        copy.End.X.ShouldBe(0, Tol);
        copy.End.Y.ShouldBe(100, Tol);
    }

    [Fact]
    public void Scale_OpcijaC_ZadrzavaIzvornikIDodajeUvecanuKopiju()
    {
        var vm = Open();
        vm.SelectAll();
        vm.StartTool("SCALE");
        Type(vm, "0,0");
        Type(vm, "C");

        Type(vm, "2");

        Entities(vm).Count.ShouldBe(2);
        Entities(vm)[0].ShouldBeOfType<CadLine>().End.X.ShouldBe(100, Tol);
        Entities(vm)[1].ShouldBeOfType<CadLine>().End.X.ShouldBe(200, Tol);
    }

    [Fact]
    public void Offset_OpcijaE_BriseIzvorNakonOdmaka()
    {
        var vm = Open();
        vm.StartTool("OFFSET");
        Type(vm, "E");
        Type(vm, "Y");
        Type(vm, "5");
        Click(vm, 50, 0);
        Click(vm, 30, 20);

        vm.FinishTool();

        var only = Entities(vm).ShouldHaveSingleItem().ShouldBeOfType<CadLine>();
        only.Start.Y.ShouldBe(5, Tol);
    }

    [Fact]
    public void Offset_OpcijaM_PraviViseOdmakaOdIstogObjekta()
    {
        var vm = Open();
        vm.StartTool("OFFSET");
        Type(vm, "5");
        Click(vm, 50, 0);
        Type(vm, "M");
        Click(vm, 30, 20);
        Click(vm, 30, -20);

        vm.FinishTool();

        Entities(vm).Count.ShouldBe(3);
    }

    [Fact]
    public void Copy_OpcijaA_NizSRazmakom()
    {
        var vm = Open();
        vm.SelectAll();
        vm.StartTool("COPY");
        Type(vm, "0,0");
        Type(vm, "A");
        Type(vm, "3");

        Type(vm, "0,10");

        Entities(vm).Count.ShouldBe(3);
        Entities(vm).OfType<CadLine>().Select(l => l.Start.Y).OrderBy(y => y).ToArray().ShouldBe([0.0, 10.0, 20.0]);
    }

    [Fact]
    public void Copy_OpcijaA_Fit_RasporedujeDoZadnjeTocke()
    {
        var vm = Open();
        vm.SelectAll();
        vm.StartTool("COPY");
        Type(vm, "0,0");
        Type(vm, "A");
        Type(vm, "3");
        Type(vm, "F");

        Type(vm, "0,40");

        Entities(vm).OfType<CadLine>().Select(l => l.Start.Y).OrderBy(y => y).ToArray().ShouldBe([0.0, 20.0, 40.0]);
    }

    [Fact]
    public void Rect_OpcijaD_ZadajeDimenzije_KursorBiraKvadrant()
    {
        var vm = Open();
        vm.StartTool("RECT");
        Type(vm, "D");
        Type(vm, "10");
        Type(vm, "20");
        Type(vm, "0,0");

        Click(vm, 5, 5);

        var rect = Entities(vm)[1].ShouldBeOfType<CadPolyline>();
        rect.Vertices[2].X.ShouldBe(10, Tol);
        rect.Vertices[2].Y.ShouldBe(20, Tol);
    }

    [Fact]
    public void Rect_OpcijaA_PovrsinaIDuljina_DajeDrugiBrid()
    {
        var vm = Open();
        vm.StartTool("RECT");
        Type(vm, "A");
        Type(vm, "200");
        Type(vm, "L");
        Type(vm, "10");
        Type(vm, "50,50");

        Click(vm, 60, 60);

        var rect = Entities(vm)[1].ShouldBeOfType<CadPolyline>();
        rect.Vertices[2].X.ShouldBe(60, Tol);
        rect.Vertices[2].Y.ShouldBe(70, Tol);
    }

    [Fact]
    public void Rect_OpcijaR_ZakreceOkoPrvogKuta()
    {
        var vm = Open();
        vm.StartTool("RECT");
        Type(vm, "R");
        Type(vm, "90");
        Type(vm, "0,0");

        Click(vm, 10, 5);

        var rect = Entities(vm)[1].ShouldBeOfType<CadPolyline>();
        rect.Vertices[1].X.ShouldBe(0, Tol);
        rect.Vertices[1].Y.ShouldBe(5, Tol);
        rect.Vertices[2].X.ShouldBe(10, Tol);
        rect.Vertices[2].Y.ShouldBe(5, Tol);
    }

    [Fact]
    public void Pline_OpcijaL_DodajeSegmentZadaneDuljineUSmjeruPrethodnog()
    {
        var vm = Open();
        vm.StartTool("PLINE");
        Type(vm, "0,50");
        Type(vm, "10,50");
        Type(vm, "L");
        Type(vm, "5");

        vm.FinishTool();

        var pline = Entities(vm)[1].ShouldBeOfType<CadPolyline>();
        pline.Vertices.Count.ShouldBe(3);
        pline.Vertices[2].X.ShouldBe(15, Tol);
        pline.Vertices[2].Y.ShouldBe(50, Tol);
    }

    [Fact]
    public void Mirror_StvaraZrcaljenuKopijuIzvornikOstaje()
    {
        var vm = Open();
        vm.SelectAll();
        vm.StartTool("MIRROR");
        Type(vm, "0,0");
        Type(vm, "0,10");

        vm.FinishTool(); // Enter = zadano N (izvornici ostaju)

        Entities(vm).Count.ShouldBe(2);
        var original = Entities(vm)[0].ShouldBeOfType<CadLine>();
        original.End.ShouldBe(new CadPoint(100, 0));
        var mirrored = Entities(vm)[1].ShouldBeOfType<CadLine>();
        mirrored.End.X.ShouldBe(-100, Tol);
        mirrored.End.Y.ShouldBe(0, Tol);
    }

    [Fact]
    public void Offset_OdmakMetaStrana_StvaraParalelu()
    {
        var vm = Open();
        vm.StartTool("OFFSET");
        Type(vm, "5");
        Click(vm, 50, 0); // meta
        Click(vm, 30, 20); // strana

        vm.FinishTool();

        Entities(vm).Count.ShouldBe(2);
        var parallel = Entities(vm)[1].ShouldBeOfType<CadLine>();
        parallel.Start.Y.ShouldBe(5, Tol);
        parallel.End.Y.ShouldBe(5, Tol);
        parallel.End.X.ShouldBe(100, Tol);
    }

    [Fact]
    public async Task Trim_UklanjaDioDoSjecista_JedanKorak()
    {
        var vm = Open(vertical: true);
        vm.StartTool("TRIM");
        vm.FinishTool(); // Enter na odabiru rubova: svi objekti

        Click(vm, 80, 0);
        vm.FinishTool();

        Entities(vm).Count.ShouldBe(2);
        Entities(vm).OfType<CadLine>().Any(l => Math.Abs(l.End.X - 100) < Tol || Math.Abs(l.Start.X - 100) < Tol).ShouldBeFalse();
        Entities(vm).OfType<CadLine>().Any(l => Math.Abs(l.Start.Y) < Tol && Math.Abs(l.End.Y) < Tol && Math.Abs(l.End.X - 50) < Tol)
            .ShouldBeTrue();
        await vm.UndoRequestedAsync();
        Entities(vm).OfType<CadLine>().Any(l => Math.Abs(l.End.X - 100) < Tol).ShouldBeTrue();
    }

    [Fact]
    public void F3_UsredNaredbe_MarkerNestajeIOdmahSeVraca()
    {
        var vm = Open();
        vm.StartTool("LINE");
        vm.PointerHovered(new Point2(99.5, 0.4));
        vm.Viewport.Scene.SnapOverlay.ShouldNotBeNull().Kind.ShouldBe("END");

        vm.ToggleOsnap(); // bez ikakvog pomaka miša
        vm.Viewport.Scene.SnapOverlay.ShouldBeNull();

        vm.ToggleOsnap();
        vm.Viewport.Scene.SnapOverlay.ShouldNotBeNull().Kind.ShouldBe("END");
    }

    [Fact]
    public void Line_PrviKlikSeHvataNaKrajnjuTockuPostojeceDuzine()
    {
        var vm = Open();
        vm.StartTool("LINE");
        Click(vm, 99.5, 0.4);
        Click(vm, 150, 50);

        vm.FinishTool();

        Entities(vm)[1].ShouldBeOfType<CadLine>().Start.ShouldBe(new CadPoint(100, 0));
    }

    [Fact]
    public async Task Undo_JeBlokiranDokNaredbaTraje()
    {
        var vm = Open();
        vm.StartTool("LINE");
        Type(vm, "10,10");
        Type(vm, "20,20");
        vm.FinishTool();
        vm.CanUndo.ShouldBeTrue();

        vm.StartTool("CIRCLE");
        vm.CanUndo.ShouldBeFalse();
        vm.CancelGesture();

        vm.CanUndo.ShouldBeTrue();
        await vm.UndoRequestedAsync();
        Entities(vm).Count.ShouldBe(1);
    }

    [Fact]
    public void PromjenaNaredbeUsredUnosa_OdbacujeStaruBezTraga()
    {
        var vm = Open();
        vm.StartTool("LINE");
        Click(vm, 10, 10);

        vm.StartTool("CIRCLE");

        vm.ActiveToolName.ShouldBe("CIRCLE");
        Entities(vm).Count.ShouldBe(1);
        vm.Document!.CanUndo.ShouldBeFalse();
        vm.CancelGesture();
        vm.ActiveToolName.ShouldBeNull();
    }

    [Fact]
    public void NoviCrtez_PrazanJeDokumentIMozeSeCrtatiUnosomKoordinata()
    {
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(null, "x")));

        vm.NewDrawing();

        vm.HasDocument.ShouldBeTrue();
        Entities(vm).Count.ShouldBe(0);
        vm.IsDirty.ShouldBeFalse();
        vm.StartTool("LINE").ShouldBeTrue();
        Type(vm, "0,0");
        Type(vm, "10,10");
        Type(vm, string.Empty);
        Entities(vm).Count.ShouldBe(1);
        vm.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public void Pregled_PokazujeGumicuDokNaredbaTrajeINestajeNaEsc()
    {
        var vm = Open();
        vm.StartTool("LINE");
        Click(vm, 10, 10);

        vm.PointerHovered(new Point2(50, 30));

        vm.Viewport.Scene.Preview.Count.ShouldBe(1);
        Entities(vm).Count.ShouldBe(1); // pregled nije u dokumentu
        vm.CancelGesture();
        vm.Viewport.Scene.Preview.Count.ShouldBe(0);
    }

    [Fact]
    public void Enter_BezNaredbe_PonavljaZadnjuNaredbu()
    {
        var vm = Open();
        vm.StartTool("LINE");
        Type(vm, "10,10");
        Type(vm, "20,20");
        vm.FinishTool();
        vm.IsToolActive.ShouldBeFalse();

        vm.RepeatLastTool().ShouldBeTrue();

        vm.ActiveToolName.ShouldBe("LINE");
        vm.RepeatLastTool().ShouldBeFalse(); // već aktivna
    }

    [Fact]
    public void Circle_3P_KruzniceKrozTriTocke()
    {
        var vm = Open();
        vm.StartTool("CIRCLE");
        Type(vm, "3P");
        Type(vm, "0,10");
        Type(vm, "10,0");
        Type(vm, "0,-10");

        var circle = Entities(vm)[^1].ShouldBeOfType<CadCircle>();
        circle.Center.X.ShouldBe(0, Tol);
        circle.Center.Y.ShouldBe(0, Tol);
        circle.Radius.ShouldBe(10, Tol);
        vm.IsToolActive.ShouldBeFalse();
    }

    [Fact]
    public void Circle_2P_KrajeviPromjera()
    {
        var vm = Open();
        vm.StartTool("CIRCLE");
        Type(vm, "2P");
        Type(vm, "0,20");
        Type(vm, "10,20");

        var circle = Entities(vm)[^1].ShouldBeOfType<CadCircle>();
        circle.Center.X.ShouldBe(5, Tol);
        circle.Radius.ShouldBe(5, Tol);
    }

    [Fact]
    public void Circle_D_ZadajePromjerUmjestoPolumjera()
    {
        var vm = Open();
        vm.StartTool("CIRCLE");
        Type(vm, "5,25");
        Type(vm, "D");
        Type(vm, "8");

        Entities(vm)[^1].ShouldBeOfType<CadCircle>().Radius.ShouldBe(4, Tol);
    }

    [Fact]
    public void Circle_Ttr_DvijeTangenteIPolumjer_BiraRjesenjeUzKlikove()
    {
        var vm = Open(vertical: true);
        vm.StartTool("CIRCLE");
        Type(vm, "TTR");
        Click(vm, 70, 0);
        Click(vm, 50, 10);
        Type(vm, "10");

        var circle = Entities(vm)[^1].ShouldBeOfType<CadCircle>();
        circle.Center.X.ShouldBe(60, Tol);
        circle.Center.Y.ShouldBe(10, Tol);
        circle.Radius.ShouldBe(10, Tol);
    }

    [Fact]
    public void Ortho_OgranicavaKlikNaVodoravnoIliOkomitoOdPrethodneTocke_AUpisanaTockaNe()
    {
        var vm = Open();
        vm.StartTool("LINE");
        Type(vm, "10,10");
        vm.ToggleOrtho();
        vm.IsOrthoOn.ShouldBeTrue();

        Click(vm, 60, 14);
        var horizontal = Entities(vm)[^1].ShouldBeOfType<CadLine>();
        horizontal.End.X.ShouldBe(60, Tol);
        horizontal.End.Y.ShouldBe(10, Tol);

        Click(vm, 63, 55);
        var vertical = Entities(vm)[^1].ShouldBeOfType<CadLine>();
        vertical.End.X.ShouldBe(60, Tol);
        vertical.End.Y.ShouldBe(55, Tol);

        Type(vm, "70,58");
        Entities(vm)[^1].ShouldBeOfType<CadLine>().End.ShouldBe(new CadPoint(70, 58));
    }

    [Fact]
    public void Trim_RubKojiJeSkracen_OstajeRubZaSljedeciKlik()
    {
        var doc = new CadDocument("a.dxf");
        doc.Add(new CadCircle(0, "0", new CadPoint(0, 0), 30));
        doc.Add(new CadCircle(0, "0", new CadPoint(40, 0), 30));
        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)));
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        vm.StartTool("TRIM");
        vm.SelectAll(); // obje kružnice su rubovi
        vm.FinishTool();

        Click(vm, 30, 0); // unutarnji luk prve kružnice
        Click(vm, 10, 0); // unutarnji luk druge kružnice: rub je u međuvremenu zamijenjen lukom, ali mora i dalje vrijediti

        Entities(vm).OfType<CadCircle>().ShouldBeEmpty();
        Entities(vm).OfType<CadArc>().Count().ShouldBe(2);
    }

    [Fact]
    public void Trim_Ograda_SkracujeSveStoPrelazi()
    {
        var vm = Open(vertical: true);
        vm.StartTool("TRIM");
        vm.FinishTool();

        Type(vm, "F");
        Type(vm, "80,-5");
        Type(vm, "80,5");
        vm.FinishTool();

        vm.IsToolActive.ShouldBeTrue();
        Entities(vm).Count.ShouldBe(2);
        Entities(vm).OfType<CadLine>().Any(l => Math.Abs(l.Start.Y) < Tol && Math.Abs(l.End.Y) < Tol && Math.Abs(l.End.X - 50) < Tol)
            .ShouldBeTrue();
    }

    [Fact]
    public void Trim_KlikUPrazno_ZapocinjeProzorBezOpcijeC()
    {
        var vm = Open(vertical: true);
        vm.StartTool("TRIM");
        vm.FinishTool();

        vm.PointerPressed(new Point2(80, -5), false, false);
        vm.PointerPressed(new Point2(90, 5), false, false);

        vm.IsToolActive.ShouldBeTrue();
        Entities(vm).OfType<CadLine>().Any(l => Math.Abs(l.Start.Y) < Tol && Math.Abs(l.End.Y) < Tol && Math.Abs(l.End.X - 50) < Tol)
            .ShouldBeTrue();
    }

    [Fact]
    public void Trim_U_PonistavaZadnjeSkracivanje()
    {
        var vm = Open(vertical: true);
        vm.StartTool("TRIM");
        vm.FinishTool();
        Click(vm, 80, 0);
        Entities(vm).OfType<CadLine>().Any(l => Math.Abs(l.End.X - 100) < Tol).ShouldBeFalse();

        Type(vm, "U");

        Entities(vm).OfType<CadLine>().Any(l => Math.Abs(l.End.X - 100) < Tol).ShouldBeTrue();
        vm.IsToolActive.ShouldBeTrue();
    }

    [Fact]
    public void Trim_RubProduzen_SkracujeNaImplicitnomSjecistu()
    {
        var doc = new CadDocument("a.dxf");
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(100, 0)));
        doc.Add(new CadLine(0, "0", new CadPoint(50, 5), new CadPoint(50, 20)));
        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)));
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        vm.StartTool("TRIM");
        vm.FinishTool();

        Click(vm, 80, 0);
        Entities(vm).OfType<CadLine>().Any(l => Math.Abs(l.End.X - 100) < Tol).ShouldBeTrue(); // nema stvarnog sjecišta

        Type(vm, "E");
        Click(vm, 80, 0);

        Entities(vm).OfType<CadLine>().Any(l => Math.Abs(l.End.X - 100) < Tol).ShouldBeFalse();
        Entities(vm).OfType<CadLine>().Any(l => Math.Abs(l.End.Y) < Tol && Math.Abs(l.End.X - 50) < Tol).ShouldBeTrue();
    }

    [Fact]
    public void Move_EnterNaDrugojTocki_PrvaTockaJePomak()
    {
        var vm = Open();
        vm.SelectAll();
        vm.StartTool("MOVE");
        Type(vm, "7,3");

        vm.FinishTool();

        var moved = Entities(vm).ShouldHaveSingleItem().ShouldBeOfType<CadLine>();
        moved.Start.ShouldBe(new CadPoint(7, 3));
        vm.IsToolActive.ShouldBeFalse();
    }

    [Fact]
    public void Copy_ZadanoJednaKopijaITadaKraj()
    {
        var vm = Open();
        vm.SelectAll();
        vm.StartTool("COPY");
        Type(vm, "0,0");

        Type(vm, "@0,10");

        Entities(vm).Count.ShouldBe(2);
        vm.IsToolActive.ShouldBeFalse();
    }

    [Fact]
    public void Rotate_Reference_RotacijaJeRazlikaNovogIReferentnogKuta()
    {
        var vm = Open();
        vm.SelectAll();
        vm.StartTool("ROTATE");
        Type(vm, "0,0");
        Type(vm, "R");
        Type(vm, "30");

        Type(vm, "120");

        var rotated = Entities(vm).ShouldHaveSingleItem().ShouldBeOfType<CadLine>();
        rotated.End.X.ShouldBe(0, Tol);
        rotated.End.Y.ShouldBe(100, Tol);
    }

    [Fact]
    public void Mirror_Y_BrisaIzvornike()
    {
        var vm = Open();
        vm.SelectAll();
        vm.StartTool("MIRROR");
        Type(vm, "0,0");
        Type(vm, "0,10");

        Type(vm, "Y");

        var mirrored = Entities(vm).ShouldHaveSingleItem().ShouldBeOfType<CadLine>();
        mirrored.End.X.ShouldBe(-100, Tol);
    }

    [Fact]
    public void Offset_T_OdmakKrozZadanuTocku()
    {
        var vm = Open();
        vm.StartTool("OFFSET");
        vm.FinishTool(); // Enter na prvom upitu = zadano T (Through)
        Click(vm, 50, 0);

        Click(vm, 30, 12);

        var shifted = Entities(vm)[^1].ShouldBeOfType<CadLine>();
        shifted.Start.Y.ShouldBe(12, Tol);
        shifted.End.Y.ShouldBe(12, Tol);
    }

    [Fact]
    public void Arc_C_SredisteProtivPocetkaIKraja()
    {
        var vm = Open();
        vm.StartTool("ARC");
        Type(vm, "C");
        Type(vm, "0,50");
        Type(vm, "10,50");
        Type(vm, "0,60");

        var arc = Entities(vm)[^1].ShouldBeOfType<CadArc>();
        arc.Center.Y.ShouldBe(50, Tol);
        arc.Radius.ShouldBe(10, Tol);
        arc.StartAngle.ShouldBe(0, Tol);
        arc.EndAngle.ShouldBe(90, Tol);
    }

    [Fact]
    public void Ellipse_C_SredisteOsIDrugaOs()
    {
        var vm = Open();
        vm.StartTool("ELLIPSE");
        Type(vm, "C");
        Type(vm, "0,50");
        Type(vm, "20,50");
        Type(vm, "0,60");

        var ellipse = Entities(vm)[^1].ShouldBeOfType<CadEllipse>();
        ellipse.Center.Y.ShouldBe(50, Tol);
        ellipse.MajorRadius.ShouldBe(20, Tol);
        ellipse.MinorRadius.ShouldBe(10, Tol);
    }

    [Fact]
    public void Ellipse_A_EliptickiLukPoKutovima()
    {
        var vm = Open();
        vm.StartTool("ELLIPSE");
        Type(vm, "A");
        Type(vm, "0,50");
        Type(vm, "40,50");
        Type(vm, "20,60");
        Type(vm, "0");
        Type(vm, "90");

        var arc = Entities(vm)[^1].ShouldBeOfType<CadEllipse>();
        arc.IsFull.ShouldBeFalse();
        arc.StartParameter.ShouldBe(0, Tol);
        arc.EndParameter.ShouldBe(Math.PI / 2, 1e-6);
    }

    [Fact]
    public void Grid_Lwt_PostavljajuPrikazNaSceniBezPromjeneDokumenta()
    {
        var vm = Open();
        var revision = vm.Document!.Revision;

        vm.ToggleGrid();
        vm.ToggleLwt();

        vm.Viewport.Scene.GridStep.ShouldBe(CadViewerViewModel.GridSpacing);
        vm.Viewport.Scene.ShowLineweights.ShouldBeTrue();
        vm.ToggleGrid();
        vm.Viewport.Scene.GridStep.ShouldBe(0);
        vm.Document.Revision.ShouldBe(revision);
        vm.IsDirty.ShouldBeFalse();
    }
}
