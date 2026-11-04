using Inostvor.Cad;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>PLINE s opcijama W (širina) i H (pola širine), prikaz u sceni, Properties i Undo/Redo.</summary>
public sealed class CadPolylineWidthToolTests
{
    private const double Tol = 1e-6;

    private sealed class FuncLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

    private static CadViewerViewModel Open()
    {
        var doc = new CadDocument("a.dxf");
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(100, 0)));
        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)));
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        return vm;
    }

    private static void Type(CadViewerViewModel vm, string text) => vm.EnterCoordinates(text).ShouldBeTrue();

    private static CadPolyline Drawn(CadViewerViewModel vm) => vm.Document!.Entities.OfType<CadPolyline>().ShouldHaveSingleItem();

    [Fact]
    public void Pline_W_PostavljaPocetnuIZavrsnuSirinuNaSljedeceSegmente()
    {
        var vm = Open();
        vm.StartTool("PLINE");
        Type(vm, "0,50");
        Type(vm, "W");
        Type(vm, "2");
        Type(vm, "4");
        Type(vm, "10,50");
        Type(vm, "20,50");
        vm.FinishTool();

        var pline = Drawn(vm);
        pline.Vertices.Count.ShouldBe(3);
        pline.Vertices[0].StartWidth.ShouldBe(2, Tol);
        pline.Vertices[0].EndWidth.ShouldBe(4, Tol);
        pline.Vertices[1].StartWidth.ShouldBe(2, Tol);
        pline.Vertices[1].EndWidth.ShouldBe(4, Tol);
        pline.Vertices[2].StartWidth.ShouldBe(0, Tol);
    }

    [Fact]
    public void Pline_H_ZadajePolovicuSirine_PaJeSirinaDvostruka()
    {
        var vm = Open();
        vm.StartTool("PLINE");
        Type(vm, "0,50");
        Type(vm, "H");
        Type(vm, "1");
        Type(vm, "3");
        Type(vm, "10,50");
        vm.FinishTool();

        var pline = Drawn(vm);
        pline.Vertices[0].StartWidth.ShouldBe(2, Tol);
        pline.Vertices[0].EndWidth.ShouldBe(6, Tol);
    }

    [Fact]
    public void Pline_SirinaSeMijenjaTijekomCrtanja_RazlicitoPoSegmentima()
    {
        var vm = Open();
        vm.StartTool("PLINE");
        Type(vm, "0,50");
        Type(vm, "W");
        Type(vm, "0");
        Type(vm, "6");
        Type(vm, "10,50");
        Type(vm, "W");
        Type(vm, "6");
        Type(vm, "6");
        Type(vm, "20,50");
        Type(vm, "W");
        Type(vm, "0");
        Type(vm, "0");
        Type(vm, "30,50");
        vm.FinishTool();

        var pline = Drawn(vm);
        pline.Vertices.Count.ShouldBe(4);
        pline.Vertices[0].StartWidth.ShouldBe(0, Tol);
        pline.Vertices[0].EndWidth.ShouldBe(6, Tol);
        pline.Vertices[1].StartWidth.ShouldBe(6, Tol);
        pline.Vertices[1].EndWidth.ShouldBe(6, Tol);
        pline.Vertices[2].StartWidth.ShouldBe(0, Tol);
        pline.Vertices[2].EndWidth.ShouldBe(0, Tol);
    }

    [Fact]
    public void Pline_EnterNaZavrsnojSirini_PrihvacaPocetnuKaoZavrsnu()
    {
        var vm = Open();
        vm.StartTool("PLINE");
        Type(vm, "0,50");
        Type(vm, "W");
        Type(vm, "3");
        vm.FinishTool(); // Enter na „završna širina" = početna
        Type(vm, "10,50");
        vm.FinishTool();

        var pline = Drawn(vm);
        pline.Vertices[0].StartWidth.ShouldBe(3, Tol);
        pline.Vertices[0].EndWidth.ShouldBe(3, Tol);
    }

    [Fact]
    public void Pline_NegativnaSirina_JeOdbijena_PaSeUnosNastavlja()
    {
        var vm = Open();
        vm.StartTool("PLINE");
        Type(vm, "0,50");
        Type(vm, "W");
        vm.EnterCoordinates("-1"); // odbijeno, još čekamo početnu širinu
        Type(vm, "2");
        Type(vm, "2");
        Type(vm, "10,50");
        vm.FinishTool();

        var pline = Drawn(vm);
        pline.Vertices[0].StartWidth.ShouldBe(2, Tol);
        pline.Vertices[0].EndWidth.ShouldBe(2, Tol);
    }

    [Fact]
    public void Pline_ZatvaranjeCUzSirinu_ZadnjiSegmentDobivaTekucuSirinu()
    {
        var vm = Open();
        vm.StartTool("PLINE");
        Type(vm, "0,50");
        Type(vm, "W");
        Type(vm, "2");
        Type(vm, "2");
        Type(vm, "10,50");
        Type(vm, "10,60");
        Type(vm, "C");

        var pline = Drawn(vm);
        pline.Closed.ShouldBeTrue();
        pline.Vertices[2].StartWidth.ShouldBe(2, Tol);
        pline.Vertices[2].EndWidth.ShouldBe(2, Tol);
    }

    [Fact]
    public void Pline_U_PoništavaZadnjuTockuSNjenomSirinom()
    {
        var vm = Open();
        vm.StartTool("PLINE");
        Type(vm, "0,50");
        Type(vm, "W");
        Type(vm, "1");
        Type(vm, "1");
        Type(vm, "10,50");
        Type(vm, "W");
        Type(vm, "5");
        Type(vm, "5");
        Type(vm, "20,50");
        Type(vm, "U");
        Type(vm, "20,60");
        vm.FinishTool();

        var pline = Drawn(vm);
        pline.Vertices.Count.ShouldBe(3);
        pline.Vertices[1].StartWidth.ShouldBe(5, Tol); // sirina drugog segmenta ostaje tekuća
        pline.Vertices[0].StartWidth.ShouldBe(1, Tol);
    }

    [Fact]
    public async Task Pline_SirinaJeUJednomKoraku_UndoRedoJeVracaju()
    {
        var vm = Open();
        vm.StartTool("PLINE");
        Type(vm, "0,50");
        Type(vm, "W");
        Type(vm, "2");
        Type(vm, "4");
        Type(vm, "10,50");
        Type(vm, "20,50");
        vm.FinishTool();
        vm.Document!.Entities.OfType<CadPolyline>().Count().ShouldBe(1);

        await vm.UndoRequestedAsync();
        vm.Document!.Entities.OfType<CadPolyline>().ShouldBeEmpty();

        await vm.RedoRequestedAsync();
        Drawn(vm).Vertices[0].EndWidth.ShouldBe(4, Tol);
    }

    [Fact]
    public void Scena_SirokaPolilinijaDobivaPopunjeneOblike_ObicnaNe()
    {
        var wide = new CadDocument();
        wide.Add(new CadPolyline(0, "0", [new CadVertex(0, 0, 0, 2, 2), new CadVertex(10, 0, 0)], false));
        var plain = new CadDocument();
        plain.Add(new CadPolyline(0, "0", [new CadVertex(0, 0, 0), new CadVertex(10, 0, 0)], false));

        var wideScene = CadSceneBuilder.Build(wide).Scene;
        var plainScene = CadSceneBuilder.Build(plain).Scene;

        wideScene.ContourFillPolygons.Count.ShouldBe(1);
        wideScene.ContourFillPolygons.Values.Single().Polygons.ShouldNotBeEmpty();
        plainScene.ContourFillPolygons.ShouldBeEmpty();
    }

    [Fact]
    public void Properties_PrikazujeSirinuPolilinije_ABezSirineKazeObicnaLinija()
    {
        var wide = new CadPolyline(1, "0", [new CadVertex(0, 0, 0, 1, 3), new CadVertex(10, 0, 0)], false);
        var plain = new CadPolyline(2, "0", [new CadVertex(0, 0, 0), new CadVertex(10, 0, 0)], false);

        CadPropertyRows.Geometry(wide, "mm").Single(r => r.Name == "Širina segmenata (najmanja)").Value.ShouldBe("1 mm");
        CadPropertyRows.Geometry(wide, "mm").Single(r => r.Name == "Širina segmenata (najveća)").Value.ShouldBe("3 mm");
        CadPropertyRows.Geometry(wide, "mm").Single(r => r.Name == "Konstantna širina").Value.ShouldBe("Ne");
        CadPropertyRows.Geometry(plain, "mm").Single(r => r.Name == "Širina segmenata").Value.ShouldBe("0 (obična linija)");
    }
}
