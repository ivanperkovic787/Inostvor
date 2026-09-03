using System;
using System.Collections.Generic;
using System.Linq;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// ADR-045 A-8.3.6a: Core <c>PathRuleSetApplication.CompareSnapshot</c> postoji i testiran je od A-8.3.5a, ali ga
/// dosad NIJEDAN ViewModel nije zvao — status snimke bio je nevidljiv korisniku. Ovdje se spaja na
/// <see cref="TechnologyEditorViewModel"/>. VM ne duplicira logiku usporedbe; samo je izlaže i prevodi na hrvatski.
/// Ključno: <see cref="PathRuleSnapshotStatus.SourceMissing"/> je ZASEBNO stanje, nikad „sve u redu".
/// </summary>
public sealed class TechnologySnapshotStatusTests
{
    private sealed class FakeRuleSetRepo : IPathRuleSetRepository
    {
        private readonly Dictionary<Guid, PathRuleSetEntry> _store = [];
        public event EventHandler? Changed;
        public IReadOnlyList<PathRuleSetEntry> GetAll() => _store.Values.OrderBy(e => e.Name).ToList();
        public void Save(PathRuleSetEntry entry) { _store[entry.Id] = entry; Changed?.Invoke(this, EventArgs.Empty); }
        public void Delete(Guid id) { _store.Remove(id); Changed?.Invoke(this, EventArgs.Empty); }
    }

    private static ConditionRuleDef Rule(double maxSize, double feed)
        => new() { Kind = ContourKind.Hole, MaxSize = maxSize, FeedFactor = feed };

    private static TechnologyEntry TechWith(PathRuleSet rules)
        => new() { Name = "Čelik 3 mm", Settings = TechnologySettings.Default with { PathRules = rules } };

    private static PathRuleSet Snapshot(Guid? sourceId, string name, params ConditionRuleDef[] rules)
        => new() { Id = sourceId?.ToString() ?? string.Empty, Name = name, Rules = rules };

    // ---- Četiri statusa ----

    [Fact]
    public void NoRules_KadTehnologijaNemaPravila()
    {
        var vm = new TechnologyEditorViewModel(TechWith(PathRuleSet.Empty), []);

        vm.SnapshotStatus.ShouldBe(PathRuleSnapshotStatus.NoRules);
        vm.HasPathRules.ShouldBeFalse();
    }

    [Fact]
    public void InSync_KadSnimkaOdgovaraBiblioteci()
    {
        var id = Guid.NewGuid();
        var library = new PathRuleSetEntry { Id = id, Name = "Male rupe", Rules = [Rule(15, 0.6)] };
        var vm = new TechnologyEditorViewModel(TechWith(Snapshot(id, "Male rupe", Rule(15, 0.6))), [library]);

        vm.SnapshotStatus.ShouldBe(PathRuleSnapshotStatus.InSync);
        vm.SnapshotStatusText.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public void LibraryChanged_KadJeBibliotekaIzmijenjenaNakonPrimjene()
    {
        var id = Guid.NewGuid();
        var library = new PathRuleSetEntry { Id = id, Name = "Male rupe", Rules = [Rule(20, 0.5)] }; // izmijenjeno
        var vm = new TechnologyEditorViewModel(TechWith(Snapshot(id, "Male rupe", Rule(15, 0.6))), [library]);

        vm.SnapshotStatus.ShouldBe(PathRuleSnapshotStatus.LibraryChanged);
        vm.IsSnapshotDiverged.ShouldBeTrue();
    }

    [Fact]
    public void SourceMissing_KadJeRulesetObrisanIzBiblioteke()
    {
        var vm = new TechnologyEditorViewModel(
            TechWith(Snapshot(Guid.NewGuid(), "Male rupe", Rule(15, 0.6))), []); // biblioteka prazna

        vm.SnapshotStatus.ShouldBe(PathRuleSnapshotStatus.SourceMissing);
        vm.IsSnapshotDiverged.ShouldBeTrue(); // NIKAD „sve u redu"
    }

    [Fact]
    public void SourceMissing_KadSnimkaNemaProvenanceId()
    {
        var vm = new TechnologyEditorViewModel(
            TechWith(Snapshot(null, "Stara snimka", Rule(15, 0.6))), []);

        vm.SnapshotStatus.ShouldBe(PathRuleSnapshotStatus.SourceMissing);
        vm.IsSnapshotDiverged.ShouldBeTrue();
    }

    // ---- Prijevod i vidljivost ----

    [Fact]
    public void SvakiStatus_ImaNepraznTekst()
    {
        var id = Guid.NewGuid();
        var library = new PathRuleSetEntry { Id = id, Name = "R", Rules = [Rule(15, 0.6)] };

        TechnologyEditorViewModel[] all =
        [
            new(TechWith(PathRuleSet.Empty), []),                                              // NoRules
            new(TechWith(Snapshot(id, "R", Rule(15, 0.6))), [library]),                        // InSync
            new(TechWith(Snapshot(id, "R", Rule(99, 0.9))), [library]),                        // LibraryChanged
            new(TechWith(Snapshot(Guid.NewGuid(), "R", Rule(15, 0.6))), []),                   // SourceMissing
        ];

        foreach (var vm in all)
        {
            vm.SnapshotStatusText.ShouldNotBeNullOrWhiteSpace(vm.SnapshotStatus.ToString());
        }
    }

    [Fact]
    public void NoRules_NijeDivergencija()
        => new TechnologyEditorViewModel(TechWith(PathRuleSet.Empty), []).IsSnapshotDiverged.ShouldBeFalse();

    /// <summary>Uklanjanje pravila mora prebaciti status na NoRules bez ponovnog otvaranja editora.</summary>
    [Fact]
    public void RemovePathRules_PrebacujeStatusNaNoRules()
    {
        var id = Guid.NewGuid();
        var library = new PathRuleSetEntry { Id = id, Name = "R", Rules = [Rule(15, 0.6)] };
        var vm = new TechnologyEditorViewModel(TechWith(Snapshot(id, "R", Rule(15, 0.6))), [library]);
        vm.SnapshotStatus.ShouldBe(PathRuleSnapshotStatus.InSync);

        vm.RemovePathRulesCommand.Execute(null);

        vm.SnapshotStatus.ShouldBe(PathRuleSnapshotStatus.NoRules);
        vm.IsSnapshotDiverged.ShouldBeFalse();
    }

    /// <summary>Postojeći jednoargumentni ctor mora i dalje raditi (bez biblioteke → nepoznata provenance).</summary>
    [Fact]
    public void BezBiblioteke_SnimkaSPravilima_JeSourceMissing()
    {
        var vm = new TechnologyEditorViewModel(TechWith(Snapshot(Guid.NewGuid(), "R", Rule(15, 0.6))));

        vm.SnapshotStatus.ShouldBe(PathRuleSnapshotStatus.SourceMissing);
    }

    [Fact]
    public void SnapshotStatus_NeUtjeceNaToEntry()
    {
        var id = Guid.NewGuid();
        var snapshot = Snapshot(id, "R", Rule(15, 0.6));
        var vm = new TechnologyEditorViewModel(TechWith(snapshot), []); // SourceMissing

        vm.ToEntry().Settings.PathRules.Rules.Count.ShouldBe(1); // status je SAMO prikaz — ništa se ne briše
    }
}
