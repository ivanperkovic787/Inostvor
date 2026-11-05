using Inostvor.Cad;
using Inostvor.Cad.Dxf;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>FILLET/CHAMFER između krajnjeg segmenta polilinije i drugog objekta: spojni segment u polilineji, širine, bulge i odbijanje nejasnih slučajeva.</summary>
public sealed class CadPolylineSegmentCornerTests : IDisposable
{
    private static readonly double Quarter = Math.Tan(Math.PI / 8);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-cad-segcorner-" + Guid.NewGuid().ToString("N"));

    public CadPolylineSegmentCornerTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, true);
        }
    }

    private static (CadDocument Doc, CadPolyline Pl, CadLine Line) Setup(params CadVertex[] vertices)
    {
        var doc = new CadDocument();
        var pl = (CadPolyline)doc.Add(new CadPolyline(0, "0", vertices, false));
        var line = (CadLine)doc.Add(new CadLine(0, "0", new CadPoint(60, -50), new CadPoint(60, 50)));
        return (doc, pl, line);
    }

    private static CadVertex[] Wide() => [new CadVertex(0, 0, 0, 10, 20), new CadVertex(100, 0, 0)];

    private static void Widths(CadVertex v, double start, double end)
    {
        v.StartWidth.ShouldBe(start, 1e-6);
        v.EndWidth.ShouldBe(end, 1e-6);
    }

    [Fact]
    public void Fillet_end_segment_joins_arc_into_polyline_and_scales_width()
    {
        var (_, pl, line) = Setup(Wide());

        var r = CadCorners.FilletPolylineSegment(pl, new CadPoint(20, 0), line, new CadPoint(60, 30), 10, true);

        r.Success.ShouldBeTrue(r.Failure);
        r.Add.ShouldBeEmpty();
        var result = r.Replace.OfType<CadPolyline>().ShouldHaveSingleItem();
        result.Id.ShouldBe(pl.Id);
        result.Closed.ShouldBeFalse();
        result.Vertices.Count.ShouldBe(3);
        Widths(result.Vertices[0], 10, 15);
        result.Vertices[1].X.ShouldBe(50, 1e-6);
        result.Vertices[1].Bulge.ShouldBe(Quarter, 1e-6);
        Widths(result.Vertices[1], 15, 15);
        result.Vertices[2].X.ShouldBe(60, 1e-6);
        result.Vertices[2].Y.ShouldBe(10, 1e-6);
        r.Replace.OfType<CadLine>().ShouldHaveSingleItem().Id.ShouldBe(line.Id);
    }

    [Fact]
    public void Fillet_with_swapped_pick_order_gives_same_polyline()
    {
        var (_, pl, line) = Setup(Wide());

        var r = CadCorners.FilletPolylineSegment(line, new CadPoint(60, 30), pl, new CadPoint(20, 0), 10, true);

        r.Success.ShouldBeTrue(r.Failure);
        var result = r.Replace.OfType<CadPolyline>().ShouldHaveSingleItem();
        result.Vertices.Count.ShouldBe(3);
        result.Vertices[1].X.ShouldBe(50, 1e-6);
    }

    [Fact]
    public void Fillet_at_start_of_polyline_prepends_arc_vertex()
    {
        var (_, pl, line) = Setup(Wide());

        var r = CadCorners.FilletPolylineSegment(pl, new CadPoint(80, 0), line, new CadPoint(60, 30), 10, true);

        r.Success.ShouldBeTrue(r.Failure);
        var result = r.Replace.OfType<CadPolyline>().ShouldHaveSingleItem();
        result.Vertices.Count.ShouldBe(3);
        result.Vertices[0].X.ShouldBe(60, 1e-6);
        result.Vertices[0].Y.ShouldBe(10, 1e-6);
        result.Vertices[0].Bulge.ShouldBe(Quarter, 1e-6);
        Widths(result.Vertices[0], 17, 17);
        result.Vertices[1].X.ShouldBe(70, 1e-6);
        Widths(result.Vertices[1], 17, 20);
    }

    [Fact]
    public void Interior_segment_is_refused_with_clear_message()
    {
        var doc = new CadDocument();
        var pl = (CadPolyline)doc.Add(new CadPolyline(
            0,
            "0",
            [new CadVertex(0, 0, 0), new CadVertex(100, 0, 0), new CadVertex(100, 100, 0), new CadVertex(200, 100, 0)],
            false));
        var line = (CadLine)doc.Add(new CadLine(0, "0", new CadPoint(50, 50), new CadPoint(150, 50)));

        var r = CadCorners.FilletPolylineSegment(pl, new CadPoint(100, 30), line, new CadPoint(130, 50), 5, true);

        r.Success.ShouldBeFalse();
        r.Failure!.ShouldContain("krajnji");
    }

    [Fact]
    public void Closed_polyline_is_refused()
    {
        var doc = new CadDocument();
        var pl = (CadPolyline)doc.Add(new CadPolyline(0, "0", [new CadVertex(0, 0, 0), new CadVertex(100, 0, 0), new CadVertex(100, 50, 0)], true));
        var line = (CadLine)doc.Add(new CadLine(0, "0", new CadPoint(60, -50), new CadPoint(60, 50)));

        var r = CadCorners.FilletPolylineSegment(pl, new CadPoint(20, 0), line, new CadPoint(60, 30), 5, true);

        r.Success.ShouldBeFalse();
        r.Failure!.ShouldContain("zatvorene");
    }

    [Fact]
    public void Chamfer_end_segment_joins_straight_connector_with_scaled_width()
    {
        var (_, pl, line) = Setup(Wide());

        var r = CadCorners.ChamferPolylineSegment(pl, new CadPoint(20, 0), line, new CadPoint(60, 30), CadChamferMethod.Distance, 10, 10, true);

        r.Success.ShouldBeTrue(r.Failure);
        var result = r.Replace.OfType<CadPolyline>().ShouldHaveSingleItem();
        result.Vertices.Count.ShouldBe(3);
        Widths(result.Vertices[0], 10, 15);
        result.Vertices[1].X.ShouldBe(50, 1e-6);
        result.Vertices[1].Bulge.ShouldBe(0, 1e-12);
        Widths(result.Vertices[1], 15, 15);
        result.Vertices[2].X.ShouldBe(60, 1e-6);
        result.Vertices[2].Y.ShouldBe(10, 1e-6);
    }

    [Fact]
    public void Fillet_arc_segment_keeps_bulge_direction_and_shortens_sweep()
    {
        var doc = new CadDocument();
        var pl = (CadPolyline)doc.Add(new CadPolyline(0, "0", [new CadVertex(0, 0, 1), new CadVertex(20, 0, 0)], false));
        var line = (CadLine)doc.Add(new CadLine(0, "0", new CadPoint(10, -20), new CadPoint(10, 5)));

        var r = CadCorners.FilletPolylineSegment(pl, new CadPoint(1, -3), line, new CadPoint(10, -3), 2, true);

        r.Success.ShouldBeTrue(r.Failure);
        var result = r.Replace.OfType<CadPolyline>().ShouldHaveSingleItem();
        result.Vertices.Count.ShouldBe(3);
        result.Vertices[0].Bulge.ShouldBeGreaterThan(0);
        result.Vertices[0].Bulge.ShouldBeLessThan(1);
        Math.Abs(result.Vertices[1].Bulge).ShouldBeGreaterThan(0);
        result.Vertices[2].X.ShouldBe(10, 1e-6);
    }

    [Fact]
    public void No_trim_keeps_polyline_and_only_adds_connector()
    {
        var (_, pl, line) = Setup(Wide());

        var r = CadCorners.FilletPolylineSegment(pl, new CadPoint(20, 0), line, new CadPoint(60, 30), 10, false);

        r.Success.ShouldBeTrue(r.Failure);
        r.Replace.ShouldBeEmpty();
        r.Add.ShouldHaveSingleItem();
    }

    [Fact]
    public void Edit_is_one_undo_step_and_survives_dxf_round_trip()
    {
        var (doc, pl, line) = Setup(Wide());
        var r = CadCorners.FilletPolylineSegment(pl, new CadPoint(20, 0), line, new CadPoint(60, 30), 10, true);
        r.Success.ShouldBeTrue(r.Failure);

        doc.ApplyEdit([], [], r.Replace.ToArray(), "FILLET");
        doc.Entities.OfType<CadPolyline>().Single().Vertices.Count.ShouldBe(3);

        var path = Path.Combine(_dir, "seg.dxf");
        var written = CadDxfWriter.Write(doc, path, acknowledgeUnsupported: true);
        written.Success.ShouldBeTrue(written.Error);
        var read = CadDxfReader.Read(path);
        read.Success.ShouldBeTrue(read.Error);
        var back = read.Document!.Entities.OfType<CadPolyline>().ShouldHaveSingleItem();
        back.Vertices.Count.ShouldBe(3);
        back.Vertices[0].EndWidth.ShouldBe(15, 1e-6);
        back.Vertices[1].Bulge.ShouldBe(Quarter, 1e-6);

        doc.Undo();
        doc.Entities.OfType<CadPolyline>().Single().Vertices.Count.ShouldBe(2);
        doc.Entities.OfType<CadLine>().Single().Start.Y.ShouldBe(-50, 1e-9);

        doc.Redo();
        doc.Entities.OfType<CadPolyline>().Single().Vertices.Count.ShouldBe(3);
    }
}
