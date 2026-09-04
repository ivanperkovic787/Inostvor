using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// ADR-045 A-8.3.8: dijagnostika „koliko je kontura pogodilo svako pravilo".
///
/// INVARIJANTA (zaključana): za SVAKO deklarirano <see cref="ConditionRuleDef"/> u
/// <c>program.Technology.PathRules.Rules</c> postoji TOČNO JEDAN <see cref="PathRuleUsage"/>, a
/// <see cref="PathRuleUsage.ContourCount"/> je broj RAZLIČITIH <c>SourceContourId</c> čiji barem jedan potez
/// nosi tu istu definiciju. Redoslijed = deklarirani redoslijed pravila.
///
/// Time su pokriveni: nula pogodaka, više poteza iste konture, više pravila na istoj konturi, redoslijed.
/// Ne evaluira geometriju — čita tagove koje je motor već ostavio (A-8.3.7 <c>PathRuleTag.Definition</c>).
/// </summary>
public sealed class PathRuleUsageTests
{
    private static ConditionRuleDef Rule(double maxSize, double feed = 0.6)
        => new() { Kind = ContourKind.Hole, MaxSize = maxSize, FeedFactor = feed };

    private static CutMove Cut(ConditionRuleDef? rule)
        => new(new LineSeg(new Point2(0, 0), new Point2(10, 0)), MoveKind.Cut, 1000.0)
        {
            Rule = rule is null ? null : new PathRuleTag(PathRuleKind.SmallHole, 0, rule.FeedFactor, null) { Definition = rule },
        };

    private static ToolpathProgram Program(PathRuleSet rules, params CutSequence[] sequences)
        => new(sequences, [], TechnologySettings.Default with { PathRules = rules },
            new ToolpathStatistics(0, 0, 0, 0, 0, 0));

    private static CutSequence Seq(int contourId, params CutMove[] moves)
        => new(contourId, new Point2(0, 0), moves);

    private static PathRuleSet Set(params ConditionRuleDef[] rules) => new() { Name = "R", Rules = rules };

    // ---- Invarijanta: jedan zapis po deklariranom pravilu ----

    [Fact]
    public void SvakoDeklariranoPravilo_ImaTocnoJedanZapis()
    {
        var a = Rule(20);
        var b = Rule(10);
        var program = Program(Set(a, b), Seq(1, Cut(a)));

        var usage = PathRuleUsage.From(program);

        usage.Count.ShouldBe(2);
        usage.Select(u => u.Rule).ShouldBe([a, b]); // deklarirani redoslijed
    }

    [Fact]
    public void PraviloBezPogodaka_ImaNulu_INijeIzostavljeno()
    {
        var pogađa = Rule(20);
        var nePogađa = Rule(10);
        var program = Program(Set(pogađa, nePogađa), Seq(1, Cut(pogađa)));

        var usage = PathRuleUsage.From(program);

        usage[0].ContourCount.ShouldBe(1);
        usage[1].ContourCount.ShouldBe(0);
        usage[1].HasMatches.ShouldBeFalse();
    }

    // ---- Broji se po KONTURAMA, ne po potezima ----

    [Fact]
    public void ViseTezaIsteKonture_BrojiSeJednom()
    {
        var rule = Rule(20);
        var program = Program(Set(rule), Seq(1, Cut(rule), Cut(rule), Cut(rule)));

        PathRuleUsage.From(program).ShouldHaveSingleItem().ContourCount.ShouldBe(1);
    }

    [Fact]
    public void ViseKontura_BrojiSeSvaka()
    {
        var rule = Rule(20);
        var program = Program(Set(rule), Seq(1, Cut(rule)), Seq(2, Cut(rule)), Seq(3, Cut(rule)));

        PathRuleUsage.From(program).ShouldHaveSingleItem().ContourCount.ShouldBe(3);
    }

    [Fact]
    public void IstaKonturaUViseSekvenci_BrojiSeJednom()
    {
        // Ista kontura može dati više sekvenci (npr. prekid) — identitet je SourceContourId, ne sekvenca.
        var rule = Rule(20);
        var program = Program(Set(rule), Seq(7, Cut(rule)), Seq(7, Cut(rule)));

        PathRuleUsage.From(program).ShouldHaveSingleItem().ContourCount.ShouldBe(1);
    }

    // ---- Više pravila na istoj konturi ----

    [Fact]
    public void DvaPravilaNaIstojKonturi_BrojeSeSvako()
    {
        var a = Rule(20);
        var b = Rule(30, 0.8);
        var program = Program(Set(a, b), Seq(1, Cut(a), Cut(b)));

        var usage = PathRuleUsage.From(program);

        usage[0].ContourCount.ShouldBe(1);
        usage[1].ContourCount.ShouldBe(1);
    }

    // ---- Rubni slučajevi ----

    [Fact]
    public void BezPravilaUTehnologiji_PraznaLista()
        => PathRuleUsage.From(Program(PathRuleSet.Empty, Seq(1, Cut(null)))).ShouldBeEmpty();

    [Fact]
    public void PoteziBezTaga_NeBrojeSe()
    {
        var rule = Rule(20);
        var program = Program(Set(rule), Seq(1, Cut(null), Cut(null)));

        PathRuleUsage.From(program).ShouldHaveSingleItem().ContourCount.ShouldBe(0);
    }

    /// <summary>Legacy tag (bez <c>Definition</c>) ne može se pripisati pravilu — ne smije se pogrešno brojati.</summary>
    [Fact]
    public void LegacyTagBezDefinicije_NeBrojiSe()
    {
        var rule = Rule(20);
        var legacyMove = new CutMove(new LineSeg(new Point2(0, 0), new Point2(5, 0)), MoveKind.Cut, 1000.0)
        {
            Rule = new PathRuleTag(PathRuleKind.SmallHole, 20, 0.6, null), // bez Definition
        };
        var program = Program(Set(rule), Seq(1, legacyMove));

        PathRuleUsage.From(program).ShouldHaveSingleItem().ContourCount.ShouldBe(0);
    }

    /// <summary>Dva IDENTIČNA pravila u rulesetu: oba dobiju zapis, oba isti broj (value-equality).</summary>
    [Fact]
    public void DuplikatPravila_ObaDobivajuZapis()
    {
        var rule = Rule(20);
        var program = Program(Set(rule, rule), Seq(1, Cut(rule)));

        var usage = PathRuleUsage.From(program);

        usage.Count.ShouldBe(2);
        usage.ShouldAllBe(u => u.ContourCount == 1);
    }

    [Fact]
    public void From_Null_BacaArgumentNull()
        => Should.Throw<ArgumentNullException>(() => PathRuleUsage.From(null!));
}
