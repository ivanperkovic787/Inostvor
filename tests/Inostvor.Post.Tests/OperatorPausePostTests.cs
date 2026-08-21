using System.Text.RegularExpressions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;
using Inostvor.Post;
using Inostvor.Post.Plugins;
using Inostvor.Sdk.Post;
using Shouldly;
using Xunit;

namespace Inostvor.Post.Tests;

/// <summary>
/// ADR-027: postprocesor emitira operatersku pauzu (M0) SAMO na sigurnoj točki (nakon TorchOff,
/// granica sekvenci) i točno na indeksima iz <see cref="Inostvor.Core.Services.PausePlanner"/>.
/// Bez politike izlaz je identičan verziji bez pauze (goldeni ostaju netaknuti).
/// </summary>
public sealed class OperatorPausePostTests
{
    private static IPostProcessor Post()
    {
        var plugin = new Mach3PostPlugin();
        return plugin.Create(plugin.DefaultDialect, BuiltInMachineProfiles.Mach3Plasma);
    }

    // 1 mm = 1 s pri rate 60 → sekvenca traje cutSeconds.
    private static CutSequence Seq(int id, double cutSeconds)
    {
        var move = new CutMove(new LineSeg(new Point2(0, 0), new Point2(cutSeconds, 0)), MoveKind.Cut, 60.0);
        return new CutSequence(id, new Point2(0, 0), [move]);
    }

    private static ToolpathProgram Program(params CutSequence[] sequences)
    {
        var rapids = sequences.Select(_ => new RapidMove(new Point2(0, 0), new Point2(0, 0))).ToList();
        var technology = TechnologySettings.Default with { PierceTime = 0.0, RapidRate = 60.0 };
        return new ToolpathProgram(sequences, rapids, technology,
            new ToolpathStatistics(0, 0, 0, 0, 0, sequences.Length));
    }

    [Fact]
    public void BezPolitike_NemaOperaterskePauze()
    {
        var program = Program(Seq(7, 400), Seq(9, 400), Seq(11, 400));

        var gcode = Post().Generate(program).GCode;

        Regex.Count(gcode, @"(?m)^M0\b").ShouldBe(0); // ^M0\b ne hvata M05/M03/M30
    }

    [Fact]
    public void SPolitikom_M0NaSigurnojTocki_IzmeduSekvenci()
    {
        // 3 × 180 s (3 min), interval 5 min (300 s): #0=180<300; #1=360≥300 → pauza NAKON #1;
        // #2=180<300 (zadnja) → ništa. Točno jedna pauza, na granici sekvenci 2 i 3.
        var program = Program(Seq(7, 180), Seq(9, 180), Seq(11, 180));
        var policy = new PausePolicy { Enabled = true, IntervalMinutes = 5 };

        var gcode = Post().Generate(program, policy).GCode;

        Regex.Count(gcode, @"(?m)^M0\b").ShouldBe(1); // točno jedna pauza (^M0\b ne hvata M05)

        // Pauza je IZMEĐU sekvence 2 i 3 (sigurna točka), ne usred ni na kraju. Sidrimo na jedinstveni
        // komentar pauze (IndexOf("M0") bi lažno pogodio M05 torch-off).
        var pause = gcode.IndexOf("PAUZA nakon sekvence 2/3", StringComparison.Ordinal);
        pause.ShouldBeGreaterThan(-1);
        var seq2 = gcode.IndexOf("Sekvenca 2/3", StringComparison.Ordinal);
        var seq3 = gcode.IndexOf("Sekvenca 3/3", StringComparison.Ordinal);
        (seq2 < pause && pause < seq3).ShouldBeTrue();
    }

    [Fact]
    public void DisabledPolitika_IdenticnoKaoBezPauze()
    {
        var program = Program(Seq(7, 400), Seq(9, 400), Seq(11, 400));

        Post().Generate(program, PausePolicy.Disabled).GCode
            .ShouldBe(Post().Generate(program).GCode);
    }
}
