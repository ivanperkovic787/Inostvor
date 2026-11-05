using Inostvor.Cad;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>BREAK i LENGTHEN u pregledniku: tok naredbe (klikovi, @, opcije), jedan korak Undo i aliasi.</summary>
public sealed class CadBreakLengthenToolTests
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

    private static CadLine Line() => new(0, "0", new CadPoint(0, 0), new CadPoint(100, 0));

    private static void Type(CadViewerViewModel vm, string text) => vm.EnterCoordinates(text).ShouldBeTrue();

    private static void Click(CadViewerViewModel vm, double x, double y) => vm.PointerPressed(new Point2(x, y), false, false).ShouldBeTrue();

    private static IReadOnlyList<CadLine> Lines(CadViewerViewModel vm) => [.. vm.Document!.Entities.OfType<CadLine>()];

    [Fact]
    public void Break_dvije_tocke_brise_dio_i_je_jedan_korak_undo()
    {
        var vm = Open(Line());
        vm.StartTool("BREAK").ShouldBeTrue();

        Click(vm, 30, 0);
        Click(vm, 70, 0);

        vm.IsToolActive.ShouldBeFalse();
        var lines = Lines(vm);
        lines.Count.ShouldBe(2);
        lines.Any(l => Math.Abs(l.End.X - 30) < Tol).ShouldBeTrue();
        lines.Any(l => Math.Abs(l.Start.X - 70) < Tol).ShouldBeTrue();

        vm.Document!.Undo();
        var single = Lines(vm).ShouldHaveSingleItem();
        single.End.X.ShouldBe(100, Tol);
    }

    [Fact]
    public void Break_znak_at_razdvaja_u_prvoj_tocki()
    {
        var vm = Open(Line());
        vm.StartTool("BREAK").ShouldBeTrue();

        Click(vm, 40, 0);
        Type(vm, "@");

        var lines = Lines(vm);
        lines.Count.ShouldBe(2);
        lines.Any(l => Math.Abs(l.End.X - 40) < Tol).ShouldBeTrue();
        lines.Any(l => Math.Abs(l.Start.X - 40) < Tol).ShouldBeTrue();
    }

    [Fact]
    public void Lengthen_delta_produzuje_kraj_blizi_kliku()
    {
        var vm = Open(Line());
        vm.StartTool("LENGTHEN").ShouldBeTrue();

        Type(vm, "DE");
        Type(vm, "10");
        Click(vm, 95, 0);
        vm.FinishTool();

        var line = Lines(vm).ShouldHaveSingleItem();
        line.Start.X.ShouldBe(0, Tol);
        line.End.X.ShouldBe(110, Tol);

        vm.Document!.Undo();
        Lines(vm).ShouldHaveSingleItem().End.X.ShouldBe(100, Tol);
    }

    [Fact]
    public void Lengthen_percent_i_total()
    {
        var vm = Open(Line());
        vm.StartTool("LENGTHEN").ShouldBeTrue();

        Type(vm, "P");
        Type(vm, "50");
        Click(vm, 95, 0);
        Lines(vm).ShouldHaveSingleItem().End.X.ShouldBe(50, Tol);

        Type(vm, "T");
        Type(vm, "80");
        Click(vm, 45, 0);
        Lines(vm).ShouldHaveSingleItem().End.X.ShouldBe(80, Tol);
    }

    [Fact]
    public void Lengthen_dynamic_pomice_kraj_na_zadanu_tocku()
    {
        var vm = Open(Line());
        vm.StartTool("LENGTHEN").ShouldBeTrue();

        Type(vm, "DY");
        Click(vm, 95, 0);
        Click(vm, 60, 0);

        Lines(vm).ShouldHaveSingleItem().End.X.ShouldBe(60, Tol);
    }

    [Fact]
    public void Aliasi_BR_i_LEN()
    {
        CadAliasTable.Defaults.Resolve("BR").ShouldBe("BREAK");
        CadAliasTable.Defaults.Resolve("LEN").ShouldBe("LENGTHEN");
    }
}
