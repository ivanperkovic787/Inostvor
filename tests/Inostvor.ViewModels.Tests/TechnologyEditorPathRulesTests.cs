using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Toolpath;
using Inostvor.ViewModels;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// ADR-045 A-8.3.5a: snapshot Path Rules je DIO KONFIGURACIJE tehnologije, pa mora biti vidljiv i uklonjiv iz
/// editora tehnologije. <c>ToEntry()</c> sada piše <c>PathRules</c> EKSPLICITNO (ne oslanja se na <c>with</c>).
/// Uređivanje pravila ostaje isključivo u Biblioteci Path Rules (bez drugog editora iste semantike).
/// </summary>
public sealed class TechnologyEditorPathRulesTests
{
    private static TechnologyEntry WithRules(params ConditionRuleDef[] rules) => new()
    {
        Name = "Aluminij 2 mm",
        Material = "Aluminij",
        ThicknessMm = 2,
        Settings = TechnologySettings.Default with
        {
            KerfWidth = 1.4,
            FeedRate = 1750,
            PathRules = new PathRuleSet { Name = "Fini", Rules = rules },
        },
    };

    // ---- Vidljivost ----

    [Fact]
    public void TehnologijaSPravilima_IzlazeNazivISazetke()
    {
        var vm = new TechnologyEditorViewModel(WithRules(
            new ConditionRuleDef { Kind = ContourKind.Hole, MinSize = 20, FeedFactor = 0.6 },
            new ConditionRuleDef { MaxCornerAngleDeg = 45, FeedFactor = 0.6, DistanceBeforeMm = 10, DistanceAfterMm = 5 }));

        vm.HasPathRules.ShouldBeTrue();
        vm.PathRuleSetName.ShouldBe("Fini");
        vm.PathRuleSummaries.Count.ShouldBe(2);
        vm.PathRuleSummaries[0].ShouldContain("rupa");
        vm.PathRuleSummaries[0].ShouldContain("min ≤ 20 mm");
        vm.PathRuleSummaries[1].ShouldContain("kut ≤ 45");
        vm.PathRuleSummaries[1].ShouldContain("zona 10/5 mm");
    }

    [Fact]
    public void TehnologijaBezPravila_NemaPrikaza()
    {
        var vm = new TechnologyEditorViewModel(new TechnologyEntry { Name = "T" });

        vm.HasPathRules.ShouldBeFalse();
        vm.PathRuleSummaries.ShouldBeEmpty();
    }

    [Fact]
    public void RulesetBezNaziva_DajeZamjenskiTekst()
    {
        var entry = new TechnologyEntry
        {
            Name = "T",
            Settings = TechnologySettings.Default with
            {
                PathRules = new PathRuleSet { Rules = [new ConditionRuleDef { MaxArcDiameter = 20, FeedFactor = 0.6 }] },
            },
        };

        new TechnologyEditorViewModel(entry).PathRuleSetName.ShouldBe("(bez naziva)");
    }

    // ---- Uklanjanje ----

    [Fact]
    public void UkloniPravila_ToEntryDajePrazanRuleset()
    {
        var vm = new TechnologyEditorViewModel(WithRules(new ConditionRuleDef { MaxArcDiameter = 20, FeedFactor = 0.6 }));

        vm.RemovePathRulesCommand.Execute(null);

        vm.HasPathRules.ShouldBeFalse();
        vm.ToEntry().Settings.PathRules.IsEmpty.ShouldBeTrue();
    }

    [Fact]
    public void UkloniPravila_NeDiraOstalePostavke()
    {
        var vm = new TechnologyEditorViewModel(WithRules(new ConditionRuleDef { MaxArcDiameter = 20, FeedFactor = 0.6 }));

        vm.RemovePathRulesCommand.Execute(null);
        var entry = vm.ToEntry();

        entry.Name.ShouldBe("Aluminij 2 mm");
        entry.Material.ShouldBe("Aluminij");
        entry.ThicknessMm.ShouldBe(2);
        entry.Settings.KerfWidth.ShouldBe(1.4);
        entry.Settings.FeedRate.ShouldBe(1750);
    }

    // ---- Regresija: uređivanje drugih polja ČUVA pravila (sada eksplicitno) ----

    [Fact]
    public void UredivanjeDrugihPolja_CuvaPathRules()
    {
        var vm = new TechnologyEditorViewModel(WithRules(
            new ConditionRuleDef { Kind = ContourKind.Hole, MinSize = 20, FeedFactor = 0.6 }));

        vm.KerfWidth = 2.0;
        vm.FeedRate = 1200;

        var rules = vm.ToEntry().Settings.PathRules;
        rules.Name.ShouldBe("Fini");
        rules.Rules.ShouldHaveSingleItem().MinSize.ShouldBe(20);
        rules.Rules[0].Kind.ShouldBe(ContourKind.Hole);
    }

    // ---- Formatter ----

    [Fact]
    public void Describe_BezUvjeta_KazeSviPotezi()
        => ConditionRuleText.Describe(new ConditionRuleDef { FeedFactor = 0.8 })
            .ShouldBe("KADA svi potezi → TADA 80 %");

    [Fact]
    public void Describe_NazivPravila_JePrefiks()
        => ConditionRuleText.Describe(new ConditionRuleDef { MaxArcDiameter = 20, FeedFactor = 0.6, Name = "Mali krug" })
            .ShouldStartWith("Mali krug: KADA");
}
