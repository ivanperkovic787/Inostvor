using System;
using System.Linq;
using Inostvor.Cam.Rules;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Cam.Tests;

/// <summary>
/// ADR-040 A-7.1: distance-around-corner. Pravilo usporava SAMO dionicu prije/poslije oštrog kuta →
/// <see cref="PathRuleProcessor"/> reže potez na sub-segmente (lossless); srednji dio ostaje 100 %.
/// MIN po poziciji; clamp na segment (bez propagacije); tag samo na usporenim komadima; whole-move ostaje isti.
/// </summary>
public sealed class SharpCornerDistanceTests
{
    private const double Feed = 1000.0;

    private static readonly double[] ExpectedMinFeeds = [1000.0, 600.0, 500.0];

    private static CutMove Cut(Point2 a, Point2 b) => new(new LineSeg(a, b), MoveKind.Cut, Feed);

    // Pravokutni kut (90° < prag 100°) između dvije linije duljine 50.
    private static ToolpathProgram RightAngle()
    {
        var m1 = Cut(new Point2(0, 0), new Point2(50, 0));   // ulazi u kut na kraju
        var m2 = Cut(new Point2(50, 0), new Point2(50, 50));  // izlazi iz kuta na početku
        return new ToolpathProgram([new CutSequence(1, new Point2(0, 0), [m1, m2])], [],
            TechnologySettings.Default, new ToolpathStatistics(0, 0, 0, 0, 0, 0));
    }

    private static ResolvedPathRule Dist(double angle, double before, double after, double factor)
        => new(new SharpCornerDistanceRule(angle, before, after, factor),
            new PathRuleTag(PathRuleKind.SharpCorner, angle, factor, null));

    private static CutMove[] Moves(ToolpathProgram p) => p.Sequences.SelectMany(s => s.Moves).ToArray();

    [Fact]
    public void UsporavaSamo10mmPrijeIPoslijeKuta_OstatakPuni()
    {
        var result = PathRuleProcessor.Apply(RightAngle(), [Dist(100, 10, 10, 0.6)]);
        var moves = Moves(result);

        moves.Length.ShouldBe(4); // svaki potez razrezan na (puni dio + usporeni dio)

        var slow = moves.Where(m => m.Rule is not null).ToArray();
        slow.Length.ShouldBe(2);
        slow.ShouldAllBe(m => Math.Abs(m.FeedRate - Feed * 0.6) < 1e-6);
        slow.ShouldAllBe(m => Math.Abs(m.Length - 10.0) < 1e-6);           // točno 10 mm svaka strana

        var full = moves.Where(m => m.Rule is null).ToArray();
        full.ShouldAllBe(m => Math.Abs(m.FeedRate - Feed) < 1e-6);
        full.ShouldAllBe(m => Math.Abs(m.Length - 40.0) < 1e-6);

        // Path-preserving: ukupna duljina reza nepromijenjena.
        moves.Sum(m => m.Length).ShouldBe(100.0, 1e-9);

        // Usporeni komadi dodiruju vrh kuta (50,0) s obje strane.
        slow.ShouldContain(m => m.Geometry.EndPoint.AlmostEquals(new Point2(50, 0), 1e-9));   // 10 mm PRIJE (kraj u vrhu)
        slow.ShouldContain(m => m.Geometry.StartPoint.AlmostEquals(new Point2(50, 0), 1e-9)); // 10 mm POSLIJE (start u vrhu)
    }

    [Fact]
    public void MinPoPoziciji_DvijeZonePreklapanje()
    {
        // A (dBefore 20, 0.6) → [30,50]; B (dBefore 10, 0.5) → [40,50]. Preklop [40,50] = MIN 0.5.
        var result = PathRuleProcessor.Apply(RightAngle(), [Dist(100, 20, 0, 0.6), Dist(100, 10, 0, 0.5)]);
        var m1Moves = result.Sequences[0].Moves.Where(m => m.Geometry.StartPoint.Y == 0 && m.Geometry.EndPoint.Y == 0).ToArray();

        // m1 razrezan na [0,30] puni, [30,40] 0.6, [40,50] 0.5.
        var f = m1Moves.Select(m => Math.Round(m.FeedRate)).OrderByDescending(x => x).ToArray();
        f.ShouldBe(ExpectedMinFeeds);
        m1Moves.Single(m => Math.Abs(m.FeedRate - 500.0) < 1e-6).Rule!.FeedFactor.ShouldBe(0.5, 1e-9); // pobjednik MIN
    }

    [Fact]
    public void Clamp_DistanceVecaOdSegmenta_UsporiCijeliSegment_BezPropagacije()
    {
        // dBefore 200 > 50 → clamp: cijeli m1 usporen (jedna zona [0,50]) → NE reže se, whole-move.
        var result = PathRuleProcessor.Apply(RightAngle(), [Dist(100, 200, 0, 0.6)]);

        var m1 = result.Sequences[0].Moves.First(m => m.Geometry.StartPoint.AlmostEquals(new Point2(0, 0), 1e-9));
        Math.Abs(m1.FeedRate - Feed * 0.6).ShouldBeLessThan(1e-6);
        m1.Length.ShouldBe(50.0, 1e-9);   // nije razrezan
        m1.Rule.ShouldNotBeNull();

        // m2 NIJE pogođen (dAfter=0) → ostaje pun, jedan potez.
        var m2 = result.Sequences[0].Moves.First(m => m.Geometry.StartPoint.AlmostEquals(new Point2(50, 0), 1e-9));
        m2.Rule.ShouldBeNull();
        m2.FeedRate.ShouldBe(Feed);
    }

    [Fact]
    public void BezDistancePravila_ProgramNepromijenjen()
    {
        var prog = RightAngle();
        var result = PathRuleProcessor.Apply(prog, Array.Empty<ResolvedPathRule>());
        result.ShouldBeSameAs(prog);
    }
}
