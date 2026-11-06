using Inostvor.Cad;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>UNITS: naredba otvara sučelje, alias UN, postavke prikaza.</summary>
public sealed class CadUnitsCommandTests
{
    private sealed class FuncLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

    private static CadViewerViewModel Open()
    {
        var doc = new CadDocument("a.dxf");
        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)));
        vm.Open("a.dxf");
        return vm;
    }

    [Fact]
    public void UNITS_trazi_sucelje_i_alias_UN_je_isti()
    {
        var vm = Open();
        var requested = new List<string>();
        vm.UiCommandRequested += (_, command) => requested.Add(command);

        vm.RunCommandByName("UNITS").ShouldBeTrue();

        requested.ShouldBe(["UNITS"]);
        CadAliasTable.DefaultAliases["UN"].ShouldBe("UNITS");
        CadAliasTable.Commands.ShouldContain("UNITS");
    }

    [Fact]
    public void Postavke_prikaza_se_mijenjaju_i_svode_u_raspon()
    {
        var vm = Open();
        vm.UnitSettings.ShouldBe(CadUnitSettings.Default);

        vm.SetUnitSettings(new CadUnitSettings { LengthPrecision = 20 }).ShouldBeTrue();

        vm.UnitSettings.LengthPrecision.ShouldBe(8);
    }

    [Fact]
    public void Ista_postavka_se_ne_primjenjuje_dvaput()
    {
        var vm = Open();

        vm.SetUnitSettings(CadUnitSettings.Default).ShouldBeFalse();
    }
}
