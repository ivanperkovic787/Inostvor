using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// Komponiranje SheetPrograma (ADR-012 korak 2): za svaki placement → transformirani toolpath
/// kao operacija; statistika je AGREGAT; neovisno o redoslijedu dijelova (lookup po PartId).
/// </summary>
public sealed class SheetProgramComposerTests
{
    private sealed class IdentityTransform : IToolpathTransformService
    {
        public ToolpathProgram Transform(ToolpathProgram program, Placement placement) => program;
    }

    private static PartResult Result(Guid partId, ToolpathStatistics stats)
        => new()
        {
            PartId = partId,
            Validation = new ValidationReport([]),
            Toolpaths = [new PartToolpath { Program = new ToolpathProgram([], [], TechnologySettings.Default, stats) }],
        };

    private static (NestingLayout Layout, Placement A, Placement B) LayoutOf(Guid partA, Guid partB)
    {
        var sheetId = Guid.NewGuid();
        var a = new Placement { PartId = partA, SheetId = sheetId };
        var b = new Placement { PartId = partB, SheetId = sheetId };
        var sheet = new NestedSheet
        {
            Id = sheetId, SheetStockId = Guid.NewGuid(), Width = 1000.0, Height = 1000.0, Placements = [a, b],
        };
        return (new NestingLayout { Sheets = [sheet] }, a, b);
    }

    [Fact]
    public void Compose_DvaPlacementa_JedanSheetProgram_AgregiranaStatistika()
    {
        var partA = Guid.NewGuid();
        var partB = Guid.NewGuid();
        var (layout, a, b) = LayoutOf(partA, partB);
        var parts = new[]
        {
            Result(partA, new ToolpathStatistics(100.0, 10.0, 8.0, 1.0, 0.6, 1)),
            Result(partB, new ToolpathStatistics(200.0, 20.0, 16.0, 2.0, 0.6, 2)),
        };

        var sp = new SheetProgramComposer(new IdentityTransform()).Compose(layout, parts).ShouldHaveSingleItem();

        sp.SheetId.ShouldBe(layout.Sheets[0].Id);
        sp.Placements.Count.ShouldBe(2);
        sp.Operations.Count.ShouldBe(2);
        sp.Statistics.CutLength.ShouldBe(300.0);      // 100 + 200
        sp.Statistics.PierceCount.ShouldBe(3);         // 1 + 2
        sp.Statistics.OperationCount.ShouldBe(2);

        var ops = sp.Operations.Cast<PlacementOperation>().ToList();
        ops[0].PlacementId.ShouldBe(a.Id);
        ops[1].PlacementId.ShouldBe(b.Id);
    }

    [Fact]
    public void Compose_NeovisnoORedoslijeduDijelova()
    {
        var partA = Guid.NewGuid();
        var partB = Guid.NewGuid();
        var (layout, a, b) = LayoutOf(partA, partB);
        var sa = new ToolpathStatistics(100.0, 10.0, 8.0, 1.0, 0.6, 1);
        var sb = new ToolpathStatistics(200.0, 20.0, 16.0, 2.0, 0.6, 2);
        var composer = new SheetProgramComposer(new IdentityTransform());

        var r1 = composer.Compose(layout, [Result(partA, sa), Result(partB, sb)]);
        var r2 = composer.Compose(layout, [Result(partB, sb), Result(partA, sa)]); // obrnut redoslijed

        var ops1 = r1[0].Operations.Cast<PlacementOperation>().Select(o => o.PlacementId).ToList();
        var ops2 = r2[0].Operations.Cast<PlacementOperation>().Select(o => o.PlacementId).ToList();
        ops1.ShouldBe(ops2);                                       // redoslijed po placementu (a, b)
        ops1[0].ShouldBe(a.Id);
        ops1[1].ShouldBe(b.Id);
        r1[0].Statistics.CutLength.ShouldBe(r2[0].Statistics.CutLength);
    }

    [Fact]
    public void Compose_CuvaPathRuleTag_KrozStvarniTransform()
    {
        // ADR-040 #9: kompozicija nestinga koristi STVARNI ToolpathTransformService — aditivni PathRuleTag
        // ne smije nestati (isti seam kao Single Part; regresija uz ToolpathTransformService bugfix).
        var partId = Guid.NewGuid();
        var sheetId = Guid.NewGuid();
        var placement = new Placement
        {
            PartId = partId, SheetId = sheetId,
            Position = new Point2(120.0, 60.0), RotationDegrees = 90.0,
        };
        var sheet = new NestedSheet { Id = sheetId, SheetStockId = Guid.NewGuid(), Width = 1000.0, Height = 1000.0, Placements = [placement] };
        var layout = new NestingLayout { Sheets = [sheet] };

        var tag = new PathRuleTag(PathRuleKind.SmallCircle, 20.0, 0.6, "Fini");
        var move = new CutMove(new LineSeg(new Point2(0, 0), new Point2(10, 0)), MoveKind.Cut, 600.0) { Rule = tag };
        var tagged = new ToolpathProgram(
            [new CutSequence(1, new Point2(0, 0), [move])], [],
            TechnologySettings.Default, new ToolpathStatistics(10, 0, 1, 0, 0, 1));
        var part = new PartResult
        {
            PartId = partId, Validation = new ValidationReport([]),
            Toolpaths = [new PartToolpath { Program = tagged }],
        };

        var sp = new SheetProgramComposer(new ToolpathTransformService()).Compose(layout, [part]).ShouldHaveSingleItem();

        var opMove = sp.Operations.ShouldHaveSingleItem().Toolpath.Sequences.ShouldHaveSingleItem().Moves.ShouldHaveSingleItem();
        opMove.Rule.ShouldBe(tag);   // tag preživio kompoziciju + rotaciju/translaciju
    }

    [Fact]
    public void Compose_PlacementBezRezultata_Baca()
    {
        var sheetId = Guid.NewGuid();
        var placement = new Placement { PartId = Guid.NewGuid(), SheetId = sheetId };
        var sheet = new NestedSheet { Id = sheetId, SheetStockId = Guid.NewGuid(), Width = 100.0, Height = 100.0, Placements = [placement] };
        var layout = new NestingLayout { Sheets = [sheet] };

        Should.Throw<InvalidOperationException>(() => new SheetProgramComposer(new IdentityTransform()).Compose(layout, []));
    }
}
