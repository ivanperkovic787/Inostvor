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
        Entities(vm).Count.ShouldBe(1); // do potvrde u dokumentu nema ničega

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
    public void Esc_OdbacujeNedovrsenuGeometrijuBezTraga()
    {
        var vm = Open();
        var revision = vm.Document!.Revision;
        vm.StartTool("LINE");
        Click(vm, 10, 10);
        Click(vm, 60, 10);

        vm.CancelGesture().ShouldBeTrue();

        vm.IsToolActive.ShouldBeFalse();
        Entities(vm).Count.ShouldBe(1);
        vm.Document.Revision.ShouldBe(revision);
        vm.Document.CanUndo.ShouldBeFalse();
        vm.IsDirty.ShouldBeFalse();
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
    public void Mirror_StvaraZrcaljenuKopijuIzvornikOstaje()
    {
        var vm = Open();
        vm.SelectAll();
        vm.StartTool("MIRROR");
        Type(vm, "0,0");

        Type(vm, "0,10");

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
}
