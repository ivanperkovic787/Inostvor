using Inostvor.Cad;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>SNAP, GRID, ORTHO, POLAR, POLARANG i POLARADDANG: tok naredbe, učinak na točke naredbi, Undo/Redo i međusobno isključivanje ORTHO/POLAR.</summary>
public sealed class CadSnapPolarCommandsTests
{
    private const double Tol = 1e-6;

    private sealed class FuncLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

    private static CadViewerViewModel Open()
    {
        var doc = new CadDocument("a.dxf");
        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)));
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        return vm;
    }

    private static void Type(CadViewerViewModel vm, string text) => vm.EnterCoordinates(text).ShouldBeTrue();

    private static void Click(CadViewerViewModel vm, double x, double y) => vm.PointerPressed(new Point2(x, y), false, false).ShouldBeTrue();

    private static void Run(CadViewerViewModel vm, string command, params string[] answers)
    {
        vm.StartTool(command).ShouldBeTrue();
        foreach (var answer in answers)
        {
            Type(vm, answer);
        }
    }

    [Fact]
    public async Task Snap_razmak_i_ON_su_koraci_undo_i_ne_prljaju_crtez()
    {
        var vm = Open();

        Run(vm, "SNAP", "5");
        vm.IsToolActive.ShouldBeFalse();
        vm.SnapSpacingX.ShouldBe(5, Tol);
        vm.SnapSpacingY.ShouldBe(5, Tol);

        Run(vm, "SNAP", "ON");
        vm.IsSnapOn.ShouldBeTrue();
        vm.IsDirty.ShouldBeFalse();

        await vm.UndoRequestedAsync();
        vm.IsSnapOn.ShouldBeFalse();
        await vm.UndoRequestedAsync();
        vm.SnapSpacingX.ShouldBe(10, Tol);
        await vm.RedoRequestedAsync();
        vm.SnapSpacingX.ShouldBe(5, Tol);
    }

    [Fact]
    public void Snap_uključen_hvata_tocke_naredbe_na_resetku()
    {
        var vm = Open();
        Run(vm, "SNAP", "5");
        Run(vm, "SNAP", "ON");

        vm.StartTool("LINE").ShouldBeTrue();
        Click(vm, 12, 13);
        Click(vm, 31, 14);
        vm.FinishTool();

        var line = vm.Document!.Entities.OfType<CadLine>().Single();
        line.Start.X.ShouldBe(10, Tol);
        line.Start.Y.ShouldBe(15, Tol);
        line.End.X.ShouldBe(30, Tol);
        line.End.Y.ShouldBe(15, Tol);
    }

    [Fact]
    public void Snap_isključen_ne_hvata_tocke()
    {
        var vm = Open();
        Run(vm, "SNAP", "5");

        vm.StartTool("LINE").ShouldBeTrue();
        Click(vm, 12, 13);
        Click(vm, 31, 14);
        vm.FinishTool();

        var line = vm.Document!.Entities.OfType<CadLine>().Single();
        line.Start.X.ShouldBe(12, Tol);
        line.End.Y.ShouldBe(14, Tol);
    }

    [Fact]
    public void Snap_Aspect_postavlja_razlicit_razmak_po_osima()
    {
        var vm = Open();

        Run(vm, "SNAP", "A", "4", "8");

        vm.IsToolActive.ShouldBeFalse();
        vm.SnapSpacingX.ShouldBe(4, Tol);
        vm.SnapSpacingY.ShouldBe(8, Tol);
    }

    [Fact]
    public void Snap_Rotate_trazi_baznu_tocku_pa_kut()
    {
        var vm = Open();

        vm.StartTool("SNAP").ShouldBeTrue();
        Type(vm, "R");
        Click(vm, 20, 30);
        vm.IsToolActive.ShouldBeTrue();
        Type(vm, "30");

        vm.IsToolActive.ShouldBeFalse();
        vm.SnapAngleDegrees.ShouldBe(30, Tol);
        vm.SnapBasePoint.X.ShouldBe(20, Tol);
        vm.SnapBasePoint.Y.ShouldBe(30, Tol);
    }

    [Fact]
    public void Snap_Style_Isometric_se_izricito_odbija_a_Standard_zavrsava()
    {
        var vm = Open();
        vm.StartTool("SNAP").ShouldBeTrue();
        Type(vm, "S");

        Type(vm, "I");
        vm.IsToolActive.ShouldBeTrue(); // odbijeno, ostaje na upitu stila
        Type(vm, "S");

        vm.IsToolActive.ShouldBeFalse();
    }

    [Fact]
    public void Snap_Type_Polar_zaokruzuje_udaljenost_uz_polar()
    {
        var vm = Open();
        Run(vm, "SNAP", "T", "P");
        vm.IsPolarSnapType.ShouldBeTrue();
        Run(vm, "SNAP", "ON");
        Run(vm, "POLAR", "ON");

        vm.StartTool("LINE").ShouldBeTrue();
        Click(vm, 0, 0);
        Click(vm, 47, 2);
        vm.FinishTool();

        var line = vm.Document!.Entities.OfType<CadLine>().Single();
        line.End.X.ShouldBe(50, Tol); // 47 -> 50 duž kuta 0°
        line.End.Y.ShouldBe(0, Tol);
    }

    [Fact]
    public void Polar_hvata_polarni_kut_od_prethodne_tocke()
    {
        var vm = Open();
        Run(vm, "POLARANG", "45");
        Run(vm, "POLAR", "ON");
        vm.PolarIncrementDegrees.ShouldBe(45, Tol);
        vm.IsPolarOn.ShouldBeTrue();

        vm.StartTool("LINE").ShouldBeTrue();
        Click(vm, 0, 0);
        Click(vm, 100, 3);
        vm.FinishTool();

        var line = vm.Document!.Entities.OfType<CadLine>().Single();
        line.End.X.ShouldBe(100, Tol);
        line.End.Y.ShouldBe(0, Tol);
    }

    [Fact]
    public void Polar_odbija_nevaljan_prirast()
    {
        var vm = Open();

        Run(vm, "POLARANG", "0");

        vm.IsToolActive.ShouldBeTrue();
        vm.PolarIncrementDegrees.ShouldBe(90, Tol);
    }

    [Fact]
    public void PolarAddAng_postavlja_i_brise_dodatne_kutove_i_ogranicava_broj()
    {
        var vm = Open();

        Run(vm, "POLARADDANG", "30;45");
        vm.PolarAdditionalAngles.ShouldBe([30.0, 45.0]);

        Run(vm, "POLARADDANG", "1;2;3;4;5;6;7;8;9;10;11");
        vm.IsToolActive.ShouldBeTrue(); // odbijeno: najviše 10
        vm.PolarAdditionalAngles.ShouldBe([30.0, 45.0]);
    }

    [Fact]
    public void PolarAddAng_tocka_brise_sve()
    {
        var vm = Open();
        Run(vm, "POLARADDANG", "30");

        Run(vm, "POLARADDANG", ".");

        vm.PolarAdditionalAngles.ShouldBeEmpty();
    }

    [Fact]
    public async Task Ortho_i_Polar_se_medusobno_iskljucuju_i_undo_vraca_oba()
    {
        var vm = Open();
        vm.ToggleOrtho();
        vm.IsOrthoOn.ShouldBeTrue();

        vm.TogglePolar();
        vm.IsPolarOn.ShouldBeTrue();
        vm.IsOrthoOn.ShouldBeFalse();

        await vm.UndoRequestedAsync();
        vm.IsPolarOn.ShouldBeFalse();
        vm.IsOrthoOn.ShouldBeTrue();

        vm.ToggleOrtho(); // isključi
        vm.TogglePolar();
        vm.ToggleOrtho(); // uključi: gasi polar
        vm.IsOrthoOn.ShouldBeTrue();
        vm.IsPolarOn.ShouldBeFalse();
    }

    [Fact]
    public void Ortho_naredba_ON_OFF()
    {
        var vm = Open();

        Run(vm, "ORTHO", "ON");
        vm.IsOrthoOn.ShouldBeTrue();
        Run(vm, "ORTHO", "OFF");
        vm.IsOrthoOn.ShouldBeFalse();
    }

    [Fact]
    public void Grid_razmak_Snap_i_Aspect()
    {
        var vm = Open();
        Run(vm, "GRID", "25");
        vm.GridStep.ShouldBe(25, Tol);

        vm.IsGridOn = true;
        vm.Viewport.Scene.GridStep.ShouldBe(25, Tol);

        Run(vm, "SNAP", "5");
        Run(vm, "GRID", "S");
        vm.GridStep.ShouldBe(5, Tol);

        Run(vm, "GRID", "A", "5", "10");
        vm.IsToolActive.ShouldBeTrue(); // različit X/Y odbijen
        vm.GridStep.ShouldBe(5, Tol);
    }

    [Fact]
    public void Grid_nepodrzane_opcije_se_izricito_javljaju_a_naredba_ostaje()
    {
        var vm = Open();
        vm.StartTool("GRID").ShouldBeTrue();

        Type(vm, "M");

        vm.IsToolActive.ShouldBeTrue();
        vm.GridStep.ShouldBe(CadViewerViewModel.GridSpacing, Tol);
    }

    [Fact]
    public async Task Promjena_postavki_pomagala_ne_mijenja_crtez_i_ide_u_undo()
    {
        var vm = Open();

        Run(vm, "GRID", "40");
        Run(vm, "POLARANG", "30");

        vm.IsDirty.ShouldBeFalse();
        await vm.UndoRequestedAsync();
        vm.PolarIncrementDegrees.ShouldBe(90, Tol);
        vm.GridStep.ShouldBe(40, Tol);
        await vm.UndoRequestedAsync();
        vm.GridStep.ShouldBe(CadViewerViewModel.GridSpacing, Tol);
    }

    [Theory]
    [InlineData("SN", "SNAP")]
    public void Alias_SN_i_sve_naredbe_postoje(string alias, string command)
    {
        CadAliasTable.DefaultAliases[alias].ShouldBe(command);
        foreach (var name in new[] { "SNAP", "GRID", "ORTHO", "POLAR", "POLARANG", "POLARADDANG" })
        {
            CadAliasTable.Commands.ShouldContain(name);
        }
    }
}
