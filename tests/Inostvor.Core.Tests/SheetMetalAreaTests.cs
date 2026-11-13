using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>Neto površina metala i neto iskoristivost lima.</summary>
public sealed class SheetMetalAreaTests
{
    private static Contour Square(int id, double x, double y, double size, ContourKind kind)
    {
        var a = new Point2(x, y);
        var b = new Point2(x + size, y);
        var c = new Point2(x + size, y + size);
        var d = new Point2(x, y + size);
        return new Contour(id, new Polyline2([new LineSeg(a, b), new LineSeg(b, c), new LineSeg(c, d), new LineSeg(d, a)]), "0", kind, false);
    }

    private static Contour Circle(int id, double cx, double cy, double r, ContourKind kind)
        => new(id, new Polyline2([new ArcSeg(new Point2(cx, cy), r, 0.0, Math.Tau)]), "0", kind, false);

    [Fact]
    public void Net_area_subtracts_square_and_circular_holes()
    {
        var contours = new[]
        {
            Square(1, 0, 0, 100, ContourKind.Outer),
            Square(2, 10, 10, 20, ContourKind.Hole),
            Circle(3, 60, 60, 10, ContourKind.Hole),
        };

        SheetMetalArea.Net(contours).ShouldBe(10000.0 - 400.0 - (Math.PI * 100.0), 1e-6);
    }

    [Fact]
    public void Open_contours_are_ignored_and_utilization_is_clamped()
    {
        SheetMetalArea.Net([Square(1, 0, 0, 10, ContourKind.Open)]).ShouldBe(0.0);
        SheetMetalArea.Utilization(2500.0, 100.0, 100.0).ShouldBe(0.25, 1e-12);
        SheetMetalArea.Utilization(5.0, 0.0, 100.0).ShouldBe(0.0);
        SheetMetalArea.Utilization(99999.0, 10.0, 10.0).ShouldBe(1.0);
    }
}
