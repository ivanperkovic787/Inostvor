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
/// ADR-045 A-8.3.6a: „Primijeni na tehnologiju" više NE SMIJE biti gumb koji izgleda aktivno, a klik tiho ne
/// napravi ništa. Do sada je <c>ApplyToTechnologyCommand</c> bio <c>[RelayCommand]</c> BEZ <c>CanExecute</c>, pa je
/// bio uvijek omogućen, a tijelo je izlazilo na <c>!CanApplyToTechnology</c>. Ovdje se dokazuje da je
/// <c>CanExecute</c> vezan na isti uvjet I da se osvježava na SVAKU promjenu koja na njega utječe.
/// </summary>
public sealed class ApplyCommandGatingTests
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
        public int SaveCount { get; private set; }
        public IReadOnlyList<TechnologyEntry> GetAll() => _store.Values.OrderBy(e => e.Name).ToList();
        public void Save(TechnologyEntry entry) { SaveCount++; _store[entry.Id] = entry; Changed?.Invoke(this, EventArgs.Empty); }
        public void Delete(Guid id) { _store.Remove(id); Changed?.Invoke(this, EventArgs.Empty); }
    }

    private readonly FakeRuleSetRepo _repo = new();
    private readonly FakeTechRepo _techRepo = new();

    private PathRuleSetLibraryViewModel Vm() => new(_repo, _techRepo);

    private TechnologyEntry SeedTechnology()
    {
        var tech = new TechnologyEntry { Name = "Čelik 3 mm" };
        _techRepo.Save(tech);
        return tech;
    }

    /// <summary>Dovede VM u JEDINO stanje u kojem je primjena dopuštena: spremljen ruleset + odabrana tehnologija.</summary>
    private PathRuleSetLibraryViewModel ReadyVm()
    {
        SeedTechnology();
        var vm = Vm();
        vm.NewCommand.Execute(null);
        vm.Editor!.Name = "Male rupe";
        vm.SaveCommand.Execute(null);
        vm.SelectedTechnology = vm.TechnologyOptions[0].Entry;
        return vm;
    }

    private static bool CanRun(PathRuleSetLibraryViewModel vm) => vm.ApplyToTechnologyCommand.CanExecute(null);

    // ---- Blokirana stanja: CanExecute mora biti false (gumb je disabled u UI-ju) ----

    [Fact]
    public void BezEditora_CanExecuteFalse()
    {
        SeedTechnology();
        var vm = Vm();
        vm.SelectedTechnology = vm.TechnologyOptions[0].Entry;

        vm.Editor.ShouldBeNull();
        CanRun(vm).ShouldBeFalse();
        vm.ApplyBlockedReason.ShouldBe("Odaberi ruleset.");
    }

    [Fact]
    public void NespremljenRuleset_CanExecuteFalse()
    {
        SeedTechnology();
        var vm = Vm();
        vm.NewCommand.Execute(null); // otvoren, ali NIJE spremljen
        vm.SelectedTechnology = vm.TechnologyOptions[0].Entry;

        vm.IsEditorSaved.ShouldBeFalse();
        CanRun(vm).ShouldBeFalse();
        vm.ApplyBlockedReason.ShouldBe("Prvo spremi ruleset.");
    }

    [Fact]
    public void NespremljeneIzmjene_CanExecuteFalse()
    {
        var vm = ReadyVm();
        CanRun(vm).ShouldBeTrue(); // preduvjet

        vm.Editor!.Name = "Promijenjeno ime"; // postaje dirty

        vm.Editor.IsDirty.ShouldBeTrue();
        CanRun(vm).ShouldBeFalse();
        vm.ApplyBlockedReason.ShouldBe("Ruleset ima nespremljene izmjene — prvo spremi.");
    }

    [Fact]
    public void BezOdabraneTehnologije_CanExecuteFalse()
    {
        var vm = ReadyVm();
        vm.SelectedTechnology = null;

        CanRun(vm).ShouldBeFalse();
        vm.ApplyBlockedReason.ShouldBe("Odaberi tehnologiju.");
    }

    // ---- Valjano stanje ----

    [Fact]
    public void SpremljenoIOdabranaTehnologija_CanExecuteTrue()
    {
        var vm = ReadyVm();

        CanRun(vm).ShouldBeTrue();
        vm.ApplyBlockedReason.ShouldBeEmpty();
    }

    [Fact]
    public void Primjena_ZaistaKopiraPravilaUTehnologiju()
    {
        SeedTechnology();
        var vm = Vm();
        vm.NewCommand.Execute(null);
        vm.Editor!.Name = "Male rupe";
        vm.Editor.Rules[0].Kind = ContourKind.Hole;
        vm.Editor.Rules[0].MaxSize = 15.0;
        vm.Editor.Rules[0].FeedPercent = 60.0;
        vm.SaveCommand.Execute(null);
        vm.SelectedTechnology = vm.TechnologyOptions[0].Entry;

        vm.ApplyToTechnologyCommand.Execute(null);

        var tech = _techRepo.GetAll()[0];
        tech.Settings.PathRules.Rules.Count.ShouldBe(1);
        tech.Settings.PathRules.Rules[0].MaxSize.ShouldBe(15.0);
        tech.Settings.PathRules.Name.ShouldBe("Male rupe");
    }

    // ---- Osvježavanje CanExecute: UI mora reagirati BEZ ponovnog otvaranja panela ----

    [Fact]
    public void CanExecuteChanged_OkidaNaOdabirTehnologije()
    {
        var vm = ReadyVm();
        vm.SelectedTechnology = null;

        var raised = 0;
        vm.ApplyToTechnologyCommand.CanExecuteChanged += (_, _) => raised++;

        vm.SelectedTechnology = vm.TechnologyOptions[0].Entry;

        raised.ShouldBeGreaterThan(0);
        CanRun(vm).ShouldBeTrue();
    }

    [Fact]
    public void CanExecuteChanged_OkidaNaIzmjenuUEditoru()
    {
        var vm = ReadyVm();

        var raised = 0;
        vm.ApplyToTechnologyCommand.CanExecuteChanged += (_, _) => raised++;

        vm.Editor!.Rules[0].FeedPercent = 42.0; // dirty preko DJETETA (ConditionRuleEditorViewModel)

        raised.ShouldBeGreaterThan(0);
        CanRun(vm).ShouldBeFalse();
    }

    [Fact]
    public void CanExecuteChanged_OkidaNaSpremanje()
    {
        SeedTechnology();
        var vm = Vm();
        vm.NewCommand.Execute(null);
        vm.SelectedTechnology = vm.TechnologyOptions[0].Entry;
        CanRun(vm).ShouldBeFalse(); // nespremljen

        var raised = 0;
        vm.ApplyToTechnologyCommand.CanExecuteChanged += (_, _) => raised++;

        vm.SaveCommand.Execute(null);

        raised.ShouldBeGreaterThan(0);
        CanRun(vm).ShouldBeTrue();
    }
}
