using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// ADR-045 A-8.3.5c: <see cref="PathRuleSetEditorViewModel.AddPresetCommand"/> — preset je SJEME, ne tip. Dodano
/// pravilo je običan <see cref="ConditionRuleEditorViewModel"/> koji se dalje normalno uređuje, ulazi u
/// <see cref="PathRuleSetEditorViewModel.IsDirty"/> i u <see cref="PathRuleSetEditorViewModel.ToEntry"/>.
/// Postojeći <c>AddRuleCommand</c> ostaje nepromijenjen („Prazno pravilo").
/// </summary>
public sealed class ConditionRulePresetCommandTests
{
    private static PathRuleSetEditorViewModel Editor()
        => new(new PathRuleSetEntry { Name = "R" });

    private static ConditionRulePreset Preset(string label)
        => ConditionRulePresets.All.Single(p => p.Label == label);

    [Fact]
    public void Presets_IzlozeniIzVM_IstiKatalogKaoCore()
        => Editor().Presets.ShouldBe(ConditionRulePresets.All);

    [Fact]
    public void AddPreset_DodajePravilo_SVrijednostimaPreseta()
    {
        var vm = Editor();

        vm.AddPresetCommand.Execute(Preset("Male kružne rupe"));

        vm.Rules.Count.ShouldBe(1);
        var rule = vm.Rules[0];
        rule.Kind.ShouldBe(ContourKind.Hole);
        rule.Shape.ShouldBe(ContourShape.Circular);
        rule.MaxSize.ShouldBe(15.0);
        rule.FeedPercent.ShouldBe(60.0); // 0.6 → 60 %
        double.IsNaN(rule.MinSize).ShouldBeTrue(); // neupotrijebljen uvjet = prazno, NE 0
        double.IsNaN(rule.MaxCornerAngleDeg).ShouldBeTrue();
    }

    [Fact]
    public void AddPreset_OstriKutovi_DistanceNula_IValjano()
    {
        var vm = Editor();

        vm.AddPresetCommand.Execute(Preset("Oštri kutovi"));

        var rule = vm.Rules[0];
        rule.MaxCornerAngleDeg.ShouldBe(30.0);
        rule.DistanceBeforeMm.ShouldBe(0.0);
        rule.DistanceAfterMm.ShouldBe(0.0);
        rule.IsValid.ShouldBeTrue();
    }

    [Fact]
    public void AddPreset_DodanoPravilo_JeUredivo()
    {
        var vm = Editor();
        vm.AddPresetCommand.Execute(Preset("Male rupe (bilo koji oblik)"));

        var rule = vm.Rules[0];
        rule.MinSize = 40.0;
        rule.FeedPercent = 85.0;
        rule.Kind = null; // preset ne zaključava ništa

        rule.IsValid.ShouldBeTrue();
        var saved = vm.ToEntry().Rules[0];
        saved.MinSize.ShouldBe(40.0);
        saved.FeedFactor.ShouldBe(0.85);
        saved.Kind.ShouldBeNull();
    }

    [Fact]
    public void AddPreset_CiniEditorDirty_IUlaziUToEntry()
    {
        var vm = Editor();
        vm.IsDirty.ShouldBeFalse();

        vm.AddPresetCommand.Execute(Preset("Oštri kutovi"));

        vm.IsDirty.ShouldBeTrue();
        vm.ToEntry().Rules.Count.ShouldBe(1);
        vm.ToEntry().Rules[0].MaxCornerAngleDeg.ShouldBe(30.0);
    }

    [Fact]
    public void AddPreset_SviPreseti_DajuValjanoPravilo()
    {
        foreach (var preset in ConditionRulePresets.All)
        {
            var vm = Editor();
            vm.AddPresetCommand.Execute(preset);
            vm.Rules[0].IsValid.ShouldBeTrue(preset.Label);
            vm.IsValid.ShouldBeTrue(preset.Label);
        }
    }

    [Fact]
    public void AddPreset_ViseputaSeAkumulira_BezDijeljenogStanja()
    {
        var vm = Editor();
        vm.AddPresetCommand.Execute(Preset("Oštri kutovi"));
        vm.AddPresetCommand.Execute(Preset("Oštri kutovi"));

        vm.Rules.Count.ShouldBe(2);
        vm.Rules[0].MaxCornerAngleDeg = 12.0;
        vm.Rules[1].MaxCornerAngleDeg.ShouldBe(30.0); // drugo pravilo netaknuto
    }

    [Fact]
    public void AddPreset_Null_NeDodajeNista()
    {
        var vm = Editor();
        vm.AddPresetCommand.Execute(null);
        vm.Rules.ShouldBeEmpty();
    }

    /// <summary>„Prazno pravilo" preset mora dati ISTO što i postojeći AddRuleCommand (bez regresije A-8.3.2).</summary>
    [Fact]
    public void PraznoPravilo_Preset_JednakoAddRuleCommand()
    {
        var a = Editor();
        a.AddRuleCommand.Execute(null);

        var b = Editor();
        b.AddPresetCommand.Execute(Preset("Prazno pravilo"));

        b.ToEntry().Rules[0].ShouldBe(a.ToEntry().Rules[0]);
    }
}
