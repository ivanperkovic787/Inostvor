using Inostvor.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>SPLINE u naredbama izmjene: TRIM, EXTEND, FILLET, OFFSET, MOVE/ROTATE/MIRROR (kubični neracionalni spline iz naredbe SPLINE).</summary>
public sealed class CadSplineEditTests
{
    private const double Tol = 1e-6;

    private static CadSpline Arch()
    {
        CadSplineFit.TryFit("0", [new CadPoint(0, 0), new CadPoint(20, 20), new CadPoint(40, 0)], false, null, null, out var spline, out var error).ShouldBeTrue(error);
        return spline.ShouldNotBeNull();
    }

    private static CadLine Vertical(double x) => new(0, "0", new CadPoint(x, -200), new CadPoint(x, 200));

    private static (CadDocument Doc, CadSpline Spline) DocWith(params CadEntity[] others)
    {
        var doc = new CadDocument();
        doc.Add(Arch());
        foreach (var other in others)
        {
            doc.Add(other);
        }

        return (doc, doc.Entities.OfType<CadSpline>().Single());
    }

    [Fact]
    public void Trim_Spline_UklanjaDioDoSjecista()
    {
        var (doc, spline) = DocWith(Vertical(10));
        var click = spline.Approximation.First(p => p.X > 3);

        var result = CadTrim.Trim(doc, spline, click);

        result.Success.ShouldBeTrue(result.Failure);
        var piece = result.Pieces.ShouldHaveSingleItem().ShouldBeOfType<CadSpline>();
        piece.Approximation[0].X.ShouldBe(10, 0.05);
        piece.Approximation[^1].X.ShouldBe(40, Tol);
        piece.DistanceTo(spline.Approximation.First(p => p.X > 30)).ShouldBeLessThan(0.05);
        CadSplineFit.IsWritable(piece).ShouldBeTrue();
    }

    [Fact]
    public void Trim_Spline_SrednjiDioMedjuDvijeGranice_OstajuDvaDijela()
    {
        var (doc, spline) = DocWith(Vertical(10), Vertical(30));
        var click = spline.Approximation.OrderBy(p => Math.Abs(p.X - 20)).First();

        var result = CadTrim.Trim(doc, spline, click);

        result.Success.ShouldBeTrue(result.Failure);
        result.Pieces.Count.ShouldBe(2);
        var first = result.Pieces[0].ShouldBeOfType<CadSpline>();
        var second = result.Pieces[1].ShouldBeOfType<CadSpline>();
        first.Approximation[^1].X.ShouldBe(10, 0.05);
        second.Approximation[0].X.ShouldBe(30, 0.05);
    }

    [Fact]
    public void Trim_Spline_BezGranice_Odbija()
    {
        var (doc, spline) = DocWith();

        CadTrim.Trim(doc, spline, spline.Approximation[3]).Success.ShouldBeFalse();
    }

    [Fact]
    public void Extend_Spline_ProduzujeKrajPrirodnimNastavkomDoRuba()
    {
        var (doc, spline) = DocWith(Vertical(45));

        var result = CadTrim.Extend(doc, spline, new CadPoint(40, 0));

        result.Success.ShouldBeTrue(result.Failure);
        var extended = result.Pieces.ShouldHaveSingleItem().ShouldBeOfType<CadSpline>();
        extended.Approximation[0].X.ShouldBe(0, Tol);
        extended.Approximation[0].Y.ShouldBe(0, Tol);
        extended.Approximation[^1].X.ShouldBe(45, 0.1);
        CadSplineFit.IsWritable(extended).ShouldBeTrue();
    }

    [Fact]
    public void Fillet_DuzinaISpline_DajeTangentniLukITrimaOba()
    {
        var (doc, spline) = DocWith();
        var line = new CadLine(7, "0", new CadPoint(-30, 0), new CadPoint(30, 0));
        _ = doc;

        var result = CadCorners.FilletLines(line, new CadPoint(20, 0), spline, spline.Approximation.First(p => p.Y > 12), 5, trim: true);

        result.Success.ShouldBeTrue(result.Failure);
        var arc = result.Add.ShouldHaveSingleItem().ShouldBeOfType<CadArc>();
        arc.Radius.ShouldBe(5, Tol);
        arc.Center.Y.ShouldBe(5, 0.01);
        var trimmedLine = result.Replace.OfType<CadLine>().ShouldHaveSingleItem();
        trimmedLine.Start.X.ShouldBeGreaterThan(0);
        trimmedLine.End.X.ShouldBe(30, Tol);
        var trimmedSpline = result.Replace.OfType<CadSpline>().ShouldHaveSingleItem();
        var start = trimmedSpline.Approximation[0];
        var distance = Math.Sqrt(Math.Pow(start.X - arc.Center.X, 2) + Math.Pow(start.Y - arc.Center.Y, 2));
        distance.ShouldBe(5, 0.05);
    }

    [Fact]
    public void Fillet_Spline_PolumjerNula_SkracujeDoSjecistaBezLuka()
    {
        var spline = Arch();
        var line = new CadLine(7, "0", new CadPoint(-30, 0), new CadPoint(30, 0));

        var result = CadCorners.FilletLines(line, new CadPoint(20, 0), spline, spline.Approximation[3], 0, trim: true);

        result.Success.ShouldBeTrue(result.Failure);
        result.Add.ShouldBeEmpty();
    }

    [Fact]
    public void Move_Spline_PomiceKontrolneTockeIAproksimaciju()
    {
        var spline = Arch() with { Id = 4 };

        var moved = CadTransforms.Move(spline, 5, 7).ShouldBeOfType<CadSpline>();

        moved.Id.ShouldBe(4);
        moved.ControlPoints[0].X.ShouldBe(spline.ControlPoints[0].X + 5, Tol);
        moved.ControlPoints[0].Y.ShouldBe(spline.ControlPoints[0].Y + 7, Tol);
        moved.Approximation[^1].X.ShouldBe(spline.Approximation[^1].X + 5, Tol);
        CadSplineFit.IsWritable(moved).ShouldBeTrue();
    }

    [Fact]
    public void Mirror_Spline_ZrcaliKrajeKrozOs()
    {
        var spline = Arch();

        var mirrored = CadTransforms.Mirror(spline, new CadPoint(0, 0), new CadPoint(1, 0)).ShouldBeOfType<CadSpline>();

        mirrored.Approximation[1].Y.ShouldBe(-spline.Approximation[1].Y, Tol);
        mirrored.Approximation[^1].X.ShouldBe(40, Tol);
    }

    [Fact]
    public void Offset_Spline_DajeSplineNaUdaljenostiOdmaka()
    {
        var spline = Arch();

        var offset = CadOffset.TryOffset(spline, new CadPoint(20, 60), 2, out var reason).ShouldBeOfType<CadSpline>(reason);

        offset.DistanceTo(new CadPoint(20, 22)).ShouldBeLessThan(0.2);
        var middle = offset.Approximation[offset.Approximation.Count / 2];
        spline.DistanceTo(middle).ShouldBe(2, 0.1);
        middle.Y.ShouldBeGreaterThan(spline.Approximation[spline.Approximation.Count / 2].Y);
    }
}
