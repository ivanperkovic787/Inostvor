using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Inostvor.Post;
using Inostvor.Post.Plugins;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>
/// ADR-032 Single Part END-TO-END: stvarni DXF → putanja → SinglePartLayout (1/1/1) → SheetProgram →
/// G-code. Dokazuje NE samo da se generira, nego: G1–G6 → Ready for G-code → DETERMINISTIČKI izlaz; te
/// placement invariant (odluka D) — rotacija mijenja izlaz, a sama dimenzija lima (isti placement) NE.
/// </summary>
public sealed class SinglePartPipelineTests
{
    private const string Dxf = "100x100_20xHF.dxf";

    private sealed record RunResult(string GCode, bool Fits, ValidationReport Report, bool HasToolpath);

    private static RunResult Build(double rotationDeg, SheetStock? sheet)
    {
        var chain = IntegrationChain.RunFull(IntegrationChain.ByVendor(Dxf), TechnologySettings.Default);
        var partId = Guid.NewGuid();

        var bounds = chain.Contours[0].Bounds;
        for (var i = 1; i < chain.Contours.Count; i++)
        {
            bounds = bounds.Union(chain.Contours[i].Bounds);
        }

        var partResult = new PartResult
        {
            PartId = partId,
            Validation = chain.Report,
            Contours = chain.Contours,
            Toolpaths = [new PartToolpath { Process = CutProcess.Plasma, Program = chain.Program }],
            HasToolpath = true,
        };

        var layout = SinglePartLayoutFactory.Create(partId, bounds, rotationDeg, marginMm: 10, sheet);
        var sheetProgram = new SheetProgramComposer(new ToolpathTransformService())
            .Compose(layout, [partResult]).Single();

        var plugin = new Mach3PostPlugin();
        var gcode = plugin.Create(plugin.DefaultDialect, BuiltInMachineProfiles.Uc300EthPlasma)
            .Generate(sheetProgram).GCode;

        return new RunResult(gcode, SinglePartLayoutFactory.FitsOnSheet(layout), chain.Report, partResult.HasToolpath);
    }

    [Fact]
    public void EndToEnd_DXF_do_Gcode_Ready_iDeterministicki()
    {
        var a = Build(0, sheet: null);

        var readiness = ReadyForGCodeEvaluator.Evaluate(new SinglePartReadinessInput
        {
            Validation = a.Report,
            HasTechnology = true,
            Material = "S235JR",
            ThicknessMm = 2.0,
            MachineId = Guid.NewGuid(),
            FitsOnSheet = a.Fits,
            IsFresh = true,
            HasToolpath = a.HasToolpath,
        });

        readiness.ReadyForGCode.ShouldBeTrue(); // svih G1–G6 drži
        a.GCode.ShouldNotBeNullOrWhiteSpace();

        // Deterministički: isti ulaz → identičan G-code.
        Build(0, sheet: null).GCode.ShouldBe(a.GCode);
    }

    [Fact]
    public void PlacementInvariant_Rotacija_MijenjaIzlaz_SamoDimenzijaLima_Ne()
    {
        var rot0 = Build(0, sheet: null).GCode;
        var rot90 = Build(90, sheet: null).GCode;
        rot90.ShouldNotBe(rot0); // rotacija mijenja koordinate → drukčiji G-code (dirty)

        var small = Build(0, new SheetStock { Width = 500, Height = 500 }).GCode;
        var big = Build(0, new SheetStock { Width = 1000, Height = 2000 }).GCode;
        big.ShouldBe(small); // sama dimenzija lima (isti placement) → identičan G-code (ne regenerira se)
    }
}
