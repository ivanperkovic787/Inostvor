using Inostvor.Cad;
using Inostvor.Core.Model.Geometry;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>JOB → izvoz odabranih pozicija: konture pozicije postaju linije i lukovi CAD dokumenta (vjerna geometrija).</summary>
public sealed class PartExportTests
{
    private static Contour Of(int id, params ISegment[] segments)
        => new(id, new Polyline2(segments), "0", ContourKind.Outer, true);

    [Fact]
    public void Closed_contour_becomes_one_closed_polyline_and_full_circle_a_circle()
    {
        var square = Of(
            0,
            new LineSeg(new Point2(0, 0), new Point2(10, 0)),
            new LineSeg(new Point2(10, 0), new Point2(10, 10)),
            new LineSeg(new Point2(10, 10), new Point2(0, 10)),
            new LineSeg(new Point2(0, 10), new Point2(0, 0)));
        var circle = Of(1, new ArcSeg(new Point2(5, 5), 2, 0, Math.PI * 2));

        var document = MainViewModel.ContoursToDocument([square, circle]);

        // Deepnest i slični programi: zatvoreni obris kao JEDNA zatvorena polilinija, rupa kao CIRCLE (ne ARC 0°→0°).
        var outline = document.Entities.OfType<CadPolyline>().ShouldHaveSingleItem();
        outline.Closed.ShouldBeTrue();
        outline.Vertices.Count.ShouldBe(4);
        outline.Vertices.ShouldAllBe(v => v.Bulge == 0.0);
        var hole = document.Entities.OfType<CadCircle>().ShouldHaveSingleItem();
        hole.Radius.ShouldBe(2.0);
        hole.Center.X.ShouldBe(5.0);
        document.Entities.OfType<CadArc>().ShouldBeEmpty();
        document.Entities.OfType<CadLine>().ShouldBeEmpty();
        document.Entities.ShouldAllBe(e => e.Layer == MainViewModel.PartExportLayer);
    }

    [Fact]
    public void Arc_in_a_closed_contour_becomes_a_bulge()
    {
        // Pola kruga (CCW, 180°) zatvoren promjerom: izbočenje tan(π/4) = 1.
        var half = Of(
            0,
            new ArcSeg(new Point2(0, 0), 5, 0, Math.PI),
            new LineSeg(new Point2(-5, 0), new Point2(5, 0)));

        var outline = MainViewModel.ContoursToDocument([half]).Entities.OfType<CadPolyline>().ShouldHaveSingleItem();

        outline.Closed.ShouldBeTrue();
        outline.Vertices[0].Bulge.ShouldBe(1.0, 1e-9);
        outline.Vertices[1].Bulge.ShouldBe(0.0);
    }

    [Fact]
    public void Clockwise_arc_is_written_counter_clockwise_over_the_same_curve()
    {
        // CW luk od 90° za −90° (do 0°): isti luk kao CCW od 0° do 90°.
        var cw = Of(0, new ArcSeg(new Point2(0, 0), 5, Math.PI / 2, -Math.PI / 2));

        var arc = MainViewModel.ContoursToDocument([cw]).Entities.OfType<CadArc>().Single();

        arc.StartAngle.ShouldBe(0.0, 1e-9);
        arc.EndAngle.ShouldBe(90.0, 1e-9);
        arc.Radius.ShouldBe(5.0);
    }

    [Fact]
    public void No_contours_give_an_empty_document()
        => MainViewModel.ContoursToDocument([]).Entities.ShouldBeEmpty();
}
