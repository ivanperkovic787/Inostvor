using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// ADR-040 A-6: presentacijska formatacija Path Rules legende (Croatian) + izvod iz programa.
/// Dedup po vrijednosti taga → dva ista pravila = jedna stavka.
/// </summary>
public sealed class PathRuleLegendTextTests
{
    private static CutMove Cut(double x2, PathRuleTag? tag)
        => new(new LineSeg(new Point2(0, 0), new Point2(x2, 0)), MoveKind.Cut, 1000.0) { Rule = tag };

    private static ToolpathProgram Program(params CutMove[] moves)
        => new([new CutSequence(1, new Point2(0, 0), moves)], [],
            TechnologySettings.Default, new ToolpathStatistics(0, 0, 0, 0, 0, 0));

    [Fact]
    public void Format_MaliKrug_SNazivom()
        => PathRuleLegendText.Format(new PathRuleTag(PathRuleKind.SmallCircle, 5, 0.6, "Fini"))
            .ShouldBe("Fini · Mali krug ≤ 5 mm · 60 %");

    [Fact]
    public void Format_OstarKut_BezNaziva()
        => PathRuleLegendText.Format(new PathRuleTag(PathRuleKind.SharpCorner, 45, 0.8, null))
            .ShouldBe("Oštar kut ≤ 45° · 80 %");

    [Fact]
    public void Build_Null_Prazno()
        => PathRuleLegendText.Build(null).ShouldBeEmpty();

    [Fact]
    public void Build_IstiTag_JednaStavka()
    {
        var tag = new PathRuleTag(PathRuleKind.SmallCircle, 5, 0.6, "Fini");

        var legend = PathRuleLegendText.Build(Program(Cut(1, tag), Cut(2, tag)));

        legend.Count.ShouldBe(1);
        legend[0].ShouldBe("Fini · Mali krug ≤ 5 mm · 60 %");
    }
}
