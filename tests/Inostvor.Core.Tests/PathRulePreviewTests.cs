using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// ADR-040 A-6: aditivni <see cref="PathRuleTag"/> na <see cref="CutMove"/> + izvod legende
/// (<see cref="PathRuleLegend"/>). Legenda se izvodi iz STVARNO pogođenih poteza i deduplicira po
/// vrijednosti taga (Kind + Threshold + Factor + RuleSetName). PipelineVersion bumpan (5→6).
/// </summary>
public sealed class PathRulePreviewTests
{
    private static CutMove Cut(double x2, PathRuleTag? tag = null)
        => new(new LineSeg(new Point2(0, 0), new Point2(x2, 0)), MoveKind.Cut, 1000.0) { Rule = tag };

    private static ToolpathProgram Program(params CutMove[] moves)
        => new([new CutSequence(1, new Point2(0, 0), moves)], [],
            TechnologySettings.Default, new ToolpathStatistics(0, 0, 0, 0, 0, 0));

    [Fact]
    public void CutMove_Rule_DefaultNull_AditivnoNeDiraOstalo()
    {
        var move = new CutMove(new LineSeg(new Point2(0, 0), new Point2(5, 0)), MoveKind.Cut, 1000.0);
        move.Rule.ShouldBeNull();

        var tagged = move with { Rule = new PathRuleTag(PathRuleKind.SmallCircle, 30, 0.6, "R") };
        tagged.Rule.ShouldNotBeNull();
        tagged.Geometry.ShouldBeSameAs(move.Geometry); // aditivno — geometrija ista referenca
        tagged.FeedRate.ShouldBe(move.FeedRate);
    }

    [Fact]
    public void Legenda_DedupiraIstiTag_JednaStavka()
    {
        var tag = new PathRuleTag(PathRuleKind.SmallCircle, 30, 0.6, "Fini");
        var legend = PathRuleLegend.From(Program(Cut(5, tag), Cut(6, tag), Cut(7, tag)));

        legend.Count.ShouldBe(1);
        legend[0].ShouldBe(tag);
    }

    [Fact]
    public void Legenda_RazlicitiTagovi_ViseStavki_RedoslijedPrvogPojavljivanja()
    {
        var small = new PathRuleTag(PathRuleKind.SmallCircle, 30, 0.6, "Fini");
        var sharp = new PathRuleTag(PathRuleKind.SharpCorner, 90, 0.8, "Fini");

        var legend = PathRuleLegend.From(Program(Cut(5, small), Cut(6, sharp), Cut(7, small)));

        legend.Count.ShouldBe(2);
        legend[0].ShouldBe(small);
        legend[1].ShouldBe(sharp);
    }

    [Fact]
    public void Legenda_BezTagova_Prazna()
        => PathRuleLegend.From(Program(Cut(5), Cut(6))).ShouldBeEmpty();

    /// <summary>
    /// Brava na verziju cjevovoda. Bump je uvijek SVJESNA odluka, pa test mora pasti kad se dogodi — i onda ga
    /// se ažurira zajedno s razlogom, umjesto da tiho prati konstantu.
    ///
    /// v9 → v10 (nalaz 7.4): u Single Partu bez lima nula DIJELA postala je nula PROGRAMA — placement više ne
    /// normalizira dio po bounding boxu. Mijenja koordinate G-koda, dakle stari cachevi se moraju odbaciti.
    ///
    /// v10 → v11 (T2): <c>CutSequence</c> nosi vlastiti <c>PierceTime</c>. G-kod je NEPROMIJENJEN, ali sekvenca
    /// spremljena u v10 to polje nema — deserijalizacija bi joj dala default umjesto stvarne tehnologije, pa bi
    /// simulacija i planiranje pauza tiho računali krivo vrijeme. Bump je jedini način da takav zapis ne uđe.
    /// </summary>
    [Fact]
    public void PipelineVersion_JeJedanaest()
        => CacheKey.PipelineVersion.ShouldBe(11);
}
