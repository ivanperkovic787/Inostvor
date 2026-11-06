using Inostvor.Cad;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>ARRAY, ALIGN, DIVIDE, MEASURE i DONUT u pregledniku: tok naredbe kroz naredbeni redak i klikove, jedan korak Undo, aliasi.</summary>
public sealed class CadArrayCommandsToolTests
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

    private static CadLine Line(double x1 = 0, double x2 = 100) => new(0, "0", new CadPoint(x1, 0), new CadPoint(x2, 0));

    private static void Type(CadViewerViewModel vm, string text) => vm.EnterCoordinates(text).ShouldBeTrue();

    private static void Click(CadViewerViewModel vm, double x, double y) => vm.PointerPressed(new Point2(x, y), false, false).ShouldBeTrue();

    private static List<double> PointXs(CadViewerViewModel vm)
        => [.. vm.Document!.Entities.OfType<CadPointMark>().Select(p => p.Position.X).OrderBy(x => x)];

    [Fact]
    public void Donut_crta_zatvorenu_poliliniju_sa_sirinom_i_ponavlja_do_entera()
    {
        var vm = Open();
        vm.StartTool("DONUT").ShouldBeTrue();

        Type(vm, "10");
        Type(vm, "20");
        Click(vm, 100, 100);
        Click(vm, 200, 100);
        vm.FinishTool();

        var donuts = vm.Document!.Entities.OfType<CadPolyline>().ToList();
        donuts.Count.ShouldBe(2);
        donuts.All(d => d.Closed && d.Vertices.All(v => Math.Abs(v.StartWidth - 5) < Tol)).ShouldBeTrue();
        vm.Document.Undo(); // oba donuta jedne naredbe = jedan korak Undo
        vm.Document.Entities.OfType<CadPolyline>().ShouldBeEmpty();
    }

    [Fact]
    public void Donut_odbija_vanjski_promjer_manji_od_unutarnjeg()
    {
        var vm = Open();
        vm.StartTool("DONUT").ShouldBeTrue();

        Type(vm, "10");
        Type(vm, "5");

        vm.IsToolActive.ShouldBeTrue();
        vm.Document!.Entities.OfType<CadPolyline>().ShouldBeEmpty();
    }

    [Fact]
    public void Divide_dijeli_dužinu_na_n_dijelova_tockama()
    {
        var vm = Open(Line());
        vm.StartTool("DIVIDE").ShouldBeTrue();

        Click(vm, 50, 0);
        Type(vm, "4");

        PointXs(vm).Count.ShouldBe(3);
        PointXs(vm).ShouldBe([25.0, 50.0, 75.0], Tol);
        vm.IsToolActive.ShouldBeFalse();
        vm.Document!.Undo();
        vm.Document.Entities.OfType<CadPointMark>().ShouldBeEmpty();
    }

    [Fact]
    public void Divide_odbija_manje_od_2_segmenta_i_ostaje_aktivan()
    {
        var vm = Open(Line());
        vm.StartTool("DIVIDE").ShouldBeTrue();

        Click(vm, 50, 0);
        Type(vm, "1");

        vm.IsToolActive.ShouldBeTrue();
        PointXs(vm).ShouldBeEmpty();
    }

    [Fact]
    public void Measure_krece_od_kraja_blizeg_kliku()
    {
        var vm = Open(Line());
        vm.StartTool("MEASURE").ShouldBeTrue();

        Click(vm, 100, 0); // kraj
        Type(vm, "30");

        PointXs(vm).ShouldBe([10.0, 40.0, 70.0], Tol);
    }

    [Fact]
    public void Measure_od_pocetka_za_klik_uz_pocetak()
    {
        var vm = Open(Line());
        vm.StartTool("MEASURE").ShouldBeTrue();

        Click(vm, 0, 0);
        Type(vm, "30");

        PointXs(vm).ShouldBe([30.0, 60.0, 90.0], Tol);
    }

    [Fact]
    public void Divide_opcija_block_javlja_da_blokova_nema()
    {
        var vm = Open(Line());
        vm.StartTool("DIVIDE").ShouldBeTrue();
        Click(vm, 50, 0);

        Type(vm, "B");

        vm.IsToolActive.ShouldBeTrue();
        PointXs(vm).ShouldBeEmpty();
    }

    [Fact]
    public void Array_pravokutni_dodaje_kopije_kao_jedan_korak_undo()
    {
        var vm = Open(Line(0, 10));
        vm.SelectAll();
        vm.StartTool("ARRAY").ShouldBeTrue();

        Type(vm, "R");
        Type(vm, "COU");
        Type(vm, "3");
        Type(vm, "2");
        vm.FinishTool();

        vm.Document!.Entities.OfType<CadLine>().Count().ShouldBe(6);
        vm.Document.Undo();
        vm.Document.Entities.OfType<CadLine>().Count().ShouldBe(1);
    }

    [Fact]
    public void Array_polarni_oko_zadanog_sredista()
    {
        var vm = Open(new CadCircle(0, "0", new CadPoint(10, 0), 2));
        vm.SelectAll();
        vm.StartTool("ARRAY").ShouldBeTrue();

        Type(vm, "PO");
        Click(vm, 0, 0);
        Type(vm, "I");
        Type(vm, "4");
        vm.FinishTool();

        var circles = vm.Document!.Entities.OfType<CadCircle>().ToList();
        circles.Count.ShouldBe(4);
        circles.Any(c => Math.Abs(c.Center.X + 10) < 1e-5 && Math.Abs(c.Center.Y) < 1e-5).ShouldBeTrue();
    }

    [Fact]
    public void Array_asocijativni_niz_se_izricito_odbija()
    {
        var vm = Open(Line(0, 10));
        vm.SelectAll();
        vm.StartTool("ARRAY").ShouldBeTrue();
        Type(vm, "R");

        Type(vm, "AS");
        Type(vm, "Y");

        vm.IsToolActive.ShouldBeTrue();
        vm.Document!.Entities.OfType<CadLine>().Count().ShouldBe(1); // ništa nije zapisano
    }

    [Fact]
    public void Align_jedan_par_pomice_objekte()
    {
        var vm = Open(Line(0, 10));
        vm.SelectAll();
        vm.StartTool("ALIGN").ShouldBeTrue();

        Click(vm, 0, 0);
        Click(vm, 5, 7);
        vm.FinishTool();

        var line = vm.Document!.Entities.OfType<CadLine>().Single();
        line.Start.X.ShouldBe(5, Tol);
        line.Start.Y.ShouldBe(7, Tol);
        vm.Document.Undo();
        vm.Document.Entities.OfType<CadLine>().Single().Start.X.ShouldBe(0, Tol);
    }

    [Theory]
    [InlineData("AR", "ARRAY")]
    [InlineData("AL", "ALIGN")]
    [InlineData("DIV", "DIVIDE")]
    [InlineData("ME", "MEASURE")]
    [InlineData("DO", "DONUT")]
    public void Aliasi_novih_naredbi_postoje(string alias, string command)
    {
        CadAliasTable.DefaultAliases[alias].ShouldBe(command);
        CadAliasTable.Commands.ShouldContain(command);
    }
}
