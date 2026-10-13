using Inostvor.Core.Model.Import;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Import.Common.Tests;

/// <summary>
/// E1 / T-E4 (docs/design/E1-ELIPSA-PLAN.md): zajednička pretvorba eliptičnog luka nad SINTETSKIM primitivom.
/// Elipsa a = 20, b = 8, rotacija 30°, središte (5, −3). Granice zadane kao POLARNI kut (semantika netDxf-a):
/// ispravna točka je na parametru t = atan2(a·sin θ, b·cos θ).
/// Korak A: T-E4a bio je CRVEN (polarni kut korišten kao parametar). Korak B: konstruktor dobiva izričitu semantiku
/// granica (mehanička prilagodba, C) i dodan je T-E4b — isti luk zadan kao PARAMETAR daje iste točke.
/// </summary>
public sealed class CadEllipseTests
{
    private const double A = 20.0;
    private const double B = 8.0;
    private const double RotationDeg = 30.0;
    private const double Cx = 5.0;
    private const double Cy = -3.0;
    private const double Tolerance = 1e-9;

    private static CadEllipse Ellipse(double startDeg, double endDeg, bool isFull = false)
        => Ellipse(CadEllipseBounds.PolarAngleDegrees, startDeg, endDeg, isFull);

    private static CadEllipse Ellipse(CadEllipseBounds bounds, double start, double end, bool isFull = false)
        => new("E", "0", false, true, new CadPoint3(0, 0, 1), "Ellipse",
            new CadPoint3(Cx, Cy, 0), 2 * A, 2 * B, RotationDeg, bounds, start, end, isFull);

    private static ImportedEntity Convert(CadEllipse ellipse)
        => CadConversion.Convert(new CadDocument(CadUnits.Millimeters, "Millimeters", [ellipse]), ImportSettings.Default)
            .Entities.ShouldHaveSingleItem();

    /// <summary>Točka elipse za PARAMETAR t.</summary>
    private static Point2 AtParameter(double t)
    {
        var r = RotationDeg * Math.PI / 180.0;
        var x = A * Math.Cos(t);
        var y = B * Math.Sin(t);
        return new Point2(Cx + (x * Math.Cos(r)) - (y * Math.Sin(r)), Cy + (x * Math.Sin(r)) + (y * Math.Cos(r)));
    }

    /// <summary>Parametar točke koja leži pod polarnim kutom θ (stupnjevi, lokalni okvir).</summary>
    private static double ParameterOfPolar(double thetaDeg)
    {
        var theta = thetaDeg * Math.PI / 180.0;
        return Math.Atan2(A * Math.Sin(theta), B * Math.Cos(theta));
    }

    private static double Distance(Point2 p, Point2 q) => Math.Sqrt(((p.X - q.X) * (p.X - q.X)) + ((p.Y - q.Y) * (p.Y - q.Y)));

    /// <summary>T-E4a — CRVEN do ispravka: luk 45° → 112,5° (polarni kutovi, izvan osi).</summary>
    [Fact]
    public void T_E4a_LukIzvanOsi_PolarniKut_KrajeviNaIspravnomParametru()
    {
        var e = Convert(Ellipse(45.0, 112.5));

        Distance(e.Segments[0].StartPoint, AtParameter(ParameterOfPolar(45.0))).ShouldBeLessThan(Tolerance, "početak");
        Distance(e.Segments[^1].EndPoint, AtParameter(ParameterOfPolar(112.5))).ShouldBeLessThan(Tolerance, "kraj");
    }

    /// <summary>T-E4b — isti luk zadan kao PARAMETAR (semantika DXF-a / ACadSharp) daje iste krajeve kao polarni kut.</summary>
    [Fact]
    public void T_E4b_LukIzvanOsi_Parametar_IstiKrajeviKaoPolarniKut()
    {
        var byParameter = Convert(Ellipse(CadEllipseBounds.ParameterRadians, ParameterOfPolar(45.0), ParameterOfPolar(112.5)));
        var byPolar = Convert(Ellipse(CadEllipseBounds.PolarAngleDegrees, 45.0, 112.5));

        Distance(byParameter.Segments[0].StartPoint, AtParameter(ParameterOfPolar(45.0))).ShouldBeLessThan(Tolerance, "početak");
        Distance(byParameter.Segments[^1].EndPoint, AtParameter(ParameterOfPolar(112.5))).ShouldBeLessThan(Tolerance, "kraj");
        Distance(byParameter.Segments[0].StartPoint, byPolar.Segments[0].StartPoint).ShouldBeLessThan(Tolerance, "ista točka obje semantike");
    }

    /// <summary>T-E4c' — kontrola: na osima parametar 0 → π daje iste krajeve kao polarni kut 0° → 180°.</summary>
    [Fact]
    public void T_E4c_LukNaOsima_ParametarIstiKaoKut()
    {
        var e = Convert(Ellipse(CadEllipseBounds.ParameterRadians, 0.0, Math.PI));

        Distance(e.Segments[0].StartPoint, AtParameter(0.0)).ShouldBeLessThan(Tolerance, "početak");
        Distance(e.Segments[^1].EndPoint, AtParameter(Math.PI)).ShouldBeLessThan(Tolerance, "kraj");
    }

    /// <summary>T-E4c — kontrola (zelena prije i poslije): na osima se kut i parametar podudaraju.</summary>
    [Fact]
    public void T_E4c_LukNaOsima_KrajeviNaOsi()
    {
        var e = Convert(Ellipse(0.0, 180.0));

        Distance(e.Segments[0].StartPoint, AtParameter(0.0)).ShouldBeLessThan(Tolerance, "početak");
        Distance(e.Segments[^1].EndPoint, AtParameter(Math.PI)).ShouldBeLessThan(Tolerance, "kraj");
    }

    /// <summary>T-E4d — kontrola (zelena prije i poslije): puna elipsa je zatvorena i ostaje na krivulji.</summary>
    [Fact]
    public void T_E4d_PunaElipsa_ZatvorenaINaKrivulji()
    {
        var e = Convert(Ellipse(0.0, 0.0, isFull: true));

        Distance(e.Segments[^1].EndPoint, e.Segments[0].StartPoint).ShouldBeLessThan(Tolerance, "zatvorenost");
        Distance(e.Segments[0].StartPoint, AtParameter(0.0)).ShouldBeLessThan(Tolerance, "početak na t = 0");
    }
}
