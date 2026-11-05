using Inostvor.Cad;
using Inostvor.Cad.Dxf;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>LENGTHEN: Delta, Percent, Total i Dynamic na dužini, luku, krajnjem segmentu polilinije (širine, bulge) i splineu; odbijanje nejasnih slučajeva.</summary>
public sealed class CadLengthenTests : IDisposable
{
    private const double Tol = 1e-6;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-cad-lengthen-" + Guid.NewGuid().ToString("N"));

    public CadLengthenTests() => Directory.CreateDirectory(_dir);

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

    private static T Ok<T>(CadLengthenResult r)
        where T : CadEntity
    {
        r.Success.ShouldBeTrue(r.Failure);
        return r.Entity.ShouldBeOfType<T>();
    }

    // ------------------------------------------------------------------------------------------------ dužina

    [Fact]
    public void Line_delta_extends_the_end_nearest_to_pick()
    {
        var line = Ok<CadLine>(CadLengthen.Apply(Line(), P(95, 0), CadLengthenMode.Delta, 10));

        line.Start.X.ShouldBe(0, Tol);
        line.End.X.ShouldBe(110, Tol);
        line.Id.ShouldBe(1);
    }

    [Fact]
    public void Line_negative_delta_shortens_from_the_start()
    {
        var line = Ok<CadLine>(CadLengthen.Apply(Line(), P(5, 0), CadLengthenMode.Delta, -30));

        line.Start.X.ShouldBe(30, Tol);
        line.End.X.ShouldBe(100, Tol);
    }

    [Fact]
    public void Line_percent_and_total()
    {
        Ok<CadLine>(CadLengthen.Apply(Line(), P(95, 0), CadLengthenMode.Percent, 150)).End.X.ShouldBe(150, Tol);
        Ok<CadLine>(CadLengthen.Apply(Line(), P(95, 0), CadLengthenMode.Percent, 50)).End.X.ShouldBe(50, Tol);
        Ok<CadLine>(CadLengthen.Apply(Line(), P(95, 0), CadLengthenMode.Total, 80)).End.X.ShouldBe(80, Tol);
    }

    [Fact]
    public void Line_shortening_to_zero_or_less_is_refused()
    {
        CadLengthen.Apply(Line(), P(95, 0), CadLengthenMode.Delta, -100).Success.ShouldBeFalse();
        CadLengthen.Apply(Line(), P(95, 0), CadLengthenMode.Percent, 0).Success.ShouldBeFalse();
        CadLengthen.Apply(Line(), P(95, 0), CadLengthenMode.Total, -5).Success.ShouldBeFalse();
    }

    [Fact]
    public void Line_dynamic_projects_the_target_onto_the_line()
    {
        var line = Ok<CadLine>(CadLengthen.Dynamic(Line(), P(95, 0), P(60, 5)));

        line.End.X.ShouldBe(60, Tol);
        line.End.Y.ShouldBe(0, Tol);
    }

    // ------------------------------------------------------------------------------------------------ luk

    [Fact]
    public void Arc_delta_extends_along_its_circle()
    {
        var arc = new CadArc(1, "0", P(0, 0), 10, 0, 90);

        var result = Ok<CadArc>(CadLengthen.Apply(arc, P(0, 10), CadLengthenMode.Delta, 5 * Math.PI));

        result.StartAngle.ShouldBe(0, Tol);
        result.EndAngle.ShouldBe(180, Tol);
        result.Radius.ShouldBe(10, Tol);
    }

    [Fact]
    public void Arc_that_would_become_a_full_circle_is_refused()
    {
        var arc = new CadArc(1, "0", P(0, 0), 10, 0, 90);

        CadLengthen.Apply(arc, P(0, 10), CadLengthenMode.Delta, 15 * Math.PI).Success.ShouldBeFalse();
    }

    [Fact]
    public void Arc_dynamic_moves_the_end_to_target_angle()
    {
        var arc = new CadArc(1, "0", P(0, 0), 10, 0, 90);

        var result = Ok<CadArc>(CadLengthen.Dynamic(arc, P(0, 10), P(-20, 20)));

        result.EndAngle.ShouldBe(135, 1e-6);
        result.StartAngle.ShouldBe(0, Tol);
    }

    [Fact]
    public void Arc_start_end_can_be_shortened_from_the_start()
    {
        var arc = new CadArc(1, "0", P(0, 0), 10, 0, 90);

        var result = Ok<CadArc>(CadLengthen.Apply(arc, P(10, 0), CadLengthenMode.Total, 2.5 * Math.PI));

        result.EndAngle.ShouldBe(90, Tol);
        result.StartAngle.ShouldBe(45, Tol);
    }

    // ------------------------------------------------------------------------------------------------ polilinija

    [Fact]
    public void Polyline_changes_only_the_end_segment_and_continues_the_width_taper()
    {
        var pl = new CadPolyline(
            1,
            "0",
            [new CadVertex(0, 0, 0, 3, 3), new CadVertex(50, 0, 0, 10, 20), new CadVertex(50, 50, 0)],
            false);

        var result = Ok<CadPolyline>(CadLengthen.Apply(pl, P(50, 48), CadLengthenMode.Delta, 25));

        result.Vertices.Count.ShouldBe(3);
        result.Vertices[2].X.ShouldBe(50, Tol);
        result.Vertices[2].Y.ShouldBe(75, Tol);
        Widths(result.Vertices[0], 3, 3);
        Widths(result.Vertices[1], 10, 25);
    }

    [Fact]
    public void Polyline_start_extension_moves_first_vertex_and_scales_start_width()
    {
        var pl = new CadPolyline(1, "0", [new CadVertex(0, 0, 0, 4, 8), new CadVertex(50, 0, 0)], false);

        var result = Ok<CadPolyline>(CadLengthen.Apply(pl, P(2, 0), CadLengthenMode.Delta, 10));

        result.Vertices[0].X.ShouldBe(-10, Tol);
        Widths(result.Vertices[0], 3.2, 8);
        result.Vertices[1].X.ShouldBe(50, Tol);
    }

    [Fact]
    public void Polyline_arc_end_segment_grows_along_its_circle()
    {
        var pl = new CadPolyline(1, "0", [new CadVertex(0, 0, 1, 0, 6), new CadVertex(20, 0, 0)], false);

        var result = Ok<CadPolyline>(CadLengthen.Apply(pl, P(20, 0), CadLengthenMode.Delta, 5 * Math.PI));

        result.Vertices[0].Bulge.ShouldBe(Math.Tan(3 * Math.PI / 8), 1e-6);
        result.Vertices[1].X.ShouldBe(10, 1e-6);
        result.Vertices[1].Y.ShouldBe(10, 1e-6);
        Widths(result.Vertices[0], 0, 9);
    }

    [Fact]
    public void Polyline_shortening_beyond_the_end_segment_is_refused()
    {
        var pl = new CadPolyline(1, "0", [new CadVertex(0, 0, 0), new CadVertex(50, 0, 0), new CadVertex(50, 50, 0)], false);

        var r = CadLengthen.Apply(pl, P(50, 48), CadLengthenMode.Delta, -60);

        r.Success.ShouldBeFalse();
        r.Failure!.ShouldContain("krajnjeg segmenta");
    }

    [Fact]
    public void Polyline_total_changes_by_the_difference_on_the_end_segment()
    {
        var pl = new CadPolyline(1, "0", [new CadVertex(0, 0, 0), new CadVertex(50, 0, 0), new CadVertex(50, 50, 0)], false);

        var result = Ok<CadPolyline>(CadLengthen.Apply(pl, P(50, 48), CadLengthenMode.Total, 120));

        result.Vertices[2].Y.ShouldBe(70, Tol);
    }

    [Fact]
    public void Closed_polyline_and_circle_are_refused()
    {
        var closed = new CadPolyline(1, "0", [new CadVertex(0, 0, 0), new CadVertex(10, 0, 0), new CadVertex(10, 10, 0)], true);

        CadLengthen.Apply(closed, P(0, 0), CadLengthenMode.Delta, 5).Success.ShouldBeFalse();
        CadLengthen.Apply(new CadCircle(1, "0", P(0, 0), 5), P(5, 0), CadLengthenMode.Delta, 5).Success.ShouldBeFalse();
    }

    // ------------------------------------------------------------------------------------------------ spline

    private static CadSpline Spline() => new(1, "0", 1, [0, 0, 1, 1], [P(0, 0), P(10, 0)], null, false, [P(0, 0), P(10, 0)], 0.001);

    [Fact]
    public void Spline_can_be_shortened_by_length_but_not_extended()
    {
        var shorter = Ok<CadSpline>(CadLengthen.Apply(Spline(), P(10, 0), CadLengthenMode.Delta, -4));
        CadLengthen.TryLength(shorter, out var length).ShouldBeTrue();
        length.ShouldBe(6, 0.01);

    }

    [Fact]
    public void Spline_can_be_extended_along_its_end_tangent()
    {
        var longer = Ok<CadSpline>(CadLengthen.Apply(Spline(), P(10, 0), CadLengthenMode.Delta, 3));
        CadLengthen.TryLength(longer, out var length).ShouldBeTrue();
        length.ShouldBe(13, 0.01);

        var viaDynamic = Ok<CadSpline>(CadLengthen.Dynamic(Spline(), P(10, 0), P(15, 2)));
        CadLengthen.TryLength(viaDynamic, out var dynamicLength).ShouldBeTrue();
        dynamicLength.ShouldBe(15, 0.01);
    }

    // ------------------------------------------------------------------------------------------------ Undo + DXF

    [Fact]
    public void Edit_is_one_undo_step_and_survives_dxf()
    {
        var doc = new CadDocument();
        var pl = (CadPolyline)doc.Add(new CadPolyline(0, "0", [new CadVertex(0, 0, 0, 4, 8), new CadVertex(50, 0, 0)], false));
        var result = Ok<CadPolyline>(CadLengthen.Apply(pl, P(2, 0), CadLengthenMode.Delta, 10));

        doc.ApplyEdit([], [], [result], "LENGTHEN");

        var path = Path.Combine(_dir, "len.dxf");
        var written = CadDxfWriter.Write(doc, path, acknowledgeUnsupported: true);
        written.Success.ShouldBeTrue(written.Error);
        var read = CadDxfReader.Read(path);
        read.Success.ShouldBeTrue(read.Error);
        var back = read.Document!.Entities.OfType<CadPolyline>().ShouldHaveSingleItem();
        back.Vertices[0].X.ShouldBe(-10, Tol);
        Widths(back.Vertices[0], 3.2, 8);

        doc.Undo();
        doc.Entities.OfType<CadPolyline>().Single().Vertices[0].X.ShouldBe(0, Tol);
        doc.Redo();
        doc.Entities.OfType<CadPolyline>().Single().Vertices[0].X.ShouldBe(-10, Tol);
    }
}
