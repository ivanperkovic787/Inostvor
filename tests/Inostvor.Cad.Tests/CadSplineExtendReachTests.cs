using Inostvor.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>EXTEND otvorenog splinea: produljenje mora doseći daleki rub (polinomno ili ravno po tangenti).</summary>
public sealed class CadSplineExtendReachTests
{
    [Fact]
    public void ExtendEnd_DosezeDalekiRub()
    {
        CadPoint[] through = [new(0, 0), new(10, 6), new(20, 0)];
        CadSplineFit.TryFit("0", through, false, null, null, out var spline, out var error).ShouldBeTrue(error);
        spline.ShouldNotBeNull();

        var boundary = CadSnap.Prim.Seg(new CadPoint(60, -500), new CadPoint(60, 500));
        var extended = CadSplineOps.ExtendEnd(spline, [boundary]);

        extended.ShouldNotBeNull();
        var end = CadSplineOps.PointAt(extended, CadSplineOps.DomainEnd(extended));
        end.X.ShouldBe(60, 1e-6);
    }

    [Fact]
    public void Gripovi_Spline_SuKontrolneTocke_APovlacenjeJePomice()
    {
        CadPoint[] through = [new(0, 0), new(10, 6), new(20, 0)];
        CadSplineFit.TryFit("0", through, false, null, null, out var spline, out var error).ShouldBeTrue(error);
        spline.ShouldNotBeNull();

        CadGrips.Of(spline).Count.ShouldBe(spline.ControlPoints.Count);

        var moved = CadGrips.Stretch(spline, 1, new CadPoint(5, 50)).ShouldBeOfType<CadSpline>();
        moved.ControlPoints.Count.ShouldBe(spline.ControlPoints.Count);
        moved.ControlPoints[1].X.ShouldBe(5, 1e-9);
        moved.ControlPoints[1].Y.ShouldBe(50, 1e-9);
        moved.ControlPoints[0].ShouldBe(spline.ControlPoints[0]);
    }
}
