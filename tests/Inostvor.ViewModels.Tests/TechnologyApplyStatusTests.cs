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
/// ADR-045 A-8.3.6d: izbornik „Primijeni na tehnologiju" pokazuje GDJE je ovaj ruleset već primijenjen i u kojoj
/// verziji. Bez toga korisnik ne vidi ni to da primjena PREBRISUJE pravila koja su u tehnologiji već zatečena.
/// Usporedba ide prema SPREMLJENOM rulesetu, ne prema uređivanoj kopiji.
/// </summary>
public sealed class TechnologyApplyStatusTests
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

    private static ConditionRuleDef Rule(double maxSize, double feed)
        => new() { Kind = ContourKind.Hole, MaxSize = maxSize, FeedFactor = feed };

    private TechnologyEntry Tech(string name, PathRuleSet? rules = null)
    {
        var entry = new TechnologyEntry
        {
            Name = name,
            Settings = TechnologySettings.Default with { PathRules = rules ?? PathRuleSet.Empty },
        };
        _techRepo.Save(entry);
        return entry;
    }

    private PathRuleSetLibraryViewModel Vm() => new(_repo, _techRepo);

    private static TechnologyApplyStatus StatusOf(PathRuleSetLibraryViewModel vm, string techName)
        => vm.TechnologyOptions.Single(o => o.Entry.Name == techName).Status;

    // ---- Četiri stanja ----

    [Fact]
    public void BezPravila_NotApplied()
    {
        Tech("Bez pravila");
        var vm = Vm();
        vm.NewCommand.Execute(null);
        vm.SaveCommand.Execute(null);

        StatusOf(vm, "Bez pravila").ShouldBe(TechnologyApplyStatus.NotApplied);
        vm.TechnologyOptions[0].Label.ShouldBe("Bez pravila"); // bez oznake
    }

    [Fact]
    public void NakonPrimjene_Applied()
    {
        Tech("Čelik 3 mm");
        var vm = Vm();
        vm.NewCommand.Execute(null);
        vm.Editor!.Name = "Male rupe";
        vm.SaveCommand.Execute(null);
        vm.SelectedTechnology = vm.TechnologyOptions[0].Entry;

        vm.ApplyToTechnologyCommand.Execute(null);

        StatusOf(vm, "Čelik 3 mm").ShouldBe(TechnologyApplyStatus.Applied);
        vm.TechnologyOptions.Single().Label.ShouldStartWith("✓ ");
    }

    [Fact]
    public void IzmjenaUBiblioteciNakonPrimjene_AppliedOlder()
    {
        Tech("Čelik 3 mm");
        var vm = Vm();
        vm.NewCommand.Execute(null);
        vm.Editor!.Name = "Male rupe";
        vm.SaveCommand.Execute(null);
        vm.SelectedTechnology = vm.TechnologyOptions[0].Entry;
        vm.ApplyToTechnologyCommand.Execute(null);
        StatusOf(vm, "Čelik 3 mm").ShouldBe(TechnologyApplyStatus.Applied);

        vm.Editor!.Rules[0].FeedPercent = 42.0; // izmjena…
        vm.SaveCommand.Execute(null);           // …i spremanje u biblioteku

        StatusOf(vm, "Čelik 3 mm").ShouldBe(TechnologyApplyStatus.AppliedOlder);
        vm.TechnologyOptions.Single().Label.ShouldStartWith("↻ ");
    }

    [Fact]
    public void PravilaIzDrugogRuleseta_HasOtherRules()
    {
        var tudji = new PathRuleSetEntry { Name = "Tuđi", Rules = [Rule(15, 0.6)] };
        _repo.Save(tudji);
        Tech("Čelik 3 mm", new PathRuleSet
        {
            Id = tudji.Id.ToString(),
            Name = tudji.Name,
            Rules = tudji.Rules,
        });

        var vm = Vm();
        vm.NewCommand.Execute(null);
        vm.Editor!.Name = "Naš ruleset";
        vm.SaveCommand.Execute(null);

        StatusOf(vm, "Čelik 3 mm").ShouldBe(TechnologyApplyStatus.HasOtherRules);
        vm.TechnologyOptions.Single(o => o.Entry.Name == "Čelik 3 mm").Label.ShouldStartWith("⚠ ");
    }

    // ---- Ponašanje ----

    /// <summary>Nespremljena izmjena NE smije lažno označiti tehnologiju kao „starija verzija".</summary>
    [Fact]
    public void NespremljenaIzmjena_NeMijenjaStatus()
    {
        Tech("Čelik 3 mm");
        var vm = Vm();
        vm.NewCommand.Execute(null);
        vm.SaveCommand.Execute(null);
        vm.SelectedTechnology = vm.TechnologyOptions[0].Entry;
        vm.ApplyToTechnologyCommand.Execute(null);

        vm.Editor!.Rules[0].FeedPercent = 42.0; // BEZ spremanja

        StatusOf(vm, "Čelik 3 mm").ShouldBe(TechnologyApplyStatus.Applied);
    }

    /// <summary>Lista se rekreira pri svakom osvježavanju — selekcija se mora zadržati (izvedena po Id-u).</summary>
    [Fact]
    public void Selekcija_PrezivljavaOsvjezavanjeListe()
    {
        var tech = Tech("Čelik 3 mm");
        Tech("Aluminij 2 mm");
        var vm = Vm();
        vm.NewCommand.Execute(null);
        vm.SaveCommand.Execute(null);
        vm.SelectedTechnology = tech;

        var prije = vm.SelectedTechnologyOption;
        prije.ShouldNotBeNull();

        vm.ApplyToTechnologyCommand.Execute(null); // rekreira listu

        vm.SelectedTechnologyOption.ShouldNotBeNull();
        vm.SelectedTechnologyOption!.Entry.Id.ShouldBe(tech.Id);
        vm.SelectedTechnologyOption.Status.ShouldBe(TechnologyApplyStatus.Applied); // svježa instanca, novi status
    }

    [Fact]
    public void BezOdabraneTehnologije_OptionJeNull()
    {
        Tech("Čelik 3 mm");
        var vm = Vm();

        vm.SelectedTechnologyOption.ShouldBeNull();
    }

    /// <summary>Statusi su relativni na UREĐIVANI ruleset — promjena selekcije u biblioteci ih mora preračunati.</summary>
    [Fact]
    public void PromjenaRuleseta_PreracunavaStatuse()
    {
        Tech("Čelik 3 mm");
        var vm = Vm();

        vm.NewCommand.Execute(null);
        vm.Editor!.Name = "Prvi";
        vm.SaveCommand.Execute(null);
        vm.SelectedTechnology = vm.TechnologyOptions[0].Entry;
        vm.ApplyToTechnologyCommand.Execute(null);
        StatusOf(vm, "Čelik 3 mm").ShouldBe(TechnologyApplyStatus.Applied);

        vm.NewCommand.Execute(null); // drugi, još nespremljen ruleset
        vm.Editor!.Name = "Drugi";
        vm.SaveCommand.Execute(null);

        // Tehnologija nosi pravila PRVOG ruleseta → iz perspektive drugog to su tuđa pravila.
        StatusOf(vm, "Čelik 3 mm").ShouldBe(TechnologyApplyStatus.HasOtherRules);
    }
}
