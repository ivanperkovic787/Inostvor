using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

public class CadGeometryTests
{
    private const double Eps = 1e-9;

    [Fact]
    public void Line_Bounds_ISegmentUdaljenost()
    {
        var line = new CadLine(1, "0", new CadPoint(10, 5), new CadPoint(0, 0));
        line.Bounds.ShouldBe(new CadBounds(0, 0, 10, 5));
        line.DistanceTo(new CadPoint(5, 2.5)).ShouldBe(0, Eps);
        line.DistanceTo(new CadPoint(-3, -4)).ShouldBe(5, Eps); // do krajnje točke
    }

    [Fact]
    public void Circle_Bounds_Udaljenost()
    {
        var c = new CadCircle(1, "0", new CadPoint(2, 3), 4);
        c.Bounds.ShouldBe(new CadBounds(-2, -1, 6, 7));
        c.DistanceTo(new CadPoint(2, 3)).ShouldBe(4, Eps);
        c.DistanceTo(new CadPoint(6, 3)).ShouldBe(0, Eps);
    }

    [Fact]
    public void Arc_Prvi_Kvadrant_Okvir()
    {
        var a = new CadArc(1, "0", new CadPoint(0, 0), 10, 0, 90);
        var b = a.Bounds;
        b.MinX.ShouldBe(0, Eps);
        b.MinY.ShouldBe(0, Eps);
        b.MaxX.ShouldBe(10, Eps);
        b.MaxY.ShouldBe(10, Eps);
    }

    [Fact]
    public void Arc_PrelaziNulu_Okvir_ObuhvacaKut0()
    {
        var a = new CadArc(1, "0", new CadPoint(0, 0), 10, 270, 90); // 270 -> 360 -> 90, preko kuta 0
        a.Bounds.MaxX.ShouldBe(10, Eps);
        a.Bounds.MinX.ShouldBe(0, 1e-9);
        a.Bounds.MinY.ShouldBe(-10, Eps);
        a.Bounds.MaxY.ShouldBe(10, Eps);
        a.DistanceTo(new CadPoint(12, 0)).ShouldBe(2, Eps);
        a.DistanceTo(new CadPoint(-12, 0)).ShouldBeGreaterThan(10); // izvan raspona: do krajnjih točaka
    }

    [Fact]
    public void Polyline_Bulge_Poluluk_Okvir()
    {
        // (0,0)->(2,0), bulge 1 = CCW poluluk ispod tetive
        var p = new CadPolyline(1, "0", [new CadVertex(0, 0, 1), new CadVertex(2, 0, 0)], false);
        var b = p.Bounds;
        b.MinX.ShouldBe(0, Eps);
        b.MaxX.ShouldBe(2, Eps);
        b.MinY.ShouldBe(-1, Eps);
        b.MaxY.ShouldBe(0, Eps);
        p.DistanceTo(new CadPoint(1, -1)).ShouldBe(0, Eps);
    }

    [Fact]
    public void Polyline_NegativanBulge_LukIznadTetive()
    {
        var p = new CadPolyline(1, "0", [new CadVertex(0, 0, -1), new CadVertex(2, 0, 0)], false);
        p.Bounds.MaxY.ShouldBe(1, Eps);
        p.Bounds.MinY.ShouldBe(0, Eps);
        p.DistanceTo(new CadPoint(1, 1)).ShouldBe(0, Eps);
    }

    [Fact]
    public void Polyline_Zatvorena_ImaZavrsniSegment()
    {
        var p = new CadPolyline(1, "0", [new CadVertex(0, 0, 0), new CadVertex(10, 0, 0), new CadVertex(10, 10, 0)], true);
        p.DistanceTo(new CadPoint(5, 5)).ShouldBe(0, Eps); // dijagonala (10,10)->(0,0)
    }
}
