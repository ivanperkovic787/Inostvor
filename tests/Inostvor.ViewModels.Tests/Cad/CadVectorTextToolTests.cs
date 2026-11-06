using Inostvor.Cad;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>VTEXT (Vector Text) kroz naredbeni redak i klikove: ravna linija, Height, Box, Curve, odbijanja i jedan korak Undo.</summary>
public sealed class CadVectorTextToolTests
{
    private const double Tol = 1e-6;

    private sealed class FuncLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

    private sealed class FakeSource : ICadGlyphSource
    {
        public IReadOnlyList<string> Families { get; } = ["Fake"];

        public CadGlyphOutline? GetOutline(string family, char ch)
        {
            if (ch != 'A')
            {
                return null;
            }

            IReadOnlyList<CadPoint> square = [new(0, 0), new(0.6, 0), new(0.6, 1), new(0, 1), new(0, 0)];
            return new CadGlyphOutline([square], 0.8);
        }
    }

    private static CadViewerViewModel Open(params CadEntity[] entities)
    {
        var doc = new CadDocument("a.dxf");
        foreach (var entity in entities)
        {
            doc.Add(entity);
        }

        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null))) { GlyphSource = new FakeSource() };
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        return vm;
    }

    private static void Type(CadViewerViewModel vm, string text) => vm.EnterCoordinates(text).ShouldBeTrue();

    private static void Click(CadViewerViewModel vm, double x, double y) => vm.PointerPressed(new Point2(x, y), false, false).ShouldBeTrue();

    private static List<CadPolyline> Contours(CadViewerViewModel vm) => [.. vm.Document!.Entities.OfType<CadPolyline>()];

    private static (double MinX, double MaxX, double MinY, double MaxY) Box(CadPolyline p)
        => (p.Vertices.Min(v => v.X), p.Vertices.Max(v => v.X), p.Vertices.Min(v => v.Y), p.Vertices.Max(v => v.Y));

    [Fact]
    public void Ravna_linija_stvara_zatvorenu_poliliniju_i_kut_se_zadaje_brojem()
    {
        var vm = Open();
        vm.StartTool("VTEXT").ShouldBeTrue();

        Type(vm, "A");
        Click(vm, 5, 5);
        Type(vm, "0");

        vm.IsToolActive.ShouldBeFalse();
        var contour = Contours(vm).ShouldHaveSingleItem();
        contour.Closed.ShouldBeTrue();
        contour.Vertices.Count.ShouldBe(4); // ponovljena zadnja točka je uklonjena
        var b = Box(contour);
        b.MinX.ShouldBe(5, Tol);
        b.MaxX.ShouldBe(11, Tol);
        b.MaxY.ShouldBe(15, Tol); // zadana visina 10
    }

    [Fact]
    public void Enter_na_upitu_kuta_prihvaca_nula_stupnjeva()
    {
        var vm = Open();
        vm.StartTool("VTEXT").ShouldBeTrue();
        Type(vm, "A");
        Click(vm, 0, 0);

        vm.FinishTool();

        Box(Contours(vm).ShouldHaveSingleItem()).MaxX.ShouldBe(6, Tol);
    }

    [Fact]
    public void Height_mijenja_visinu_velikih_slova()
    {
        var vm = Open();
        vm.StartTool("VTEXT").ShouldBeTrue();
        Type(vm, "A");
        Type(vm, "H");
        Type(vm, "20");
        Click(vm, 0, 0);
        vm.FinishTool();

        Box(Contours(vm).ShouldHaveSingleItem()).MaxY.ShouldBe(20, Tol);
    }

    [Fact]
    public void Box_uklapa_tekst_u_okvir()
    {
        var vm = Open();
        vm.StartTool("VTEXT").ShouldBeTrue();
        Type(vm, "A");
        Type(vm, "B");
        Click(vm, 0, 0);
        Click(vm, 100, 10);

        var b = Box(Contours(vm).ShouldHaveSingleItem());
        (b.MaxX - b.MinX).ShouldBe(6, Tol);
        b.MaxY.ShouldBe(10, Tol);
    }

    [Fact]
    public void Curve_postavlja_tekst_iznad_odabrane_krivulje()
    {
        var vm = Open(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(100, 0)));
        vm.StartTool("VTEXT").ShouldBeTrue();
        Type(vm, "A");
        Type(vm, "C");
        Click(vm, 50, 0);
        vm.FinishTool();

        var contour = Contours(vm).ShouldHaveSingleItem();
        var b = Box(contour);
        b.MinY.ShouldBe(0, Tol);
        b.MaxY.ShouldBe(10, Tol);
        vm.Document!.Entities.OfType<CadLine>().Count().ShouldBe(1); // krivulja ostaje netaknuta
    }

    [Fact]
    public void Curve_odbija_tekst_dulji_od_krivulje_i_naredba_ostaje_aktivna()
    {
        var vm = Open(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(10, 0)));
        vm.StartTool("VTEXT").ShouldBeTrue();
        Type(vm, "AA");
        Type(vm, "C");
        Click(vm, 5, 0);

        vm.FinishTool();

        vm.IsToolActive.ShouldBeTrue();
        Contours(vm).ShouldBeEmpty();
    }

    [Fact]
    public void Nepostojeci_font_se_odbija()
    {
        var vm = Open();
        vm.StartTool("VTEXT").ShouldBeTrue();
        Type(vm, "A");
        Type(vm, "F");

        Type(vm, "NemaTakvogFonta");

        vm.IsToolActive.ShouldBeTrue();
        Contours(vm).ShouldBeEmpty();
    }

    [Fact]
    public void Vise_kontura_jedne_naredbe_je_jedan_korak_undo()
    {
        var vm = Open();
        vm.StartTool("VTEXT").ShouldBeTrue();
        Type(vm, "AA");
        Click(vm, 0, 0);
        vm.FinishTool();
        Contours(vm).Count.ShouldBe(2);

        vm.Document!.Undo();

        Contours(vm).ShouldBeEmpty();
    }

    [Fact]
    public void Alias_VT_pokrece_VTEXT()
    {
        CadAliasTable.DefaultAliases["VT"].ShouldBe("VTEXT");
        CadAliasTable.Commands.ShouldContain("VTEXT");
    }
}
