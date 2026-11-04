using Inostvor.Cad;
using Inostvor.Cad.Dxf;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Zatvorenost splinea kroz DXF, opći NURBS (racionalni, nekorišteni čvorovi), odbijanje periodičnih te FILLET s R=0.</summary>
public sealed class CadSplineClosedNurbsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-cad-nurbs-" + Guid.NewGuid().ToString("N"));

    public CadSplineClosedNurbsTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, true);
        }
    }

    private static CadSpline Ring()
    {
        CadSplineFit.TryFit("0", [new CadPoint(0, 0), new CadPoint(10, 0), new CadPoint(10, 10), new CadPoint(0, 10)], true, null, null, out var s, out var e).ShouldBeTrue(e);
        return s.ShouldNotBeNull();
    }

    private static CadSpline Open()
    {
        CadSplineFit.TryFit("0", [new CadPoint(0, 0), new CadPoint(10, 10), new CadPoint(20, 0), new CadPoint(30, 10)], false, null, null, out var s, out var e).ShouldBeTrue(e);
        return s.ShouldNotBeNull();
    }

    /// <summary>Četvrtina kružnice polumjera 10 kao racionalni kvadratni NURBS.</summary>
    private static CadSpline QuarterCircle(int id = 0)
    {
        var w = Math.Sqrt(0.5);
        CadPoint[] control = [new CadPoint(10, 0), new CadPoint(10, 10), new CadPoint(0, 10)];
        double[] weights = [1, w, 1];
        var approx = new List<CadPoint>();
        for (var i = 0; i <= 64; i++)
        {
            var t = i / 64.0;
            var b0 = (1 - t) * (1 - t);
            var b1 = 2 * t * (1 - t);
            var b2 = t * t;
            var den = (b0 * weights[0]) + (b1 * weights[1]) + (b2 * weights[2]);
            approx.Add(new CadPoint(
                ((b0 * weights[0] * control[0].X) + (b1 * weights[1] * control[1].X) + (b2 * weights[2] * control[2].X)) / den,
                ((b0 * weights[0] * control[0].Y) + (b1 * weights[1] * control[1].Y) + (b2 * weights[2] * control[2].Y)) / den));
        }

        return new CadSpline(id, "0", 2, [0, 0, 0, 1, 1, 1], control, weights, false, approx, 0.001);
    }

    private string RoundTrip(CadDocument doc, string name)
    {
        var path = Path.Combine(_dir, name);
        var written = CadDxfWriter.Write(doc, path, acknowledgeUnsupported: true);
        written.Success.ShouldBeTrue(written.Error);
        return path;
    }

    private static CadSpline ReadSpline(string path)
    {
        var read = CadDxfReader.Read(path);
        read.Success.ShouldBeTrue(read.Error);
        var why = string.Join("; ", read.Document!.Unsupported.Select(u => u.TypeName + ": " + u.Reason));
        return read.Document.Entities.OfType<CadSpline>().ShouldHaveSingleItem(why);
    }

    [Fact]
    public void Dxf_ZatvoreniSpline_ZastavicaPrezivljavaExportImportExport()
    {
        var doc = new CadDocument();
        doc.Add(Ring());

        var first = ReadSpline(RoundTrip(doc, "a.dxf"));
        first.Closed.ShouldBeTrue();

        var doc2 = new CadDocument();
        doc2.Add(first);
        var second = ReadSpline(RoundTrip(doc2, "b.dxf"));
        second.Closed.ShouldBeTrue();
        second.ControlPoints.Count.ShouldBe(first.ControlPoints.Count);
    }

    [Fact]
    public void Dxf_OtvoreniSpline_OstajeOtvoren()
    {
        var doc = new CadDocument();
        doc.Add(Open());

        ReadSpline(RoundTrip(doc, "open.dxf")).Closed.ShouldBeFalse();
    }

    [Fact]
    public void Dxf_ZatvoreniSplineNakonTransformacija_OstajeZatvorenPoslijeSpremanja()
    {
        var ring = Ring();
        var moved = (CadSpline)CadTransforms.Move(ring, 5, 5)!;
        var rotated = (CadSpline)CadTransforms.Rotate(ring, new CadPoint(0, 0), 0.7)!;
        var scaled = (CadSpline)CadTransforms.Scale(ring, new CadPoint(0, 0), 2)!;
        var mirrored = (CadSpline)CadTransforms.Mirror(ring, new CadPoint(0, 0), new CadPoint(1, 0))!;

        foreach (var s in new[] { moved, rotated, scaled, mirrored })
        {
            s.Closed.ShouldBeTrue();
            var doc = new CadDocument();
            doc.Add(s);
            ReadSpline(RoundTrip(doc, "t" + Guid.NewGuid().ToString("N") + ".dxf")).Closed.ShouldBeTrue();
        }
    }

    [Fact]
    public void Offset_ZatvorenogSplinea_OstajeZatvoren()
    {
        var result = CadOffset.TryOffset(Ring(), new CadPoint(5, 5), 1, out var reason);

        result.ShouldBeOfType<CadSpline>(reason).Closed.ShouldBeTrue();
    }

    [Fact]
    public void Nurbs_RacionalniSpline_JeValjan()
    {
        CadNurbs.TryValidate(QuarterCircle(), out var reason).ShouldBeTrue(reason);
    }

    [Fact]
    public void Trim_RacionalniSpline_SijeceSeKaoOstali()
    {
        var doc = new CadDocument();
        var arc = doc.Add(QuarterCircle());
        var edge = doc.Add(new CadLine(0, "0", new CadPoint(7, -1), new CadPoint(7, 20)));

        var result = CadTrim.Trim(doc, arc, new CadPoint(10, 0.1), [edge.Id]);

        result.Success.ShouldBeTrue(result.Failure);
        var piece = result.Pieces.OfType<CadSpline>().ShouldHaveSingleItem();
        piece.Weights.ShouldNotBeNull();
        piece.Bounds.MaxX.ShouldBeLessThanOrEqualTo(7 + 0.01);
    }

    [Fact]
    public void Periodicni_Spline_OdbijenJasnomPorukomIOriginalNepromijenjen()
    {
        var p = QuarterCircle() with { Periodic = true };
        CadNurbs.TryValidate(p, out var reason).ShouldBeFalse();
        reason.ShouldNotBeNullOrWhiteSpace();

        var doc = new CadDocument();
        var spline = doc.Add(p);
        var edge = doc.Add(new CadLine(0, "0", new CadPoint(7, -1), new CadPoint(7, 20)));
        var before = doc.Entities.Count;

        var trim = CadTrim.Trim(doc, spline, new CadPoint(10, 0.1), [edge.Id]);

        trim.Success.ShouldBeFalse();
        trim.Failure.ShouldNotBeNullOrWhiteSpace();
        CadOffset.TryOffset(p, new CadPoint(0, 0), 1, out var offsetReason).ShouldBeNull();
        offsetReason.ShouldNotBeNullOrWhiteSpace();
        doc.Entities.Count.ShouldBe(before);
        doc.Entities.OfType<CadSpline>().Single().ShouldBe(spline);
    }

    [Fact]
    public void Extend_ZatvorenogSplinea_Odbijen()
    {
        var doc = new CadDocument();
        var ring = doc.Add(Ring());
        var edge = doc.Add(new CadLine(0, "0", new CadPoint(100, -100), new CadPoint(100, 100)));

        var result = CadTrim.Extend(doc, ring, new CadPoint(10, 5), [edge.Id]);

        result.Success.ShouldBeFalse();
        result.Failure.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public void Stretch_Spline_ZadrzavaDegreeIZatvorenost()
    {
        var ring = Ring();
        var window = new CadBounds(-1, -1, 5, 11);

        var result = CadStretch.Stretch(ring, [window], 0, 3).ShouldBeOfType<CadSpline>();

        result.Closed.ShouldBeTrue();
        result.Degree.ShouldBe(ring.Degree);
        result.Knots.Count.ShouldBe(ring.Knots.Count);
    }

    [Fact]
    public void FilletR0_DuzinaDuzina_ProdljuzujeDoSjecista_BezLuka()
    {
        var a = new CadLine(1, "0", new CadPoint(0, 0), new CadPoint(5, 0));
        var b = new CadLine(2, "0", new CadPoint(10, -5), new CadPoint(10, 5));

        var r = CadCorners.FilletLines(a, new CadPoint(2, 0), b, new CadPoint(10, 3), 0, true);

        r.Success.ShouldBeTrue(r.Failure);
        r.Add.ShouldBeEmpty();
        r.Replace.OfType<CadLine>().Count().ShouldBe(2);
        r.Replace.OfType<CadLine>().First(l => l.Id == 1).End.X.ShouldBe(10, 1e-6);
    }

    [Fact]
    public void FilletR0_DuzinaKruznica_PrilagodavaDoSjecista()
    {
        var line = new CadLine(1, "0", new CadPoint(-20, 0), new CadPoint(-5, 0));
        var circle = new CadCircle(2, "0", new CadPoint(0, 0), 10);

        var r = CadCorners.FilletLines(line, new CadPoint(-18, 0), circle, new CadPoint(-10, 0), 0, true);

        r.Success.ShouldBeTrue(r.Failure);
        r.Add.ShouldBeEmpty();
        var l = r.Replace.OfType<CadLine>().Single();
        Math.Max(l.Start.X, l.End.X).ShouldBe(-10, 1e-6);
    }

    [Fact]
    public void FilletR0_DuzinaSpline_KracaDoSjecista()
    {
        var spline = QuarterCircle(2);
        var line = new CadLine(1, "0", new CadPoint(0, 0), new CadPoint(20, 20));

        var r = CadCorners.FilletLines(line, new CadPoint(2, 2), spline, new CadPoint(10, 1), 0, true);

        r.Success.ShouldBeTrue(r.Failure);
        r.Add.ShouldBeEmpty();
        r.Replace.Count.ShouldBe(2);
    }

    [Fact]
    public void FilletR0_ParalelneDuzine_NemaRjesenja_PorukaIBezPromjene()
    {
        var a = new CadLine(1, "0", new CadPoint(0, 0), new CadPoint(5, 0));
        var b = new CadLine(2, "0", new CadPoint(0, 3), new CadPoint(5, 3));

        var r = CadCorners.FilletLines(a, new CadPoint(2, 0), b, new CadPoint(2, 3), 0, true);

        r.Success.ShouldBeFalse();
        r.Failure.ShouldNotBeNullOrWhiteSpace();
        r.Replace.ShouldBeEmpty();
        r.Add.ShouldBeEmpty();
    }

    [Fact]
    public void FilletR0_PeriodicniSpline_OdbijenBezPromjene()
    {
        var periodic = QuarterCircle(2) with { Periodic = true };
        var line = new CadLine(1, "0", new CadPoint(0, 0), new CadPoint(20, 20));

        var r = CadCorners.FilletLines(line, new CadPoint(2, 2), periodic, new CadPoint(10, 1), 0, true);

        r.Success.ShouldBeFalse();
        r.Failure.ShouldNotBeNullOrWhiteSpace();
        r.Replace.ShouldBeEmpty();
    }
}
