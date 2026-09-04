using System;
using System.Collections.Generic;
using System.Linq;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Toolpath;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// ADR-045 A-8.3.5a-dorada: <c>IsDirty</c> je IZVEDEN (bez pohranjenog flaga), a „Primijeni na tehnologiju" je
/// strogo gejtan: kopira SPREMLJENI ruleset, pa je dopušten samo kad je spremljen i bez nespremljenih izmjena.
/// Nikad tiha primjena stare verzije ni tihi no-op.
/// </summary>
public sealed class PathRuleSetDirtyAndApplyTests
{
    private sealed class FakeRuleSetRepo : IPathRuleSetRepository
    {
        private readonly Dictionary<Guid, PathRuleSetEntry> _store = [];
        public event EventHandler? Changed;
        public int SaveCount { get; private set; }
        public IReadOnlyList<PathRuleSetEntry> GetAll() => _store.Values.OrderBy(e => e.Name).ToList();
        public void Save(PathRuleSetEntry entry) { SaveCount++; _store[entry.Id] = entry; Changed?.Invoke(this, EventArgs.Empty); }
        public void Delete(Guid id) { _store.Remove(id); Changed?.Invoke(this, EventArgs.Empty); }
    }

    private sealed class FakeTechRepo : ITechnologyRepository
    {
        private readonly Dictionary<Guid, TechnologyEntry> _store = [];
        public event EventHandler? Changed;
        public int SaveCount { get; private set; }
        public IReadOnlyList<TechnologyEntry> GetAll() => _store.Values.OrderBy(e => e.Name).ToList();
        public void Save(TechnologyEntry entry) { SaveCount++; _store[entry.Id] = entry; Changed?.Invoke(this, EventArgs.Empty); }
        public void Delete(Guid id) { _store.Remove(id); Changed?.Invoke(this, EventArgs.Empty); }
    }

    private readonly FakeRuleSetRepo _repo = new();
    private readonly FakeTechRepo _techRepo = new();

    private PathRuleSetLibraryViewModel Vm() => new(_repo, _techRepo);

    // Po jedno pravilo SVAKE vrste koju editor može proizvesti (uklj. prazne/null uvjete i distance).
    private static ConditionRuleDef[] EveryRuleType() =>
    [
        new() { Kind = ContourKind.Hole, MinSize = 20, FeedFactor = 0.6 },
        new() { MaxArcDiameter = 20, FeedFactor = 0.6 },
        new() { MaxCornerAngleDeg = 45, FeedFactor = 0.7, DistanceBeforeMm = 10, DistanceAfterMm = 8 },
        new() { Kind = ContourKind.Outer, Shape = ContourShape.Circular, MinSize = 10, MaxSize = 50, FeedFactor = 0.5 },
        new() { FeedFactor = 0.8 }, // samo THEN
        new() { MaxArcDiameter = 15, FeedFactor = 1.0, Name = "Imenovano" },
    ];

    // ---- PRVI TEST: svjež editor NE SMIJE biti dirty (inače je editorska reprezentacija kriva) ----

    [Fact]
    public void FreshEditor_FromEveryRuleType_IsNotDirty()
    {
        var entry = new PathRuleSetEntry { Name = "Svi tipovi", Rules = EveryRuleType() };

        var editor = new PathRuleSetEditorViewModel(entry);

        editor.IsDirty.ShouldBeFalse();
        editor.ToEntry().Rules.ShouldBe(entry.Rules); // round-trip je i sadržajno identičan
    }

    [Fact]
    public void FreshEditor_PrazanRuleset_NijeDirty()
        => new PathRuleSetEditorViewModel(new PathRuleSetEntry { Name = "Prazan" }).IsDirty.ShouldBeFalse();

    // ---- IsDirty reagira na sve izvore promjene ----

    [Fact]
    public void PromjenaNaziva_CiniDirty()
    {
        var editor = new PathRuleSetEditorViewModel(new PathRuleSetEntry { Name = "R" });
        editor.Name = "R2";
        editor.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public void SamoRazmaciUNazivu_NisuDirty()
    {
        var editor = new PathRuleSetEditorViewModel(new PathRuleSetEntry { Name = "R" });
        editor.Name = "  R  "; // ToEntry ionako trima
        editor.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public void PromjenaPoljaPravila_CiniDirty()
    {
        var editor = new PathRuleSetEditorViewModel(
            new PathRuleSetEntry { Name = "R", Rules = [new ConditionRuleDef { MaxArcDiameter = 20, FeedFactor = 0.6 }] });

        editor.Rules[0].FeedPercent = 55;

        editor.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public void DodavanjeIUklanjanjePravila_CiniDirty()
    {
        var editor = new PathRuleSetEditorViewModel(new PathRuleSetEntry { Name = "R" });

        editor.AddRuleCommand.Execute(null);
        editor.IsDirty.ShouldBeTrue();

        editor.RemoveRuleCommand.Execute(editor.Rules[0]);
        editor.IsDirty.ShouldBeFalse(); // vraćeno na izvorno stanje
    }

    [Fact]
    public void PromjenaPaVracanje_NijeDirty()
    {
        var editor = new PathRuleSetEditorViewModel(
            new PathRuleSetEntry { Name = "R", Rules = [new ConditionRuleDef { MaxArcDiameter = 20, FeedFactor = 0.6 }] });

        editor.Rules[0].MaxArcDiameter = 25;
        editor.IsDirty.ShouldBeTrue();

        editor.Rules[0].MaxArcDiameter = 20;
        editor.IsDirty.ShouldBeFalse();
    }

    // ---- Lifecycle: baseline se resetira sam (nema pohranjenog flaga) ----

    [Fact]
    public void NakonSavea_EditorNijeDirty_IJeSpremljen()
    {
        var vm = Vm();
        vm.NewCommand.Execute(null);
        vm.Editor!.Name = "R";

        vm.IsEditorSaved.ShouldBeFalse(); // novi ruleset još nije u biblioteci
        vm.SaveCommand.Execute(null);

        vm.Editor.ShouldNotBeNull().IsDirty.ShouldBeFalse();
        vm.IsEditorSaved.ShouldBeTrue();
    }

    [Fact]
    public void PromjenaSelekcije_DajeCistEditor()
    {
        _repo.Save(new PathRuleSetEntry { Name = "A", Rules = [new ConditionRuleDef { MaxArcDiameter = 10, FeedFactor = 0.5 }] });
        _repo.Save(new PathRuleSetEntry { Name = "B" });
        var vm = Vm();

        vm.SelectedEntry = vm.Entries.First(e => e.Name == "A");
        vm.Editor!.Name = "PROMIJENJENO";
        vm.Editor.IsDirty.ShouldBeTrue();

        vm.SelectedEntry = vm.Entries.First(e => e.Name == "B");
        vm.Editor.ShouldNotBeNull().IsDirty.ShouldBeFalse();
    }

    [Fact]
    public void NakonDuplicate_EditorNijeDirty_IJeSpremljen()
    {
        var original = new PathRuleSetEntry { Name = "R", Rules = [new ConditionRuleDef { MaxArcDiameter = 5, FeedFactor = 0.6 }] };
        _repo.Save(original);
        var vm = Vm();
        vm.SelectedEntry = vm.Entries.First(e => e.Id == original.Id);

        vm.DuplicateCommand.Execute(null);

        vm.Editor.ShouldNotBeNull().IsDirty.ShouldBeFalse();
        vm.IsEditorSaved.ShouldBeTrue();
    }

    // ---- „Primijeni" gejtanje ----

    private (PathRuleSetLibraryViewModel Vm, TechnologyEntry Tech) Prepared()
    {
        var tech = new TechnologyEntry { Name = "T", Settings = TechnologySettings.Default };
        _techRepo.Save(tech);
        _repo.Save(new PathRuleSetEntry { Name = "R", Rules = [new ConditionRuleDef { MaxArcDiameter = 20, FeedFactor = 0.6 }] });

        var vm = Vm();
        vm.SelectedEntry = vm.Entries[0];
        vm.SelectedTechnology = vm.TechnologyOptions.First(o => o.Entry.Id == tech.Id).Entry;
        return (vm, tech);
    }

    [Fact]
    public void Apply_SpremljenICist_JeDopusten()
    {
        var (vm, tech) = Prepared();

        vm.CanApplyToTechnology.ShouldBeTrue();
        vm.ApplyBlockedReason.ShouldBe(string.Empty);

        vm.ApplyToTechnologyCommand.Execute(null);

        _techRepo.GetAll().First(t => t.Id == tech.Id).Settings.PathRules.Rules.Count.ShouldBe(1);
    }

    [Fact]
    public void Apply_NespremljeneIzmjene_JeBlokiran_INeDiraTehnologiju()
    {
        var (vm, tech) = Prepared();
        vm.Editor!.Rules[0].FeedPercent = 40; // uređeno, ali NE spremljeno

        vm.CanApplyToTechnology.ShouldBeFalse();
        vm.ApplyBlockedReason.ShouldContain("nespremljene izmjene");

        vm.ApplyToTechnologyCommand.Execute(null);

        _techRepo.GetAll().First(t => t.Id == tech.Id).Settings.PathRules.IsEmpty.ShouldBeTrue();
    }

    [Fact]
    public void Apply_NoviNespremljenRuleset_JeBlokiran_SJasnimRazlogom()
    {
        var tech = new TechnologyEntry { Name = "T", Settings = TechnologySettings.Default };
        _techRepo.Save(tech);
        var vm = Vm();
        vm.NewCommand.Execute(null);
        vm.SelectedTechnology = vm.TechnologyOptions[0].Entry;

        vm.CanApplyToTechnology.ShouldBeFalse();
        vm.ApplyBlockedReason.ShouldBe("Prvo spremi ruleset.");

        vm.ApplyToTechnologyCommand.Execute(null);

        _techRepo.GetAll().First(t => t.Id == tech.Id).Settings.PathRules.IsEmpty.ShouldBeTrue();
    }

    [Fact]
    public void Apply_BezOdabraneTehnologije_JeBlokiran()
    {
        _repo.Save(new PathRuleSetEntry { Name = "R" });
        var vm = Vm();
        vm.SelectedEntry = vm.Entries[0];

        vm.CanApplyToTechnology.ShouldBeFalse();
        vm.ApplyBlockedReason.ShouldBe("Odaberi tehnologiju.");
    }

    [Fact]
    public void Apply_PostajeDopusten_NakonSpremanjaIzmjena()
    {
        var (vm, _) = Prepared();
        vm.Editor!.Rules[0].FeedPercent = 40;
        vm.CanApplyToTechnology.ShouldBeFalse();

        vm.SaveCommand.Execute(null);
        vm.SelectedTechnology = vm.TechnologyOptions[0].Entry; // reselect ruleseta ne dira tehnologiju, ali budimo eksplicitni

        vm.CanApplyToTechnology.ShouldBeTrue();
    }
}
