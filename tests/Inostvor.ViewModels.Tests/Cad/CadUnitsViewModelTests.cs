using Inostvor.Cad;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// E1a: oznaka gabarita i jedna linija upozorenja o jedinicama crteža. mm je bez upozorenja; nedeklarirane i nepodržane jedinice nose
/// oznaku „jed." i upozorenje da uvoz u Job pretpostavlja mm; dokument bez podatka o jedinicama (null) ostaje kao prije.
/// </summary>
public sealed class CadUnitsViewModelTests
{
    private sealed class FuncLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

    /// <summary>Dvije dužine: gabarit 50 × 40.</summary>
    private static CadDocument Doc(CadDrawingUnits? units, string? name = null)
    {
        var doc = new CadDocument("a.dxf");
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(50, 0)));
        doc.Add(new CadLine(0, "0", new CadPoint(0, 40), new CadPoint(50, 40)));
        if (units is { } u)
        {
            doc.SetSourceUnits(u, name, u == CadDrawingUnits.Other ? 7 : null); // E1b: Other traži izvorni kod
        }

        doc.MarkSaved(doc.Revision);
        return doc;
    }

    private static CadViewerViewModel Open(CadDocument doc)
    {
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)));
        vm.Open("a.dxf");
        return vm;
    }

    [Fact]
    public void Milimetri_BezUpozorenja_OznakaMm()
    {
        var vm = Open(Doc(CadDrawingUnits.Millimeters));

        vm.HudFootprint.ShouldBe("50 × 40 mm");
        vm.HasWarnings.ShouldBeFalse();
        vm.WarningsText.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(CadDrawingUnits.Centimeters, "cm")]
    [InlineData(CadDrawingUnits.Meters, "m")]
    [InlineData(CadDrawingUnits.Inches, "in")]
    [InlineData(CadDrawingUnits.Feet, "ft")]
    public void PodrzaneJedinice_VlastitaOznaka_IJednaLinijaUpozorenja(CadDrawingUnits units, string label)
    {
        var vm = Open(Doc(units));

        vm.HudFootprint.ShouldBe("50 × 40 " + label);
        vm.HasWarnings.ShouldBeTrue();
        vm.WarningsText.ShouldBe("Jedinice crteža: " + label + ". CAD ne pretvara mjerilo; mjere se prikazuju u " + label + ".");
        vm.WarningsText.Contains('\n', StringComparison.Ordinal).ShouldBeFalse();
    }

    [Fact]
    public void DeklariranoBezJedinica_JedAUpozorenjeDaUvozPretpostavljaMm()
    {
        var vm = Open(Doc(CadDrawingUnits.Unitless));

        vm.HudFootprint.ShouldBe("50 × 40 jed.");
        vm.WarningsText.ShouldContain("$INSUNITS=0");
        vm.WarningsText.ShouldContain("uvoz u Job pretpostavlja mm");
        vm.HudFootprint.ShouldNotContain("mm");
    }

    [Fact]
    public void VarijableNema_JedAUpozorenjeRazlikujeSeOdDeklariranogNula()
    {
        var undeclared = Open(Doc(CadDrawingUnits.Undeclared));
        var unitless = Open(Doc(CadDrawingUnits.Unitless));

        undeclared.HudFootprint.ShouldBe("50 × 40 jed.");
        undeclared.WarningsText.ShouldContain("nema $INSUNITS");
        undeclared.WarningsText.ShouldContain("uvoz u Job pretpostavlja mm");
        undeclared.WarningsText.ShouldNotBe(unitless.WarningsText);
    }

    [Fact]
    public void NepodrzaneJedinice_ImeUUpozorenju_OznakaJed()
    {
        var vm = Open(Doc(CadDrawingUnits.Other, "Kilometers"));

        vm.HudFootprint.ShouldBe("50 × 40 jed.");
        vm.WarningsText.ShouldContain("'Kilometers' nisu podržane");
        vm.WarningsText.ShouldContain("uvoz u Job pretpostavlja mm");
    }

    [Fact]
    public void BezPodatkaOJedinicama_Null_PonasaSeKaoPrije()
    {
        var vm = Open(Doc(units: null));

        vm.HudFootprint.ShouldBe("50 × 40 mm");
        vm.HasWarnings.ShouldBeFalse();
    }

    [Fact]
    public void UpozorenjeJedinica_IdeUzOstalaUpozorenja_Prvo()
    {
        var doc = Doc(CadDrawingUnits.Centimeters);
        doc.RegisterLayerAttributeLoss("tip linije sloja");

        var vm = Open(doc);

        var lines = vm.WarningsText.Split(Environment.NewLine);
        lines[0].ShouldStartWith("Jedinice crteža: cm");
        vm.WarningsText.ShouldContain("tip linije sloja × 1");
    }

    [Fact]
    public void NovoOtvaranjeSMm_BrisePrethodnoUpozorenje_ZatvaranjeGaBrise()
    {
        var current = Doc(CadDrawingUnits.Centimeters);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(current, null)));
        vm.Open("a.dxf");
        vm.HasWarnings.ShouldBeTrue();

        current = Doc(CadDrawingUnits.Millimeters);
        vm.Open("b.dxf");
        vm.HasWarnings.ShouldBeFalse();
        vm.HudFootprint.ShouldBe("50 × 40 mm");

        current = Doc(CadDrawingUnits.Inches);
        vm.Open("c.dxf");
        vm.HasWarnings.ShouldBeTrue();

        vm.Close();

        vm.WarningsText.ShouldBeEmpty();
        vm.HudFootprint.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(CadDrawingUnits.Centimeters, " cm")]
    [InlineData(CadDrawingUnits.Meters, " m")]
    [InlineData(CadDrawingUnits.Inches, " in")]
    [InlineData(CadDrawingUnits.Feet, " ft")]
    [InlineData(CadDrawingUnits.Unitless, " jed.")]
    [InlineData(CadDrawingUnits.Undeclared, " jed.")]
    [InlineData(CadDrawingUnits.Other, " jed.")]
    public void MjernaTraka_NosiOznakuJedinicaCrteza_NikadMm(CadDrawingUnits units, string suffix)
    {
        var vm = Open(Doc(units, units == CadDrawingUnits.Other ? "Kilometers" : null));

        vm.HudScale.ShouldNotBeEmpty();
        vm.HudScale.ShouldEndWith(suffix);
        vm.HudScale.ShouldNotEndWith("mm");
    }

    [Fact]
    public void MjernaTraka_MmIDokumentBezPodatka_ZadrzavaMilimetarskuOznaku()
    {
        var mm = Open(Doc(CadDrawingUnits.Millimeters));
        var none = Open(Doc(units: null));

        (mm.HudScale.EndsWith(" mm", StringComparison.Ordinal) || mm.HudScale.EndsWith(" m", StringComparison.Ordinal)).ShouldBeTrue();
        none.HudScale.ShouldBe(mm.HudScale);
    }

    [Fact]
    public void MjernaTraka_PrijelazSCmNaMm_OsvjezavaOznaku()
    {
        var current = Doc(CadDrawingUnits.Centimeters);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(current, null)));
        vm.Open("a.dxf");
        vm.HudScale.ShouldEndWith(" cm");

        current = Doc(CadDrawingUnits.Millimeters);
        vm.Open("b.dxf");

        vm.HudScale.ShouldNotEndWith(" cm");
        vm.HudScale.ShouldNotBeEmpty();
    }

    [Fact]
    public void Jedinice_NeUlazeUStanjeIzmijenjeno_NiUPovijest()
    {
        var doc = Doc(CadDrawingUnits.Centimeters);

        var vm = Open(doc);

        doc.IsDirty.ShouldBeFalse();
        vm.CanUndo.ShouldBeFalse();
        vm.CanSave.ShouldBeFalse();
    }
}
