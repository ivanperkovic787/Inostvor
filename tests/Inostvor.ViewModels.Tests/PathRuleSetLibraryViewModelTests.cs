using System;
using System.Collections.Generic;
using System.Linq;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Toolpath;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// ADR-040 A-5: Path Rules Library UI (VM sloj). CRUD/Duplicate/Apply kroz A-4 repo/apply; % ↔ FeedFactor;
/// validacija (prazan naziv/nevaljano pravilo se NE sprema); ljudske oznake; nepoznat Kind ne ruši editor.
/// </summary>
public sealed class PathRuleSetLibraryViewModelTests
{
    private sealed class FakeRuleSetRepo : IPathRuleSetRepository
    {
        private readonly Dictionary<Guid, PathRuleSetEntry> _store = [];
        public event EventHandler? Changed;
        public IReadOnlyList<PathRuleSetEntry> GetAll() => _store.Values.OrderBy(e => e.Name).ToList();
        public void Save(PathRuleSetEntry entry) { _store[entry.Id] = entry; Changed?.Invoke(this, EventArgs.Empty); }
        public void Delete(Guid id) { _store.Remove(id); Changed?.Invoke(this, EventArgs.Empty); }
    }

    private sealed class FakeTechRepo : ITechnologyRepository
    {
        private readonly Dictionary<Guid, TechnologyEntry> _store = [];
        public event EventHandler? Changed;
        public IReadOnlyList<TechnologyEntry> GetAll() => _store.Values.OrderBy(e => e.Name).ToList();
        public void Save(TechnologyEntry entry) { _store[entry.Id] = entry; Changed?.Invoke(this, EventArgs.Empty); }
        public void Delete(Guid id) { _store.Remove(id); Changed?.Invoke(this, EventArgs.Empty); }
    }

    private readonly FakeRuleSetRepo _repo = new();
    private readonly FakeTechRepo _techRepo = new();

    private PathRuleSetLibraryViewModel Vm() => new(_repo, _techRepo);

    // ---- CRUD / Duplicate ----

    [Fact]
    public void New_OtvaraEditor_PrazanRuleset()
    {
        var vm = Vm();
        vm.NewCommand.Execute(null);

        vm.HasEditor.ShouldBeTrue();
        vm.Editor!.Name.ShouldBe("Novi ruleset");
        vm.Editor.Rules.ShouldBeEmpty();
    }

    [Fact]
    public void Save_ValjanRuleset_Persistira()
    {
        var vm = Vm();
        vm.NewCommand.Execute(null);
        vm.Editor!.AddRuleCommand.Execute(null);

        vm.SaveCommand.Execute(null);

        _repo.GetAll().ShouldHaveSingleItem().Rules.Count.ShouldBe(1);
    }

    [Fact]
    public void Save_PrazanRulesetBezPravila_JeValjan()
    {
        var vm = Vm();
        vm.NewCommand.Execute(null); // naziv „Novi ruleset", 0 pravila

        vm.SaveCommand.Execute(null);

        _repo.GetAll().ShouldHaveSingleItem().Rules.ShouldBeEmpty();
    }

    [Fact]
    public void Save_PrazanNaziv_NePersistira()
    {
        var vm = Vm();
        vm.NewCommand.Execute(null);
        vm.Editor!.Name = "   ";

        vm.SaveCommand.Execute(null);

        _repo.GetAll().ShouldBeEmpty();
    }

    [Fact]
    public void Save_NevaljanoPravilo_PragNula_NePersistira()
    {
        var vm = Vm();
        vm.NewCommand.Execute(null);
        vm.Editor!.AddRuleCommand.Execute(null);
        vm.Editor.Rules[0].Threshold = 0; // prag mora biti > 0

        vm.Editor.IsValid.ShouldBeFalse();
        vm.SaveCommand.Execute(null);

        _repo.GetAll().ShouldBeEmpty();
    }

    [Fact]
    public void Duplicate_NoviId_IsteRules()
    {
        var original = new PathRuleSetEntry { Name = "R", Rules = [new PathRuleDef(PathRuleKind.SmallCircle, 5, 0.6)] };
        _repo.Save(original);
        var vm = Vm();
        vm.SelectedEntry = vm.Entries.First(e => e.Id == original.Id);

        vm.DuplicateCommand.Execute(null);

        _repo.GetAll().Count.ShouldBe(2);
        var dup = _repo.GetAll().First(e => e.Id != original.Id);
        dup.Name.ShouldBe("R (kopija)");
        dup.Rules.Count.ShouldBe(1);
    }

    [Fact]
    public void Delete_UklanjaIZatvaraEditor()
    {
        var original = new PathRuleSetEntry { Name = "R" };
        _repo.Save(original);
        var vm = Vm();
        vm.SelectedEntry = vm.Entries[0];

        vm.DeleteCommand.Execute(null);

        _repo.GetAll().ShouldBeEmpty();
        vm.HasEditor.ShouldBeFalse();
    }

    [Fact]
    public void AddRule_RemoveRule_MijenjaListu()
    {
        var vm = Vm();
        vm.NewCommand.Execute(null);
        vm.Editor!.AddRuleCommand.Execute(null);
        vm.Editor.AddRuleCommand.Execute(null);
        vm.Editor.Rules.Count.ShouldBe(2);

        vm.Editor.RemoveRuleCommand.Execute(vm.Editor.Rules[0]);

        vm.Editor.Rules.Count.ShouldBe(1);
    }

    // ---- Core ↔ UI mapiranje % + ljudske oznake ----

    [Fact]
    public void FeedPercent_MapiraNaFeedFactor()
    {
        var rule = new PathRuleDefEditorViewModel(new PathRuleDef(PathRuleKind.SmallCircle, 5, 0.6));
        rule.FeedPercent.ShouldBe(60.0, 1e-9);

        rule.FeedPercent = 75;
        rule.ToDef().FeedFactor.ShouldBe(0.75, 1e-9);
    }

    [Fact]
    public void LjudskeOznake_PoTipu()
    {
        var sc = new PathRuleDefEditorViewModel(new PathRuleDef(PathRuleKind.SmallCircle, 5, 0.6));
        sc.ThresholdLabel.ShouldBe("Ako je promjer ≤");
        sc.ThresholdUnit.ShouldBe("mm");

        var sh = new PathRuleDefEditorViewModel(new PathRuleDef(PathRuleKind.SharpCorner, 45, 0.7));
        sh.ThresholdLabel.ShouldBe("Ako je kut ≤");
        sh.ThresholdUnit.ShouldBe("°");
    }

    [Fact]
    public void Scope_RoundTrip_IZadrzavaSkrivenaPolja()
    {
        // A-7.2b: editor izlaže AppliesTo; ToDef ga vraća i ČUVA polja koja editor ne prikazuje (A-7.1 distance).
        var source = new PathRuleDef(PathRuleKind.SharpCorner, 45, 0.6) { DistanceBeforeMm = 10, DistanceAfterMm = 8 };
        var editor = new PathRuleDefEditorViewModel(source);

        editor.AppliesTo.ShouldBe(RuleScope.All); // default izvornog defa
        editor.ScopeOptions.ShouldContain(RuleScope.Hole);

        editor.AppliesTo = RuleScope.Outer;
        var def = editor.ToDef();
        def.AppliesTo.ShouldBe(RuleScope.Outer);
        def.DistanceBeforeMm.ShouldBe(10);  // skriveno polje zadržano
        def.DistanceAfterMm.ShouldBe(8);
    }

    [Fact]
    public void NepoznatiKind_NeRusiEditor()
    {
        var rule = new PathRuleDefEditorViewModel(new PathRuleDef((PathRuleKind)99, 5, 0.6));

        Should.NotThrow(() => { _ = rule.ThresholdLabel; _ = rule.ThresholdUnit; });
        rule.ThresholdLabel.ShouldBe("Ako je vrijednost ≤");
    }

    [Fact]
    public void ToEntry_CuvaId_DubokaKopija()
    {
        var original = new PathRuleSetEntry { Name = "R", Rules = [new PathRuleDef(PathRuleKind.SmallCircle, 5, 0.6)] };
        var editor = new PathRuleSetEditorViewModel(original);

        var entry = editor.ToEntry();
        entry.Id.ShouldBe(original.Id);
        entry.Rules.Count.ShouldBe(1);

        editor.AddRuleCommand.Execute(null); // mutacija editora NAKON ToEntry

        entry.Rules.Count.ShouldBe(1); // snapshot nepromijenjen
    }

    // ---- Apply to Technology (kopija, bez live linka) ----

    [Fact]
    public void ApplyToTechnology_KopiraRulesetUTehnologiju()
    {
        var tech = new TechnologyEntry { Name = "T", Settings = TechnologySettings.Default };
        _techRepo.Save(tech);
        var ruleset = new PathRuleSetEntry { Name = "R", Rules = [new PathRuleDef(PathRuleKind.SmallCircle, 5, 0.6)] };
        _repo.Save(ruleset);

        var vm = Vm();
        vm.SelectedEntry = vm.Entries.First(e => e.Id == ruleset.Id);
        vm.SelectedTechnology = vm.TechnologyOptions.First(t => t.Id == tech.Id);

        vm.ApplyToTechnologyCommand.Execute(null);

        var updated = _techRepo.GetAll().First(t => t.Id == tech.Id);
        updated.Settings.PathRules.Rules.Count.ShouldBe(1);
        updated.Settings.PathRules.Name.ShouldBe("R");
    }
}
