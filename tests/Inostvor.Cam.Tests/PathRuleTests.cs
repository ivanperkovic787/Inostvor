using System;
using Inostvor.Cam.Rules;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Cam.Tests;

/// <summary>
/// ADR-040 A-1 (Cutting/Path Rules): motor <see cref="PathRuleProcessor"/> + <see cref="SmallCircleRule"/> /
/// <see cref="SharpCornerRule"/>. Pravila mijenjaju SAMO FeedRate na <see cref="MoveKind.Cut"/> potezima —
/// NIKAD geometriju (dokazano referencijalnim identitetom). Kombinacija = MIN. Nije spojeno u CAM pipeline.
/// </summary>
public sealed class PathRuleTests
{
    private const double Feed = 1000.0;

    private static CutMove Cut(ISegment g, double feed = Feed) => new(g, MoveKind.Cut, feed);

    // A-6: pravilo sparovano s tagom koji ga identificira (Kind + Threshold + Factor). Tag prati def.
    private static ResolvedPathRule Small(double threshold, double factor)
        => new(new SmallCircleRule(threshold, factor), new PathRuleTag(PathRuleKind.SmallCircle, threshold, factor, null));

    private static ResolvedPathRule Sharp(double threshold, double factor)
        => new(new SharpCornerRule(threshold, factor), new PathRuleTag(PathRuleKind.SharpCorner, threshold, factor, null));

    private static ToolpathProgram Program(params CutMove[] moves)
    {
        var start = moves.Length > 0 ? moves[0].Geometry.StartPoint : new Point2(0, 0);
        var seq = new CutSequence(1, start, moves);
        return new ToolpathProgram([seq], [], TechnologySettings.Default, new ToolpathStatistics(0, 0, 0, 0, 0, 0));
    }

    private static CutMove FirstMove(ToolpathProgram p) => p.Sequences[0].Moves[0];

    // r=10 → promjer 20 mm (mali); r=50 → 100 mm (velik). Puni krug (sweep 2π).
    private static ArcSeg Circle(double radius) => new(new Point2(0, 0), radius, 0.0, 2.0 * Math.PI);

    private static LineSeg Line(double x1, double y1, double x2, double y2)
        => new(new Point2(x1, y1), new Point2(x2, y2));

    // ---- Procesor / ugovor ----

    [Fact]
    public void PrazanRuleset_VracaIstiReferentniProgram()
    {
        var prog = Program(Cut(Line(0, 0, 10, 0)));
        PathRuleProcessor.Apply(prog, Array.Empty<ResolvedPathRule>()).ShouldBeSameAs(prog);
    }

    [Fact]
    public void NormalanSegment_NijednoPravilo_NemaOverridea()
    {
        var move = Cut(Line(0, 0, 50, 0));
        var rules = new[] { Small(30, 0.8), Sharp(90, 0.8) };

        var result = PathRuleProcessor.Apply(Program(move), rules);

        FirstMove(result).FeedRate.ShouldBe(Feed);
        FirstMove(result).Geometry.ShouldBeSameAs(move.Geometry); // geometrija netaknuta
        FirstMove(result).Rule.ShouldBeNull(); // nema override → nema taga
    }

    [Fact]
    public void DvaPravila_UzimaMinFaktor_Deterministicki()
    {
        // Oba se oglase na istom malom krugu (0.9 i 0.6) → MIN = 0.6 → feed 600.
        var move = Cut(Circle(10));
        var rules = new[] { Small(30, 0.9), Small(30, 0.6) };

        var result = PathRuleProcessor.Apply(Program(move), rules);

        FirstMove(result).FeedRate.ShouldBe(600.0, 1e-9);
        // A-6: tag = EFEKTIVNO pravilo (pobjednik MIN-a), tj. faktor 0.6.
        FirstMove(result).Rule.ShouldNotBeNull();
        FirstMove(result).Rule!.FeedFactor.ShouldBe(0.6, 1e-9);
    }

    [Fact]
    public void Override_CuvaReferencijalniIdentitetGeometrije()
    {
        var arc = Circle(10);
        var move = Cut(arc);

        var result = PathRuleProcessor.Apply(Program(move), new[] { Small(30, 0.8) });

        FirstMove(result).FeedRate.ShouldBe(800.0, 1e-9); // feed promijenjen
        FirstMove(result).Geometry.ShouldBeSameAs(arc);   // geometrija ISTA referenca
    }

    [Fact]
    public void SamoCut_LeadInSmallArc_Netaknut()
    {
        // Mali LUK ali kao LeadIn → SmallCircle ga NE dira (samo Cut). Ista referenca poteza.
        var lead = new CutMove(Circle(10), MoveKind.LeadIn, Feed);
        var seq = new CutSequence(1, lead.Geometry.StartPoint, [lead]);
        var prog = new ToolpathProgram([seq], [], TechnologySettings.Default, new ToolpathStatistics(0, 0, 0, 0, 0, 0));

        var result = PathRuleProcessor.Apply(prog, new[] { Small(30, 0.8) });

        result.Sequences[0].Moves[0].FeedRate.ShouldBe(Feed);
        result.Sequences[0].Moves[0].ShouldBeSameAs(lead);
    }

    // ---- SmallCircleRule ----

    [Fact]
    public void SmallCircle_MaliKrug_Override()
    {
        var result = PathRuleProcessor.Apply(Program(Cut(Circle(10))), new[] { Small(30, 0.8) });
        FirstMove(result).FeedRate.ShouldBe(800.0, 1e-9);
    }

    [Fact]
    public void SmallCircle_VelikiKrug_NemaOverridea()
    {
        var result = PathRuleProcessor.Apply(Program(Cut(Circle(50))), new[] { Small(30, 0.8) });
        FirstMove(result).FeedRate.ShouldBe(Feed);
    }

    [Fact]
    public void SmallCircle_Linija_NemaMisljenja()
    {
        var result = PathRuleProcessor.Apply(Program(Cut(Line(0, 0, 5, 0))), new[] { Small(30, 0.8) });
        FirstMove(result).FeedRate.ShouldBe(Feed);
    }

    // ---- SharpCornerRule ----

    [Fact]
    public void SharpCorner_OstarKut_ObaSusjeda_Override()
    {
        // m1 ide +x, m2 skreće na 120° (unutarnji kut 60° < 90° → oštar). Oba dobiju override.
        var m1 = Cut(Line(0, 0, 50, 0));
        var m2 = Cut(Line(50, 0, 45, 8.66)); // smjer ≈ (-0.5, 0.866) = 120° od +x
        var rules = new[] { Sharp(90, 0.8) };

        var result = PathRuleProcessor.Apply(Program(m1, m2), rules);

        result.Sequences[0].Moves[0].FeedRate.ShouldBe(800.0, 1e-9);
        result.Sequences[0].Moves[1].FeedRate.ShouldBe(800.0, 1e-9);
    }

    [Fact]
    public void SharpCorner_BlagKut_NemaOverridea()
    {
        // Gotovo ravno (unutarnji kut ≈ 174° > 90°) → nije oštro.
        var m1 = Cut(Line(0, 0, 50, 0));
        var m2 = Cut(Line(50, 0, 100, 5));
        var rules = new[] { Sharp(90, 0.8) };

        var result = PathRuleProcessor.Apply(Program(m1, m2), rules);

        result.Sequences[0].Moves[0].FeedRate.ShouldBe(Feed);
        result.Sequences[0].Moves[1].FeedRate.ShouldBe(Feed);
    }

    [Fact]
    public void SharpCorner_JedanCutBezSusjeda_NemaOverridea()
    {
        var result = PathRuleProcessor.Apply(Program(Cut(Line(0, 0, 50, 0))), new[] { Sharp(90, 0.8) });
        FirstMove(result).FeedRate.ShouldBe(Feed);
    }
}
