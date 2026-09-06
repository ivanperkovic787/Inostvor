using System;
using System.Collections.Generic;
using System.Linq;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Library;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Nalaz 3.1 (ručni prolaz 2026-09-03): spremanje tehnologije s praznim brojčanim poljem RUŠILO je aplikaciju.
/// Prazan <c>NumberBox</c> zapisuje <c>double.NaN</c> kroz TwoWay binding, <c>ToEntry()</c> ga je propuštao, a
/// <c>JsonSerializer</c> ga ne može zapisati.
///
/// Ovdje se dokazuje da NaN više ne može doći do repozitorija ni kroz JEDAN od deset brojčanih ulaza, i da je
/// gumb Spremi ZASIVLJEN (a ne „aktivan pa tiho ne radi ništa" — greška zatvorena u A-8.3.6a).
/// </summary>
public sealed class TechnologySaveGatingTests
{
    /// <summary>Fake koji uz brojanje i ČUVA STRAŽU: nefinitna vrijednost u zapisu je pad testa, ne tiho stanje.</summary>
    private sealed class GuardingTechRepo : ITechnologyRepository
    {
        private readonly Dictionary<Guid, TechnologyEntry> _store = [];
        public event EventHandler? Changed;
        public int SaveCount { get; private set; }

        public IReadOnlyList<TechnologyEntry> GetAll() => _store.Values.OrderBy(e => e.Name).ToList();

        public void Save(TechnologyEntry entry)
        {
            ArgumentNullException.ThrowIfNull(entry);
            var s = entry.Settings;
            var numbers = new[]
            {
                entry.ThicknessMm, entry.Amperage, s.KerfWidth, s.FeedRate, s.PierceTime,
                s.PierceHeight, s.CutHeight, s.LeadInLength, s.LeadOutLength, s.OvercutLength,
            };
            numbers.ShouldAllBe(v => double.IsFinite(v), "Nefinitna vrijednost je stigla do repozitorija — ovo je pad aplikacije pri serijalizaciji.");

            SaveCount++;
            _store[entry.Id] = entry;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public void Delete(Guid id) { _store.Remove(id); Changed?.Invoke(this, EventArgs.Empty); }
    }

    private readonly GuardingTechRepo _repo = new();

    private TechnologyLibraryViewModel Vm() => new(_repo);

    /// <summary>Otvori NOVU tehnologiju — mora biti odmah valjana (inače je Spremi zasivljen bez korisnikove greške).</summary>
    private TechnologyLibraryViewModel NewVm()
    {
        var vm = Vm();
        vm.NewCommand.Execute(null);
        vm.Editor!.Material = "Čelik";
        return vm;
    }

    private static bool CanRun(TechnologyLibraryViewModel vm) => vm.SaveCommand.CanExecute(null);

    /// <summary>Postavi JEDNO brojčano polje editora. Imena odgovaraju oznakama u TechnologyLibraryView.xaml.</summary>
    private static void SetField(TechnologyEditorViewModel ed, string field, double value)
    {
        switch (field)
        {
            case "Debljina": ed.ThicknessMm = value; break;
            case "Amperaža": ed.Amperage = value; break;
            case "Kerf": ed.KerfWidth = value; break;
            case "Feed": ed.FeedRate = value; break;
            case "PierceDelay": ed.PierceTime = value; break;
            case "PierceVisina": ed.PierceHeight = value; break;
            case "CutVisina": ed.CutHeight = value; break;
            case "UlazDuljina": ed.LeadInLength = value; break;
            case "IzlazDuljina": ed.LeadOutLength = value; break;
            case "Overcut": ed.OvercutLength = value; break;
            default: throw new ArgumentOutOfRangeException(nameof(field), field, "Nepoznato polje u testnoj tablici.");
        }
    }

    /// <summary>
    /// Svih deset <c>NumberBox</c>-eva iz editora. Novo brojčano polje u formi MORA doći i ovamo — inače se ista
    /// klasa kvara vrati kroz ulaz koji nitko nije pokrio.
    /// </summary>
    public static TheoryData<string> SvaBrojcanaPolja => new()
    {
        "Debljina", "Amperaža", "Kerf", "Feed", "PierceDelay",
        "PierceVisina", "CutVisina", "UlazDuljina", "IzlazDuljina", "Overcut",
    };

    // ---- Jezgra: NaN u BILO KOJEM polju blokira spremanje ----

    [Theory]
    [MemberData(nameof(SvaBrojcanaPolja))]
    public void PraznoPolje_ZasiviSpremi(string field)
    {
        var vm = NewVm();
        CanRun(vm).ShouldBeTrue(); // preduvjet: nova tehnologija je valjana

        SetField(vm.Editor!, field, double.NaN);

        CanRun(vm).ShouldBeFalse();
        vm.CanSave.ShouldBeFalse();
        vm.SaveBlockedReason.ShouldNotBeNullOrWhiteSpace();
    }

    /// <summary>Obrana i u TIJELU komande: čak i ako UI nekako pozove Save, repozitorij se ne smije dotaknuti.</summary>
    [Theory]
    [MemberData(nameof(SvaBrojcanaPolja))]
    public void PraznoPolje_SaveNeDiraRepozitorij(string field)
    {
        var vm = NewVm();
        SetField(vm.Editor!, field, double.NaN);

        vm.SaveCommand.Execute(null);

        _repo.SaveCount.ShouldBe(0);
    }

    [Theory]
    [MemberData(nameof(SvaBrojcanaPolja))]
    public void NegativnaVrijednost_ZasiviSpremi(string field)
    {
        var vm = NewVm();

        SetField(vm.Editor!, field, -1.0);

        CanRun(vm).ShouldBeFalse();
    }

    // ---- CanExecuteChanged mora okidati UŽIVO ----

    /// <summary>Bez ovoga gumb ostane omogućen nakon što korisnik obriše sadržaj polja — točno scenarij pada.</summary>
    [Fact]
    public void CanExecuteChanged_OkidaNaPraznjenjePolja()
    {
        var vm = NewVm();
        var raised = 0;
        vm.SaveCommand.CanExecuteChanged += (_, _) => raised++;

        vm.Editor!.KerfWidth = double.NaN;

        raised.ShouldBeGreaterThan(0);
        CanRun(vm).ShouldBeFalse();
    }

    [Fact]
    public void CanExecuteChanged_OkidaNaPovratakValjaneVrijednosti()
    {
        var vm = NewVm();
        vm.Editor!.KerfWidth = double.NaN;
        var raised = 0;
        vm.SaveCommand.CanExecuteChanged += (_, _) => raised++;

        vm.Editor.KerfWidth = 1.2;

        raised.ShouldBeGreaterThan(0);
        CanRun(vm).ShouldBeTrue();
    }

    // ---- Naziv ----

    [Fact]
    public void PrazanNaziv_ZasiviSpremi()
    {
        var vm = NewVm();

        vm.Editor!.Name = "   ";

        CanRun(vm).ShouldBeFalse();
        vm.SaveBlockedReason.ShouldBe("Naziv tehnologije ne smije biti prazan.");
    }

    // ---- Valjano stanje ----

    /// <summary>Nova tehnologija mora biti spremna za spremanje ODMAH — Debljina i Feed dobivaju smislen početak.</summary>
    [Fact]
    public void NovaTehnologija_JeOdmahValjana()
    {
        var vm = Vm();

        vm.NewCommand.Execute(null);

        vm.Editor!.ThicknessMm.ShouldBeGreaterThan(0.0);
        vm.Editor.FeedRate.ShouldBeGreaterThan(0.0);
        CanRun(vm).ShouldBeTrue();
        vm.SaveBlockedReason.ShouldBeEmpty();
    }

    [Fact]
    public void ValjanaTehnologija_SeSprema()
    {
        var vm = NewVm();
        vm.Editor!.Name = "Čelik 3 mm";
        vm.Editor.ThicknessMm = 3.0;

        vm.SaveCommand.Execute(null);

        _repo.SaveCount.ShouldBe(1);
        _repo.GetAll().ShouldHaveSingleItem().ThicknessMm.ShouldBe(3.0);
    }

    /// <summary>Bez otvorenog editora nema što spremiti — gumb je zasivljen, a razlog to i kaže.</summary>
    [Fact]
    public void BezEditora_ZasivljenoIObrazlozeno()
    {
        var vm = Vm();

        CanRun(vm).ShouldBeFalse();
        vm.SaveBlockedReason.ShouldBe("Odaberi ili otvori tehnologiju.");
    }

    /// <summary>Prijelaz na drugi editor mora ponijeti i stanje gejta (stara pretplata se odjavljuje).</summary>
    [Fact]
    public void PromjenaEditora_OsvjezavaGejt()
    {
        var vm = NewVm();
        vm.Editor!.KerfWidth = double.NaN;
        CanRun(vm).ShouldBeFalse();

        vm.NewCommand.Execute(null); // svjež editor

        CanRun(vm).ShouldBeTrue();
    }
}
