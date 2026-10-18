using Inostvor.Core.Model.Import;
using Inostvor.Kernel.Primitives;
using Inostvor.Kernel.Transforms;
using Shouldly;
using Xunit;

namespace Inostvor.Import.Common.Tests;

/// <summary>
/// Common v5.1, korak V2 — podcjelina B (docs/design/R3-DWG-PLAN.md §16.19.4, I-3, I-7 (a)): luk, puna kružnica i
/// bulge-segment pod NEUNIFORMNIM mjerilom INSERT-a. Tolerancija je svjetska (ε = TessellationTolerance/2), N je siguran
/// broj iz §16.19.5.2 s σ̄ ukupne matrice. Odstupanje se mjeri gusto prema PRIPADNOJ tetivi (empirijska provjera,
/// ne dokaz). Očekivani brojevi tetiva izračunati su neovisno (Python, isti propis).
/// </summary>
public sealed class R51NonUniformArcTests
{
    private const double Epsilon = 0.005;
    private const int SamplesPerChord = 64;
    private static readonly CadPoint3 Up = new(0, 0, 1);

    private static CadInsert Insert(IReadOnlyList<CadEntity> children, double sx, double sy)
        => new("I", "0", false, true, Up, "Insert",
            new Lazy<CadBlock>(() => new CadBlock("B", new CadPoint3(0, 0, 0), children)),
            new CadPoint3(0, 0, 0), sx, sy, 0.0);

    private static ImportResult Convert(params CadEntity[] entities)
        => CadConversion.Convert(new CadDocument(CadUnits.Millimeters, "Millimeters", entities), ImportSettings.Default);

    private static double DistanceToSegment(Point2 p, ISegment s)
    {
        var dx = s.EndPoint.X - s.StartPoint.X;
        var dy = s.EndPoint.Y - s.StartPoint.Y;
        var len2 = (dx * dx) + (dy * dy);
        var u = len2 == 0 ? 0 : Math.Clamp((((p.X - s.StartPoint.X) * dx) + ((p.Y - s.StartPoint.Y) * dy)) / len2, 0, 1);
        var qx = s.StartPoint.X + (u * dx) - p.X;
        var qy = s.StartPoint.Y + (u * dy) - p.Y;
        return Math.Sqrt((qx * qx) + (qy * qy));
    }

    /// <summary>Svjetska točka kružnice polumjera r oko ishodišta pod mjerilom (sx, sy), kut φ.</summary>
    private static Func<double, Point2> Curve(double r, double sx, double sy)
        => phi => new Point2(r * Math.Cos(phi) * sx, r * Math.Sin(phi) * sy);

    private static double MaxDeviation(IReadOnlyList<ISegment> segments, double start, double sweep, Func<double, Point2> curve)
    {
        var n = segments.Count;
        var max = 0.0;
        for (var i = 0; i < n; i++)
        {
            for (var j = 1; j < SamplesPerChord; j++)
            {
                var phi = start + (sweep * (i + ((double)j / SamplesPerChord)) / n);
                max = Math.Max(max, DistanceToSegment(curve(phi), segments[i]));
            }
        }

        return max;
    }

    // ------------------------------------------------------------------ T-B1: ARC

    [Theory]
    [InlineData(3.0, 1.0, 44)]
    [InlineData(1.0, 0.2, 25)]
    public void T_B1_LukPodNeuniformnimMjerilom_OdstupanjeUSvijetuIspodEpsilona(double sx, double sy, int expected)
    {
        var arc = new CadArc("A", "0", false, true, Up, "Arc", new CadPoint3(0, 0, 0), 10.0, 0.0, 90.0);
        var r = Convert(Insert([arc], sx, sy));

        var e = r.Entities.ShouldHaveSingleItem();
        e.Segments.Count.ShouldBe(expected);
        MaxDeviation(e.Segments, 0.0, Math.PI / 2, Curve(10.0, sx, sy)).ShouldBeLessThanOrEqualTo(Epsilon);
        r.Warnings.ShouldContain(w => w.Code == ImportWarningCodes.NonUniformScale);
    }

    // ------------------------------------------------------------------ T-B2: puna kružnica

    [Theory]
    [InlineData(3.0, 1.0, 173)]
    [InlineData(1.0, 0.2, 100)]
    [InlineData(2.0, 1.0, 141)] // Nested/insert_nonuniform_scale.dxf (V0: 71 → 141)
    public void T_B2_PunaKruznicaPodNeuniformnimMjerilom_OdstupanjeUSvijetuIspodEpsilona(double sx, double sy, int expected)
    {
        var circle = new CadCircle("C", "0", false, true, Up, "Circle", new CadPoint3(0, 0, 0), 10.0);
        var e = Convert(Insert([circle], sx, sy)).Entities.ShouldHaveSingleItem();

        e.Segments.Count.ShouldBe(expected);
        MaxDeviation(e.Segments, 0.0, Math.Tau, Curve(10.0, sx, sy)).ShouldBeLessThanOrEqualTo(Epsilon);
    }

    // ------------------------------------------------------------------ T-B3: bulge-segment

    [Theory]
    [InlineData(3.0, 1.0, 87)]
    [InlineData(1.0, 0.2, 50)]
    public void T_B3_BulgeSegmentPodNeuniformnimMjerilom_OdstupanjeUSvijetuIspodEpsilona(double sx, double sy, int expected)
    {
        // Polukrug polumjera 10 od (−10, 0) do (10, 0) (bulge 1), središte u ishodištu.
        var poly = new CadPolyline2D("P", "0", false, true, Up, "LwPolyline",
            [new CadPolylineVertex(-10, 0, 1.0), new CadPolylineVertex(10, 0, 0.0)], IsClosed: false);
        var e = Convert(Insert([poly], sx, sy)).Entities.ShouldHaveSingleItem();

        var local = ArcSeg.FromBulge(new Point2(-10, 0), new Point2(10, 0), 1.0);
        e.Segments.Count.ShouldBe(expected);
        MaxDeviation(e.Segments, local.StartAngle, local.SweepAngle, Curve(local.Radius, sx, sy)).ShouldBeLessThanOrEqualTo(Epsilon);
    }

    // ------------------------------------------------------------------ T-B4: konformno ostaje luk; > 4096 odbijeno

    [Fact]
    public void T_B4_KonformnaMatrica_OstajeLuk()
    {
        var circle = new CadCircle("C", "0", false, true, Up, "Circle", new CadPoint3(0, 0, 0), 10.0);
        var e = Convert(Insert([circle], 2.0, 2.0)).Entities.ShouldHaveSingleItem();

        e.Segments.ShouldHaveSingleItem().ShouldBeOfType<ArcSeg>().Radius.ShouldBe(20.0, 1e-12);
    }

    [Fact]
    public void T_B4_ViseOd4096Tetiva_OdbijenoSRazlogom_OstaloNetaknuto()
    {
        var circle = new CadCircle("BIG", "0", false, true, Up, "Circle", new CadPoint3(0, 0, 0), 10000.0);
        var line = new CadLine("L", "0", false, true, Up, "Line", new CadPoint3(0, 0, 0), new CadPoint3(10, 0, 0));
        var r = Convert(Insert([circle, line], 3.0, 1.0));

        r.Entities.ShouldHaveSingleItem().SourceType.ShouldBe("INSERT/LINE");
        var w = r.Warnings.Single(x => x.Handle == "BIG");
        w.Code.ShouldBe(ImportWarningCodes.UnsupportedEntity);
        w.Message.ShouldBe("CIRCLE pod neuniformnom skalom zahtijeva 5442 tetiva (najviše 4096) i preskočen je.");
    }

    [Fact]
    public void T_B4_BulgeIznad4096_OdbijaCijeluPoliliniju()
    {
        var poly = new CadPolyline2D("P", "0", false, true, Up, "LwPolyline",
            [new CadPolylineVertex(-50000, 0, 1.0), new CadPolylineVertex(50000, 0, 0.0)], IsClosed: false);
        var r = Convert(Insert([poly], 3.0, 1.0));

        r.Entities.ShouldBeEmpty();
        var w = r.Warnings.Single(x => x.Handle == "P" && x.Code == ImportWarningCodes.UnsupportedEntity);
        w.Message.ShouldStartWith("LWPOLYLINE: bulge segment pod neuniformnom skalom zahtijeva");
    }

    // ------------------------------------------------------------------ I-7 (a): pred-provjera = broj u Kernelu

    [Theory]
    [InlineData(3.0, 1.0, 10.0, 0.0, 6.283185307179586)]
    [InlineData(1.0, 0.2, 10.0, 0.0, 1.5707963267948966)]
    [InlineData(2.0, 1.0, 10.0, 1.0, -3.0)]
    public void I7_PredProvjeraIKernel_IstiBrojTetiva(double sx, double sy, double radius, double start, double sweep)
    {
        var arc = new ArcSeg(new Point2(0, 0), radius, start, sweep);
        var m = Matrix3x2d.CreateScale(sx, sy);

        var sigma = SafeTessellation.SigmaUpper(m, SafeTessellation.LinearNorm(m));
        SafeTessellation.TryChordCount(Math.Abs(arc.SweepAngle), sigma, arc.Radius, Epsilon, 1, out var chords, out _).ShouldBeTrue();

        SegmentTransform.Transform(arc, m, Epsilon, out var tessellated).Count.ShouldBe(chords);
        tessellated.ShouldBeTrue();
    }
}
