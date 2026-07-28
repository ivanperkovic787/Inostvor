using Inostvor.Core.Model.Machines;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// Sposobnosti stroja su deklarativan skup (ADR-010): kod pita Has(capability), ne grana
/// po tipu stroja. Nove sposobnosti = nove enum vrijednosti bez izmjene postojećeg koda.
/// </summary>
public sealed class MachineCapabilityTests
{
    [Fact]
    public void Has_PrisutneIOdsutne()
    {
        var machine = new MachineProfile
        {
            Name = "T",
            PostProcessorId = "x",
            Capabilities = [MachineCapability.Thc, MachineCapability.Ohmic],
        };

        machine.Has(MachineCapability.Thc).ShouldBeTrue();
        machine.Has(MachineCapability.Ohmic).ShouldBeTrue();
        machine.Has(MachineCapability.Marker).ShouldBeFalse();
    }

    [Fact]
    public void Default_NemaSposobnosti()
    {
        var machine = new MachineProfile { Name = "T", PostProcessorId = "x" };

        machine.Capabilities.ShouldBeEmpty();
        machine.Has(MachineCapability.Thc).ShouldBeFalse();
    }
}
