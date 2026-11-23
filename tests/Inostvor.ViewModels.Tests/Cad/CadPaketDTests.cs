using Inostvor.Cad;
using Inostvor.Rendering.Scene;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>Paket D: Drafting Settings (D-12), QSELECT po upitu i postavke SELECTSIMILAR (D-13), naredbe i uzorci tipova linije (D-17).</summary>
public sealed class CadPaketDTests
{
    private static readonly double[] AdditionalAngles = [15.0];
    private static readonly double[] TooManyAngles = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12];
    private static readonly float[] UserPattern = [8f, 4f];
    private static readonly float[] ClashPattern = [1f, 1f];
    private static readonly float[] DashedPattern = [12f, 6f];

    private sealed class FuncLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

    private static CadViewerViewModel Open(CadDocument doc)
    {
        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)));
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        return vm;
    }

    /// <summary>Linija (sloj 0), linija (sloj REZ_1, crvena), krug r=1 (REZ_2), krug r=10 (REZ_2).</summary>
    private static CadDocument Mixed()
    {
        var doc = new CadDocument("a.dxf");
        doc.AddLayer(new CadLayer("REZ_1", 1));
        doc.AddLayer(new CadLayer("REZ_2", 3));
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(10, 0)));
        doc.Add(new CadLine(0, "REZ_1", new CadPoint(0, 5), new CadPoint(10, 5)) { Color = 1 });
        doc.Add(new CadCircle(0, "REZ_2", new CadPoint(50, 50), 1));
        doc.Add(new CadCircle(0, "REZ_2", new CadPoint(80, 80), 10));
        return doc;
    }

    // ---------------------------------------------------------------- D-12 Drafting Settings

    [Fact]
    public void DraftingSettings_PrimjenjujeSveOdjednom()
    {
        var vm = Open(Mixed());

        vm.ApplyDraftingSettings(new CadDraftingSettings
        {
            SnapOn = true,
            SnapX = 5,
            SnapY = 2.5,
            SnapAngleDegrees = 30,
            SnapBaseX = 1,
            SnapBaseY = 2,
            GridOn = true,
            GridStep = 20,
            PolarOn = true,
            PolarIncrementDegrees = 45,
            PolarAdditionalAngles = AdditionalAngles,
        }).ShouldBeTrue();

        var s = vm.DraftingSettings;
        s.SnapOn.ShouldBeTrue();
        s.SnapX.ShouldBe(5);
        s.SnapY.ShouldBe(2.5);
        s.SnapAngleDegrees.ShouldBe(30);
        s.SnapBaseX.ShouldBe(1);
        s.SnapBaseY.ShouldBe(2);
        s.GridOn.ShouldBeTrue();
        s.GridStep.ShouldBe(20);
        s.PolarOn.ShouldBeTrue();
        s.PolarIncrementDegrees.ShouldBe(45);
        s.PolarAdditionalAngles.ShouldBe(AdditionalAngles);
        vm.IsSnapOn.ShouldBeTrue();
        vm.IsGridOn.ShouldBeTrue();
        vm.IsPolarOn.ShouldBeTrue();
    }

    [Fact]
    public void DraftingSettings_NeispravnaVrijednostNistaNeMijenja()
    {
        var vm = Open(Mixed());
        var before = vm.DraftingSettings;

        vm.ApplyDraftingSettings(new CadDraftingSettings { SnapX = 0 }).ShouldBeFalse();
        vm.ApplyDraftingSettings(new CadDraftingSettings { GridStep = -1 }).ShouldBeFalse();
        vm.ApplyDraftingSettings(new CadDraftingSettings { PolarIncrementDegrees = 0 }).ShouldBeFalse();
        vm.ApplyDraftingSettings(new CadDraftingSettings { PolarAdditionalAngles = TooManyAngles }).ShouldBeFalse();

        var after = vm.DraftingSettings;
        after.SnapX.ShouldBe(before.SnapX);
        after.GridStep.ShouldBe(before.GridStep);
        after.PolarIncrementDegrees.ShouldBe(before.PolarIncrementDegrees);
        after.PolarAdditionalAngles.Count.ShouldBe(before.PolarAdditionalAngles.Count);
    }

    [Fact]
    public void DraftingSettings_PolarIskljucujeOrtho()
    {
        var vm = Open(Mixed());

        vm.ApplyDraftingSettings(new CadDraftingSettings { OrthoOn = true, PolarOn = true }).ShouldBeTrue();

        vm.DraftingSettings.PolarOn.ShouldBeTrue();
        vm.DraftingSettings.OrthoOn.ShouldBeFalse();
        vm.IsOrthoOn.ShouldBeFalse();
    }

    [Fact]
    public async Task DraftingSettings_JedanKorakPoništavanja()
    {
        var vm = Open(Mixed());
        vm.ApplyDraftingSettings(new CadDraftingSettings { SnapOn = true, SnapX = 7, SnapY = 7, GridOn = true, GridStep = 40 }).ShouldBeTrue();

        await vm.UndoRequestedAsync();

        var s = vm.DraftingSettings;
        s.SnapOn.ShouldBeFalse();
        s.GridOn.ShouldBeFalse();
        s.SnapX.ShouldBe(CadViewerViewModel.GridSpacing);
        s.GridStep.ShouldBe(CadViewerViewModel.GridSpacing);
    }

    // ---------------------------------------------------------------- D-13 QSELECT po upitu

    [Fact]
    public void QuerySelect_PolumjerVeciOd()
    {
        var vm = Open(Mixed());

        vm.QuickSelect(new CadQuickSelectQuery { Property = CadQuickSelectProperty.Radius, Operator = CadQuickSelectOperator.GreaterThan, Value = "5" })
            .ShouldBe(1);
        vm.QuickSelect(new CadQuickSelectQuery { Property = CadQuickSelectProperty.Radius, Operator = CadQuickSelectOperator.LessThan, Value = "5" })
            .ShouldBe(1);
    }

    [Fact]
    public void QuerySelect_SlojUzorak()
    {
        var vm = Open(Mixed());

        vm.QuickSelect(new CadQuickSelectQuery { Property = CadQuickSelectProperty.Layer, Operator = CadQuickSelectOperator.Wildcard, Value = "REZ*" })
            .ShouldBe(3);
        vm.QuickSelect(new CadQuickSelectQuery { Property = CadQuickSelectProperty.Layer, Operator = CadQuickSelectOperator.Wildcard, Value = "REZ_?" })
            .ShouldBe(3);
        vm.QuickSelect(new CadQuickSelectQuery { Property = CadQuickSelectProperty.Layer, Operator = CadQuickSelectOperator.NotEqual, Value = "REZ_2" })
            .ShouldBe(2);
    }

    [Fact]
    public void QuerySelect_BojaJeStvarnaBoja()
    {
        var vm = Open(Mixed());

        // Linija na REZ_1 ima vlastitu crvenu (1); krugovi na REZ_2 nasljeđuju zelenu (3) od sloja.
        vm.QuickSelect(new CadQuickSelectQuery { Property = CadQuickSelectProperty.Color, Operator = CadQuickSelectOperator.Equal, Value = "3" })
            .ShouldBe(2);
        vm.QuickSelect(new CadQuickSelectQuery { Property = CadQuickSelectProperty.Color, Operator = CadQuickSelectOperator.Equal, Value = "1", TypeName = "LINE" })
            .ShouldBe(1);
    }

    [Fact]
    public void QuerySelect_IskljuciIzNovogOdabira()
    {
        var vm = Open(Mixed());

        vm.QuickSelect(new CadQuickSelectQuery { TypeName = "LINE", Exclude = true }).ShouldBe(2);
    }

    [Fact]
    public void QuerySelect_PrimijeniNaTrenutniOdabir()
    {
        var vm = Open(Mixed());
        vm.QuickSelect(new CadQuickSelectQuery { TypeName = "CIRCLE" }).ShouldBe(2);

        // Unutar trenutnog odabira (2 kruga) traže se samo oni s polumjerom > 5.
        vm.QuickSelect(new CadQuickSelectQuery
        {
            ApplyToCurrentSelection = true,
            Property = CadQuickSelectProperty.Radius,
            Operator = CadQuickSelectOperator.GreaterThan,
            Value = "5",
        }).ShouldBe(1);

        // Isključivanje unutar odabira: ostaje ono što NIJE veće od 5 → u odabiru je samo veliki krug pa ostaje 0.
        vm.QuickSelect(new CadQuickSelectQuery
        {
            ApplyToCurrentSelection = true,
            Property = CadQuickSelectProperty.Radius,
            Operator = CadQuickSelectOperator.GreaterThan,
            Value = "5",
            Exclude = true,
        }).ShouldBe(0);
    }

    [Fact]
    public void QuerySelect_DodajTrenutnomOdabiru()
    {
        var vm = Open(Mixed());
        vm.QuickSelect(new CadQuickSelectQuery { TypeName = "LINE" }).ShouldBe(2);

        vm.QuickSelect(new CadQuickSelectQuery
        {
            Property = CadQuickSelectProperty.Radius,
            Operator = CadQuickSelectOperator.GreaterThan,
            Value = "5",
            AppendToSelection = true,
        }).ShouldBe(3);
    }

    [Fact]
    public void QuerySelect_SvojstvaPoVrstiObjekta()
    {
        CadViewerViewModel.QuickSelectProperties("LINE").ShouldNotContain(CadQuickSelectProperty.Radius);
        CadViewerViewModel.QuickSelectProperties("CIRCLE").ShouldContain(CadQuickSelectProperty.Radius);
        CadViewerViewModel.QuickSelectProperties(null).ShouldContain(CadQuickSelectProperty.Radius);
    }

    [Theory]
    [InlineData("REZ*", "REZ_1", true)]
    [InlineData("rez*", "REZ_1", true)]
    [InlineData("REZ_?", "REZ_12", false)]
    [InlineData("*_2", "REZ_2", true)]
    [InlineData("A.B", "AxB", false)]
    public void WildcardMatch_StarIUpitnik(string pattern, string text, bool expected)
        => CadQuickSelectQuery.WildcardMatch(text, pattern).ShouldBe(expected);

    // ---------------------------------------------------------------- D-13 SELECTSIMILAR postavke

    [Fact]
    public void SelectSimilar_ZadanoPodudaraSvaSvojstva()
    {
        var vm = Open(Mixed());
        vm.SelectSimilarSettings.ShouldBe(CadSelectSimilarProperties.Color | CadSelectSimilarProperties.Layer | CadSelectSimilarProperties.Linetype | CadSelectSimilarProperties.Lineweight);

        // Odabrana je crvena linija (REZ_1): druga linija je na drugom sloju i drugačije boje pa se ne odabire.
        vm.QuickSelect(new CadQuickSelectQuery { Property = CadQuickSelectProperty.Layer, Operator = CadQuickSelectOperator.Equal, Value = "REZ_1" })
            .ShouldBe(1);
        vm.RunCommandByName("SELECTSIMILAR").ShouldBeTrue();

        vm.SelectedIdList().Count.ShouldBe(1);
    }

    [Fact]
    public void SelectSimilar_SamoVrstaObjekta()
    {
        var vm = Open(Mixed());
        vm.SelectSimilarSettings = CadSelectSimilarProperties.None;
        vm.QuickSelect(new CadQuickSelectQuery { Property = CadQuickSelectProperty.Layer, Operator = CadQuickSelectOperator.Equal, Value = "REZ_1" })
            .ShouldBe(1);

        vm.RunCommandByName("SELECTSIMILAR").ShouldBeTrue();

        vm.SelectedIdList().Count.ShouldBe(2); // obje linije, neovisno o sloju i boji
    }

    [Fact]
    public void SelectSimilar_SamoSloj()
    {
        var vm = Open(Mixed());
        vm.SelectSimilarSettings = CadSelectSimilarProperties.Layer;
        vm.QuickSelect(new CadQuickSelectQuery { TypeName = "CIRCLE", Property = CadQuickSelectProperty.Radius, Operator = CadQuickSelectOperator.LessThan, Value = "5" })
            .ShouldBe(1);

        vm.RunCommandByName("SELECTSIMILAR").ShouldBeTrue();

        vm.SelectedIdList().Count.ShouldBe(2); // oba kruga su na sloju REZ_2
    }

    // ---------------------------------------------------------------- D-17 naredbe i uzorci

    [Theory]
    [InlineData("DSETTINGS")]
    [InlineData("SSSETTINGS")]
    [InlineData("LINETYPE")]
    public void Naredbe_SuUPopisuAliasa(string command)
        => CadAliasTable.Commands.ShouldContain(command);

    [Theory]
    [InlineData("DS", "DSETTINGS")]
    [InlineData("SE", "DSETTINGS")]
    [InlineData("SSS", "SSSETTINGS")]
    [InlineData("LT", "LINETYPE")]
    [InlineData("LTYPE", "LINETYPE")]
    public void Aliasi_RazrjesavajuNaredbu(string alias, string command)
        => CadAliasTable.Defaults.Resolve(alias).ShouldBe(command);

    [Fact]
    public void UzorciRenderera_KorisnickiSeDodajuAliUgradjeniSeNeNadjacavaju()
    {
        try
        {
            LinetypePatternLibrary.SetUserPatterns(
            [
                KeyValuePair.Create("UT_RENDER_TIP", UserPattern),
                KeyValuePair.Create("Dashed", ClashPattern),
            ]);

            LinetypePatternLibrary.Patterns.TryGetValue("ut_render_tip", out var user).ShouldBeTrue();
            user.ShouldBe(UserPattern);
            LinetypePatternLibrary.Patterns["Dashed"].ShouldBe(DashedPattern);
        }
        finally
        {
            LinetypePatternLibrary.SetUserPatterns([]);
        }

        LinetypePatternLibrary.Patterns.ContainsKey("UT_RENDER_TIP").ShouldBeFalse();
    }
}
