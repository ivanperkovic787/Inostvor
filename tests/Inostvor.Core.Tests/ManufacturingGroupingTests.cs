using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// Nesting N1 — grupiranje dijelova u proizvodne grupe `Stroj · Materijal · Debljina`.
///
/// Najvažniji test u ovoj datoteci je <see cref="RazlicitStroj_RazliciteGrupe"/>. Jednostrojnost lima
/// (odluka korisnika uz 10.8: „lim ima jedan stroj") NIJE provjera koju netko zove — ona je posljedica
/// ovog ključa. Ako stroj ikad ispadne iz ključa, jednostrojnost tiho nestaje, a ovaj test je jedino
/// mjesto koje bi to primijetilo.
/// </summary>
public sealed class ManufacturingGroupingTests
{
    private static readonly MachineProfile Everlast = new() { Name = "Everlast 52i", PostProcessorId = "mach3" };
    private static readonly MachineProfile Uc300 = new() { Name = "UC300ETH Plasma", PostProcessorId = "uc300" };

    private static Part P(
        string name,
        MachineProfile? machine = null,
        string material = "Čelik",
        double thickness = 5.0,
        int quantity = 1)
        => new()
        {
            Name = name,
            Source = PartSource.FromShape("x", new Dictionary<string, double>()),
            Machine = machine ?? Everlast,
            Material = material,
            ThicknessMm = thickness,
            Quantity = quantity,
        };

    [Fact]
    public void IstaKlasifikacija_JednaGrupa_KolicineSeZbrajaju()
    {
        var result = ManufacturingGrouping.From([P("A", quantity: 3), P("B", quantity: 2)]);

        result.Groups.Count.ShouldBe(1);
        result.Groups[0].Parts.Count.ShouldBe(2);
        result.Groups[0].TotalQuantity.ShouldBe(5);
        result.Unclassified.ShouldBeEmpty();
    }

    [Fact]
    public void RazlicitMaterijal_RazliciteGrupe()
    {
        // Korisnikov primjer, doslovno: „Čelik 5mm i Aluminij 5mm ne idu na isti lim."
        var result = ManufacturingGrouping.From([P("A", material: "Čelik"), P("B", material: "Aluminij")]);

        result.Groups.Count.ShouldBe(2);
    }

    [Fact]
    public void RazlicitaDebljina_RazliciteGrupe()
    {
        var result = ManufacturingGrouping.From([P("A", thickness: 5.0), P("B", thickness: 8.0)]);

        result.Groups.Count.ShouldBe(2);
    }

    [Fact]
    public void RazlicitStroj_RazliciteGrupe()
    {
        // JEZGRA: isti materijal i debljina, ali dva stroja. Da stroj nije u ključu, ova bi dva dijela
        // završila na istom limu — što je izričito zabranjeno (10.8).
        var result = ManufacturingGrouping.From([P("A", Everlast), P("B", Uc300)]);

        result.Groups.Count.ShouldBe(2);
        result.Groups.Select(g => g.Key.MachineId).Distinct().Count().ShouldBe(2);
    }

    [Fact]
    public void BezStroja_NijeUGrupi_RazlogImenujeStroj()
    {
        var result = ManufacturingGrouping.From([P("A") with { Machine = null }]);

        result.Groups.ShouldBeEmpty();
        result.Unclassified.Count.ShouldBe(1);
        result.Unclassified[0].Reason.ShouldContain("stroja");
    }

    [Fact]
    public void BezMaterijala_NijeUGrupi_RazlogImenujeMaterijal()
    {
        var result = ManufacturingGrouping.From([P("A", material: "   ")]);

        result.Groups.ShouldBeEmpty();
        result.Unclassified[0].Reason.ShouldContain("materijala");
    }

    [Fact]
    public void DebljinaNula_NijeUGrupi_RazlogImenujeDebljinu()
    {
        var result = ManufacturingGrouping.From([P("A", thickness: 0.0)]);

        result.Groups.ShouldBeEmpty();
        result.Unclassified[0].Reason.ShouldContain("debljine");
    }

    [Fact]
    public void ViseNedostataka_RazlogNabrajaSVE()
    {
        // Inače operater popravi jedno, pa opet dobije isti dio kao nedefiniran — i tako u krug.
        var part = P("A", material: "", thickness: 0.0) with { Machine = null };

        var reason = ManufacturingGrouping.From([part]).Unclassified[0].Reason;

        reason.ShouldContain("stroja");
        reason.ShouldContain("materijala");
        reason.ShouldContain("debljine");
    }

    [Fact]
    public void NedefiniraniOstajuVidljivi_UzDefinirane()
    {
        var result = ManufacturingGrouping.From([P("dobar"), P("los", thickness: 0.0)]);

        result.Groups.Count.ShouldBe(1);      // ispravan dio je grupiran…
        result.Unclassified.Count.ShouldBe(1); // …a neispravan se NE gubi
    }

    [Fact]
    public void Materijal_SeTrimA_PrijeUsporedbe()
    {
        var result = ManufacturingGrouping.From([P("A", material: "Čelik"), P("B", material: " Čelik ")]);

        result.Groups.Count.ShouldBe(1);
    }

    [Fact]
    public void Redoslijed_JeDeterministicki_BezObziraNaUlaznuSekvencu()
    {
        Part[] a = [P("1", material: "Čelik", thickness: 8), P("2", material: "Aluminij", thickness: 5)];
        Part[] b = [a[1], a[0]];

        var first = ManufacturingGrouping.From(a).Groups.Select(ManufacturingGrouping.DisplayName);
        var second = ManufacturingGrouping.From(b).Groups.Select(ManufacturingGrouping.DisplayName);

        first.ShouldBe(second);
    }

    [Fact]
    public void NazivGrupe_SadrziStrojMaterijalIDebljinu()
    {
        var group = ManufacturingGrouping.From([P("A", Everlast, "Čelik", 5.0)]).Groups[0];

        var name = ManufacturingGrouping.DisplayName(group);

        name.ShouldContain("Everlast 52i");
        name.ShouldContain("Čelik");
        name.ShouldContain("5");
    }
}
