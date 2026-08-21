using Inostvor.Core.Model.Machines;
using Inostvor.ViewModels;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>ADR-033 korak 4: VM dijaloga klasifikacije uvoza — §10 obaveznost stroja + batch vrijednosti.</summary>
public sealed class ImportClassificationTests
{
    private static MachineProfile Machine(string name) => new() { Name = name, PostProcessorId = "inostvor.post.mach3" };

    [Fact]
    public void CanImport_PraznaBibliotekaStrojeva_DopustenoBezStroja()
        => new ImportClassificationViewModel([], ["čelik"]).CanImport.ShouldBeTrue();

    [Fact]
    public void CanImport_ImaStrojeva_DefaultOdabran_MoziImport()
    {
        var uc = Machine("UC300ETH");
        var vm = new ImportClassificationViewModel([uc], ["čelik"]);

        vm.SelectedMachine.ShouldBe(uc); // prvi stroj kao default
        vm.CanImport.ShouldBeTrue();
    }

    [Fact]
    public void CanImport_ImaStrojeva_AliNijeOdabran_Blokira()
    {
        var vm = new ImportClassificationViewModel([Machine("UC300ETH")], ["čelik"]);

        vm.SelectedMachine = null; // odustao od stroja
        vm.CanImport.ShouldBeFalse();
    }

    [Fact]
    public void SelectedMachineId_VezanjePoId_DefaultPrviStroj()
    {
        var uc = Machine("UC300ETH");
        var vm = new ImportClassificationViewModel([uc], ["čelik"]);

        vm.SelectedMachineId.ShouldBe(uc.Id); // default = prvi stroj → njegov Id

        vm.SelectedMachineId = null;
        vm.SelectedMachine.ShouldBeNull();
        vm.CanImport.ShouldBeFalse(); // §10: bez stroja (a biblioteka nije prazna) → blokira
    }

    [Fact]
    public void ToClassification_PrenosiOdabir()
    {
        var uc = Machine("UC300ETH");
        var vm = new ImportClassificationViewModel([uc], ["čelik", "aluminij"])
        {
            Material = "čelik",
            ThicknessMm = 3.0,
            Quantity = 5,
        };

        var c = vm.ToClassification();
        c.Machine!.Name.ShouldBe("UC300ETH");
        c.Material.ShouldBe("čelik");
        c.ThicknessMm.ShouldBe(3.0);
        c.Quantity.ShouldBe(5);
    }
}
