using Inostvor.Cad;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>VTEXT (Vector Text) kroz karticu i klikove: ravna linija, Height, Box, Curve, odbijanja, jedan objekt i jedan korak Undo.</summary>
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

    /// <summary>Tekst se upisuje u karticu i potvrđuje s „U redu”, ne u naredbeni redak.</summary>
    private static void Compose(CadViewerViewModel vm, string text)
    {
        vm.VectorText.Text = text;
        vm.ConfirmVectorText().ShouldBeTrue();
    }

    private static List<CadVectorTextObject> Texts(CadViewerViewModel vm) => [.. vm.Document!.Entities.OfType<CadVectorTextObject>()];

    [Fact]
    public void Ctrl_pri_kliku_kuta_daje_vodoravan_ili_okomit_smjer()
    {
        var vm = Open();
        vm.StartTool("VTEXT").ShouldBeTrue();
        Compose(vm, "A");
        Click(vm, 0, 0);

        vm.PointerPressed(new Point2(100, 30), true, false).ShouldBeTrue(); // Ctrl: privremeni ORTHO

        var t = Texts(vm).ShouldHaveSingleItem();
        t.AxisX.Y.ShouldBe(0, Tol);
        vm.TemporaryOrtho.ShouldBeFalse();
    }

    [Fact]
    public void Ravna_linija_stvara_jedan_objekt_sa_zatvorenom_konturom_i_kut_se_zadaje_brojem()
    {
        var vm = Open();
        vm.StartTool("VTEXT").ShouldBeTrue();

        Compose(vm, "A");
        Click(vm, 5, 5);
        Type(vm, "0");

        vm.IsToolActive.ShouldBeFalse();
        var text = Texts(vm).ShouldHaveSingleItem();
        text.Spec.Text.ShouldBe("A");
        text.Contours.ShouldHaveSingleItem().Count.ShouldBe(4); // ponovljena zadnja točka je uklonjena
        text.Bounds.MinX.ShouldBe(5, Tol);
        text.Bounds.MaxX.ShouldBe(11, Tol);
        text.Bounds.MaxY.ShouldBe(15, Tol); // zadana visina 10
        vm.Document!.Entities.OfType<CadPolyline>().ShouldBeEmpty(); // tekst je jedan objekt, ne hrpa polilinija
    }

    [Fact]
    public void Tekst_vrijedi_bez_klika_na_U_redu_a_prazan_tekst_ne_postavlja_nista()
    {
        var vm = Open();
        vm.StartTool("VTEXT").ShouldBeTrue();

        vm.PointerPressed(new Point2(1, 1), false, false); // prazan tekst: klik ne smije krenuti s postavljanjem
        vm.VectorText.Text = "A";
        Click(vm, 5, 5);
        Type(vm, "0");

        Texts(vm).ShouldHaveSingleItem().Spec.Text.ShouldBe("A");
    }

    [Fact]
    public void Tekst_upisan_u_naredbeni_redak_se_ne_prihvaca()
    {
        var vm = Open();
        vm.StartTool("VTEXT").ShouldBeTrue();

        _ = vm.EnterCoordinates("NekiTekst");

        vm.IsToolActive.ShouldBeTrue();
        vm.VectorText.Text.ShouldBe(string.Empty);
        Texts(vm).ShouldBeEmpty();
    }

    [Fact]
    public void Prazan_tekst_se_ne_potvrduje_i_kartica_ne_pamti_zadnji_tekst()
    {
        var vm = Open();
        vm.StartTool("VTEXT").ShouldBeTrue();
        vm.ConfirmVectorText().ShouldBeFalse();

        Compose(vm, "A");
        Click(vm, 0, 0);
        vm.FinishTool();
        vm.StartTool("VTEXT").ShouldBeTrue();

        vm.VectorText.Text.ShouldBe(string.Empty);
        vm.VectorText.HasText.ShouldBeFalse();
    }

    [Fact]
    public void Enter_na_upitu_kuta_prihvaca_nula_stupnjeva()
    {
        var vm = Open();
        vm.StartTool("VTEXT").ShouldBeTrue();
        Compose(vm, "A");
        Click(vm, 0, 0);

        vm.FinishTool();

        Texts(vm).ShouldHaveSingleItem().Bounds.MaxX.ShouldBe(6, Tol);
    }

    [Fact]
    public void Height_mijenja_visinu_velikih_slova()
    {
        var vm = Open();
        vm.StartTool("VTEXT").ShouldBeTrue();
        Compose(vm, "A");
        Type(vm, "H");
        Type(vm, "20");
        Click(vm, 0, 0);
        vm.FinishTool();

        Texts(vm).ShouldHaveSingleItem().Bounds.MaxY.ShouldBe(20, Tol);
    }

    [Fact]
    public void Box_uklapa_tekst_u_okvir()
    {
        var vm = Open();
        vm.StartTool("VTEXT").ShouldBeTrue();
        Compose(vm, "A");
        Type(vm, "B");
        Click(vm, 0, 0);
        Click(vm, 100, 10);

        var b = Texts(vm).ShouldHaveSingleItem().Bounds;
        (b.MaxX - b.MinX).ShouldBe(6, Tol);
        b.MaxY.ShouldBe(10, Tol);

        // Okvir ostaje na crtežu kao zatvoreni pravokutnik (zadano „Zadrži okvir").
        var frame = vm.Document!.Entities.OfType<CadPolyline>().ShouldHaveSingleItem();
        frame.Closed.ShouldBeTrue();
        frame.Vertices.Count.ShouldBe(4);
    }

    [Fact]
    public void Curve_postavlja_tekst_iznad_odabrane_krivulje()
    {
        var vm = Open(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(100, 0)));
        vm.StartTool("VTEXT").ShouldBeTrue();
        Compose(vm, "A");
        Type(vm, "C");
        Click(vm, 50, 0);
        vm.FinishTool();

        var b = Texts(vm).ShouldHaveSingleItem().Bounds;
        b.MinY.ShouldBe(0, Tol);
        b.MaxY.ShouldBe(10, Tol);
        vm.Document!.Entities.OfType<CadLine>().Count().ShouldBe(1); // krivulja ostaje netaknuta
    }

    [Fact]
    public void Curve_odbija_tekst_dulji_od_krivulje_i_naredba_ostaje_aktivna()
    {
        var vm = Open(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(10, 0)));
        vm.StartTool("VTEXT").ShouldBeTrue();
        Compose(vm, "AA");
        Type(vm, "C");
        Click(vm, 5, 0);

        vm.FinishTool();

        vm.IsToolActive.ShouldBeTrue();
        Texts(vm).ShouldBeEmpty();
    }

    [Fact]
    public void Nepostojeci_font_se_odbija()
    {
        var vm = Open();
        vm.StartTool("VTEXT").ShouldBeTrue();
        Compose(vm, "A");
        Type(vm, "F");

        Type(vm, "NemaTakvogFonta");

        vm.IsToolActive.ShouldBeTrue();
        Texts(vm).ShouldBeEmpty();
    }

    [Fact]
    public void Vise_slova_su_jedan_objekt_i_jedan_korak_undo()
    {
        var vm = Open();
        vm.StartTool("VTEXT").ShouldBeTrue();
        Compose(vm, "AA");
        Click(vm, 0, 0);
        vm.FinishTool();
        Texts(vm).ShouldHaveSingleItem().Contours.Count.ShouldBe(2);

        vm.Document!.Undo();

        Texts(vm).ShouldBeEmpty();
    }

    [Fact]
    public void Prvi_EXPLODE_daje_zatvorene_konture_a_drugi_dužine()
    {
        var vm = Open();
        vm.StartTool("VTEXT").ShouldBeTrue();
        Compose(vm, "AA");
        Click(vm, 0, 0);
        vm.FinishTool();
        var text = Texts(vm).ShouldHaveSingleItem();

        var first = CadExplode.Of(text, "0").ShouldNotBeNull();

        first.Count.ShouldBe(2);
        first.ShouldAllBe(e => e is CadPolyline && ((CadPolyline)e).Closed);
        var second = CadExplode.Of(first[0], "0").ShouldNotBeNull();
        second.ShouldAllBe(e => e is CadLine);
        second.Count.ShouldBe(4);
    }

    [Fact]
    public void Alias_VT_pokrece_VTEXT()
    {
        CadAliasTable.DefaultAliases["VT"].ShouldBe("VTEXT");
        CadAliasTable.Commands.ShouldContain("VTEXT");
    }
}
