using Inostvor.Cad;
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering.Scene;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// AutoCAD-like okruženje CAD modula: oznaka jedinica u traci svojstava i naredbeni redak (zadnje tri linije povijesti naredbi).
/// Sve je samo prikaz: ne ulazi u dokument, reviziju, povijest ni spremanje.
/// </summary>
public sealed class CadEnvironmentViewModelTests
{
    private sealed class FuncLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

    private static CadDocument Doc(CadDrawingUnits? units = CadDrawingUnits.Centimeters)
    {
        var doc = new CadDocument("a.dxf");
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(30, 40)));
        doc.Add(new CadCircle(0, "0", new CadPoint(100, 100), 10));
        if (units is { } u)
        {
            doc.SetSourceUnits(u, null, u == CadDrawingUnits.Other ? 7 : null);
        }

        doc.MarkSaved(doc.Revision);
        return doc;
    }

    private static CadViewerViewModel Open(CadDocument doc)
    {
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)));
        vm.IsOsnapOn = false; // osnap ima vlastite testove; ovdje klik znači točno zadanu točku
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        return vm;
    }

    private static void Click(CadViewerViewModel vm, Point2 at)
    {
        vm.PointerPressed(at, false, false);
        vm.PointerReleased(at);
    }

    private static string[] Lines(CadViewerViewModel vm) => vm.CommandLineText.Split('\n');

    private static readonly Point2 OnLine = new(15, 20);
    private static readonly string[] ExpectedAfterDistStart = ["Otvoreno: a.dxf", "Naredba: DIST", "Prva točka:"];
    private static readonly string[] ExpectedAfterDistResult = ["Druga točka:", "  DIST: 5 cm (ΔX 3, ΔY 4)", "Prva točka (Esc za izlaz):"];

    // ---- jedinice u traci svojstava ----

    [Fact]
    public void Jedinice_Tekst_UJedinicamaCrteza()
        => Open(Doc(CadDrawingUnits.Centimeters)).UnitsText.ShouldBe("Jedinice: cm");

    [Fact]
    public void Jedinice_Nedeklarirane_NoseOznakuJed()
        => Open(Doc(CadDrawingUnits.Unitless)).UnitsText.ShouldBe("Jedinice: jed.");

    [Fact]
    public void Jedinice_BezDokumenta_Prazno()
        => new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(null, "x"))).UnitsText.ShouldBeEmpty();

    // ---- naredbeni redak ----

    [Fact]
    public void Redak_NakonOtvaranja_JavljaOtvoreno()
        => Open(Doc()).CommandLineText.ShouldBe("Otvoreno: a.dxf");

    [Fact]
    public void Redak_Dist_NaredbaIUpit()
    {
        var vm = Open(Doc());

        vm.ToggleDistance();

        Lines(vm).ShouldBe(ExpectedAfterDistStart);
    }

    [Fact]
    public void Redak_Dist_RezultatIPonovniUpit()
    {
        var vm = Open(Doc());
        vm.ToggleDistance();

        vm.PointerPressed(new Point2(0, 0));
        vm.PointerPressed(new Point2(3, 4));

        Lines(vm).ShouldBe(ExpectedAfterDistResult);
    }

    [Fact]
    public void Redak_Esc_BiljeziPrekid()
    {
        var vm = Open(Doc());
        vm.ToggleDistance();

        vm.CancelGesture().ShouldBeTrue();

        Lines(vm)[^1].ShouldBe("*Prekinuto*");
    }

    [Fact]
    public void Redak_List_NaredbaIRezultat()
    {
        var vm = Open(Doc());
        Click(vm, OnLine);

        vm.ListSelected();

        Lines(vm).ShouldContain("Naredba: LIST");
        Lines(vm)[^1].ShouldStartWith("  LIST: LINE #");
    }

    [Fact]
    public void Redak_Brisanje_BiljeziNaredbuIOpis()
    {
        var vm = Open(Doc());
        Click(vm, OnLine);

        vm.DeleteRequested();

        Lines(vm).ShouldContain("Naredba: ERASE");
        Lines(vm)[^1].ShouldStartWith("  Brisanje: LINE #");
    }

    [Fact]
    public async Task Redak_Undo_BiljeziNaredbu()
    {
        var vm = Open(Doc());
        Click(vm, OnLine);
        vm.DeleteRequested();

        await vm.UndoRequestedAsync();

        Lines(vm)[^1].ShouldBe("Naredba: UNDO");
    }

    [Fact]
    public void Redak_PokazujeNajvisheTriLinije()
    {
        var vm = Open(Doc());
        Click(vm, OnLine);

        vm.ListSelected();
        vm.AreaSelected();
        vm.ListSelected();

        Lines(vm).Length.ShouldBe(3);
    }

    [Fact]
    public void Redak_ZatvaranjeIliNovoOtvaranje_BriseStaruPovijest()
    {
        var current = Doc();
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(current, null)));
        vm.IsOsnapOn = false; // osnap ima vlastite testove; ovdje klik znači točno zadanu točku
        vm.Open("a.dxf");
        vm.ToggleDistance();

        current = Doc();
        vm.Open("b.dxf");
        vm.CommandLineText.ShouldBe("Otvoreno: b.dxf");

        vm.Close();
        vm.CommandLineText.ShouldBeEmpty();
    }

    [Fact]
    public void Redak_SamoPrikaz_NeDirajeDokument()
    {
        var doc = Doc();
        var vm = Open(doc);
        var revision = doc.Revision;
        Click(vm, OnLine);

        vm.ListSelected();
        vm.ToggleDistance();
        vm.PointerPressed(new Point2(0, 0));
        vm.PointerPressed(new Point2(3, 4));

        doc.Revision.ShouldBe(revision);
        doc.IsDirty.ShouldBeFalse();
        vm.CanUndo.ShouldBeFalse();
    }
    // ---- DIST: prikaz mjerne dužine ----

    [Fact]
    public void Dist_PrvaTocka_PokazujeGumicuDoPokazivaca()
    {
        var vm = Open(Doc());
        vm.ToggleDistance();
        vm.MeasureLine.ShouldBeNull();

        Click(vm, new Point2(0, 0));
        vm.PointerHovered(new Point2(30, 40));

        vm.MeasureLine.ShouldBe(new SceneMeasureLine(new Point2(0, 0), new Point2(30, 40)));
    }

    [Fact]
    public void Dist_DrugaTocka_DuzinaOstajeVidljiva()
    {
        var vm = Open(Doc());
        vm.ToggleDistance();
        Click(vm, new Point2(0, 0));
        Click(vm, new Point2(30, 40));

        vm.MeasureLine.ShouldBe(new SceneMeasureLine(new Point2(0, 0), new Point2(30, 40)));
        vm.PointerHovered(new Point2(99, 99)); // nakon mjerenja pokazivač ne pomiče dužinu
        vm.MeasureLine.ShouldBe(new SceneMeasureLine(new Point2(0, 0), new Point2(30, 40)));
    }

    [Fact]
    public void Dist_NovoMjerenje_ZamjenjujeDuzinu()
    {
        var vm = Open(Doc());
        vm.ToggleDistance();
        Click(vm, new Point2(0, 0));
        Click(vm, new Point2(30, 40));
        Click(vm, new Point2(5, 5));

        vm.MeasureLine.ShouldBe(new SceneMeasureLine(new Point2(5, 5), new Point2(5, 5)));
    }

    [Fact]
    public void Dist_Prekid_BriseDuzinu_BezIzmjeneDokumenta()
    {
        var doc = Doc();
        var vm = Open(doc);
        var revision = doc.Revision;
        vm.ToggleDistance();
        Click(vm, new Point2(0, 0));
        Click(vm, new Point2(30, 40));

        vm.CancelGesture();

        vm.MeasureLine.ShouldBeNull();
        doc.Revision.ShouldBe(revision);
    }

    // ---- Properties panel ----

    private static string ValueOf(CadViewerViewModel vm, string name)
        => vm.Properties.First(r => r.Name == name && !r.IsHeader).Value;

    [Fact]
    public void Svojstva_BezOdabira_PokazujuPogledICrtez()
    {
        var vm = Open(Doc(CadDrawingUnits.Centimeters));

        ValueOf(vm, "Odabir").ShouldBe("ništa odabrano");
        ValueOf(vm, "Jedinice").ShouldBe("cm");
        ValueOf(vm, "Entiteta").ShouldBe("2");
        vm.Properties.Count(r => r.IsHeader).ShouldBe(3);
        vm.Properties.Any(r => r.Name == "Širina").ShouldBeTrue();
    }

    [Fact]
    public void Svojstva_JedanEntitet_PokazujuTipSlojOpis_Odabir_Clear()
    {
        var vm = Open(Doc());

        Click(vm, OnLine);

        ValueOf(vm, "Tip").ShouldBe("LINE");
        ValueOf(vm, "Sloj").ShouldBe("0");
        ValueOf(vm, "Duljina").ShouldBe("50 cm");

        Click(vm, new Point2(-500, -500)); // klik u prazno briše odabir

        ValueOf(vm, "Odabir").ShouldBe("ništa odabrano");
    }

    [Fact]
    public void Svojstva_BezDokumenta_Prazno()
        => new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(null, "x"))).Properties.ShouldBeEmpty();

    // ---- MASSPROP ----

    [Fact]
    public void Massprop_KlikNaKruznicu_PokazujeTezisteIMomenteUSvojstvima()
    {
        var vm = Open(Doc(CadDrawingUnits.Centimeters));
        vm.MassPropsSelected();
        vm.IsMassActive.ShouldBeTrue();

        Click(vm, new Point2(110, 100)); // rub kružnice c(100,100) r10

        ValueOf(vm, "Težište X").ShouldBe("100");
        ValueOf(vm, "Težište Y").ShouldBe("100");
        vm.Properties.Any(r => r.Name == "Glavni moment I1").ShouldBeTrue();
        vm.InquiryText.ShouldStartWith("MASSPROP: površina 314.159 cm²");
    }

    [Fact]
    public void Massprop_EscGasiNaredbuIBriseRezultat()
    {
        var vm = Open(Doc());
        vm.MassPropsSelected();
        Click(vm, new Point2(110, 100));
        vm.Properties.Any(r => r.Name == "Težište X").ShouldBeTrue();

        vm.CancelGesture();

        vm.IsMassActive.ShouldBeFalse();
        vm.Properties.Any(r => r.Name == "Težište X").ShouldBeFalse();
    }

    [Fact]
    public void Massprop_DvijeKruznice_VanjskaIRupa_DajeMomentOtpora()
    {
        var doc = new CadDocument("c.dxf");
        doc.SetSourceUnits(CadDrawingUnits.Millimeters, null, null);
        doc.Add(new CadCircle(0, "0", new CadPoint(0, 0), 50));
        doc.Add(new CadCircle(0, "0", new CadPoint(0, 0), 40));
        doc.MarkSaved(doc.Revision);
        var vm = Open(doc);
        vm.MassPropsSelected();

        vm.PointerPressed(new Point2(50, 0), false, false);
        vm.PointerReleased(new Point2(50, 0));
        vm.PointerPressed(new Point2(40, 0), true, false); // Ctrl+klik: dodaje unutarnju kružnicu
        vm.PointerReleased(new Point2(40, 0));

        vm.InquiryText.ShouldStartWith("MASSPROP: presjek s 1 rupa(e)");
        ValueOf(vm, "Moment otpora Wx = Ix/cy").ShouldStartWith("57962");
        ValueOf(vm, "Moment otpora Wx = Ix/cy").ShouldEndWith("mm³");
        vm.CommandLineText.ShouldContain("Moment otpora: Wx = ");
        vm.CommandLineText.ShouldContain(", Wy = ");
    }
}
