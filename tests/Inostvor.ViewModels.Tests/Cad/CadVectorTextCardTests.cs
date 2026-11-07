using Inostvor.Cad;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>Kartica „Vector Text”: dijeljene postavke, aktivnost kartice, fontovi i promjena iz kartice tijekom naredbe.</summary>
public sealed class CadVectorTextCardTests
{
    private sealed class FuncLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

    private sealed class FakeSource : ICadGlyphSource
    {
        public IReadOnlyList<string> Families { get; } = ["Fake", "Other"];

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

    private static CadViewerViewModel Open()
    {
        var doc = new CadDocument("a.dxf");
        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null))) { GlyphSource = new FakeSource() };
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        return vm;
    }

    [Fact]
    public void Kartica_je_aktivna_samo_dok_traje_VTEXT()
    {
        var vm = Open();
        vm.IsVectorTextActive.ShouldBeFalse();

        vm.StartTool("VTEXT").ShouldBeTrue();
        vm.IsVectorTextActive.ShouldBeTrue();

        vm.CancelGesture();
        vm.IsVectorTextActive.ShouldBeFalse();
    }

    [Fact]
    public void Pokretanje_naredbe_puni_fontove_iz_izvora()
    {
        var vm = Open();
        vm.StartTool("VTEXT").ShouldBeTrue();

        vm.VectorText.Families.ShouldBe(["Fake", "Other", .. CadHersheyGlyphSource.FontNames]);
    }

    [Fact]
    public void Filter_jedna_linija_prikazuje_samo_jednolinijske_fontove_uz_trenutni()
    {
        var vm = Open();
        vm.StartTool("VTEXT").ShouldBeTrue();
        var s = vm.VectorText;

        s.Family = "Other";
        s.SingleLineOnly = true;
        s.VisibleFamilies.ShouldBe(["Other", .. CadHersheyGlyphSource.FontNames]); // FakeSource nema jednolinijskih fontova: odabrani font + ugrađeni Hershey

        s.SingleLineOnly = false;
        s.VisibleFamilies.ShouldBe(["Fake", "Other", .. CadHersheyGlyphSource.FontNames]);
    }

    [Fact]
    public void Postavke_se_pamte_izmedu_poziva_i_ogranicuju_na_dopusteni_raspon()
    {
        var vm = Open();
        var s = vm.VectorText;

        s.SpacingPercent = 1000;
        s.SpacingPercent.ShouldBe(400);
        s.SpacingPercent = 10;
        s.SpacingPercent.ShouldBe(50);
        s.Height = -5;
        s.Height.ShouldBe(10);
        s.ModeIndex = 2;
        s.IsCurve.ShouldBeTrue();
        s.IsBox.ShouldBeFalse();

        vm.StartTool("VTEXT").ShouldBeTrue();

        // Naredba uvijek počinje osnovnom karticom (tekst na krivulji je zaseban prozor unutar nje); ostale postavke se pamte.
        s.ModeIndex.ShouldBe(0);
        vm.IsVectorTextMainCardVisible.ShouldBeTrue();
        vm.IsVectorTextCurveCardVisible.ShouldBeFalse();
        vm.CancelGesture();
        s.Height.ShouldBe(10);
    }

    [Fact]
    public void Visina_iz_kartice_odredjuje_velicinu_stvorenih_kontura()
    {
        var vm = Open();
        vm.VectorText.Height = 20;
        vm.StartTool("VTEXT").ShouldBeTrue();

        vm.VectorText.Text = "A";
        vm.ConfirmVectorText().ShouldBeTrue();
        vm.PointerPressed(new Point2(0, 0), false, false).ShouldBeTrue();
        vm.EnterCoordinates("0").ShouldBeTrue();

        var b = vm.Document!.Entities.OfType<CadVectorTextObject>().Single().Bounds;
        (b.MaxY - b.MinY).ShouldBe(20, 1e-6);
    }

    private static CadViewerViewModel OpenWithLine()
    {
        var doc = new CadDocument("a.dxf");
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(100, 0)));
        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null))) { GlyphSource = new FakeSource() };
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        return vm;
    }

    [Fact]
    public void Tekst_na_krivulji_ima_zaseban_prozor_a_kartica_se_skriva()
    {
        var vm = Open();
        vm.StartTool("VTEXT").ShouldBeTrue();
        vm.IsVectorTextMainCardVisible.ShouldBeTrue();
        vm.IsVectorTextCurveCardVisible.ShouldBeFalse();

        vm.VectorText.ModeIndex = 2;

        vm.IsVectorTextMainCardVisible.ShouldBeFalse();
        vm.IsVectorTextCurveCardVisible.ShouldBeTrue();

        vm.VectorText.ModeIndex = 0;
        vm.IsVectorTextMainCardVisible.ShouldBeTrue();

        vm.CancelGesture();
        vm.IsVectorTextMainCardVisible.ShouldBeFalse();
        vm.IsVectorTextCurveCardVisible.ShouldBeFalse();
    }

    [Fact]
    public void Prozor_stvara_tekst_na_krivulji_gumbom_bez_naredbenog_retka()
    {
        var vm = OpenWithLine();
        vm.StartTool("VTEXT").ShouldBeTrue();
        vm.VectorText.ModeIndex = 2;
        vm.VectorText.Text = "A";
        vm.ConfirmVectorText().ShouldBeTrue();
        vm.VectorText.CurveSelected.ShouldBeFalse();

        vm.PointerPressed(new Point2(50, 0), false, false).ShouldBeTrue();

        vm.VectorText.CurveSelected.ShouldBeTrue();
        vm.CreateVectorTextOnCurve().ShouldBeTrue();
        vm.Document!.Entities.OfType<CadVectorTextObject>().ShouldHaveSingleItem().Spec.Mode.ShouldBe(CadVectorTextMode.Curve);
    }

    [Fact]
    public void Stvaranje_na_krivulji_bez_odabrane_krivulje_se_odbija_a_ponovni_odabir_je_moguc()
    {
        var vm = OpenWithLine();
        vm.StartTool("VTEXT").ShouldBeTrue();
        vm.VectorText.ModeIndex = 2;
        vm.VectorText.Text = "A";
        vm.ConfirmVectorText().ShouldBeTrue();

        vm.CreateVectorTextOnCurve().ShouldBeFalse();

        vm.PointerPressed(new Point2(50, 0), false, false).ShouldBeTrue();
        vm.VectorText.CurveSelected.ShouldBeTrue();
        vm.PickVectorTextCurve().ShouldBeTrue();
        vm.VectorText.CurveSelected.ShouldBeFalse();
        vm.CreateVectorTextOnCurve().ShouldBeFalse();
        vm.Document!.Entities.OfType<CadVectorTextObject>().ShouldBeEmpty();
    }

    [Fact]
    public void KeepVertical_je_suprotnost_AlignToCurve()
    {
        var s = new CadVectorTextSettings();
        s.AlignToCurve.ShouldBeTrue();

        s.KeepVertical = true;
        s.AlignToCurve.ShouldBeFalse();
    }
}
