using Inostvor.Cad;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// E2: koordinate pokazivača i svojstva odabranog entiteta u CAD pregledu. Sve je SAMO prikaz u jedinicama crteža: hover i svojstva ne mijenjaju
/// dokument, reviziju, stanje „izmijenjeno", povijest, odabir ni scenu; pri izlasku pokazivača, zatvaranju i novom otvaranju brišu se.
/// </summary>
public sealed class CadCursorSelectionViewModelTests
{
    private sealed class FuncLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

    /// <summary>
    /// Dužina (0,0)-(30,40), kružnica c(100,100) r10, luk c(200,0) r10 0°→90°, polilinija (300,0)-(340,0) — razmaknuti da klik pogodi jedan entitet.
    /// </summary>
    private static CadDocument Doc(CadDrawingUnits? units, string? name = null)
    {
        var doc = new CadDocument("a.dxf");
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(30, 40)));
        doc.Add(new CadCircle(0, "0", new CadPoint(100, 100), 10));
        doc.Add(new CadArc(0, "0", new CadPoint(200, 0), 10, 0, 90));
        doc.Add(new CadPolyline(0, "0", [new CadVertex(300, 0, 0), new CadVertex(340, 0, 0)], false));
        if (units is { } u)
        {
            doc.SetSourceUnits(u, name, u == CadDrawingUnits.Other ? 7 : null);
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

    private static void Click(CadViewerViewModel vm, Point2 at, bool ctrl = false)
    {
        vm.PointerPressed(at, ctrl, false);
        vm.PointerReleased(at);
    }

    private static readonly Point2 OnLine = new(15, 20);
    private static readonly Point2 OnCircle = new(110, 100);
    private static readonly Point2 OnArc = new(200 + (10 * Math.Cos(Math.PI / 4)), 10 * Math.Sin(Math.PI / 4));
    private static readonly Point2 OnPolyline = new(320, 0);

    // ---- koordinate pokazivača ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData(CadDrawingUnits.Millimeters, "mm")]
    [InlineData(CadDrawingUnits.Centimeters, "cm")]
    [InlineData(CadDrawingUnits.Meters, "m")]
    [InlineData(CadDrawingUnits.Inches, "in")]
    [InlineData(CadDrawingUnits.Feet, "ft")]
    [InlineData(CadDrawingUnits.Unitless, "jed.")]
    [InlineData(CadDrawingUnits.Undeclared, "jed.")]
    [InlineData(CadDrawingUnits.Other, "jed.")]
    public void Koordinate_PrikazujuSeUJedinicamaCrteza_BezPretvorbeBrojeva(CadDrawingUnits units, string label)
    {
        var vm = Open(Doc(units, units == CadDrawingUnits.Other ? "Kilometers" : null));

        vm.PointerHovered(new Point2(12.5, 7.25));

        vm.CursorText.ShouldBe("X 12.5  Y 7.25 " + label);
    }

    [Fact]
    public void Koordinate_DokumentBezPodatkaOJedinicama_ZadrzavaMm()
    {
        var vm = Open(Doc(units: null));

        vm.PointerHovered(new Point2(1, 2));

        vm.CursorText.ShouldBe("X 1  Y 2 mm");
    }

    [Fact]
    public void Koordinate_IzlazakPokazivacaBrise()
    {
        var vm = Open(Doc(CadDrawingUnits.Centimeters));
        vm.PointerHovered(new Point2(1, 2));
        vm.CursorText.ShouldNotBeEmpty();

        vm.PointerHovered(null);

        vm.CursorText.ShouldBeEmpty();
    }

    [Fact]
    public void Koordinate_BezDokumenta_NemaIh()
    {
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(null, "x")));

        vm.PointerHovered(new Point2(1, 2));

        vm.CursorText.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(double.NaN, 1.0)]
    [InlineData(1.0, double.PositiveInfinity)]
    public void Koordinate_NeKonacneVrijednosti_NisuPrikazane(double x, double y)
    {
        var vm = Open(Doc(CadDrawingUnits.Centimeters));

        vm.PointerHovered(new Point2(x, y));

        vm.CursorText.ShouldBeEmpty();
    }

    [Fact]
    public void Koordinate_ZatvaranjeDokumentaBrise()
    {
        var vm = Open(Doc(CadDrawingUnits.Centimeters));
        vm.PointerHovered(new Point2(1, 2));

        vm.Close();

        vm.CursorText.ShouldBeEmpty();
        vm.SelectionDetailsText.ShouldBeEmpty();
    }

    [Fact]
    public void Koordinate_NovoOtvaranje_BriseKoordinateStarogDokumenta_INovaOznaka()
    {
        var current = Doc(CadDrawingUnits.Centimeters);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(current, null)));
        vm.IsOsnapOn = false; // osnap ima vlastite testove; ovdje klik znači točno zadanu točku
        vm.Open("a.dxf");
        vm.PointerHovered(new Point2(1, 2));
        vm.CursorText.ShouldEndWith(" cm");

        current = Doc(CadDrawingUnits.Inches);
        vm.Open("b.dxf");

        vm.CursorText.ShouldBeEmpty();
        vm.PointerHovered(new Point2(1, 2));
        vm.CursorText.ShouldEndWith(" in");
    }

    [Fact]
    public void Koordinate_SamoPrikaz_NeDirajuDokumentOdabirNiScenu()
    {
        var doc = Doc(CadDrawingUnits.Centimeters);
        var vm = Open(doc);
        Click(vm, OnLine);
        var revision = doc.Revision;
        var scene = vm.Viewport.Scene;
        var selected = vm.SelectedIds.ToArray();
        var raised = new List<string>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName ?? string.Empty);

        vm.PointerHovered(new Point2(50, 50));
        vm.PointerHovered(new Point2(60, 60));
        vm.PointerHovered(null);

        doc.Revision.ShouldBe(revision);
        doc.IsDirty.ShouldBeFalse();
        vm.CanUndo.ShouldBeFalse();
        vm.CanSave.ShouldBeFalse();
        ReferenceEquals(vm.Viewport.Scene, scene).ShouldBeTrue();
        vm.SelectedIds.ToArray().ShouldBe(selected);
        raised.Distinct().ShouldBe(new[] { nameof(CadViewerViewModel.CursorText) }); // osvježava se SAMO tekst koordinata
    }

    // ---- svojstva odabranog entiteta ---------------------------------------------------------------------------------

    [Fact]
    public void Svojstva_Duzina_UJedinicamaCrteza()
    {
        var vm = Open(Doc(CadDrawingUnits.Centimeters));

        Click(vm, OnLine);

        vm.SelectionText.ShouldStartWith("LINE #");
        vm.SelectionDetailsText.ShouldBe("od (0, 0) do (30, 40) · duljina 50 cm");
    }

    [Fact]
    public void Svojstva_Kruznica_UJedinicamaCrteza()
    {
        var vm = Open(Doc(CadDrawingUnits.Inches));

        Click(vm, OnCircle);

        vm.SelectionText.ShouldStartWith("CIRCLE #");
        vm.SelectionDetailsText.ShouldBe("središte (100, 100) · polumjer 10 in");
    }

    [Fact]
    public void Svojstva_Luk_PocetniZavrsniKutIRaspon()
    {
        var vm = Open(Doc(CadDrawingUnits.Millimeters));

        Click(vm, OnArc);

        vm.SelectionText.ShouldStartWith("ARC #");
        vm.SelectionDetailsText.ShouldBe("središte (200, 0) · polumjer 10 mm · kut 0° → 90° · raspon 90°");
    }

    [Fact]
    public void Svojstva_Unitless_NoseOznakuJed_BezPretvorbe()
    {
        var vm = Open(Doc(CadDrawingUnits.Unitless));

        Click(vm, OnLine);

        vm.SelectionDetailsText.ShouldBe("od (0, 0) do (30, 40) · duljina 50 jed.");
    }

    [Fact]
    public void Svojstva_Polilinija_ZasadSamoTipIdISloj()
    {
        var vm = Open(Doc(CadDrawingUnits.Centimeters));

        Click(vm, OnPolyline);

        vm.SelectionText.ShouldStartWith("LWPOLYLINE #");
        vm.SelectionDetailsText.ShouldBeEmpty();
    }

    [Fact]
    public void Svojstva_ViseOdabranih_SamoBroj_BezSvojstava()
    {
        var vm = Open(Doc(CadDrawingUnits.Centimeters));
        Click(vm, OnLine);
        vm.SelectionDetailsText.ShouldNotBeEmpty();

        Click(vm, OnCircle, ctrl: true);

        vm.SelectionText.ShouldBe("Odabrano: 2");
        vm.SelectionDetailsText.ShouldBeEmpty();
    }

    [Fact]
    public void Svojstva_PromjenaOdabira_Osvjezava_BrisanjeOdabiraBrise()
    {
        var vm = Open(Doc(CadDrawingUnits.Centimeters));
        Click(vm, OnLine);
        var first = vm.SelectionDetailsText;

        Click(vm, OnCircle);
        vm.SelectionDetailsText.ShouldNotBe(first);
        vm.SelectionDetailsText.ShouldStartWith("središte (100, 100)");

        vm.DeleteRequested();
        vm.SelectionDetailsText.ShouldBeEmpty();
    }

    [Fact]
    public async Task Svojstva_UndoVracaOdabirISvojstva()
    {
        var vm = Open(Doc(CadDrawingUnits.Centimeters));
        Click(vm, OnCircle);
        vm.DeleteRequested();
        vm.SelectionDetailsText.ShouldBeEmpty();

        await vm.UndoRequestedAsync();

        vm.SelectionDetailsText.ShouldBe("središte (100, 100) · polumjer 10 cm");
    }

    [Fact]
    public void Svojstva_SamoPrikaz_NeDirajuDokumentNiPovijest()
    {
        var doc = Doc(CadDrawingUnits.Centimeters);
        var vm = Open(doc);
        var revision = doc.Revision;

        Click(vm, OnLine);
        Click(vm, OnCircle);
        Click(vm, OnArc);

        doc.Revision.ShouldBe(revision);
        doc.IsDirty.ShouldBeFalse();
        vm.CanUndo.ShouldBeFalse();
    }

    [Fact]
    public void Svojstva_NovoOtvaranje_BrisePrethodnaSvojstva()
    {
        var current = Doc(CadDrawingUnits.Centimeters);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(current, null)));
        vm.IsOsnapOn = false; // osnap ima vlastite testove; ovdje klik znači točno zadanu točku
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        Click(vm, OnLine);
        vm.SelectionDetailsText.ShouldNotBeEmpty();

        current = Doc(CadDrawingUnits.Millimeters);
        vm.Open("b.dxf");

        vm.SelectionDetailsText.ShouldBeEmpty();
        vm.SelectionText.ShouldBeEmpty();
    }
}
