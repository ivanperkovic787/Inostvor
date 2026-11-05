using Inostvor.Cad;
using Inostvor.Cad.Dxf;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Širine polilinije (W/H) kroz TRIM, EXTEND, FILLET, CHAMFER i OFFSET: interpolacija, produženje, spojni segmenti, Undo/Redo i DXF.</summary>
public sealed class CadPolylineWidthOperationsTests : IDisposable
{
    private const double Tol = 1e-6;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-cad-widthops-" + Guid.NewGuid().ToString("N"));

    public CadPolylineWidthOperationsTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, true);
        }
    }

    private static CadLine Cut(double x1, double y1, double x2, double y2) => new(0, "0", new CadPoint(x1, y1), new CadPoint(x2, y2));

    private static void Widths(CadVertex v, double start, double end)
    {
        v.StartWidth.ShouldBe(start, Tol);
        v.EndWidth.ShouldBe(end, Tol);
    }

    // ------------------------------------------------------------------------------------------------ TRIM

    [Fact]
    public void Trim_straight_open_interpolates_width_at_cut()
    {
        var doc = new CadDocument();
        var pl = (CadPolyline)doc.Add(new CadPolyline(0, "0", [new CadVertex(0, 0, 0, 10, 20), new CadVertex(100, 0, 0)], false));
        doc.Add(Cut(40, -10, 40, 10));

        var r = CadTrim.Trim(doc, pl, new CadPoint(80, 0));

        r.Success.ShouldBeTrue(r.Failure);
        var piece = r.Pieces.OfType<CadPolyline>().ShouldHaveSingleItem();
        piece.Vertices.Count.ShouldBe(2);
        Widths(piece.Vertices[0], 10, 14);
    }

    [Fact]
    public void Trim_between_two_cuts_keeps_both_ends_with_matching_widths()
    {
        var doc = new CadDocument();
        var pl = (CadPolyline)doc.Add(new CadPolyline(0, "0", [new CadVertex(0, 0, 0, 10, 20), new CadVertex(100, 0, 0)], false));
        doc.Add(Cut(30, -10, 30, 10));
        doc.Add(Cut(70, -10, 70, 10));

        var r = CadTrim.Trim(doc, pl, new CadPoint(50, 0));

        r.Success.ShouldBeTrue(r.Failure);
        var pieces = r.Pieces.OfType<CadPolyline>().ToList();
        pieces.Count.ShouldBe(2);
        Widths(pieces[0].Vertices[0], 10, 13);
        Widths(pieces[1].Vertices[0], 17, 20);
    }

    [Fact]
    public void Trim_multi_vertex_keeps_inner_segments_and_cuts_last()
    {
        var doc = new CadDocument();
        var pl = (CadPolyline)doc.Add(new CadPolyline(
            0,
            "0",
            [new CadVertex(0, 0, 0, 4, 8), new CadVertex(50, 0, 0, 8, 2), new CadVertex(100, 0, 0)],
            false));
        doc.Add(Cut(75, -10, 75, 10));

        var r = CadTrim.Trim(doc, pl, new CadPoint(90, 0));

        r.Success.ShouldBeTrue(r.Failure);
        var piece = r.Pieces.OfType<CadPolyline>().ShouldHaveSingleItem();
        piece.Vertices.Count.ShouldBe(3);
        Widths(piece.Vertices[0], 4, 8);
        Widths(piece.Vertices[1], 8, 5);
    }

    [Fact]
    public void Trim_arc_segment_interpolates_width_by_angle_and_keeps_bulge()
    {
        var doc = new CadDocument();
        var pl = (CadPolyline)doc.Add(new CadPolyline(0, "0", [new CadVertex(0, 0, 1, 0, 10), new CadVertex(20, 0, 0)], false));
        doc.Add(Cut(10, -20, 10, 5));

        var r = CadTrim.Trim(doc, pl, new CadPoint(18, -6));

        r.Success.ShouldBeTrue(r.Failure);
        var piece = r.Pieces.OfType<CadPolyline>().ShouldHaveSingleItem();
        piece.Vertices.Count.ShouldBe(2);
        piece.Vertices[0].Bulge.ShouldBe(Math.Tan(Math.PI / 8), 1e-6);
        Widths(piece.Vertices[0], 0, 5);
    }

    [Fact]
    public void Trim_closed_wraps_over_vertex_zero_with_widths()
    {
        var doc = new CadDocument();
        var pl = (CadPolyline)doc.Add(new CadPolyline(
            0,
            "0",
            [
                new CadVertex(0, 0, 0, 2, 4),
                new CadVertex(100, 0, 0, 5, 5),
                new CadVertex(100, 50, 0, 6, 6),
                new CadVertex(0, 50, 0, 7, 7),
            ],
            true));
        doc.Add(Cut(30, -10, 30, 10));
        doc.Add(Cut(70, -10, 70, 10));

        var r = CadTrim.Trim(doc, pl, new CadPoint(50, 0));

        r.Success.ShouldBeTrue(r.Failure);
        var piece = r.Pieces.OfType<CadPolyline>().ShouldHaveSingleItem();
        piece.Closed.ShouldBeFalse();
        piece.Vertices.Count.ShouldBe(6);
        Widths(piece.Vertices[0], 3.4, 4);
        Widths(piece.Vertices[1], 5, 5);
        Widths(piece.Vertices[2], 6, 6);
        Widths(piece.Vertices[3], 7, 7);
        Widths(piece.Vertices[4], 2, 2.6);
    }

    [Fact]
    public void Trim_polyline_without_width_stays_without_width()
    {
        var doc = new CadDocument();
        var pl = (CadPolyline)doc.Add(new CadPolyline(0, "0", [new CadVertex(0, 0, 0), new CadVertex(100, 0, 0)], false));
        doc.Add(Cut(40, -10, 40, 10));

        var r = CadTrim.Trim(doc, pl, new CadPoint(80, 0));

        var piece = r.Pieces.OfType<CadPolyline>().ShouldHaveSingleItem();
        CadPolylineWidth.HasWidth(piece).ShouldBeFalse();
    }

    // ------------------------------------------------------------------------------------------------ EXTEND

    [Fact]
    public void Extend_end_continues_taper_linearly()
    {
        var doc = new CadDocument();
        var pl = (CadPolyline)doc.Add(new CadPolyline(0, "0", [new CadVertex(0, 0, 0, 10, 20), new CadVertex(50, 0, 0)], false));
        doc.Add(Cut(100, -10, 100, 10));

        var r = CadTrim.Extend(doc, pl, new CadPoint(48, 0));

        r.Success.ShouldBeTrue(r.Failure);
        var piece = r.Pieces.OfType<CadPolyline>().ShouldHaveSingleItem();
        piece.Vertices[1].X.ShouldBe(100, Tol);
        Widths(piece.Vertices[0], 10, 30);
    }

    [Fact]
    public void Extend_start_continues_taper_backwards()
    {
        var doc = new CadDocument();
        var pl = (CadPolyline)doc.Add(new CadPolyline(0, "0", [new CadVertex(50, 0, 0, 20, 10), new CadVertex(100, 0, 0)], false));
        doc.Add(Cut(0, -10, 0, 10));

        var r = CadTrim.Extend(doc, pl, new CadPoint(52, 0));

        r.Success.ShouldBeTrue(r.Failure);
        var piece = r.Pieces.OfType<CadPolyline>().ShouldHaveSingleItem();
        piece.Vertices[0].X.ShouldBe(0, Tol);
        Widths(piece.Vertices[0], 30, 10);
    }

    [Fact]
    public void Extend_taper_never_goes_below_zero()
    {
        var doc = new CadDocument();
        var pl = (CadPolyline)doc.Add(new CadPolyline(0, "0", [new CadVertex(0, 0, 0, 10, 2), new CadVertex(50, 0, 0)], false));
        doc.Add(Cut(200, -10, 200, 10));

        var r = CadTrim.Extend(doc, pl, new CadPoint(48, 0));

        var piece = r.Pieces.OfType<CadPolyline>().ShouldHaveSingleItem();
        Widths(piece.Vertices[0], 10, 0);
    }

    [Fact]
    public void Extend_arc_end_segment_scales_width_by_angle()
    {
        var doc = new CadDocument();
        var pl = (CadPolyline)doc.Add(new CadPolyline(0, "0", [new CadVertex(0, 0, 1, 0, 8), new CadVertex(20, 0, 0)], false));
        doc.Add(Cut(10, 5, 10, 20));

        var r = CadTrim.Extend(doc, pl, new CadPoint(20, 0));

        r.Success.ShouldBeTrue(r.Failure);
        var piece = r.Pieces.OfType<CadPolyline>().ShouldHaveSingleItem();
        piece.Vertices[0].Bulge.ShouldBe(Math.Tan(3 * Math.PI / 8), 1e-6);
        Widths(piece.Vertices[0], 0, 12);
    }

    // ------------------------------------------------------------------------------------------------ FILLET / CHAMFER

    private static CadPolyline Corner() => new(
        1,
        "0",
        [new CadVertex(0, 0, 0, 10, 20), new CadVertex(100, 0, 0, 30, 30), new CadVertex(100, 100, 0)],
        false);

    [Fact]
    public void Chamfer_shortens_segment_widths_and_tapers_bevel()
    {
        var r = CadCorners.ChamferPolyline(Corner(), 10, 10, out var count);

        r.Success.ShouldBeTrue(r.Failure);
        count.ShouldBe(1);
        var result = (CadPolyline)r.Replace.ShouldHaveSingleItem();
        result.Vertices.Count.ShouldBe(4);
        Widths(result.Vertices[0], 10, 19);
        Widths(result.Vertices[1], 19, 30);
        Widths(result.Vertices[2], 30, 30);
    }

    [Fact]
    public void Fillet_keeps_widths_and_tapers_arc_between_neighbours()
    {
        var r = CadCorners.FilletPolyline(Corner(), 10, out var count);

        r.Success.ShouldBeTrue(r.Failure);
        count.ShouldBe(1);
        var result = (CadPolyline)r.Replace.ShouldHaveSingleItem();
        result.Vertices.Count.ShouldBe(4);
        Widths(result.Vertices[0], 10, 19);
        Math.Abs(result.Vertices[1].Bulge).ShouldBeGreaterThan(0.1);
        Widths(result.Vertices[1], 19, 30);
        Widths(result.Vertices[2], 30, 30);
    }

    [Fact]
    public void Chamfer_closed_polyline_keeps_closedness_and_constant_width()
    {
        var square = new CadPolyline(
            1,
            "0",
            [new CadVertex(0, 0, 0, 5, 5), new CadVertex(100, 0, 0, 5, 5), new CadVertex(100, 100, 0, 5, 5), new CadVertex(0, 100, 0, 5, 5)],
            true);

        var r = CadCorners.ChamferPolyline(square, 10, 10, out var count);

        r.Success.ShouldBeTrue(r.Failure);
        count.ShouldBe(4);
        var result = (CadPolyline)r.Replace.ShouldHaveSingleItem();
        result.Closed.ShouldBeTrue();
        result.Vertices.Count.ShouldBe(8);
        result.Vertices.All(v => Math.Abs(v.StartWidth - 5) < Tol && Math.Abs(v.EndWidth - 5) < Tol).ShouldBeTrue();
    }

    [Fact]
    public void Fillet_polyline_with_arc_segment_keeps_widths()
    {
        var pl = new CadPolyline(
            1,
            "0",
            [
                new CadVertex(0, 0, 0, 10, 20),
                new CadVertex(100, 0, 0, 20, 20),
                new CadVertex(100, 100, 0.5, 6, 6),
                new CadVertex(50, 100, 0),
            ],
            false);

        var r = CadCorners.FilletPolyline(pl, 10, out var count);

        r.Success.ShouldBeTrue(r.Failure);
        count.ShouldBeGreaterThan(0);
        var result = (CadPolyline)r.Replace.ShouldHaveSingleItem();
        Widths(result.Vertices[0], 10, 19);
        Widths(result.Vertices[1], 19, 20);
    }

    [Fact]
    public void Fillet_and_chamfer_polyline_without_width_has_no_width()
    {
        var plain = new CadPolyline(1, "0", [new CadVertex(0, 0, 0), new CadVertex(100, 0, 0), new CadVertex(100, 100, 0)], false);

        var f = (CadPolyline)CadCorners.FilletPolyline(plain, 10, out _).Replace.ShouldHaveSingleItem();
        var c = (CadPolyline)CadCorners.ChamferPolyline(plain, 10, 10, out _).Replace.ShouldHaveSingleItem();

        CadPolylineWidth.HasWidth(f).ShouldBeFalse();
        CadPolylineWidth.HasWidth(c).ShouldBeFalse();
    }

    // ------------------------------------------------------------------------------------------------ OFFSET

    [Fact]
    public void Offset_straight_open_carries_widths_per_segment()
    {
        var pl = new CadPolyline(
            1,
            "0",
            [new CadVertex(0, 0, 0, 4, 8), new CadVertex(100, 0, 0, 8, 2), new CadVertex(100, 100, 0)],
            false);

        var o = (CadPolyline?)CadOffset.TryOffset(pl, new CadPoint(50, 30), 5, out var reason);

        o.ShouldNotBeNull(reason);
        o.Vertices.Count.ShouldBe(3);
        Widths(o.Vertices[0], 4, 8);
        Widths(o.Vertices[1], 8, 2);
    }

    [Fact]
    public void Offset_closed_carries_widths_and_closedness()
    {
        var pl = new CadPolyline(
            1,
            "0",
            [new CadVertex(0, 0, 0, 2, 3), new CadVertex(100, 0, 0, 4, 5), new CadVertex(100, 100, 0, 6, 7), new CadVertex(0, 100, 0, 8, 9)],
            true);

        var o = (CadPolyline?)CadOffset.TryOffset(pl, new CadPoint(50, 50), 5, out var reason);

        o.ShouldNotBeNull(reason);
        o.Closed.ShouldBeTrue();
        Widths(o.Vertices[0], 2, 3);
        Widths(o.Vertices[1], 4, 5);
        Widths(o.Vertices[2], 6, 7);
        Widths(o.Vertices[3], 8, 9);
    }

    [Fact]
    public void Offset_with_arc_carries_widths()
    {
        var pl = new CadPolyline(1, "0", [new CadVertex(0, 0, 1, 4, 8), new CadVertex(20, 0, 0, 2, 2), new CadVertex(40, 0, 0)], false);

        var o = (CadPolyline?)CadOffset.TryOffset(pl, new CadPoint(10, -20), 2, out var reason);

        o.ShouldNotBeNull(reason);
        Widths(o.Vertices[0], 4, 8);
        o.Vertices.Any(v => Math.Abs(v.StartWidth - 2) < Tol && Math.Abs(v.EndWidth - 2) < Tol).ShouldBeTrue();
    }

    // ------------------------------------------------------------------------------------------------ Undo/Redo + DXF

    [Fact]
    public void Fillet_edit_undo_redo_restores_widths()
    {
        var doc = new CadDocument();
        var original = (CadPolyline)doc.Add(new CadPolyline(
            0,
            "0",
            [new CadVertex(0, 0, 0, 10, 20), new CadVertex(100, 0, 0, 30, 30), new CadVertex(100, 100, 0)],
            false));
        var r = CadCorners.ChamferPolyline(original, 10, 10, out _);
        r.Success.ShouldBeTrue(r.Failure);

        doc.ApplyEdit([], [], r.Replace.ToArray(), "CHAMFER");
        var after = doc.Entities.OfType<CadPolyline>().Single();
        after.Vertices.Count.ShouldBe(4);
        Widths(after.Vertices[0], 10, 19);

        doc.Undo();
        var undone = doc.Entities.OfType<CadPolyline>().Single();
        undone.Vertices.Count.ShouldBe(3);
        Widths(undone.Vertices[0], 10, 20);

        doc.Redo();
        var redone = doc.Entities.OfType<CadPolyline>().Single();
        redone.Vertices.Count.ShouldBe(4);
        Widths(redone.Vertices[1], 19, 30);
    }

    [Fact]
    public void Trimmed_polyline_widths_survive_dxf_round_trip()
    {
        var doc = new CadDocument();
        var pl = (CadPolyline)doc.Add(new CadPolyline(0, "0", [new CadVertex(0, 0, 0, 10, 20), new CadVertex(100, 0, 0)], false));
        doc.Add(Cut(40, -10, 40, 10));
        var piece = CadTrim.Trim(doc, pl, new CadPoint(80, 0)).Pieces.OfType<CadPolyline>().Single();

        var outDoc = new CadDocument();
        outDoc.Add(piece);
        var path = Path.Combine(_dir, "trim.dxf");
        var written = CadDxfWriter.Write(outDoc, path, acknowledgeUnsupported: true);
        written.Success.ShouldBeTrue(written.Error);
        var read = CadDxfReader.Read(path);
        read.Success.ShouldBeTrue(read.Error);

        var back = read.Document!.Entities.OfType<CadPolyline>().ShouldHaveSingleItem();
        Widths(back.Vertices[0], 10, 14);
    }
}
