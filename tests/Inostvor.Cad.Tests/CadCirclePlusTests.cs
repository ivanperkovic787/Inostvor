using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

public sealed class CadCirclePlusTests
{
    [Fact]
    public void Axes_AreFourLinesOnAxisLayer()
    {
        var axes = CadCirclePlus.Axes("AXIS", new CadPoint(10, 20), 5, 3, 0).ShouldNotBeNull();

        axes.Count.ShouldBe(4);
        axes.ShouldAllBe(l => l.Layer == "AXIS");
    }

    [Fact]
    public void Axes_ReachRadiusPlusOvershoot()
    {
        var axes = CadCirclePlus.Axes("AXIS", new CadPoint(10, 20), 5, 3, 0).ShouldNotBeNull();

        axes[0].End.X.ShouldBe(18, 1e-9);
        axes[1].End.Y.ShouldBe(28, 1e-9);
        axes[2].End.X.ShouldBe(2, 1e-9);
        axes[3].End.Y.ShouldBe(12, 1e-9);
    }

    [Fact]
    public void Axes_CenterGapLeavesHalfGapOnEachSide()
    {
        var axes = CadCirclePlus.Axes("AXIS", new CadPoint(0, 0), 5, 3, 4).ShouldNotBeNull();

        axes[0].Start.X.ShouldBe(2, 1e-9);
        axes[1].Start.Y.ShouldBe(2, 1e-9);
        axes[2].Start.X.ShouldBe(-2, 1e-9);
        axes[3].Start.Y.ShouldBe(-2, 1e-9);
    }

    [Theory]
    [InlineData(0.0, 3.0, 0.0)]
    [InlineData(-1.0, 3.0, 0.0)]
    [InlineData(5.0, -1.0, 0.0)]
    [InlineData(5.0, 3.0, -1.0)]
    [InlineData(5.0, 0.0, 20.0)]
    [InlineData(double.NaN, 3.0, 0.0)]
    public void Axes_InvalidInput_ReturnsNull(double radius, double overshoot, double gap)
        => CadCirclePlus.Axes("AXIS", new CadPoint(0, 0), radius, overshoot, gap).ShouldBeNull();

    [Fact]
    public void Overshoot_Percent_IsRelativeToDiameter()
    {
        var s = new CadCirclePlusSettings(Overshoot: 10, OvershootIsPercent: true);

        CadCirclePlus.OvershootFor(s, 5).ShouldBe(1.0, 1e-9); // 10 % od promjera 10
        CadCirclePlus.OvershootFor(s with { OvershootIsPercent = false }, 5).ShouldBe(10.0, 1e-9);
    }

    [Fact]
    public void Tangent_PolylineSegmentAt_ReturnsNearestSide()
    {
        var rect = new CadPolyline(0, "0", [new CadVertex(0, 0, 0), new CadVertex(10, 0, 0), new CadVertex(10, 5, 0), new CadVertex(0, 5, 0)], true);

        var right = CadTangent.PolylineSegmentAt(rect, new CadPoint(10.2, 2.5)).ShouldBeOfType<CadLine>();
        right.Start.X.ShouldBe(10, 1e-9);
        right.End.X.ShouldBe(10, 1e-9);

        var closing = CadTangent.PolylineSegmentAt(rect, new CadPoint(-0.2, 2.5)).ShouldBeOfType<CadLine>();
        closing.Start.X.ShouldBe(0, 1e-9);
        closing.End.X.ShouldBe(0, 1e-9);
    }

    [Fact]
    public void Tangent_CircleOnRectangleSideAndLine_Exists()
    {
        var rect = new CadPolyline(0, "0", [new CadVertex(0, 0, 0), new CadVertex(10, 0, 0), new CadVertex(10, 5, 0), new CadVertex(0, 5, 0)], true);
        var side = CadTangent.PolylineSegmentAt(rect, new CadPoint(10, 2.5)).ShouldNotBeNull();
        var line = new CadLine(0, "0", new CadPoint(0, 20), new CadPoint(10, 20));

        CadTangent.CircleCenter(side, new CadPoint(10, 2.5), line, new CadPoint(5, 20), 3).ShouldNotBeNull();
    }

    [Fact]
    public void Defaults_AreOvershootThreeAndNoGap()
    {
        var s = new CadCirclePlusSettings();

        s.Definition.ShouldBe(CadCircleDefinition.CenterRadius);
        s.Overshoot.ShouldBe(3.0);
        s.CenterGap.ShouldBe(0.0);
    }
}
