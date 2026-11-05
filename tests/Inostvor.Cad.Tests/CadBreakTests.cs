using Inostvor.Cad;
using Inostvor.Cad.Dxf;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>BREAK: dvije točke i jedna točka na dužini, luku, kružnici i polilinijama (širine, bulge, zatvorenost), Undo i DXF.</summary>
public sealed class CadBreakTests : IDisposable
{
    private const double Tol = 1e-6;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-cad-break-" + Guid.NewGuid().ToString("N"));

    public CadBreakTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, true);
        }
    }

    private static CadPoint P(double x, double y) => new(x, y);

    private static CadLine Line() => new(1, "0", P(0, 0), P(100, 0));

    private static void Widths(CadVertex v, double start, double end)
    {
        v.StartWidth.ShouldBe(start, Tol);
        v.EndWidth.ShouldBe(end, Tol);
    }

    [Fact]
    public void Line_two_points_keeps_outer_parts()
    {
        var r = CadBreak.Break(Line(), P(30, 5), P(70, -5));

        r.Success.ShouldBeTrue(r.Failure);
        var pieces = r.Pieces.OfType<CadLine>().ToList();
        pieces.Count.ShouldBe(2);
        pieces[0].End.X.ShouldBe(30, Tol);
        pieces[1].Start.X.ShouldBe(70, Tol);
        pieces[1].End.X.ShouldBe(100, Tol);
    }

    [Fact]
    public void Line_points_in_reverse_order_give_same_result()
    {
        var r = CadBreak.Break(Line(), P(70, 0), P(30, 0));

        var pieces = r.Pieces.OfType<CadLine>().ToList();
        pieces.Count.ShouldBe(2);
        pieces[0].End.X.ShouldBe(30, Tol);
        pieces[1].Start.X.ShouldBe(70, Tol);
    }

    [Fact]
    public void Line_single_point_splits_without_gap()
    {
        var r = CadBreak.Break(Line(), P(40, 0), P(40, 0));

        var pieces = r.Pieces.OfType<CadLine>().ToList();
        pieces.Count.ShouldBe(2);
        pieces[0].End.X.ShouldBe(40, Tol);
        pieces[1].Start.X.ShouldBe(40, Tol);
    }

    [Fact]
    public void Line_single_point_at_end_is_refused()
    {
        var r = CadBreak.Break(Line(), P(100, 0), P(100, 0));

        r.Success.ShouldBeFalse();
    }

    [Fact]
    public void Line_second_point_beyond_end_trims_the_end()
    {
        var r = CadBreak.Break(Line(), P(60, 0), P(150, 0));

        var piece = r.Pieces.OfType<CadLine>().ShouldHaveSingleItem();
        piece.Start.X.ShouldBe(0, Tol);
        piece.End.X.ShouldBe(60, Tol);
    }

    [Fact]
    public void Arc_two_points_keeps_outer_arcs()
    {
        var arc = new CadArc(1, "0", P(0, 0), 10, 0, 180);

        var r = CadBreak.Break(arc, P(10 * Math.Cos(Math.PI / 3), 10 * Math.Sin(Math.PI / 3)), P(10 * Math.Cos(2 * Math.PI / 3), 10 * Math.Sin(2 * Math.PI / 3)));

        var pieces = r.Pieces.OfType<CadArc>().ToList();
        pieces.Count.ShouldBe(2);
        pieces[0].StartAngle.ShouldBe(0, 1e-6);
        pieces[0].EndAngle.ShouldBe(60, 1e-6);
        pieces[1].StartAngle.ShouldBe(120, 1e-6);
        pieces[1].EndAngle.ShouldBe(180, 1e-6);
    }

    [Fact]
    public void Circle_two_points_leaves_counter_clockwise_arc_from_second_to_first()
    {
        var circle = new CadCircle(1, "0", P(0, 0), 10);

        var r = CadBreak.Break(circle, P(10, 0), P(0, 10));

        var arc = r.Pieces.OfType<CadArc>().ShouldHaveSingleItem();
        arc.StartAngle.ShouldBe(90, 1e-6);
        arc.EndAngle.ShouldBe(0, 1e-6);
        (arc.SweepRadians * 180.0 / Math.PI).ShouldBe(270, 1e-6);
    }

    [Fact]
    public void Circle_single_point_is_refused()
    {
        var r = CadBreak.Break(new CadCircle(1, "0", P(0, 0), 10), P(10, 0), P(10, 0));

        r.Success.ShouldBeFalse();
    }

    [Fact]
    public void Polyline_open_interpolates_widths_at_both_breaks()
    {
        var pl = new CadPolyline(1, "0", [new CadVertex(0, 0, 0, 10, 20), new CadVertex(100, 0, 0)], false);

        var r = CadBreak.Break(pl, P(30, 0), P(70, 0));

        var pieces = r.Pieces.OfType<CadPolyline>().ToList();
        pieces.Count.ShouldBe(2);
        Widths(pieces[0].Vertices[0], 10, 13);
        Widths(pieces[1].Vertices[0], 17, 20);
    }

    [Fact]
    public void Polyline_single_point_on_arc_segment_keeps_bulge_and_splits_widths_by_angle()
    {
        var pl = new CadPolyline(
            1,
            "0",
            [new CadVertex(0, 0, 0, 4, 8), new CadVertex(50, 0, 1, 2, 6), new CadVertex(50, 40, 0)],
            false);

        var r = CadBreak.Break(pl, P(70, 20), P(70, 20));

        r.Success.ShouldBeTrue(r.Failure);
        var pieces = r.Pieces.OfType<CadPolyline>().ToList();
        pieces.Count.ShouldBe(2);
        Widths(pieces[0].Vertices[0], 4, 8);
        pieces[0].Vertices[1].Bulge.ShouldBe(Math.Tan(Math.PI / 8), 1e-6);
        Widths(pieces[0].Vertices[1], 2, 4);
        pieces[1].Vertices[0].Bulge.ShouldBe(Math.Tan(Math.PI / 8), 1e-6);
        Widths(pieces[1].Vertices[0], 4, 6);
        pieces[1].Vertices[0].X.ShouldBe(70, 1e-6);
    }

    [Fact]
    public void Polyline_closed_two_points_leaves_one_open_polyline()
    {
        var square = new CadPolyline(
            1,
            "0",
            [new CadVertex(0, 0, 0, 5, 5), new CadVertex(100, 0, 0, 5, 5), new CadVertex(100, 100, 0, 5, 5), new CadVertex(0, 100, 0, 5, 5)],
            true);

        var r = CadBreak.Break(square, P(30, 0), P(70, 0));

        var piece = r.Pieces.OfType<CadPolyline>().ShouldHaveSingleItem();
        piece.Closed.ShouldBeFalse();
        piece.Vertices.Count.ShouldBe(6);
        piece.Vertices[0].X.ShouldBe(70, Tol);
        piece.Vertices[^1].X.ShouldBe(30, Tol);
        Widths(piece.Vertices[0], 5, 5);
    }

    [Fact]
    public void Polyline_closed_single_point_opens_the_loop()
    {
        var square = new CadPolyline(1, "0", [new CadVertex(0, 0, 0), new CadVertex(100, 0, 0), new CadVertex(100, 100, 0), new CadVertex(0, 100, 0)], true);

        var r = CadBreak.Break(square, P(50, 0), P(50, 0));

        var piece = r.Pieces.OfType<CadPolyline>().ShouldHaveSingleItem();
        piece.Closed.ShouldBeFalse();
        piece.Vertices.Count.ShouldBe(6);
        piece.Vertices[0].X.ShouldBe(50, Tol);
        piece.Vertices[^1].X.ShouldBe(50, Tol);
    }

    [Fact]
    public void Edit_is_one_undo_step_and_pieces_survive_dxf()
    {
        var doc = new CadDocument();
        var pl = (CadPolyline)doc.Add(new CadPolyline(0, "0", [new CadVertex(0, 0, 0, 10, 20), new CadVertex(100, 0, 0)], false));
        var r = CadBreak.Break(pl, P(30, 0), P(70, 0));
        r.Success.ShouldBeTrue(r.Failure);

        doc.ApplyEdit([], [r.Pieces[1]], [r.Pieces[0] with { Id = pl.Id }], "BREAK");
        doc.Entities.OfType<CadPolyline>().Count().ShouldBe(2);

        var path = Path.Combine(_dir, "break.dxf");
        var written = CadDxfWriter.Write(doc, path, acknowledgeUnsupported: true);
        written.Success.ShouldBeTrue(written.Error);
        var read = CadDxfReader.Read(path);
        read.Success.ShouldBeTrue(read.Error);
        read.Document!.Entities.OfType<CadPolyline>().Any(x => Math.Abs(x.Vertices[0].StartWidth - 17) < Tol).ShouldBeTrue();

        doc.Undo();
        var single = doc.Entities.OfType<CadPolyline>().ShouldHaveSingleItem();
        single.Vertices.Count.ShouldBe(2);
        Widths(single.Vertices[0], 10, 20);

        doc.Redo();
        doc.Entities.OfType<CadPolyline>().Count().ShouldBe(2);
    }
}
