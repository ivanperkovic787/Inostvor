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
/// ADR-045 A-8.2b.3: Path Rules Library (VM sloj) je PRIVREMENO READ-ONLY nakon storage swapa na
/// <see cref="ConditionRuleDef"/>. Testira se: read-only prikaz pravila (KADA→TADA), Dupliciraj/Obriši (stabilan
/// Id), Primijeni na tehnologiju (kopija bez live linka). Pravi WHEN→THEN editor + testovi dolaze u A-8.3.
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

    // ---- Read-only prikaz ----

    [Fact]
    public void BezSelekcije_NemaPrikaza()
    {
        var vm = Vm();
        vm.HasSelection.ShouldBeFalse();
        vm.SelectedRuleSummaries.ShouldBeEmpty();
    }

    [Fact]
    public void Selekcija_ProizvodiReadOnlySazetak_KadaTada()
    {
        var entry = new PathRuleSetEntry
        {
            Name = "R",
            Rules =
            [
                new ConditionRuleDef { Kind = ContourKind.Hole, MaxArcDiameter = 20, FeedFactor = 0.6 },
                new ConditionRuleDef { MaxCornerAngleDeg = 45, FeedFactor = 0.8 },
            ],
        };
        _repo.Save(entry);
        var vm = Vm();

        vm.SelectedEntry = vm.Entries.First(e => e.Id == entry.Id);

        vm.HasSelection.ShouldBeTrue();
        vm.SelectedRuleSummaries.Count.ShouldBe(2);
        vm.SelectedRuleSummaries[0].ShouldContain("KADA");
        vm.SelectedRuleSummaries[0].ShouldContain("rupa");
        vm.SelectedRuleSummaries[0].ShouldContain("promjer ≤ 20 mm");
        vm.SelectedRuleSummaries[0].ShouldContain("TADA");
        vm.SelectedRuleSummaries[1].ShouldContain("kut ≤ 45");
    }

    // ---- Dupliciraj / Obriši ----

    [Fact]
    public void Duplicate_NoviId_IsteRules()
    {
        var original = new PathRuleSetEntry { Name = "R", Rules = [new ConditionRuleDef { MaxArcDiameter = 5, FeedFactor = 0.6 }] };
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
    public void Delete_UklanjaIZatvaraPrikaz()
    {
        var original = new PathRuleSetEntry { Name = "R" };
        _repo.Save(original);
        var vm = Vm();
        vm.SelectedEntry = vm.Entries[0];

        vm.DeleteCommand.Execute(null);

        _repo.GetAll().ShouldBeEmpty();
        vm.HasSelection.ShouldBeFalse();
    }

    // ---- Apply to Technology (kopija, bez live linka) ----

    [Fact]
    public void ApplyToTechnology_KopiraRulesetUTehnologiju()
    {
        var tech = new TechnologyEntry { Name = "T", Settings = TechnologySettings.Default };
        _techRepo.Save(tech);
        var ruleset = new PathRuleSetEntry { Name = "R", Rules = [new ConditionRuleDef { MaxArcDiameter = 5, FeedFactor = 0.6 }] };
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
