using System;
using Inostvor.Cam.Rules;
using Inostvor.Cam.Simulation;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Cam.Tests;

/// <summary>
/// ADR-040 #7: simulacija koristi ISTI IR koji je Path Rules modificirao — nema zasebnog puta ni parsiranja.
/// Sniženi feed (rezni potez) → dulje trajanje reza u <see cref="SimulationEngine"/>, točno u omjeru faktora.
/// </summary>
public sealed class PathRuleSimulationTests
{
    private static ResolvedPathRule Small(double threshold, double factor)
        => new(new SmallCircleRule(threshold, factor), new PathRuleTag(PathRuleKind.SmallCircle, threshold, factor, null));

    [Fact]
    public void Simulacija_KoristiModificiraniFeed_IzPathRulea()
    {
        var arc = new ArcSeg(new Point2(0, 0), 10.0, 0.0, 2.0 * Math.PI); // krug d=20 → SmallCircle ga hvata
        var seq = new CutSequence(1, arc.StartPoint, [new CutMove(arc, MoveKind.Cut, 1000.0)]);
        var tech = TechnologySettings.Default with { RapidRate = 0.0, PierceTime = 0.0 };
        var program = new ToolpathProgram(
            [seq], [new RapidMove(new Point2(0, 0), arc.StartPoint)], tech, new ToolpathStatistics(0, 0, 0, 0, 0, 0));

        var ruled = PathRuleProcessor.Apply(program, new[] { Small(30.0, 0.6) });
        ruled.Sequences[0].Moves[0].FeedRate.ShouldBe(600.0, 1e-9); // feed doista snižen

        var simBase = new SimulationEngine(program);
        var simRuled = new SimulationEngine(ruled);

        // Isti IR → trajanje reza raste točno 1/0.6 (simulacija čita modificirani feed, ne izvorni).
        simRuled.FinalBreakdown.Cut.ShouldBe(simBase.FinalBreakdown.Cut / 0.6, 1e-6);
        simRuled.TotalDuration.ShouldBeGreaterThan(simBase.TotalDuration);
    }
}
