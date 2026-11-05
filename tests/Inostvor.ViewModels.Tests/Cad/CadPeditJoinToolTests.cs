using Inostvor.Cad;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>PEDIT i JOIN kao naredbe: opcije, jedan korak Undo/Redo po operaciji, neuspjeh bez promjene, aliasi.</summary>
public sealed class CadPeditJoinToolTests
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

    private static void Type(CadViewerViewModel vm, string text) => vm.EnterCoordinates(text).ShouldBeTrue();

    private static CadPolyline Only(CadViewerViewModel vm) => vm.Document!.Entities.OfType<CadPolyline>().ShouldHaveSingleItem();

    private static CadLine Line(double x1, double y1, double x2, double y2) => new(0, "0", new CadPoint(x1, y1), new CadPoint(x2, y2));

    private static CadPolyline Pline(bool closed, params CadVertex[] vertices) => new(0, "0", vertices, closed);

    private static CadViewerViewModel Edit(CadPolyline polyline)
    {
        var vm = Open(polyline);
        vm.SelectAll();
        vm.StartTool("PEDIT").ShouldBeTrue();
        vm.ActiveToolName.ShouldBe("PEDIT");
        return vm;
    }

    [Fact]
    public void Pedit_ZatvoriIOtvori_SvakaOpcijaJedanKorakUndoRedo()
    {
        var vm = Edit(Pline(false, new CadVertex(0, 0, 0.3, 1, 2), new CadVertex(100, 0, 0, 0, 0), new CadVertex(100, 50, 0, 0, 0)));

        Type(vm, "C");
        Only(vm).Closed.ShouldBeTrue();
        vm.Document!.Undo();
        Only(vm).Closed.ShouldBeFalse();
        vm.Document.Redo();
        Only(vm).Closed.ShouldBeTrue();
        Only(vm).Vertices[0].Bulge.ShouldBe(0.3, Tol);
        Only(vm).Vertices[0].EndWidth.ShouldBe(2, Tol);

        Type(vm, "O");
        Only(vm).Closed.ShouldBeFalse();
        vm.FinishTool();
        vm.IsToolActive.ShouldBeFalse();
    }

    [Fact]
    public void Pedit_Reverse_ZadrzavaLukIObrceSirine()
    {
        var vm = Edit(Pline(false, new CadVertex(0, 0, 0.5, 1, 2), new CadVertex(100, 0, 0, 0, 0)));

        Type(vm, "R");

        var p = Only(vm);
        p.Vertices[0].X.ShouldBe(100, Tol);
        p.Vertices[0].Bulge.ShouldBe(-0.5, Tol);
        p.Vertices[0].StartWidth.ShouldBe(2, Tol);
        p.Vertices[0].EndWidth.ShouldBe(1, Tol);
        p.Vertices[1].X.ShouldBe(0, Tol);
        vm.Document!.Undo();
        Only(vm).Vertices[0].X.ShouldBe(0, Tol);
        Only(vm).Vertices[0].Bulge.ShouldBe(0.5, Tol);
    }

    [Fact]
    public void Pedit_Width_PostavljaPocetnuIZavrsnuSirinuSvihSegmenata()
    {
        var vm = Edit(Pline(false, new CadVertex(0, 0, 0, 0, 0), new CadVertex(100, 0, 0, 0, 0), new CadVertex(100, 50, 0, 0, 0)));

        Type(vm, "W");
        Type(vm, "3");
        Type(vm, "5");

        var p = Only(vm);
        p.Vertices[0].StartWidth.ShouldBe(3, Tol);
        p.Vertices[0].EndWidth.ShouldBe(5, Tol);
        p.Vertices[1].StartWidth.ShouldBe(3, Tol);
        p.Vertices[1].EndWidth.ShouldBe(5, Tol);
        p.Vertices[2].StartWidth.ShouldBe(0, Tol);
        vm.Document!.Undo();
        CadPolylineWidth.HasWidth(Only(vm)).ShouldBeFalse();
    }

    [Fact]
    public void Pedit_EditVertex_PomakUmetanjeBrisanje_SvakiJedanKorakUndo()
    {
        var vm = Edit(Pline(false, new CadVertex(0, 0, 0, 0, 0), new CadVertex(100, 0, 0, 0, 0), new CadVertex(100, 50, 0, 0, 0)));

        Type(vm, "E");
        Type(vm, "N"); // vrh 2
        Type(vm, "M");
        Type(vm, "120,10");
        Only(vm).Vertices[1].X.ShouldBe(120, Tol);
        Only(vm).Vertices[1].Y.ShouldBe(10, Tol);

        Type(vm, "I");
        Type(vm, "130,30");
        Only(vm).Vertices.Count.ShouldBe(4);
        Only(vm).Vertices[2].X.ShouldBe(130, Tol);
        Only(vm).Vertices[2].Y.ShouldBe(30, Tol);

        Type(vm, "D"); // briše upravo umetnuti vrh
        Only(vm).Vertices.Count.ShouldBe(3);
        Only(vm).Vertices[2].X.ShouldBe(100, Tol);
        Only(vm).Vertices[2].Y.ShouldBe(50, Tol);

        vm.Document!.Undo();
        Only(vm).Vertices.Count.ShouldBe(4);
        vm.Document.Undo();
        Only(vm).Vertices.Count.ShouldBe(3);
        Only(vm).Vertices[1].X.ShouldBe(120, Tol);
        vm.Document.Undo();
        Only(vm).Vertices[1].X.ShouldBe(100, Tol);
        Only(vm).Vertices[1].Y.ShouldBe(0, Tol);
    }

    [Fact]
    public void Pedit_FitISpline_NisuPodrzani_BezPromjeneGeometrije()
    {
        var vm = Edit(Pline(false, new CadVertex(0, 0, 0.5, 1, 1), new CadVertex(100, 0, 0, 0, 0), new CadVertex(100, 50, 0, 0, 0)));
        var before = Only(vm);
        var revision = vm.Document!.Revision;

        Type(vm, "F");
        Type(vm, "S");

        Only(vm).ShouldBeSameAs(before);
        vm.Document.Revision.ShouldBe(revision);
        vm.IsToolActive.ShouldBeTrue();
    }

    [Fact]
    public void Pedit_Join_SpajaOdabraneObjekteNaPolilineju_UndoRedo()
    {
        var vm = Open(Pline(false, new CadVertex(0, 0, 0, 0, 0), new CadVertex(50, 0, 0, 0, 0)), Line(50, 0, 50, 50));
        vm.StartTool("PEDIT").ShouldBeTrue();
        vm.PointerPressed(new Point2(25, 0)).ShouldBeTrue(); // bira polilineju

        Type(vm, "J");
        vm.SelectAll();
        vm.FinishTool();

        vm.Document!.Entities.Count.ShouldBe(1);
        var p = Only(vm);
        p.Vertices.Count.ShouldBe(3);
        p.Vertices[2].X.ShouldBe(50, Tol);
        p.Vertices[2].Y.ShouldBe(50, Tol);
        vm.Document.Undo();
        vm.Document.Entities.Count.ShouldBe(2);
        vm.Document.Redo();
        vm.Document.Entities.Count.ShouldBe(1);
    }

    [Fact]
    public void Pedit_Duzina_PretvaraSeUPolilinijuNaUpit()
    {
        var vm = Open(Line(0, 0, 100, 0));
        vm.SelectAll();
        vm.StartTool("PEDIT").ShouldBeTrue();

        Type(vm, "Y");

        vm.Document!.Entities.OfType<CadLine>().ShouldBeEmpty();
        Only(vm).Vertices.Count.ShouldBe(2);
        vm.Document.Undo();
        vm.Document.Entities.OfType<CadLine>().ShouldHaveSingleItem();
        vm.Document.Entities.OfType<CadPolyline>().ShouldBeEmpty();
    }

    [Fact]
    public void Join_OdabraniObjekti_SpajajuSeOdmah_JedanKorakUndoRedo()
    {
        var vm = Open(Line(0, 0, 100, 0), Line(100, 0, 100, 50));
        vm.SelectAll();

        vm.StartTool("JOIN").ShouldBeTrue();

        vm.IsToolActive.ShouldBeFalse();
        var p = Only(vm);
        p.Vertices.Count.ShouldBe(3);
        vm.Document!.Entities.Count.ShouldBe(1);
        vm.Document.Undo();
        vm.Document.Entities.OfType<CadLine>().Count().ShouldBe(2);
        vm.Document.Redo();
        vm.Document.Entities.OfType<CadPolyline>().ShouldHaveSingleItem();
    }

    [Fact]
    public void Join_Neuspjeh_OstavljaOriginaleNepromijenjene()
    {
        var vm = Open(Line(0, 0, 10, 0), Line(50, 0, 60, 0));
        vm.SelectAll();
        var revision = vm.Document!.Revision;

        vm.StartTool("JOIN").ShouldBeFalse();

        vm.Document.Entities.OfType<CadLine>().Count().ShouldBe(2);
        vm.Document.Revision.ShouldBe(revision);
        vm.Document.CanUndo.ShouldBeFalse();
    }

    [Fact]
    public void Join_AlatS_OdabiromIEnter_SpajaIZavrsava()
    {
        var vm = Open(Line(0, 0, 100, 0), Line(100, 0, 100, 50));

        vm.StartTool("JOIN").ShouldBeTrue();
        vm.ActiveToolName.ShouldBe("JOIN");
        vm.SelectAll();
        vm.FinishTool();

        vm.IsToolActive.ShouldBeFalse();
        Only(vm).Vertices.Count.ShouldBe(3);
    }

    [Fact]
    public void Join_LinijaILuk_LukOstajeLukUPolilinijiKaoBulge()
    {
        var vm = Open(Line(0, 0, 10, 0), new CadArc(0, "0", new CadPoint(10, 10), 10, 270, 360));
        vm.SelectAll();

        vm.StartTool("JOIN").ShouldBeTrue();

        var p = Only(vm);
        p.Vertices.Count.ShouldBe(3);
        p.Vertices[1].Bulge.ShouldBe(Math.Tan(Math.PI / 8), Tol);
        vm.Document!.Entities.OfType<CadArc>().ShouldBeEmpty();
        vm.Document.Entities.OfType<CadLine>().ShouldBeEmpty();
    }

    [Fact]
    public void Pan_DvijeTocke_PomicuPogledBezPromjeneDokumenta()
    {
        var vm = Open(Line(0, 0, 100, 0));
        var before = vm.Viewport.Camera.Center;
        var revision = vm.Document!.Revision;

        vm.StartTool("PAN").ShouldBeTrue();
        Type(vm, "0,0");
        Type(vm, "10,5");

        vm.IsToolActive.ShouldBeFalse();
        vm.Viewport.Camera.Center.X.ShouldBe(before.X - 10, Tol);
        vm.Viewport.Camera.Center.Y.ShouldBe(before.Y - 5, Tol);
        vm.Document.Revision.ShouldBe(revision);
    }

    [Fact]
    public void OsnapLayerOptions_UpisaniUNaredbenomRetku_TraziSucelje()
    {
        var vm = Open(Line(0, 0, 100, 0));
        var requested = new List<string>();
        vm.UiCommandRequested += (_, command) => requested.Add(command);

        Type(vm, "OSNAP");
        Type(vm, "LA");
        Type(vm, "options");

        string.Join(",", requested).ShouldBe("OSNAP,LAYER,OPTIONS");
    }

    [Fact]
    public void Aliasi_PEiJ_PokrecuPeditIJoin()
    {
        CadAliasTable.Defaults.Resolve("PE").ShouldBe("PEDIT");
        CadAliasTable.Defaults.Resolve("J").ShouldBe("JOIN");
        CadAliasTable.Defaults.Resolve("pedit").ShouldBe("PEDIT");
        CadAliasTable.Commands.ShouldContain("PEDIT");
        CadAliasTable.Commands.ShouldContain("JOIN");
    }
}
