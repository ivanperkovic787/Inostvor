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
    public void Lines_and_arcs_become_cad_lines_and_arcs()
    {
        var square = Of(
            0,
            new LineSeg(new Point2(0, 0), new Point2(10, 0)),
            new LineSeg(new Point2(10, 0), new Point2(10, 10)),
            new LineSeg(new Point2(10, 10), new Point2(0, 10)),
            new LineSeg(new Point2(0, 10), new Point2(0, 0)));
        var circle = Of(1, new ArcSeg(new Point2(5, 5), 2, 0, Math.PI * 2));

        var document = MainViewModel.ContoursToDocument([square, circle]);

        document.Entities.OfType<CadLine>().Count().ShouldBe(4);
        document.Entities.OfType<CadArc>().Count().ShouldBe(1);
        document.Entities.ShouldAllBe(e => e.Layer == MainViewModel.PartExportLayer);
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
