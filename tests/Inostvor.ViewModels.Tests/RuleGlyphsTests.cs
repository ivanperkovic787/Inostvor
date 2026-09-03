using System;
using System.Linq;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// ADR-045 A-8.3.6b: ikona pravila se IZVODI iz definicije (<see cref="RuleGlyphs.For"/>), ne pohranjuje. Zato
/// preseti i ručno kreirana pravila nužno dijele isti vizualni vokabular — nema dvije liste koje se mogu razići,
/// i Core (<see cref="ConditionRulePresets"/>) ostaje potpuno UI-agnostičan.
/// </summary>
public sealed class RuleGlyphsTests
{
    // ---- Prioritet izvođenja: kut → oblik → vrsta → None ----

    [Fact]
    public void Kut_ImaPrioritetNadOblikomIVrstom()
    {
        var rule = new ConditionRuleDef
        {
            Kind = ContourKind.Hole,
            Shape = ContourShape.Circular,
            MaxCornerAngleDeg = 30,
            FeedFactor = 0.6,
        };

        RuleGlyphs.For(rule).ShouldBe(RuleGlyph.Corner);
    }

    [Fact]
    public void Oblik_ImaPrioritetNadVrstom()
    {
        var rule = new ConditionRuleDef { Kind = ContourKind.Hole, Shape = ContourShape.Circular, FeedFactor = 0.6 };

        RuleGlyphs.For(rule).ShouldBe(RuleGlyph.Circular);
    }

    [Theory]
    [InlineData(ContourShape.Circular, RuleGlyph.Circular)]
    [InlineData(ContourShape.Polygonal, RuleGlyph.Polygonal)]
    [InlineData(ContourShape.Open, RuleGlyph.OpenShape)]
    [InlineData(ContourShape.Unknown, RuleGlyph.None)]
    public void Oblik_SePreslikava(ContourShape shape, RuleGlyph expected)
        => RuleGlyphs.For(new ConditionRuleDef { Shape = shape, FeedFactor = 1.0 }).ShouldBe(expected);

    [Theory]
    [InlineData(ContourKind.Hole, RuleGlyph.Hole)]
    [InlineData(ContourKind.Outer, RuleGlyph.Outer)]
    [InlineData(ContourKind.Open, RuleGlyph.OpenPath)]
    [InlineData(ContourKind.Unclassified, RuleGlyph.None)]
    public void Vrsta_SePreslikava(ContourKind kind, RuleGlyph expected)
        => RuleGlyphs.For(new ConditionRuleDef { Kind = kind, FeedFactor = 1.0 }).ShouldBe(expected);

    [Fact]
    public void BezUvjeta_None()
        => RuleGlyphs.For(new ConditionRuleDef { FeedFactor = 1.0 }).ShouldBe(RuleGlyph.None);

    /// <summary>Sama veličina ne nosi ikonu — ona opisuje PRAG, ne geometrijski tip.</summary>
    [Fact]
    public void SamoVelicina_None()
        => RuleGlyphs.For(new ConditionRuleDef { MinSize = 15, MaxSize = 30, FeedFactor = 0.6 })
            .ShouldBe(RuleGlyph.None);

    [Fact]
    public void For_Null_BacaArgumentNull()
        => Should.Throw<ArgumentNullException>(() => RuleGlyphs.For(null!));

    // ---- Preseti (točka 7: isti vokabular bez ijednog dodatnog mapiranja) ----

    [Theory]
    [InlineData("Male kružne rupe", RuleGlyph.Circular)]
    [InlineData("Male rupe (bilo koji oblik)", RuleGlyph.Hole)]
    [InlineData("Oštri kutovi", RuleGlyph.Corner)]
    [InlineData("Prazno pravilo", RuleGlyph.None)]
    public void Preset_DobivaOcekivanuIkonu(string label, RuleGlyph expected)
        => RuleGlyphs.For(ConditionRulePresets.All.Single(p => p.Label == label).Def).ShouldBe(expected);

    /// <summary>Ista definicija → ista ikona, bez obzira je li nastala iz preseta ili ručno.</summary>
    [Fact]
    public void RucnoPravilo_IstoKaoPreset_IstaIkona()
    {
        var preset = ConditionRulePresets.All.Single(p => p.Label == "Male kružne rupe").Def;
        var rucno = new ConditionRuleDef
        {
            Kind = ContourKind.Hole,
            Shape = ContourShape.Circular,
            MaxSize = 15.0,
            FeedFactor = 0.6,
        };

        RuleGlyphs.For(rucno).ShouldBe(RuleGlyphs.For(preset));
    }

    // ---- Opcije ComboBoxeva ----

    [Fact]
    public void SvakaVrstaOpcija_ImaDefiniciju()
    {
        var vm = new ConditionRuleEditorViewModel(new ConditionRuleDef { FeedFactor = 1.0 });

        foreach (var option in vm.KindOptions)
        {
            option.Description.ShouldNotBeNullOrWhiteSpace(option.Label);
        }
    }

    [Fact]
    public void SvakiOblikOpcija_ImaDefiniciju()
    {
        var vm = new ConditionRuleEditorViewModel(new ConditionRuleDef { FeedFactor = 1.0 });

        foreach (var option in vm.ShapeOptions)
        {
            option.Description.ShouldNotBeNullOrWhiteSpace(option.Label);
        }
    }

    [Fact]
    public void OpcijeIkone_OdgovarajuIzvedenima()
    {
        var vm = new ConditionRuleEditorViewModel(new ConditionRuleDef { FeedFactor = 1.0 });

        vm.KindOptions.Single(o => o.Value == ContourKind.Hole).Glyph.ShouldBe(RuleGlyph.Hole);
        vm.KindOptions.Single(o => o.Value is null).Glyph.ShouldBe(RuleGlyph.None); // „Bilo koja"
        vm.ShapeOptions.Single(o => o.Value == ContourShape.Polygonal).Glyph.ShouldBe(RuleGlyph.Polygonal);
        vm.ShapeOptions.Single(o => o.Value is null).Glyph.ShouldBe(RuleGlyph.None);
    }

    // ---- Traka sažetka ----

    [Fact]
    public void Summary_KombiniraIkonuIOpis()
    {
        var vm = new ConditionRuleEditorViewModel(new ConditionRuleDef
        {
            Kind = ContourKind.Hole,
            Shape = ContourShape.Circular,
            MaxSize = 15.0,
            FeedFactor = 0.6,
        });

        vm.Glyph.ShouldBe(RuleGlyph.Circular);
        vm.SummaryText.ShouldBe(ConditionRuleText.Describe(vm.ToConditionRuleDef()));
        vm.SummaryText.ShouldContain("rupa");
        vm.SummaryText.ShouldContain("60 %");
    }

    [Fact]
    public void Summary_PratiIzmjenuPravila()
    {
        var vm = new ConditionRuleEditorViewModel(new ConditionRuleDef { Kind = ContourKind.Hole, FeedFactor = 0.6 });
        vm.Glyph.ShouldBe(RuleGlyph.Hole);

        var raised = 0;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(vm.Glyph) or nameof(vm.SummaryText))
            {
                raised++;
            }
        };

        vm.MaxCornerAngleDeg = 30.0;

        raised.ShouldBeGreaterThan(0);
        vm.Glyph.ShouldBe(RuleGlyph.Corner);
    }
}
