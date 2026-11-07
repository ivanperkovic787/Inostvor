using Inostvor.Cad;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>Uređivanje postavljenog Vector Texta dvoklikom: kartica se puni parametrima, „U redu” zamjenjuje objekt jednim korakom povijesti.</summary>
public sealed class CadVectorTextEditTests
{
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

    // Crtež s jednim tekstom „A” (visina 10, 6 široko) na (0, 0); pogled prilagođen tako da su gripovi daleko jedan od drugoga u pikselima.
    private static (CadViewerViewModel Vm, int Id) OpenWithText()
    {
        var doc = new CadDocument("a.dxf");
        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null))) { GlyphSource = new FakeSource() };
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        vm.StartTool("VTEXT").ShouldBeTrue();
        vm.VectorText.Text = "A";
        vm.ConfirmVectorText().ShouldBeTrue();
        vm.PointerPressed(new Point2(0, 0), false, false).ShouldBeTrue();
        vm.EnterCoordinates("0").ShouldBeTrue();
        var id = vm.Document!.Entities.OfType<CadVectorTextObject>().Single().Id;
        vm.Fit();
        return (vm, id);
    }

    private static void DoubleClickOnText(CadViewerViewModel vm)
    {
        // točka na lijevom bridu, daleko od gripova (kutovi i sredina su na 2.5 jedinice, a to je stotine piksela)
        vm.PointerPressed(new Point2(0, 2.5), false, false).ShouldBeTrue();
        vm.PointerPressed(new Point2(0, 2.5), false, false).ShouldBeTrue();
    }

    [Fact]
    public void Odabrani_tekst_ima_devet_gripova()
    {
        var (vm, id) = OpenWithText();
        vm.PointerPressed(new Point2(0, 2.5), false, false);

        vm.SelectedIds.ShouldBe([id]);
        vm.CurrentGrips.Count(g => g.EntityId == id).ShouldBe(9);
    }

    [Fact]
    public void Dvoklik_otvara_karticu_popunjenu_parametrima_teksta()
    {
        var (vm, _) = OpenWithText();
        vm.VectorText.Height = 33; // kartica se mora prebrisati parametrima objekta

        DoubleClickOnText(vm);

        vm.IsVectorTextEditing.ShouldBeTrue();
        vm.IsVectorTextActive.ShouldBeTrue();
        vm.IsVectorTextMainCardVisible.ShouldBeTrue(); // XAML kartica je vezana na ovo svojstvo, ne na IsVectorTextActive
        vm.IsVectorTextCurveCardVisible.ShouldBeFalse();
        vm.VectorText.Text.ShouldBe("A");
        vm.VectorText.Height.ShouldBe(10);
        vm.VectorText.Family.ShouldBe("Fake");
    }

    [Fact]
    public void U_redu_zamjenjuje_tekst_istog_id_a_jednim_korakom_povijesti()
    {
        var (vm, id) = OpenWithText();
        DoubleClickOnText(vm);

        vm.VectorText.Text = "AA";
        vm.ConfirmVectorText().ShouldBeTrue();

        vm.IsVectorTextEditing.ShouldBeFalse();
        vm.IsVectorTextActive.ShouldBeFalse();
        var text = vm.Document!.Entities.OfType<CadVectorTextObject>().Single();
        text.Id.ShouldBe(id);
        text.Spec.Text.ShouldBe("AA");
        text.Contours.Count.ShouldBe(2);

        vm.Document.Undo();
        vm.Document.Entities.OfType<CadVectorTextObject>().Single().Contours.Count.ShouldBe(1);
    }

    [Fact]
    public void Enter_potvrduje_uredjivanje_a_pri_uredjivanju_nema_odabira_krivulje()
    {
        var (vm, id) = OpenWithText();
        DoubleClickOnText(vm);
        vm.IsVectorTextCreating.ShouldBeFalse(); // gumbi „Odaberi krivulju”/„Stvori” se ne nude pri uređivanju

        vm.VectorText.Text = "AA";
        vm.FinishTool().ShouldBeTrue();

        vm.IsVectorTextEditing.ShouldBeFalse();
        vm.Document!.Entities.OfType<CadVectorTextObject>().Single().Spec.Text.ShouldBe("AA");
        vm.Document.Entities.OfType<CadVectorTextObject>().Single().Id.ShouldBe(id);
    }

    [Fact]
    public void Problem_pregleda_vidi_se_u_kartici_cim_se_parametar_promijeni()
    {
        var (vm, _) = OpenWithText();
        DoubleClickOnText(vm);
        vm.VectorText.HasProblem.ShouldBeFalse();

        vm.VectorText.Text = " ";

        vm.VectorText.HasProblem.ShouldBeTrue();
        vm.VectorText.Problem.ShouldNotBeNullOrWhiteSpace();

        vm.VectorText.Text = "AA"; // lažni font ima samo „A”
        vm.VectorText.HasProblem.ShouldBeFalse();
    }

    [Fact]
    public void Prazan_tekst_ne_zamjenjuje_objekt_a_kartica_ostaje_otvorena()
    {
        var (vm, _) = OpenWithText();
        DoubleClickOnText(vm);

        vm.VectorText.Text = " ";
        vm.ConfirmVectorText().ShouldBeFalse();

        vm.IsVectorTextEditing.ShouldBeTrue();
        vm.Document!.Entities.OfType<CadVectorTextObject>().Single().Spec.Text.ShouldBe("A");
    }

    [Fact]
    public void Esc_odustaje_od_uredjivanja_bez_promjene_crteza()
    {
        var (vm, _) = OpenWithText();
        DoubleClickOnText(vm);
        vm.VectorText.Text = "AAA";

        vm.CancelGesture().ShouldBeTrue();

        vm.IsVectorTextEditing.ShouldBeFalse();
        vm.Document!.Entities.OfType<CadVectorTextObject>().Single().Spec.Text.ShouldBe("A");
    }

    [Fact]
    public void Znak_kojeg_font_nema_ostavlja_original_i_karticu()
    {
        var (vm, _) = OpenWithText();
        DoubleClickOnText(vm);

        vm.VectorText.Text = "AB";
        vm.ConfirmVectorText().ShouldBeFalse();

        vm.IsVectorTextEditing.ShouldBeTrue();
        vm.Document!.Entities.OfType<CadVectorTextObject>().Single().Spec.Text.ShouldBe("A");
    }

    [Fact]
    public void Uredjivanje_nepostojeceg_objekta_ne_otvara_karticu()
    {
        var (vm, id) = OpenWithText();

        vm.BeginVectorTextEdit(id + 100).ShouldBeFalse();
        vm.IsVectorTextEditing.ShouldBeFalse();
    }
}
