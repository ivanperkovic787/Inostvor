using Inostvor.Cad;
using Inostvor.Cad.Dxf;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>SPLINE kroz fit točke (naredba SPLINE): interpolacija, tangente, zatvaranje i zapis u DXF.</summary>
public sealed class CadSplineFitTests : IDisposable
{
    private const double Tol = 1e-6;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-cad-spline-" + Guid.NewGuid().ToString("N"));

    public CadSplineFitTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, true);
        }
    }

    private static CadPoint[] Wave() => [new CadPoint(0, 0), new CadPoint(10, 10), new CadPoint(20, 0), new CadPoint(30, 10), new CadPoint(40, 0)];

    private static CadSpline Fit(IReadOnlyList<CadPoint> points, bool closed = false, CadPoint? start = null, CadPoint? end = null)
    {
        CadSplineFit.TryFit("0", points, closed, start, end, out var spline, out var error).ShouldBeTrue(error);
        return spline.ShouldNotBeNull();
    }

    [Fact]
    public void Spline_ProlaziKrozSveFitTocke()
    {
        var spline = Fit(Wave());

        foreach (var p in Wave())
        {
            spline.DistanceTo(p).ShouldBeLessThan(0.01);
        }

        spline.Degree.ShouldBe(3);
        spline.IsRational.ShouldBeFalse();
        spline.Approximation[0].X.ShouldBe(0, Tol);
        spline.Approximation[^1].X.ShouldBe(40, Tol);
        CadSplineFit.IsWritable(spline).ShouldBeTrue();
    }

    [Fact]
    public void Spline_DvijeTocke_JeRavnaKrivulja()
    {
        var spline = Fit([new CadPoint(0, 0), new CadPoint(10, 0)]);

        spline.DistanceTo(new CadPoint(5, 0)).ShouldBe(0, 1e-9);
        spline.Bounds.MaxY.ShouldBe(0, 1e-9);
        spline.Bounds.MaxX.ShouldBe(10, 1e-9);
    }

    [Fact]
    public void Spline_ZadanaPocetnaTangenta_OkomitaNaTetivu()
    {
        var spline = Fit(Wave(), start: new CadPoint(0, 1));

        spline.ControlPoints[1].X.ShouldBe(0, Tol);
        spline.ControlPoints[1].Y.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void Spline_Zatvoren_ZavrsavaNaPocetkuIProlaziKrozTocke()
    {
        CadPoint[] square = [new CadPoint(0, 0), new CadPoint(10, 0), new CadPoint(10, 10), new CadPoint(0, 10)];

        var spline = Fit(square, closed: true);

        spline.Closed.ShouldBeTrue();
        spline.Approximation[0].X.ShouldBe(spline.Approximation[^1].X, Tol);
        spline.Approximation[0].Y.ShouldBe(spline.Approximation[^1].Y, Tol);
        foreach (var p in square)
        {
            spline.DistanceTo(p).ShouldBeLessThan(0.01);
        }
    }

    [Fact]
    public void Spline_PremaloTocaka_Odbija()
    {
        CadSplineFit.TryFit("0", [new CadPoint(1, 1)], false, null, null, out var s1, out var e1).ShouldBeFalse();
        s1.ShouldBeNull();
        e1.ShouldNotBeNull();
        CadSplineFit.TryFit("0", [new CadPoint(0, 0), new CadPoint(5, 5)], true, null, null, out _, out _).ShouldBeFalse();
        CadSplineFit.TryFit("0", [new CadPoint(2, 2), new CadPoint(2, 2)], false, null, null, out _, out _).ShouldBeFalse();
    }

    [Fact]
    public void IsWritable_NekubicniSplineNijeZapisiv()
    {
        var linear = new CadSpline(1, "0", 1, [0, 0, 1, 1], [new CadPoint(0, 0), new CadPoint(10, 0)], null, false, [new CadPoint(0, 0), new CadPoint(10, 0)], 0.001);

        CadSplineFit.IsWritable(linear).ShouldBeFalse();
    }

    [Fact]
    public void Dxf_NacrtaniSpline_ZapisujeSeIVracaSeSKontrolnimTockama()
    {
        var doc = new CadDocument();
        doc.Add(Fit(Wave()));
        var path = Path.Combine(_dir, "spline.dxf");

        var written = CadDxfWriter.Write(doc, path, acknowledgeUnsupported: true);

        written.Success.ShouldBeTrue(written.Error);
        var read = CadDxfReader.Read(path);
        read.Success.ShouldBeTrue(read.Error);
        var back = read.Document!.Entities.OfType<CadSpline>().ShouldHaveSingleItem();
        back.Degree.ShouldBe(3);
        back.ControlPoints.Count.ShouldBe(doc.Entities.OfType<CadSpline>().Single().ControlPoints.Count);
        foreach (var p in Wave())
        {
            back.DistanceTo(p).ShouldBeLessThan(0.05);
        }
    }

    [Fact]
    public void Dxf_NekubicniSpline_IzvozJeIpakOdbijen()
    {
        var doc = new CadDocument();
        doc.Add(new CadSpline(0, "0", 1, [0, 0, 1, 1], [new CadPoint(0, 0), new CadPoint(10, 0)], null, false, [new CadPoint(0, 0), new CadPoint(10, 0)], 0.001));

        var written = CadDxfWriter.Write(doc, Path.Combine(_dir, "odbijen.dxf"), acknowledgeUnsupported: true);

        written.Success.ShouldBeFalse();
        written.Error.ShouldNotBeNull().ShouldContain("SPLINE");
    }
}
