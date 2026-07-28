using Inostvor.Core.Abstractions;
using Inostvor.Post.Plugins;
using Shouldly;
using Xunit;

namespace Inostvor.Post.Tests;

/// <summary>
/// Emisija cijelog lima (ADR-012): isti emitter kao za dio, sve operacije redom, bez
/// dupliciranja. Redoslijed očuvan; determinizam (bajt-identično).
/// </summary>
public sealed class SheetProgramPostTests
{
    private static int Count(string text, string needle) => text.Split(needle).Length - 1;

    private static SheetProgram TwoPartSheet()
    {
        var program = GoldenTestProgram.Build(); // 2 sekvence: kontura #7 i #9
        return new SheetProgram
        {
            SheetId = Guid.NewGuid(),
            Operations =
            [
                new PlacementOperation { PlacementId = Guid.NewGuid(), Toolpath = program },
                new PlacementOperation { PlacementId = Guid.NewGuid(), Toolpath = program },
            ],
            Statistics = new SheetStatistics(0.0, 0.0, 0.0, 0.0, 0.0, 0, 2),
        };
    }

    [Fact]
    public void Lim_EmitiraSveOperacijeRedom()
    {
        var plugin = new Mach3PostPlugin();

        var gcode = plugin.Create(plugin.DefaultDialect, BuiltInMachineProfiles.Mach3Plasma)
            .Generate(TwoPartSheet()).GCode;

        // 2 operacije × 2 sekvence = 4 sekvence, numerirane globalno 1/4 … 4/4.
        gcode.ShouldContain("Sekvenca 1/4");
        gcode.ShouldContain("Sekvenca 4/4");
        Count(gcode, "kontura #7").ShouldBe(2);
        Count(gcode, "kontura #9").ShouldBe(2);
    }

    [Fact]
    public void Lim_Determinizam_PetGeneriranja_BajtIdentican()
    {
        var plugin = new Mach3PostPlugin();
        var sheet = TwoPartSheet();
        var reference = plugin.Create(plugin.DefaultDialect, BuiltInMachineProfiles.Mach3Plasma).Generate(sheet).GCode;

        for (var i = 0; i < 5; i++)
        {
            plugin.Create(plugin.DefaultDialect, BuiltInMachineProfiles.Mach3Plasma)
                .Generate(sheet).GCode.ShouldBe(reference);
        }
    }
}
