using System;
using Inostvor.Cam.Rules;
using Inostvor.Core.Model.Geometry;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Cam.Tests;

/// <summary>
/// ADR-040 A-7.2c: <see cref="ContourClass"/> proširen oblikom/dimenzijama (zajednički jezik CAM strategija).
/// Izvedeno iz POSTOJEĆE geometrije; <see cref="ContourKind"/> (Outer/Hole/Open) ostaje izvor istine. Aditivno.
/// </summary>
public sealed class ContourClassTests
{
    private static Contour Circle(double radius, ContourKind kind)
        => new(1, new Polyline2([new ArcSeg(new Point2(0, 0), radius, 0.0, 2.0 * Math.PI)]), "0", kind, false);

    private static Contour Rectangle(double w, double h, ContourKind kind)
    {
        ISegment[] segs =
        [
            new LineSeg(new Point2(0, 0), new Point2(w, 0)),
            new LineSeg(new Point2(w, 0), new Point2(w, h)),
            new LineSeg(new Point2(w, h), new Point2(0, h)),
            new LineSeg(new Point2(0, h), new Point2(0, 0)),
        ];
        return new Contour(2, new Polyline2(segs), "0", kind, false);
    }

    private static Contour OpenPath()
        => new(3, new Polyline2([new LineSeg(new Point2(0, 0), new Point2(10, 0))]), "0", ContourKind.Open, false);

    [Fact]
    public void Krug_JeCircular_DimenzijeSuPromjer()
    {
        var cc = ContourClass.From(Circle(6.0, ContourKind.Hole)); // Ø 12

        cc.Shape.ShouldBe(ContourShape.Circular);
        cc.Kind.ShouldBe(ContourKind.Hole);                 // klasifikacija očuvana
        cc.WidthMm.ShouldBe(12.0, 1e-9);
        cc.HeightMm.ShouldBe(12.0, 1e-9);
        cc.MinSize.ShouldBe(12.0, 1e-9);
        cc.MaxSize.ShouldBe(12.0, 1e-9);
        cc.SegmentCount.ShouldBe(1);
    }

    [Fact]
    public void Kvadrat_JePolygonal()
    {
        var cc = ContourClass.From(Rectangle(20.0, 20.0, ContourKind.Outer));

        cc.Shape.ShouldBe(ContourShape.Polygonal);
        cc.Kind.ShouldBe(ContourKind.Outer);
        cc.SegmentCount.ShouldBe(4);
    }

    [Fact]
    public void Pravokutnik_WidthHeightRazliciti_MinBoundJeManja()
    {
        var cc = ContourClass.From(Rectangle(40.0, 15.0, ContourKind.Hole));

        cc.Shape.ShouldBe(ContourShape.Polygonal);
        cc.WidthMm.ShouldBe(40.0, 1e-9);
        cc.HeightMm.ShouldBe(15.0, 1e-9);
        cc.MinSize.ShouldBe(15.0, 1e-9);   // min(40,15)
        cc.MaxSize.ShouldBe(40.0, 1e-9);   // max(40,15)
    }

    [Fact]
    public void OtvorenaKontura_JeOpen()
    {
        var cc = ContourClass.From(OpenPath());

        cc.Shape.ShouldBe(ContourShape.Open);
        cc.Kind.ShouldBe(ContourKind.Open);
    }

    [Fact]
    public void Unknown_ImaUnknownShape()
    {
        ContourClass.Unknown.Shape.ShouldBe(ContourShape.Unknown);
        ContourClass.Unknown.Kind.ShouldBe(ContourKind.Unclassified);
    }
}
