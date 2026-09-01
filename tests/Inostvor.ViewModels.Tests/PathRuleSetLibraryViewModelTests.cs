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
/// ADR-045 A-8.3.3: LIFECYCLE biblioteke Path Rules — selekcija → Editor → uređivanje → Save (gejtan Core
/// validatorom) → Refresh → reselect. Nevaljan editor NE smije dirati repozitorij. Bez dirty-statea: promjena
/// selekcije odbacuje uređivanja. <c>SelectedRuleSummaries</c> je privremeni adapter nad Editorom (A-8.3.4 ga briše).
/// </summary>
public sealed class PathRuleSetLibraryViewModelTests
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
        public IReadOnlyList<TechnologyEntry> GetAll() => _store.Values.OrderBy(e => e.Name).ToList();
        public void Save(TechnologyEntry entry) { _store[entry.Id] = entry; Changed?.Invoke(this, EventArgs.Empty); }
        public void Delete(Guid id) { _store.Remove(id); Changed?.Invoke(this, EventArgs.Empty); }
    }

    private readonly FakeRuleSetRepo _repo = new();
    private readonly FakeTechRepo _techRepo = new();

    private PathRuleSetLibraryViewModel Vm() => new(_repo, _techRepo);

    private static PathRuleSetEntry Entry(string name, params ConditionRuleDef[] rules)
        => new() { Name = name, Rules = rules };

    private static ConditionRuleDef Arc(double diameter, double feed) => new() { MaxArcDiameter = diameter, FeedFactor = feed };

    // ---- Selekcija → Editor ----

    [Fact]
    public void BezSelekcije_NemaEditora()
    {
        var vm = Vm();
        vm.HasSelection.ShouldBeFalse();
        vm.HasEditor.ShouldBeFalse();
        vm.Editor.ShouldBeNull();
        vm.SelectedRuleSummaries.ShouldBeEmpty();
    }

    [Fact]
    public void SelectEntry_StvaraEditor()
    {
        var entry = Entry("R", Arc(20, 0.6));
        _repo.Save(entry);
        var vm = Vm();

        vm.SelectedEntry = vm.Entries.First(e => e.Id == entry.Id);

        vm.HasEditor.ShouldBeTrue();
        vm.Editor!.Id.ShouldBe(entry.Id);
        vm.Editor.Name.ShouldBe("R");
        vm.Editor.Rules.ShouldHaveSingleItem().MaxArcDiameter.ShouldBe(20);
    }

    [Fact]
    public void PromjenaSelekcije_StvaraNoviEditor_IOdbacujeUredivanja()
    {
        _repo.Save(Entry("A", Arc(10, 0.5)));
        _repo.Save(Entry("B", Arc(20, 0.6)));
        var vm = Vm();

        vm.SelectedEntry = vm.Entries.First(e => e.Name == "A");
        var first = vm.Editor.ShouldNotBeNull();
        first.Name = "PROMIJENJENO"; // nespremljena izmjena

        vm.SelectedEntry = vm.Entries.First(e => e.Name == "B");

        vm.Editor.ShouldNotBeSameAs(first);   // novi editor
        vm.Editor!.Name.ShouldBe("B");
        _repo.GetAll().ShouldContain(e => e.Name == "A"); // izmjena odbačena (nije spremljena)
    }

    [Fact]
    public void Summaries_ReflektirajuEditor_NeSelectedEntry()
    {
        var entry = Entry("R", new ConditionRuleDef { Kind = ContourKind.Hole, MaxArcDiameter = 20, FeedFactor = 0.6 });
        _repo.Save(entry);
        var vm = Vm();
        vm.SelectedEntry = vm.Entries.First(e => e.Id == entry.Id);

        vm.SelectedRuleSummaries.ShouldHaveSingleItem().ShouldContain("KADA");
        vm.SelectedRuleSummaries[0].ShouldContain("rupa");
        vm.SelectedRuleSummaries[0].ShouldContain("promjer ≤ 20 mm");
    }

    // ---- New ----

    [Fact]
    public void New_StvaraNespremljenEditor()
    {
        var vm = Vm();
        vm.NewCommand.Execute(null);

        vm.HasEditor.ShouldBeTrue();
        vm.Editor!.Name.ShouldBe("Novi ruleset");
        vm.Editor.Rules.ShouldHaveSingleItem();
        vm.Editor.Rules[0].FeedPercent.ShouldBe(100.0, 1e-9); // neutralno: bez uvjeta, 100 %
        vm.Editor.IsValid.ShouldBeTrue();

        _repo.GetAll().ShouldBeEmpty(); // NIJE spremljeno dok korisnik ne pozove Save
        _repo.SaveCount.ShouldBe(0);
    }

    [Fact]
    public void New_PaSave_Persistira_SNovimIdom()
    {
        var vm = Vm();
        vm.NewCommand.Execute(null);
        var newId = vm.Editor!.Id;

        vm.SaveCommand.Execute(null);

        _repo.GetAll().ShouldHaveSingleItem().Id.ShouldBe(newId);
        vm.SelectedEntry.ShouldNotBeNull().Id.ShouldBe(newId); // reselect
    }

    // ---- Save ----

    [Fact]
    public void Save_Nevaljan_NeDiraRepozitorij()
    {
        var vm = Vm();
        vm.NewCommand.Execute(null);
        vm.Editor!.Rules[0].FeedPercent = 150; // nevaljan feed (Core validator)

        vm.Editor.IsValid.ShouldBeFalse();
        vm.SaveCommand.Execute(null);

        _repo.SaveCount.ShouldBe(0);
        _repo.GetAll().ShouldBeEmpty();
    }

    [Fact]
    public void Save_PrazanNaziv_NeDiraRepozitorij()
    {
        var vm = Vm();
        vm.NewCommand.Execute(null);
        vm.Editor!.Name = "   ";

        vm.SaveCommand.Execute(null);

        _repo.SaveCount.ShouldBe(0);
    }

    [Fact]
    public void Save_BezEditora_NeDiraRepozitorij()
    {
        var vm = Vm();
        vm.SaveCommand.Execute(null);
        _repo.SaveCount.ShouldBe(0);
    }

    [Fact]
    public void Save_Valjan_Persistira_IReselecta()
    {
        var entry = Entry("R", Arc(20, 0.6));
        _repo.Save(entry);
        var vm = Vm();
        vm.SelectedEntry = vm.Entries.First(e => e.Id == entry.Id);
        vm.Editor!.Name = "R (uređen)";

        vm.SaveCommand.Execute(null);

        var saved = _repo.GetAll().ShouldHaveSingleItem();
        saved.Id.ShouldBe(entry.Id);          // upsert po stabilnom Id-u (bez duplikata)
        saved.Name.ShouldBe("R (uređen)");
        vm.SelectedEntry.ShouldNotBeNull().Id.ShouldBe(entry.Id); // reselect nakon Refresh
        vm.Editor.ShouldNotBeNull().Name.ShouldBe("R (uređen)");  // svjež editor iz spremljenog stanja
    }

    [Fact]
    public void Save_CuvaSemantikuConditionRuleDef()
    {
        var vm = Vm();
        vm.NewCommand.Execute(null);
        vm.Editor!.Name = "Mix";

        var rule = vm.Editor.Rules[0];
        rule.Kind = ContourKind.Hole;
        rule.MinSize = 12;
        rule.FeedPercent = 50;

        vm.Editor.AddRuleCommand.Execute(null);
        var corner = vm.Editor.Rules[1];
        corner.MaxCornerAngleDeg = 45;
        corner.DistanceBeforeMm = 10;
        corner.DistanceAfterMm = 8;
        corner.FeedPercent = 70;

        vm.SaveCommand.Execute(null);

        var rules = _repo.GetAll().ShouldHaveSingleItem().Rules;
        rules.Count.ShouldBe(2);
        rules[0].Kind.ShouldBe(ContourKind.Hole);
        rules[0].MinSize.ShouldBe(12);
        rules[0].FeedFactor.ShouldBe(0.5, 1e-9);
        rules[0].MaxArcDiameter.ShouldBeNull();   // null-preservation kroz cijeli lifecycle
        rules[1].MaxCornerAngleDeg.ShouldBe(45);
        rules[1].DistanceBeforeMm.ShouldBe(10);
        rules[1].DistanceAfterMm.ShouldBe(8);
        rules[1].FeedFactor.ShouldBe(0.7, 1e-9);
    }

    // ---- Duplicate / Delete / Apply (postojeće ponašanje) ----

    [Fact]
    public void Duplicate_NoviId_KopiraPravila()
    {
        var original = Entry("R", Arc(5, 0.6));
        _repo.Save(original);
        var vm = Vm();
        vm.SelectedEntry = vm.Entries.First(e => e.Id == original.Id);

        vm.DuplicateCommand.Execute(null);

        _repo.GetAll().Count.ShouldBe(2);
        var dup = _repo.GetAll().First(e => e.Id != original.Id);
        dup.Id.ShouldNotBe(original.Id);
        dup.Name.ShouldBe("R (kopija)");
        dup.Rules.ShouldHaveSingleItem().ShouldBe(original.Rules[0]); // semantički 1:1
        vm.Editor.ShouldNotBeNull().Id.ShouldBe(dup.Id);              // editor prati novu selekciju
    }

    [Fact]
    public void Delete_UklanjaIZatvaraEditor()
    {
        var original = Entry("R");
        _repo.Save(original);
        var vm = Vm();
        vm.SelectedEntry = vm.Entries[0];

        vm.DeleteCommand.Execute(null);

        _repo.GetAll().ShouldBeEmpty();
        vm.HasEditor.ShouldBeFalse();
        vm.Editor.ShouldBeNull();
    }

    [Fact]
    public void ApplyToTechnology_KopiraRulesetUTehnologiju()
    {
        var tech = new TechnologyEntry { Name = "T", Settings = TechnologySettings.Default };
        _techRepo.Save(tech);
        var ruleset = Entry("R", Arc(5, 0.6));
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
