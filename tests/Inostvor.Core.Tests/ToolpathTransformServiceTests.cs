using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// Transformacija toolpatha na placement (ADR-012): translacija/rotacija/mirror mijenjaju SAMO
/// geometriju; feed/MoveKind/statistika/duljine ostaju. Mirror invertira namotaj luka (CW↔CCW).
/// </summary>
public sealed class ToolpathTransformServiceTests
{
    private static readonly ToolpathStatistics Stats = new(100.0, 20.0, 8.0, 1.5, 0.6, 1);

    private static ToolpathProgram Program(params CutMove[] moves)
        => new([new CutSequence(1, new Point2(0.0, 0.0), moves)], [], TechnologySettings.Default, Stats);

    private static Placement At(double x, double y, double rotation = 0.0, MirrorMode mirror = MirrorMode.None)
        => new()
        {
            PartId = Guid.NewGuid(),
            SheetId = Guid.NewGuid(),
            Position = new Point2(x, y),
            RotationDegrees = rotation,
            Mirror = mirror,
        };

    private static CutMove Cut(Point2 a, Point2 b) => new(new LineSeg(a, b), MoveKind.Cut, 750.0);

    private static LineSeg Line(ToolpathProgram program) => (LineSeg)program.Sequences[0].Moves[0].Geometry;

    private static ToolpathProgram Transform(ToolpathProgram program, Placement placement)
        => new ToolpathTransformService().Transform(program, placement);

    [Fact]
    public void Translacija_PomicePierceIGeometriju()
    {
        var result = Transform(Program(Cut(new Point2(0.0, 0.0), new Point2(10.0, 0.0))), At(100.0, 50.0));

        result.Sequences[0].PiercePoint.X.ShouldBe(100.0);
        result.Sequences[0].PiercePoint.Y.ShouldBe(50.0);
        var line = Line(result);
        line.StartPoint.X.ShouldBe(100.0);
        line.EndPoint.X.ShouldBe(110.0);
        line.EndPoint.Y.ShouldBe(50.0);
    }

    [Theory]
    [InlineData(90.0, 0.0, 10.0)]
    [InlineData(180.0, -10.0, 0.0)]
    [InlineData(270.0, 0.0, -10.0)]
    public void Rotacije_PraviKut(double rotation, double endX, double endY)
    {
        var line = Line(Transform(Program(Cut(new Point2(0.0, 0.0), new Point2(10.0, 0.0))), At(0.0, 0.0, rotation)));

        line.EndPoint.X.ShouldBe(endX, 1e-9);
        line.EndPoint.Y.ShouldBe(endY, 1e-9);
    }

    [Fact]
    public void MirrorHorizontal_NegiraX()
    {
        var line = Line(Transform(Program(Cut(new Point2(0.0, 0.0), new Point2(10.0, 5.0))), At(0.0, 0.0, mirror: MirrorMode.Horizontal)));

        line.EndPoint.X.ShouldBe(-10.0);
        line.EndPoint.Y.ShouldBe(5.0);
    }

    [Fact]
    public void MirrorVertical_NegiraY()
    {
        var line = Line(Transform(Program(Cut(new Point2(0.0, 0.0), new Point2(10.0, 5.0))), At(0.0, 0.0, mirror: MirrorMode.Vertical)));

        line.EndPoint.X.ShouldBe(10.0);
        line.EndPoint.Y.ShouldBe(-5.0);
    }

    [Fact]
    public void MirrorIRotacija_Kombinacija()
    {
        // (10,0): mirror X → (-10,0), rot 90 → (0,-10).
        var line = Line(Transform(
            Program(Cut(new Point2(0.0, 0.0), new Point2(10.0, 0.0))),
            At(0.0, 0.0, rotation: 90.0, mirror: MirrorMode.Horizontal)));

        line.EndPoint.X.ShouldBe(0.0, 1e-9);
        line.EndPoint.Y.ShouldBe(-10.0, 1e-9);
    }

    [Fact]
    public void Mirror_InvertiraSmjerLuka()
    {
        var arc = new ArcSeg(new Point2(0.0, 0.0), 10.0, 0.0, Math.PI / 2.0); // CCW
        arc.IsCcw.ShouldBeTrue();

        var result = Transform(Program(new CutMove(arc, MoveKind.Cut, 750.0)), At(0.0, 0.0, mirror: MirrorMode.Horizontal));

        var arcOut = (ArcSeg)result.Sequences[0].Moves[0].Geometry;
        arcOut.IsCcw.ShouldBeFalse();     // mirror invertira namotaj
        arcOut.Radius.ShouldBe(10.0, 1e-9);
    }

    [Fact]
    public void RoundTrip_Cetiri90_VracaOriginal()
    {
        var svc = new ToolpathTransformService();
        var original = Program(Cut(new Point2(3.0, 1.0), new Point2(30.0, 10.0)));

        var p = original;
        for (var i = 0; i < 4; i++)
        {
            p = svc.Transform(p, At(0.0, 0.0, rotation: 90.0));
        }

        var l0 = Line(original);
        var l4 = Line(p);
        l4.StartPoint.X.ShouldBe(l0.StartPoint.X, 1e-6);
        l4.StartPoint.Y.ShouldBe(l0.StartPoint.Y, 1e-6);
        l4.EndPoint.X.ShouldBe(l0.EndPoint.X, 1e-6);
        l4.EndPoint.Y.ShouldBe(l0.EndPoint.Y, 1e-6);
    }

    [Fact]
    public void NeMijenja_StatistikuTehnologijuFeedKindDuljinu()
    {
        var program = Program(new CutMove(new LineSeg(new Point2(0.0, 0.0), new Point2(10.0, 0.0)), MoveKind.LeadIn, 750.0));

        var result = Transform(program, At(100.0, 50.0, rotation: 37.0, mirror: MirrorMode.Vertical));

        result.Statistics.ShouldBeSameAs(program.Statistics);   // agregat je posao kompozitora, ne transforma
        result.Technology.ShouldBeSameAs(program.Technology);
        var move = result.Sequences[0].Moves[0];
        move.Kind.ShouldBe(MoveKind.LeadIn);
        move.FeedRate.ShouldBe(750.0);
        move.Length.ShouldBe(10.0, 1e-9);                        // izometrija čuva duljinu
    }

    [Fact]
    public void CuvaPathRuleTag_KrozTransformaciju()
    {
        // ADR-040 A-6: transform je izometrija geometrije — aditivni PathRuleTag mora preživjeti (inače
        // Single Part preview crta PLACED putanju bez tagova → nema jantarnog naglaska ni legende).
        var tag = new PathRuleTag(PathRuleKind.SmallCircle, 30.0, 0.6, "Fini");
        var move = new CutMove(new LineSeg(new Point2(0.0, 0.0), new Point2(10.0, 0.0)), MoveKind.Cut, 750.0) { Rule = tag };

        var result = Transform(Program(move), At(100.0, 50.0, rotation: 37.0));

        result.Sequences[0].Moves[0].Rule.ShouldBe(tag);
    }

    [Fact]
    public void Transform_PomicaBrzePomake()
    {
        var program = new ToolpathProgram([], [new RapidMove(new Point2(0.0, 0.0), new Point2(5.0, 0.0))], TechnologySettings.Default, Stats);

        var result = Transform(program, At(100.0, 50.0));

        result.Rapids[0].From.X.ShouldBe(100.0);
        result.Rapids[0].To.X.ShouldBe(105.0);
    }
}
