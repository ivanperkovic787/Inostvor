using Inostvor.Cad;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>EXTEND, FILLET, CHAMFER, POLYGON i STRETCH u pregledniku: tok naredbe, opcije, aliasi i jedan korak Undo-a.</summary>
public sealed class CadCornerToolsViewModelTests
{
    private const double Tol = 1e-6;

    private sealed class FuncLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

    private static CadViewerViewModel Open(params CadEntity[] entities)
    {
        var doc = new CadDocument("a.dxf");
        foreach (var entity in entities)
        {
            doc.Add(entity);
        }

        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)));
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        return vm;
    }

    private static CadLine Line(double x1, double y1, double x2, double y2) => new(0, "0", new CadPoint(x1, y1), new CadPoint(x2, y2));

    private static void Type(CadViewerViewModel vm, string text) => vm.EnterCoordinates(text).ShouldBeTrue();

    private static void Click(CadViewerViewModel vm, double x, double y, bool shift = false) => vm.PointerPressed(new Point2(x, y), false, shift).ShouldBeTrue();

    private static IReadOnlyList<CadEntity> Entities(CadViewerViewModel vm) => vm.Document!.Entities;

    private static CadViewerViewModel Corner() => Open(Line(0, 0, 100, 0), Line(0, 0, 0, 100));

    // ------------------------------------------------------------------------------------------------ EXTEND

    [Fact]
    public void Extend_KlikBlizuKraja_ProduzujeDoRuba()
    {
        var vm = Open(Line(0, 0, 30, 0), Line(50, -20, 50, 20));
        vm.StartTool("EXTEND").ShouldBeTrue();
        vm.FinishTool(); // rubovi: svi objekti

        Click(vm, 28, 0);

        Entities(vm).OfType<CadLine>().Any(l => Math.Abs(l.Start.X) < Tol && Math.Abs(l.End.X - 50) < Tol).ShouldBeTrue();
    }

    [Fact]
    public void Extend_ShiftKlik_SkracujeUmjestoProduzivanja()
    {
        var vm = Open(Line(0, 0, 100, 0), Line(50, -20, 50, 20));
        vm.StartTool("EXTEND");
        vm.FinishTool();

        Click(vm, 80, 0, shift: true);

        Entities(vm).OfType<CadLine>().Any(l => Math.Abs(l.Start.X) < Tol && Math.Abs(l.End.X - 50) < Tol && Math.Abs(l.End.Y) < Tol).ShouldBeTrue();
    }

    // ------------------------------------------------------------------------------------------------ FILLET

    [Fact]
    public async Task Fillet_DvijeDuzine_ZaobljujeUJednomKoraku()
    {
        var vm = Corner();
        vm.StartTool("FILLET").ShouldBeTrue();
        Type(vm, "R");
        Type(vm, "10");

        Click(vm, 50, 0);
        Click(vm, 0, 50);

        vm.IsToolActive.ShouldBeFalse();
        Entities(vm).Count.ShouldBe(3);
        var arc = Entities(vm).OfType<CadArc>().ShouldHaveSingleItem();
        arc.Radius.ShouldBe(10, Tol);
        arc.Center.X.ShouldBe(10, Tol);
        arc.Center.Y.ShouldBe(10, Tol);
        Entities(vm).OfType<CadLine>().Any(l => Math.Abs(l.Start.X - 10) < Tol && Math.Abs(l.End.X - 100) < Tol).ShouldBeTrue();

        await vm.UndoRequestedAsync();
        Entities(vm).Count.ShouldBe(2);
        Entities(vm).OfType<CadLine>().All(l => Math.Abs(l.Start.X) < Tol && Math.Abs(l.Start.Y) < Tol).ShouldBeTrue();
    }

    [Fact]
    public void Fillet_ShiftNaDrugomKliku_DajeOstarKut()
    {
        var vm = Open(Line(0, 0, 40, 0), Line(60, 10, 60, 50));
        vm.StartTool("FILLET");
        Type(vm, "R");
        Type(vm, "10");

        Click(vm, 20, 0);
        Click(vm, 60, 30, shift: true);

        Entities(vm).OfType<CadArc>().ShouldBeEmpty();
        var lines = Entities(vm).OfType<CadLine>().ToList();
        lines.Any(l => Math.Abs(l.End.X - 60) < Tol && Math.Abs(l.End.Y) < Tol).ShouldBeTrue();
        lines.Any(l => Math.Abs(l.Start.X - 60) < Tol && Math.Abs(l.Start.Y) < Tol).ShouldBeTrue();
    }

    [Fact]
    public void Fillet_OpcijaP_ZaobljujeSveVrhovePolilinije()
    {
        var rect = new CadPolyline(0, "0", [new CadVertex(0, 0, 0), new CadVertex(100, 0, 0), new CadVertex(100, 50, 0), new CadVertex(0, 50, 0)], true);
        var vm = Open(rect);
        vm.StartTool("FILLET");
        Type(vm, "R");
        Type(vm, "5");
        Type(vm, "P");

        Click(vm, 50, 0);

        var polyline = Entities(vm).ShouldHaveSingleItem().ShouldBeOfType<CadPolyline>();
        polyline.Vertices.Count.ShouldBe(8);
        polyline.Vertices.Count(v => Math.Abs(v.Bulge) > 0.1).ShouldBe(4);
    }

    [Fact]
    public void Fillet_KruznicaIDuzina_DodajeTangentniLuk()
    {
        var vm = Open(new CadCircle(0, "0", new CadPoint(50, 50), 20), Line(0, 0, 100, 0));
        vm.StartTool("FILLET").ShouldBeTrue();
        Type(vm, "R");
        Type(vm, "20");

        Click(vm, 36.77, 35); // kružnica
        Click(vm, 10, 0); // dužina

        Entities(vm).Count.ShouldBe(3);
        var arc = Entities(vm).OfType<CadArc>().ShouldHaveSingleItem();
        arc.Radius.ShouldBe(20, Tol);
        arc.Center.Y.ShouldBe(20, Tol);
        Entities(vm).OfType<CadCircle>().ShouldHaveSingleItem().Radius.ShouldBe(20, Tol);
    }

    [Fact]
    public void Chamfer_Kruznica_NijePodrzanaINaredbaOstajeAktivna()
    {
        var vm = Open(new CadCircle(0, "0", new CadPoint(50, 50), 20), Line(0, 0, 100, 0));
        vm.StartTool("CHAMFER");

        Click(vm, 70, 50); // rub kružnice

        vm.IsToolActive.ShouldBeTrue();
        Entities(vm).Count.ShouldBe(2);
    }

    // ------------------------------------------------------------------------------------------------ CHAMFER

    [Fact]
    public void Chamfer_DvijeUdaljenosti_DodajeKosuDuzinu()
    {
        var vm = Corner();
        vm.StartTool("CHAMFER").ShouldBeTrue();
        Type(vm, "D");
        Type(vm, "10");
        Type(vm, "20");

        Click(vm, 50, 0);
        Click(vm, 0, 50);

        vm.IsToolActive.ShouldBeFalse();
        var lines = Entities(vm).OfType<CadLine>().ToList();
        lines.Count.ShouldBe(3);
        lines.Any(l => Math.Abs(l.Start.X - 10) < Tol && Math.Abs(l.Start.Y) < Tol && Math.Abs(l.End.X) < Tol && Math.Abs(l.End.Y - 20) < Tol).ShouldBeTrue();
    }

    // ------------------------------------------------------------------------------------------------ POLYGON

    [Fact]
    public void Polygon_Sesterokut_UpisanUKruzniciSPrvimVrhomUSmjeruKlika()
    {
        var vm = Open(Line(0, 0, 100, 0));
        vm.StartTool("POLYGON").ShouldBeTrue();
        Type(vm, "6");
        Click(vm, 50, 50);
        Type(vm, "I");

        Click(vm, 60, 50);

        vm.IsToolActive.ShouldBeFalse();
        var polygon = Entities(vm).OfType<CadPolyline>().ShouldHaveSingleItem();
        polygon.Closed.ShouldBeTrue();
        polygon.Vertices.Count.ShouldBe(6);
        polygon.Vertices[0].X.ShouldBe(60, Tol);
        polygon.Vertices[0].Y.ShouldBe(50, Tol);
        polygon.Vertices.All(v => Math.Abs(Math.Sqrt(((v.X - 50) * (v.X - 50)) + ((v.Y - 50) * (v.Y - 50))) - 10) < 1e-6).ShouldBeTrue();
    }

    [Fact]
    public void Polygon_OpcijaE_ZadajeSeJednomStranicom()
    {
        var vm = Open(Line(0, 0, 100, 0));
        vm.StartTool("POLYGON");
        Type(vm, "5");
        Type(vm, "E");
        Click(vm, 20, 60);

        Click(vm, 40, 60);

        var polygon = Entities(vm).OfType<CadPolyline>().ShouldHaveSingleItem();
        polygon.Vertices.Count.ShouldBe(5);
        polygon.Vertices[0].X.ShouldBe(20, Tol);
        polygon.Vertices[1].X.ShouldBe(40, Tol);
        polygon.Vertices.All(v => v.Y >= 60 - Tol).ShouldBeTrue();
    }

    [Fact]
    public void Polygon_NeispravanBrojStranica_NaredbaOstajeAktivna()
    {
        var vm = Open(Line(0, 0, 100, 0));
        vm.StartTool("POLYGON");

        Type(vm, "2");

        vm.ActiveToolName.ShouldBe("POLYGON");
        Entities(vm).Count.ShouldBe(1);
    }

    // ------------------------------------------------------------------------------------------------ STRETCH

    [Fact]
    public void Stretch_PresjecniOkvir_PomicSamoKrajUOkviru()
    {
        var vm = Open(Line(0, 0, 100, 0));
        vm.StartTool("STRETCH").ShouldBeTrue();

        vm.PointerPressed(new Point2(120, -20), false, false); // povlačenje ulijevo = crossing
        vm.PointerMoved(new Point2(80, 20));
        vm.PointerReleased(new Point2(80, 20));
        vm.FinishTool().ShouldBeTrue();
        Type(vm, "0,0");
        Type(vm, "@20,0");

        vm.IsToolActive.ShouldBeFalse();
        var line = Entities(vm).OfType<CadLine>().ShouldHaveSingleItem();
        line.Start.X.ShouldBe(0, Tol);
        line.End.X.ShouldBe(120, Tol);
    }

    [Fact]
    public void Stretch_KlikBezOkvira_PomicePuniObjekt()
    {
        var vm = Open(Line(0, 0, 100, 0));
        vm.StartTool("STRETCH");

        vm.PointerPressed(new Point2(50, 0), false, false);
        vm.PointerReleased(new Point2(50, 0));
        vm.FinishTool().ShouldBeTrue();
        Type(vm, "0,0");
        Type(vm, "@0,10");

        var line = Entities(vm).OfType<CadLine>().ShouldHaveSingleItem();
        line.Start.Y.ShouldBe(10, Tol);
        line.End.Y.ShouldBe(10, Tol);
    }

    // ------------------------------------------------------------------------------------------------ aliasi

    [Theory]
    [InlineData("EX", "EXTEND")]
    [InlineData("F", "FILLET")]
    [InlineData("CHA", "CHAMFER")]
    [InlineData("POL", "POLYGON")]
    [InlineData("S", "STRETCH")]
    public void Aliasi_PokrecuNaredbu(string alias, string expected)
    {
        var vm = Open(Line(0, 0, 100, 0));

        Type(vm, alias);

        vm.ActiveToolName.ShouldBe(expected);
    }
}
