using System.Text.Json;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Toolpath;
using Inostvor.ViewModels;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// ADR-045 A-8.3.2: <see cref="PathRuleSetEditorViewModel"/> — VM sloj (bez XAML). <see cref="PathRuleSetEditorViewModel.ToEntry"/>
/// čuva Id + duboko kopira listu; valjanost = naziv ruleseta + svako pravilo (Core validator, bez duplikacije).
/// Uključuje SEMANTIČKI round-trip UI → ConditionRuleDef → serialize → deserialize (dokaz da editor ne gubi podatke).
/// </summary>
public sealed class PathRuleSetEditorViewModelTests
{
    // ---- ToEntry ----

    [Fact]
    public void ToEntry_CuvaId_TrimNaziv_KopiraPravila()
    {
        var entry = new PathRuleSetEntry { Name = "R", Rules = [new ConditionRuleDef { MaxArcDiameter = 20, FeedFactor = 0.6 }] };
        var vm = new PathRuleSetEditorViewModel(entry);
        vm.Name = "  R2  ";

        var result = vm.ToEntry();
        result.Id.ShouldBe(entry.Id);
        result.Name.ShouldBe("R2"); // trimano
        result.Rules.Count.ShouldBe(1);
        result.Rules[0].MaxArcDiameter.ShouldBe(20);
    }

    [Fact]
    public void ToEntry_Snapshot_MutacijaNakonToEntryNeMijenja()
    {
        var vm = new PathRuleSetEditorViewModel(new PathRuleSetEntry { Name = "R" });
        vm.AddRuleCommand.Execute(null);

        var snapshot = vm.ToEntry();
        vm.AddRuleCommand.Execute(null); // mutacija editora NAKON ToEntry

        snapshot.Rules.Count.ShouldBe(1); // nepromijenjeno
    }

    // ---- IsValid ----

    [Fact]
    public void PrazanNaziv_Nevaljan()
    {
        var vm = new PathRuleSetEditorViewModel(new PathRuleSetEntry { Name = "R" });
        vm.Name = "   ";
        vm.IsValid.ShouldBeFalse();
    }

    [Fact]
    public void PrazanRuleset_Valjan()
        => new PathRuleSetEditorViewModel(new PathRuleSetEntry { Name = "Prazan" }).IsValid.ShouldBeTrue();

    [Fact]
    public void NevaljanoPravilo_CiniSetNevaljanim()
    {
        var vm = new PathRuleSetEditorViewModel(new PathRuleSetEntry { Name = "R", Rules = [new ConditionRuleDef { MaxArcDiameter = 20, FeedFactor = 0.6 }] });
        vm.IsValid.ShouldBeTrue();

        vm.Rules[0].FeedPercent = 150; // nevaljan feed
        vm.IsValid.ShouldBeFalse();
    }

    [Fact]
    public void AddRule_RemoveRule_MijenjaListu()
    {
        var vm = new PathRuleSetEditorViewModel(new PathRuleSetEntry { Name = "R" });
        vm.AddRuleCommand.Execute(null);
        vm.AddRuleCommand.Execute(null);
        vm.Rules.Count.ShouldBe(2);

        vm.RemoveRuleCommand.Execute(vm.Rules[0]);
        vm.Rules.Count.ShouldBe(1);
    }

    // ---- Semantički round-trip: UI → ConditionRuleDef → JSON → natrag ----

    [Fact]
    public void UI_ToEntry_Serialize_Deserialize_SemantickiIdentican()
    {
        var entry = new PathRuleSetEntry
        {
            Name = "Mix",
            Rules =
            [
                new ConditionRuleDef { Kind = ContourKind.Hole, MinSize = 12, FeedFactor = 0.5 },
                new ConditionRuleDef { MaxArcDiameter = 20, FeedFactor = 0.6 },
                new ConditionRuleDef { MaxCornerAngleDeg = 45, FeedFactor = 0.7, DistanceBeforeMm = 10, DistanceAfterMm = 8 },
                new ConditionRuleDef { FeedFactor = 0.8 }, // samo THEN
            ],
        };

        var toSave = new PathRuleSetEditorViewModel(entry).ToEntry();
        var json = JsonSerializer.Serialize(toSave);
        var reloaded = JsonSerializer.Deserialize<PathRuleSetEntry>(json).ShouldNotBeNull();

        reloaded.Id.ShouldBe(toSave.Id);
        reloaded.Rules.Count.ShouldBe(toSave.Rules.Count);
        for (var i = 0; i < toSave.Rules.Count; i++)
        {
            reloaded.Rules[i].ShouldBe(toSave.Rules[i]); // ConditionRuleDef record-jednakost (svi WHEN/THEN)
        }

        // I nakon reload-a editor daje identičan model (UI ne gubi ništa).
        var reVm = new PathRuleSetEditorViewModel(reloaded);
        for (var i = 0; i < reVm.Rules.Count; i++)
        {
            reVm.Rules[i].ToConditionRuleDef().ShouldBe(toSave.Rules[i]);
        }
    }
}
