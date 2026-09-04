using System.Linq;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// ADR-045 A-8.3.8 (M2): legenda postaje odgovor na „što se dogodilo s mojim pravilima na ovom dijelu",
/// a ne samo „što je obojano". Pravila bez pogodaka su VIDLJIVA (UI ih sivi preko <c>HasMatches</c>) i ostaju u
/// deklariranom redoslijedu. Bez simbola upozorenja — nula pogodaka je legitimno stanje, ne greška.
/// Opis pravila i dalje dolazi iz jednog doma (<see cref="ConditionRuleText"/>).
/// </summary>
public sealed class PathRuleUsageTextTests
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

    private static CutSequence Seq(int id, params CutMove[] moves) => new(id, new Point2(0, 0), moves);

    private static PathRuleSet Set(params ConditionRuleDef[] rules) => new() { Name = "R", Rules = rules };

    [Fact]
    public void PogodenoPravilo_PokazujeOpisIBroj()
    {
        var rule = Rule(20);
        var program = Program(Set(rule), Seq(1, Cut(rule)), Seq(2, Cut(rule)), Seq(3, Cut(rule)));

        var item = PathRuleLegendText.BuildUsage(program).ShouldHaveSingleItem();

        item.HasMatches.ShouldBeTrue();
        item.Text.ShouldStartWith(ConditionRuleText.Describe(rule));
        item.Text.ShouldEndWith("pogađa 3 konture");
    }

    [Fact]
    public void PraviloBezPogodaka_JeVidljivo_IOznaceno()
    {
        var rule = Rule(10);
        var program = Program(Set(rule), Seq(1, Cut(null)));

        var item = PathRuleLegendText.BuildUsage(program).ShouldHaveSingleItem();

        item.HasMatches.ShouldBeFalse(); // UI ovo prikazuje SIVO — razlika je boja, ne simbol
        item.Text.ShouldEndWith("ne pogađa nijednu konturu");
    }

    /// <summary>Nula pogodaka nije greška — u tekstu NE smije biti simbola upozorenja.</summary>
    [Fact]
    public void PraviloBezPogodaka_NemaSimbolUpozorenja()
    {
        var rule = Rule(10);
        var item = PathRuleLegendText.BuildUsage(Program(Set(rule), Seq(1, Cut(null)))).ShouldHaveSingleItem();

        item.Text.ShouldNotContain("⚠");
    }

    /// <summary>Zašto ovo uopće postoji: stara legenda nulu NE MOŽE prikazati (nema taga → nema stavke).</summary>
    [Fact]
    public void StaraLegenda_NuluNePrikazuje_NovaPrikazuje()
    {
        var rule = Rule(10);
        var program = Program(Set(rule), Seq(1, Cut(null)));

        PathRuleLegendText.Build(program).ShouldBeEmpty();
        PathRuleLegendText.BuildUsage(program).Count.ShouldBe(1);
    }

    [Fact]
    public void Redoslijed_PratiDeklariranaPravila()
    {
        var prvo = Rule(20);
        var drugo = Rule(10);
        var program = Program(Set(prvo, drugo), Seq(1, Cut(drugo))); // pogodilo je DRUGO

        var items = PathRuleLegendText.BuildUsage(program);

        items.Count.ShouldBe(2);
        items[0].HasMatches.ShouldBeFalse(); // prvo deklarirano, bez pogodaka
        items[1].HasMatches.ShouldBeTrue();  // drugo deklarirano, pogodilo
    }

    // ---- Hrvatska sklonidba uz broj ----

    [Theory]
    [InlineData(1, "pogađa 1 konturu")]
    [InlineData(2, "pogađa 2 konture")]
    [InlineData(4, "pogađa 4 konture")]
    [InlineData(5, "pogađa 5 kontura")]
    [InlineData(11, "pogađa 11 kontura")]
    [InlineData(12, "pogađa 12 kontura")]
    [InlineData(21, "pogađa 21 konturu")]
    [InlineData(23, "pogađa 23 konture")]
    [InlineData(25, "pogađa 25 kontura")]
    public void BrojKontura_SeSklanja(int count, string expectedEnding)
    {
        var rule = Rule(20);
        var sequences = Enumerable.Range(1, count).Select(i => Seq(i, Cut(rule))).ToArray();

        PathRuleLegendText.BuildUsage(Program(Set(rule), sequences))
            .ShouldHaveSingleItem()
            .Text.ShouldEndWith(expectedEnding);
    }

    // ---- Rubni slučajevi ----

    [Fact]
    public void BezProgramA_PraznaLista()
        => PathRuleLegendText.BuildUsage(null).ShouldBeEmpty();

    [Fact]
    public void BezPravila_PraznaLista()
        => PathRuleLegendText.BuildUsage(Program(PathRuleSet.Empty, Seq(1, Cut(null)))).ShouldBeEmpty();
}
