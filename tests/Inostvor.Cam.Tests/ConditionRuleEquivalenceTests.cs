using System;
using System.Collections.Generic;
using Inostvor.Cam.Rules;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Cam.Tests;

/// <summary>
/// ADR-045 A-8.1: DOKAZ da generički <see cref="ConditionRule"/> (WHEN→THEN) proizvodi ISTI toolpath kao stara
/// specifična pravila (SmallCircle/SharpCorner/Distance/scope) kroz isti motor (<see cref="PathRuleProcessor"/>).
/// Uspoređuje se feed + geometrija (tag je preview-only, ignorira se). Stari model se NE dira (paralelno).
/// </summary>
public sealed class ConditionRuleEquivalenceTests
{
    private const double Feed = 1000.0;

    private static CutMove Cut(ISegment g) => new(g, MoveKind.Cut, Feed);

    private static ToolpathProgram Program(int contourId, params CutMove[] moves)
        => new([new CutSequence(contourId, moves[0].Geometry.StartPoint, moves)], [],
            TechnologySettings.Default, new ToolpathStatistics(0, 0, 0, 0, 0, 0));

    private static ArcSeg Circle(double r) => new(new Point2(0, 0), r, 0.0, 2.0 * Math.PI);
    private static LineSeg Line(double x1, double y1, double x2, double y2) => new(new Point2(x1, y1), new Point2(x2, y2));

    // "Stari" put: konkretno pravilo + placeholder tag (sadržaj taga nebitan za usporedbu).
    private static ResolvedPathRule[] Old(params IPathRule[] rules)
    {
        var r = new ResolvedPathRule[rules.Length];
        for (var i = 0; i < rules.Length; i++)
        {
            r[i] = new ResolvedPathRule(rules[i], new PathRuleTag(PathRuleKind.SmallCircle, 0, 0, null));
        }

        return r;
    }

    private static IReadOnlyList<ResolvedPathRule> New(params ConditionRuleDef[] defs)
        => PathRuleFactory.ResolveConditions(defs);

    private static ToolpathProgram Run(ToolpathProgram p, IReadOnlyList<ResolvedPathRule> rules, Dictionary<int, ContourClass>? classes = null)
        => PathRuleProcessor.Apply(p, rules, classes);

    // Usporedi feed + geometriju (Kind/FeedRate/Start/End) po potezu; tag se ignorira.
    private static void AssertSameToolpath(ToolpathProgram a, ToolpathProgram b)
    {
        a.Sequences.Count.ShouldBe(b.Sequences.Count);
        for (var si = 0; si < a.Sequences.Count; si++)
        {
            var ma = a.Sequences[si].Moves;
            var mb = b.Sequences[si].Moves;
            mb.Count.ShouldBe(ma.Count);
            for (var mi = 0; mi < ma.Count; mi++)
            {
                mb[mi].Kind.ShouldBe(ma[mi].Kind);
                mb[mi].FeedRate.ShouldBe(ma[mi].FeedRate, 1e-9);
                mb[mi].Geometry.StartPoint.AlmostEquals(ma[mi].Geometry.StartPoint, 1e-9).ShouldBeTrue();
                mb[mi].Geometry.EndPoint.AlmostEquals(ma[mi].Geometry.EndPoint, 1e-9).ShouldBeTrue();
            }
        }
    }

    private static Contour HoleRect(double w, double h)
    {
        ISegment[] segs =
        [
            new LineSeg(new Point2(0, 0), new Point2(w, 0)),
            new LineSeg(new Point2(w, 0), new Point2(w, h)),
            new LineSeg(new Point2(w, h), new Point2(0, h)),
            new LineSeg(new Point2(0, h), new Point2(0, 0)),
        ];
        return new Contour(7, new Polyline2(segs), "0", ContourKind.Hole, false);
    }

    // ---- SmallCircle ----

    [Fact]
    public void SmallCircle_Ekvivalent()
    {
        var prog = Program(1, Cut(Circle(6.0))); // Ø12
        AssertSameToolpath(
            Run(prog, Old(new SmallCircleRule(20.0, 0.6))),
            Run(prog, New(new ConditionRuleDef { MaxArcDiameter = 20.0, FeedFactor = 0.6 })));
    }

    // ---- SharpCorner (whole-move) ----

    [Fact]
    public void SharpCorner_WholeMove_Ekvivalent()
    {
        var prog = Program(1, Cut(Line(0, 0, 50, 0)), Cut(Line(50, 0, 50, 50))); // 90° kut
        AssertSameToolpath(
            Run(prog, Old(new SharpCornerRule(100.0, 0.6))),
            Run(prog, New(new ConditionRuleDef { MaxCornerAngleDeg = 100.0, FeedFactor = 0.6 })));
    }

    // ---- SharpCorner distance-around-corner ----

    [Fact]
    public void SharpCornerDistance_Ekvivalent()
    {
        var prog = Program(1, Cut(Line(0, 0, 50, 0)), Cut(Line(50, 0, 50, 50)));
        AssertSameToolpath(
            Run(prog, Old(new SharpCornerDistanceRule(100.0, 10.0, 10.0, 0.6))),
            Run(prog, New(new ConditionRuleDef { MaxCornerAngleDeg = 100.0, DistanceBeforeMm = 10.0, DistanceAfterMm = 10.0, FeedFactor = 0.6 })));
    }

    // ---- SmallHole na KRUGU (min=max → ekvivalentno) ----

    [Fact]
    public void SmallHole_NaKrugu_Ekvivalent()
    {
        var prog = Program(7, Cut(Circle(6.0))); // hole Ø12; min=max=12
        var classes = new Dictionary<int, ContourClass> { [7] = ContourClass.From(new Contour(7, new Polyline2([Circle(6.0)]), "0", ContourKind.Hole, false)) };
        AssertSameToolpath(
            Run(prog, Old(new SmallHoleRule(20.0, 0.6)), classes),
            Run(prog, New(new ConditionRuleDef { Kind = ContourKind.Hole, MinSize = 20.0, FeedFactor = 0.6 }), classes));
    }

    // ---- Scope Hole (ScopedPathRule ↔ Kind=Hole uvjet) ----

    [Fact]
    public void ScopeHole_Ekvivalent_NaRupiINaVanjskoj()
    {
        var prog = Program(7, Cut(Circle(6.0)));
        var old = Old(new ScopedPathRule(new SmallCircleRule(20.0, 0.6), RuleScope.Hole));
        var neu = New(new ConditionRuleDef { Kind = ContourKind.Hole, MaxArcDiameter = 20.0, FeedFactor = 0.6 });

        foreach (var kind in new[] { ContourKind.Hole, ContourKind.Outer })
        {
            var classes = new Dictionary<int, ContourClass> { [7] = new(kind, 12.0, 0.0) { WidthMm = 12, HeightMm = 12 } };
            AssertSameToolpath(Run(prog, old, classes), Run(prog, neu, classes));
        }
    }

    // ---- MIN kombinacija ----

    [Fact]
    public void Min_DvaPravila_Ekvivalent()
    {
        var prog = Program(1, Cut(Circle(6.0)));
        AssertSameToolpath(
            Run(prog, Old(new SmallCircleRule(20.0, 0.9), new SmallCircleRule(20.0, 0.6))),
            Run(prog, New(
                new ConditionRuleDef { MaxArcDiameter = 20.0, FeedFactor = 0.9 },
                new ConditionRuleDef { MaxArcDiameter = 20.0, FeedFactor = 0.6 })));
    }

    // ---- SmallHole na PRAVOKUTNOJ rupi → EKVIVALENTNO preko MinSize (odluka (b), min-semantika očuvana) ----

    [Fact]
    public void SmallHole_NaPravokutnoj_Ekvivalent_PrekoMinSize()
    {
        // Pravokutna rupa 30×10: stari SmallHole gleda MIN(=10)≤20 → okida; novi {Kind=Hole, MinSize≤20} isto → OKIDA.
        // Ovo je REGRESIJA koja jamči da nismo slučajno vratili max-semantiku (v.  MinSize_MaxSize_SuRazliciteCinjenice).
        var prog = Program(7, Cut(Line(0, 0, 30, 0)));
        var classes = new Dictionary<int, ContourClass> { [7] = ContourClass.From(HoleRect(30.0, 10.0)) };

        AssertSameToolpath(
            Run(prog, Old(new SmallHoleRule(20.0, 0.6)), classes),
            Run(prog, New(new ConditionRuleDef { Kind = ContourKind.Hole, MinSize = 20.0, FeedFactor = 0.6 }), classes));
    }

    // ---- MinSize i MaxSize su RAZLIČITE činjenice (30×10: min=10, max=30) ----

    [Fact]
    public void MinSize_MaxSize_SuRazliciteCinjenice()
    {
        var prog = Program(7, Cut(Line(0, 0, 30, 0)));
        var classes = new Dictionary<int, ContourClass> { [7] = ContourClass.From(HoleRect(30.0, 10.0)) };

        // MinSize ≤ 20 → 10 ≤ 20 → OKIDA.
        Run(prog, New(new ConditionRuleDef { Kind = ContourKind.Hole, MinSize = 20.0, FeedFactor = 0.6 }), classes)
            .Sequences[0].Moves[0].FeedRate.ShouldBe(600.0, 1e-9);

        // MaxSize ≤ 20 → 30 > 20 → NE okida (namjerno druga činjenica, ne „mali otvor" po min-dimenziji).
        Run(prog, New(new ConditionRuleDef { Kind = ContourKind.Hole, MaxSize = 20.0, FeedFactor = 0.6 }), classes)
            .Sequences[0].Moves[0].FeedRate.ShouldBe(Feed);
    }
}
