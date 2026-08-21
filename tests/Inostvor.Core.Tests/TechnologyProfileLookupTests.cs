using Inostvor.Core.Model.Library;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// ADR-031: deterministički lookup profila po (Stroj, Materijal, Debljina). Invarijante: egzaktan ključ,
/// poredak Status→Version→Name, više kandidata, „nema profila" = prazna lista (bez izmišljanja), i SOFT
/// signal „biblioteka je novija".
/// </summary>
public sealed class TechnologyProfileLookupTests
{
    private static TechnologyEntry Profile(
        string name, string material, double thickness,
        ProfileStatus status = ProfileStatus.Tested, int version = 1, Guid? machineId = null)
        => new()
        {
            Id = Guid.NewGuid(),
            Name = name,
            Material = material,
            ThicknessMm = thickness,
            Status = status,
            Version = version,
            DefaultMachineProfileId = machineId,
        };

    private static readonly Guid Machine = Guid.NewGuid();

    [Fact]
    public void Find_EgzaktniKljuc_VracaProfil()
    {
        var profiles = new[] { Profile("Čelik 2 mm", "S235JR", 2.0, machineId: Machine) };

        var found = TechnologyProfileLookup.Find(profiles, "S235JR", 2.0);

        found.ShouldHaveSingleItem().Name.ShouldBe("Čelik 2 mm");
    }

    [Fact]
    public void Find_NemaPoklapanja_PraznaLista()
    {
        var profiles = new[] { Profile("Čelik 2 mm", "S235JR", 2.0, machineId: Machine) };

        // Kriva debljina / materijal → NEMA profila (ADR-031 §11: bez izmišljanja).
        TechnologyProfileLookup.Find(profiles, "S235JR", 3.0).ShouldBeEmpty();
        TechnologyProfileLookup.Find(profiles, "INOX", 2.0).ShouldBeEmpty();
    }

    [Fact]
    public void Find_ViseKandidata_PoredanoStatusVersionName()
    {
        var profiles = new[]
        {
            Profile("Eksperimentalni", "S235JR", 2.0, ProfileStatus.Experimental, version: 5, machineId: Machine),
            Profile("Standard v1", "S235JR", 2.0, ProfileStatus.Tested, version: 1, machineId: Machine),
            Profile("Standard v3", "S235JR", 2.0, ProfileStatus.Tested, version: 3, machineId: Machine),
            Profile("Preporučeni", "S235JR", 2.0, ProfileStatus.Recommended, version: 9, machineId: Machine),
        };

        var found = TechnologyProfileLookup.Find(profiles, "S235JR", 2.0);

        // Tested (v3 prije v1) → Recommended → Experimental. Default = prvi.
        found.Select(p => p.Name).ShouldBe(["Standard v3", "Standard v1", "Preporučeni", "Eksperimentalni"]);
    }

    [Fact]
    public void Find_ToleranciraSitnuRazlikuDebljine_AliNeVecu()
    {
        var profiles = new[] { Profile("Čelik 2 mm", "S235JR", 2.0, machineId: Machine) };

        TechnologyProfileLookup.Find(profiles, "S235JR", 2.0005).ShouldHaveSingleItem(); // unutar 0.001
        TechnologyProfileLookup.Find(profiles, "S235JR", 2.02).ShouldBeEmpty();          // izvan
    }

    [Fact]
    public void Find_MaterijalNeovisanOVelikimSlovimaITrimu()
    {
        var profiles = new[] { Profile("Čelik 2 mm", " s235jr ", 2.0, machineId: Machine) };

        TechnologyProfileLookup.Find(profiles, "S235JR", 2.0).ShouldHaveSingleItem();
    }

    [Fact]
    public void Find_StrojNijeUKljucu_TehnologijaNeovisnaOStroju()
    {
        // ADR-034: stroj NIJE dio ključa — profil se nudi po (materijal, debljina) neovisno o DefaultMachineProfileId.
        var profiles = new[]
        {
            Profile("Bez stroja", "S235JR", 2.0, machineId: null),
            Profile("S drugim strojem", "S235JR", 2.0, machineId: Guid.NewGuid()),
        };

        TechnologyProfileLookup.Find(profiles, "S235JR", 2.0).Count.ShouldBe(2); // oba kandidata — stroj se ignorira
    }

    [Fact]
    public void IsNewerAvailable_BibliotekaNovija_True()
    {
        var id = Guid.NewGuid();
        var prov = new TechnologyProvenance { ProfileId = id, ProfileVersion = 1 };
        var profiles = new[] { new TechnologyEntry { Id = id, Name = "X", Version = 2 } };

        TechnologyProfileLookup.IsNewerAvailable(prov, profiles).ShouldBeTrue();
    }

    [Fact]
    public void IsNewerAvailable_IstaVerzijaIliNemaProfila_False()
    {
        var id = Guid.NewGuid();
        var prov = new TechnologyProvenance { ProfileId = id, ProfileVersion = 3 };

        TechnologyProfileLookup.IsNewerAvailable(prov, [new TechnologyEntry { Id = id, Name = "X", Version = 3 }]).ShouldBeFalse();
        TechnologyProfileLookup.IsNewerAvailable(prov, [new TechnologyEntry { Id = Guid.NewGuid(), Name = "Y", Version = 9 }]).ShouldBeFalse();
    }
}
