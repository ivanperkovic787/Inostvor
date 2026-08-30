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
/// ADR-040 A-7.2b: <see cref="RuleScope"/> gejta postojeća pravila po vrsti konture (dekorator <see cref="ScopedPathRule"/>).
/// <see cref="RuleScope.All"/> = izvorno pravilo BEZ omota (identičan execution path); Hole/Outer/Open omotani.
/// </summary>
public sealed class ScopedRuleTests
{
    private const double Feed = 1000.0;
    private const int ContourId = 3;

    private static ToolpathProgram CircleProgram()
    {
        var arc = new ArcSeg(new Point2(0, 0), 6.0, 0.0, 2.0 * Math.PI); // d=12
        return new ToolpathProgram([new CutSequence(ContourId, arc.StartPoint, [new CutMove(arc, MoveKind.Cut, Feed)])],
            [], TechnologySettings.Default, new ToolpathStatistics(0, 0, 0, 0, 0, 0));
    }

    private static IReadOnlyList<ResolvedPathRule> SmallCircle(RuleScope scope)
        => PathRuleFactory.Resolve(new PathRuleSet
        {
            Rules = [new PathRuleDef(PathRuleKind.SmallCircle, 20.0, 0.6) { AppliesTo = scope }],
        });

    private static Dictionary<int, ContourClass> Classes(ContourKind kind)
        => new() { [ContourId] = new ContourClass(kind, 12.0, 40.0) };

    private static double Feeds(ToolpathProgram p) => p.Sequences[0].Moves[0].FeedRate;

    // ---- Matches ----

    [Theory]
    [InlineData(RuleScope.All, ContourKind.Outer, true)]
    [InlineData(RuleScope.All, ContourKind.Hole, true)]
    [InlineData(RuleScope.Hole, ContourKind.Hole, true)]
    [InlineData(RuleScope.Hole, ContourKind.Outer, false)]
    [InlineData(RuleScope.Outer, ContourKind.Outer, true)]
    [InlineData(RuleScope.Outer, ContourKind.Hole, false)]
    [InlineData(RuleScope.Open, ContourKind.Open, true)]
    [InlineData(RuleScope.Open, ContourKind.Hole, false)]
    public void Matches_PoVrstiKonture(RuleScope scope, ContourKind kind, bool expected)
        => ScopedPathRule.Matches(scope, kind).ShouldBe(expected);

    // ---- Factory: All bez omota, ostalo omotano ----

    [Fact]
    public void Factory_All_VracaIzvornoPravilo_BezOmota()
        => SmallCircle(RuleScope.All)[0].Rule.ShouldBeOfType<SmallCircleRule>();

    [Fact]
    public void Factory_Hole_OmotaDekoratorom()
        => SmallCircle(RuleScope.Hole)[0].Rule.ShouldBeOfType<ScopedPathRule>();

    // ---- Gating kroz procesor ----

    [Fact]
    public void ScopeHole_Okida_NaRupi_NeNaVanjskoj()
    {
        var onHole = PathRuleProcessor.Apply(CircleProgram(), SmallCircle(RuleScope.Hole), Classes(ContourKind.Hole));
        Feeds(onHole).ShouldBe(600.0, 1e-9); // rupa → okida

        var onOuter = PathRuleProcessor.Apply(CircleProgram(), SmallCircle(RuleScope.Hole), Classes(ContourKind.Outer));
        Feeds(onOuter).ShouldBe(Feed);        // vanjska → NE okida
    }

    [Fact]
    public void ScopeAll_BitIdentican_NeovisnoOVrstiKonture()
    {
        // All ignorira vrstu → isti feed na rupi i na vanjskoj (dosadašnje ponašanje, dekorator nije umiješan).
        Feeds(PathRuleProcessor.Apply(CircleProgram(), SmallCircle(RuleScope.All), Classes(ContourKind.Hole)))
            .ShouldBe(600.0, 1e-9);
        Feeds(PathRuleProcessor.Apply(CircleProgram(), SmallCircle(RuleScope.All), Classes(ContourKind.Outer)))
            .ShouldBe(600.0, 1e-9);
    }
}
