using System;
using System.Linq;
using Inostvor.Cam.Fitting;
using Inostvor.Cam.Generation;
using Inostvor.Cam.Offset;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;
using static Inostvor.Cam.Tests.CamTestHelpers;

namespace Inostvor.Cam.Tests;

/// <summary>
/// ADR-040 A-2/A-3: path-pravila su wire-ana u ToolpathGenerator.Generate (nakon cutOrder, prije statistike),
/// TOČNO JEDNOM. Izvor ruleseta je TEHNOLOGIJA (TechnologySettings.PathRules, A-3), razriješena PathRuleFactory-jem.
/// Prazan ruleset = identično ponašanje; aktivno pravilo → feed override SAMO na Cut; leadovi netaknuti;
/// Statistics iz POST-rules programa; cache-hit ne primjenjuje pravilo drugi put. Mali krug = rezni potezi su lukovi.
/// </summary>
public sealed class ToolpathGeneratorPathRulesTests
{
    private const double Feed = 1500.0;

    private static ToolpathGenerator Generator() => new(
        new KerfOffsetService(),
        new ArcFitter(),
        new OvercutService(),
        new CutOrderStrategyProvider([new DefaultCutOrderStrategy(), new NearestNeighborCutOrderStrategy()]));

    private static TechnologySettings Tech => TechnologySettings.Default with { FeedRate = Feed, KerfWidth = 2.0 };

    // Ruleset kroz tehnologiju (A-3): SmallCircle prag 100 hvata SVE rezne lukove kruga (d ≈ 22).
    // A-8.2b.3: storage je ConditionRuleDef → legacy defovi se konvertiraju JEDNIM autoritetom (FromLegacy).
    private static TechnologySettings TechWith(params PathRuleDef[] rules)
        => Tech with { PathRules = new PathRuleSet { Rules = [.. rules.Select(ConditionRuleDef.FromLegacy)] } };

    private static System.Collections.Generic.IReadOnlyList<Inostvor.Core.Model.Geometry.Contour> Circle()
        => Contours(("0", [FullCircle(50, 50, 10)]));

    private static double[] Feeds(ToolpathProgram p, MoveKind kind)
        => p.Sequences.SelectMany(s => s.Moves).Where(m => m.Kind == kind).Select(m => m.FeedRate).ToArray();

    [Fact]
    public void BezPravila_FeedNepromijenjen_KaoDosad()
    {
        var program = Generator().Generate(Circle(), Tech);

        Feeds(program, MoveKind.Cut).Length.ShouldBeGreaterThan(0);
        Feeds(program, MoveKind.Cut).ShouldAllBe(f => Math.Abs(f - Feed) < 1e-6);
    }

    [Fact]
    public void AktivnoPravilo_FeedOverrideSamoNaCut_LeadoviNetaknuti()
    {
        var tech = TechWith(new PathRuleDef(PathRuleKind.SmallCircle, 100, 0.5));

        var program = Generator().Generate(Circle(), tech);

        Feeds(program, MoveKind.Cut).Length.ShouldBeGreaterThan(0);
        Feeds(program, MoveKind.Cut).ShouldAllBe(f => Math.Abs(f - (Feed * 0.5)) < 1e-6);
        Feeds(program, MoveKind.LeadIn).ShouldAllBe(f => Math.Abs(f - Feed) < 1e-6);
        Feeds(program, MoveKind.LeadOut).ShouldAllBe(f => Math.Abs(f - Feed) < 1e-6);
    }

    [Fact]
    public void AktivnoPravilo_CutPotezi_DobivajuTag_LeadoviNe()
    {
        // A-6: efektivno pravilo ožigosa Cut poteze; leadovi ostaju bez taga; tag nosi Kind+Threshold+Factor+Name.
        var tech = Tech with { PathRules = new PathRuleSet { Name = "Fini", Rules = [ConditionRuleDef.FromLegacy(new PathRuleDef(PathRuleKind.SmallCircle, 100, 0.5))] } };

        var program = Generator().Generate(Circle(), tech);

        var cutTags = program.Sequences.SelectMany(s => s.Moves)
            .Where(m => m.Kind == MoveKind.Cut).Select(m => m.Rule).ToArray();
        cutTags.Length.ShouldBeGreaterThan(0);
        cutTags.ShouldAllBe(t => t != null);
        cutTags[0]!.Kind.ShouldBe(PathRuleKind.SmallCircle);
        cutTags[0]!.FeedFactor.ShouldBe(0.5, 1e-9);
        cutTags[0]!.RuleSetName.ShouldBe("Fini");

        program.Sequences.SelectMany(s => s.Moves)
            .Where(m => m.Kind is MoveKind.LeadIn or MoveKind.LeadOut)
            .ShouldAllBe(m => m.Rule == null);

        // Legenda: JEDNA stavka (svi Cut potezi imaju identičan tag → dedup).
        PathRuleLegend.From(program).Count.ShouldBe(1);
    }

    [Fact]
    public void BezPravila_NemaTagova_LegendaPrazna()
    {
        var program = Generator().Generate(Circle(), Tech);

        program.Sequences.SelectMany(s => s.Moves).ShouldAllBe(m => m.Rule == null);
        PathRuleLegend.From(program).ShouldBeEmpty();
    }

    [Fact]
    public void Statistics_NastajuIzPostRulesPrograma()
    {
        var noRule = Generator().Generate(Circle(), Tech);
        var withRule = Generator().Generate(Circle(), TechWith(new PathRuleDef(PathRuleKind.SmallCircle, 100, 0.5)));

        withRule.Statistics.CutTimeSeconds.ShouldBe(
            withRule.Sequences.SelectMany(s => s.Moves).Sum(m => m.Duration), 1e-6);
        withRule.Statistics.CutTimeSeconds.ShouldBeGreaterThan(noRule.Statistics.CutTimeSeconds);
    }

    [Fact]
    public void Geometrija_Nepromijenjena_SPravilom()
    {
        var noRule = Generator().Generate(Circle(), Tech);
        var withRule = Generator().Generate(Circle(), TechWith(new PathRuleDef(PathRuleKind.SmallCircle, 100, 0.5)));

        var g1 = noRule.Sequences.SelectMany(s => s.Moves).Where(m => m.Kind == MoveKind.Cut).Select(m => m.Geometry).ToArray();
        var g2 = withRule.Sequences.SelectMany(s => s.Moves).Where(m => m.Kind == MoveKind.Cut).Select(m => m.Geometry).ToArray();

        g2.Length.ShouldBe(g1.Length);
        for (var i = 0; i < g1.Length; i++)
        {
            g2[i].StartPoint.AlmostEquals(g1[i].StartPoint, 1e-9).ShouldBeTrue();
            g2[i].EndPoint.AlmostEquals(g1[i].EndPoint, 1e-9).ShouldBeTrue();
        }
    }

    [Fact]
    public void CacheHit_PraviloSePrimjenjujeTocnoJednom()
    {
        var program1 = Generator().Generate(Circle(), TechWith(new PathRuleDef(PathRuleKind.SmallCircle, 100, 0.5)));

        var cache = new InMemoryBaseToolpathCache();
        var key = new PartProcessingFingerprint("k");
        cache.Store(key, program1);
        cache.TryGet(key, out var program2).ShouldBeTrue();

        program2.ShouldBeSameAs(program1);
        Feeds(program2!, MoveKind.Cut).ShouldAllBe(f => Math.Abs(f - (Feed * 0.5)) < 1e-6);
    }
}
