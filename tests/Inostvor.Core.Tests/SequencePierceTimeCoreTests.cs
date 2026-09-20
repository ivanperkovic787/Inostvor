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
/// T2 u Core sloju: <c>CutSequence.PierceTime</c> mora preživjeti transformaciju i kompoziciju lima, a
/// <see cref="PausePlanner"/> ga mora čitati po sekvenci.
///
/// Autoritet ostaje <c>TechnologySettings</c> na dijelu; ovo je izvedeni izvršni snapshot, kao
/// <c>CutMove.FeedRate</c>.
/// </summary>
public sealed class SequencePierceTimeCoreTests
{
    private const double Feed = 3000.0;

    private static CutSequence Seq(int id, double x, double pierceTime)
        => new(id, new Point2(x, 0),
            [new CutMove(new LineSeg(new Point2(x, 0), new Point2(x + 10, 0)), MoveKind.Cut, Feed)])
        {
            PierceTime = pierceTime,
        };

    private static ToolpathProgram Program(double programPierce, params CutSequence[] sequences)
        => new(
            sequences,
            [.. sequences.Select(s => new RapidMove(new Point2(0, 0), s.PiercePoint))],
            TechnologySettings.Default with { FeedRate = Feed, RapidRate = 6000.0, PierceTime = programPierce },
            new ToolpathStatistics(0, 0, 0, 0, sequences.Sum(s => s.PierceTime), sequences.Length));

    /// <summary>
    /// GUARD — najvažniji test u T2.
    ///
    /// <c>ToolpathTransformService</c> je do T2 gradio sekvencu POZICIJSKIM konstruktorom, pa bi svako novo
    /// init-svojstvo nestalo TIHO: kod se kompajlira, podatak se izgubi. Prelazak na <c>with</c> to rješava, a
    /// ovaj test drži vrata zatvorena.
    /// </summary>
    [Fact]
    public void Transform_NeGubiPierceTime()
    {
        var program = Program(0.6, Seq(1, 0, 1.25), Seq(2, 100, 3.75));
        var placement = new Placement
        {
            PartId = Guid.NewGuid(),
            SheetId = Guid.NewGuid(),
            Position = new Point2(500, 250),
            RotationDegrees = 90,
        };

        var moved = new ToolpathTransformService().Transform(program, placement);

        moved.Sequences[0].PierceTime.ShouldBe(1.25);
        moved.Sequences[1].PierceTime.ShouldBe(3.75);
    }

    /// <summary>Transformacija je izometrija — ostala svojstva sekvence moraju proći nepromijenjena.</summary>
    [Fact]
    public void Transform_CuvaIOstalaSvojstvaSekvence()
    {
        var program = Program(0.6, Seq(7, 0, 1.25));
        var placement = new Placement { PartId = Guid.NewGuid(), SheetId = Guid.NewGuid() };

        var moved = new ToolpathTransformService().Transform(program, placement).Sequences.ShouldHaveSingleItem();

        moved.SourceContourId.ShouldBe(7);
        moved.Moves.Count.ShouldBe(1);
        moved.Moves[0].Kind.ShouldBe(MoveKind.Cut);
        moved.Moves[0].FeedRate.ShouldBe(Feed);
    }

    /// <summary>
    /// JEZGRA za N4b: dva dijela s RAZLIČITIM tehnologijama na istom limu. Nakon kompozicije svaka sekvenca
    /// mora nositi vrijeme SVOG dijela — nema „uzmi prvi komad".
    /// </summary>
    [Fact]
    public void Kompozicija_DvijeTehnologije_SvakaSekvencaZadrzavaSvojePierceTime()
    {
        var sheetId = Guid.NewGuid();
        var partA = Guid.NewGuid();
        var partB = Guid.NewGuid();

        PartResult Result(Guid id, double pierce) => new()
        {
            PartId = id,
            Validation = new ValidationReport([]),
            Contours = [],
            Review = [],
            HasToolpath = true,
            Toolpaths = [new PartToolpath { Program = Program(pierce, Seq(1, 0, pierce)) }],
        };

        Placement At(Guid partId, double x) => new()
        {
            PartId = partId,
            SheetId = sheetId,
            Position = new Point2(x, 0),
            BoundingBox = new Aabb(x, 0, x + 10, 10),
        };

        var layout = new NestingLayout
        {
            Sheets =
            [
                new NestedSheet
                {
                    Id = sheetId,
                    SheetStockId = Guid.NewGuid(),
                    Placements = [At(partA, 100), At(partB, 500)],
                },
            ],
        };

        var program = new SheetProgramComposer(new ToolpathTransformService())
            .Compose(layout, [Result(partA, 1.0), Result(partB, 4.0)])
            .ShouldHaveSingleItem();

        var operations = program.Operations.Cast<PlacementOperation>().ToList();
        operations[0].Toolpath.Sequences.ShouldHaveSingleItem().PierceTime.ShouldBe(1.0);
        operations[1].Toolpath.Sequences.ShouldHaveSingleItem().PierceTime.ShouldBe(4.0);
    }

    /// <summary>
    /// <see cref="PausePlanner"/> je bio drugi skriveni potrošač globalnog <c>Technology.PierceTime</c>.
    /// Ovdje je vrijeme programa namjerno 0, pa bi stari izraz dao „nikad ne prekorači interval".
    /// </summary>
    [Fact]
    public void PausePlanner_KoristiPierceTimeSekvence()
    {
        // Rezni potezi su kratki (10 mm pri 3000 mm/min = 0.2 s), pa vrijeme dolazi gotovo isključivo iz proboda.
        var program = Program(0.0, Seq(1, 0, 30.0), Seq(2, 100, 30.0), Seq(3, 200, 30.0));
        var policy = new PausePolicy { Enabled = true, IntervalMinutes = 0.5 };   // 30 s

        var pauses = PausePlanner.PlanPauses(program, policy);

        // Svaka sekvenca sama prekorači 30 s → pauza nakon 1. i 2.; nakon zadnje se namjerno ne pauzira.
        pauses.Count.ShouldBe(2);
    }

    /// <summary>Single Part regresija: jedna tehnologija → planer se ponaša kao prije T2.</summary>
    [Fact]
    public void PausePlanner_JednaTehnologija_NepromijenjenoPonasanje()
    {
        var program = Program(0.6, Seq(1, 0, 0.6), Seq(2, 100, 0.6), Seq(3, 200, 0.6));
        var policy = new PausePolicy { Enabled = true, IntervalMinutes = 60.0 };  // nedostižno

        PausePlanner.PlanPauses(program, policy).ShouldBeEmpty();
    }
}
