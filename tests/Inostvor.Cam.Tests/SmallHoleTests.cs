using System;
using System.Collections.Generic;
using System.Linq;
using Inostvor.Cam.Rules;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Cam.Tests;

/// <summary>
/// ADR-040 A-7.2: <see cref="SmallHoleRule"/> koristi POSTOJEĆU klasifikaciju konture (<see cref="ContourClass"/>
/// adapter nad <see cref="Contour"/>). Okida SAMO na maloj RUPI; ne na velikoj rupi, vanjskoj ni otvorenoj;
/// bez konturnog konteksta ne okida (backward-compat); MIN se slaže s ostalim pravilima.
/// </summary>
public sealed class SmallHoleTests
{
    private const double Feed = 1000.0;
    private const int ContourId = 7;

    private static CutMove Cut(ISegment g) => new(g, MoveKind.Cut, Feed);

    private static ToolpathProgram Program(ISegment g)
        => new([new CutSequence(ContourId, g.StartPoint, [Cut(g)])], [],
            TechnologySettings.Default, new ToolpathStatistics(0, 0, 0, 0, 0, 0));

    private static Dictionary<int, ContourClass> Classes(ContourKind kind, double minBound)
        => new() { [ContourId] = new ContourClass(kind, minBound, 100.0) };

    private static ResolvedPathRule Hole(double size, double factor)
        => new(new SmallHoleRule(size, factor), new PathRuleTag(PathRuleKind.SmallHole, size, factor, null));

    private static ResolvedPathRule Small(double dia, double factor)
        => new(new SmallCircleRule(dia, factor), new PathRuleTag(PathRuleKind.SmallCircle, dia, factor, null));

    private static CutMove First(ToolpathProgram p) => p.Sequences[0].Moves[0];

    // ---- ContourClass adapter (nad postojećim Contour) ----

    [Fact]
    public void ContourClass_From_CitaKindMinBoundLength_IzPostojeceConture()
    {
        ISegment[] rect =
        [
            new LineSeg(new Point2(0, 0), new Point2(12, 0)),
            new LineSeg(new Point2(12, 0), new Point2(12, 8)),
            new LineSeg(new Point2(12, 8), new Point2(0, 8)),
            new LineSeg(new Point2(0, 8), new Point2(0, 0)),
        ];
        var contour = new Contour(1, new Polyline2(rect), "0", ContourKind.Hole, false);

        var cc = ContourClass.From(contour);

        cc.Kind.ShouldBe(ContourKind.Hole);
        cc.MinSize.ShouldBe(8.0, 1e-9);        // min(12, 8)
        cc.MaxSize.ShouldBe(12.0, 1e-9);       // max(12, 8)
        cc.LengthMm.ShouldBe(40.0, 1e-9);       // opseg
    }

    // ---- SmallHoleRule preko procesora ----

    [Fact]
    public void MaliOtvor_Okida_UsporiCijeliPotez_ITagira()
    {
        var prog = Program(new LineSeg(new Point2(0, 0), new Point2(20, 0)));
        var result = PathRuleProcessor.Apply(prog, [Hole(20, 0.6)], Classes(ContourKind.Hole, 12.0));

        First(result).FeedRate.ShouldBe(600.0, 1e-9);
        First(result).Rule.ShouldNotBeNull().Kind.ShouldBe(PathRuleKind.SmallHole);
    }

    [Fact]
    public void VelikiOtvor_NeOkida()
    {
        var prog = Program(new LineSeg(new Point2(0, 0), new Point2(20, 0)));
        var result = PathRuleProcessor.Apply(prog, [Hole(20, 0.6)], Classes(ContourKind.Hole, 40.0)); // 40 > 20

        First(result).FeedRate.ShouldBe(Feed);
        First(result).Rule.ShouldBeNull();
    }

    [Theory]
    [InlineData(ContourKind.Outer)]
    [InlineData(ContourKind.Open)]
    [InlineData(ContourKind.Unclassified)]
    public void NijeRupa_NeOkida(ContourKind kind)
    {
        var prog = Program(new LineSeg(new Point2(0, 0), new Point2(20, 0)));
        var result = PathRuleProcessor.Apply(prog, [Hole(20, 0.6)], Classes(kind, 12.0));

        First(result).FeedRate.ShouldBe(Feed);
        First(result).Rule.ShouldBeNull();
    }

    [Fact]
    public void BezKonturnogKonteksta_NeOkida_BackwardCompat()
    {
        // 2-arg Apply (bez mape) → ContourClass.Unknown → konturno pravilo ne okida (postojeći pozivatelji).
        var prog = Program(new LineSeg(new Point2(0, 0), new Point2(20, 0)));
        var result = PathRuleProcessor.Apply(prog, [Hole(20, 0.6)]);

        First(result).FeedRate.ShouldBe(Feed);
        First(result).Rule.ShouldBeNull();
    }

    [Fact]
    public void Min_SmallCircleISmallHole_NaIstojMalojRupi()
    {
        // Mali krug (r=6 → d=12) koji je ujedno RUPA: SmallCircle 0.8 + SmallHole 0.6 → MIN 0.6.
        var prog = Program(new ArcSeg(new Point2(0, 0), 6.0, 0.0, 2.0 * Math.PI));
        var result = PathRuleProcessor.Apply(prog, [Small(20, 0.8), Hole(20, 0.6)], Classes(ContourKind.Hole, 12.0));

        First(result).FeedRate.ShouldBe(600.0, 1e-9);
        First(result).Rule.ShouldNotBeNull().FeedFactor.ShouldBe(0.6, 1e-9); // pobjednik MIN je SmallHole
    }
}
