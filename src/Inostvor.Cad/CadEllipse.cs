namespace Inostvor.Cad;

/// <summary>
/// Elipsa ili eliptični luk kao PRAVA elipsa (ne segmenti): središte, vektor velike osi od središta, omjer osi (0, 1]
/// i parametri t (radijani, točka = središte + cos t · a + sin t · b, gdje je b = omjer · a zakrenut za +90°).
/// Isti oblik kao DXF kodovi 10/11/40/41/42. Luk ide suprotno od kazaljke na satu od <see cref="StartParameter"/> do
/// <see cref="EndParameter"/>; |kraj − početak| ≥ 2π je puna elipsa. Samo ravnina +Z (kao ostali entiteti).
/// </summary>
public sealed record CadEllipse(
    int Id, string Layer, CadPoint Center, CadPoint MajorAxisEnd, double Ratio, double StartParameter, double EndParameter)
    : CadEntity(Id, Layer)
{
    private const double TwoPi = 2 * Math.PI;

    public override string TypeName => "ELLIPSE";

    /// <summary>Velika poluos (duljina vektora).</summary>
    public double MajorRadius => Math.Sqrt((MajorAxisEnd.X * MajorAxisEnd.X) + (MajorAxisEnd.Y * MajorAxisEnd.Y));

    public double MinorRadius => MajorRadius * Ratio;

    /// <summary>Kut velike osi u stupnjevima.</summary>
    public double RotationDegrees => Math.Atan2(MajorAxisEnd.Y, MajorAxisEnd.X) * 180.0 / Math.PI;

    public bool IsFull => Math.Abs(EndParameter - StartParameter) >= TwoPi - 1e-9;

    /// <summary>CCW raspon parametra, (0, 2π]. Jednaki parametri bez kanonskog zapisa puna elipse (kao kod luka).</summary>
    public double SweepRadians
    {
        get
        {
            if (IsFull)
            {
                return TwoPi;
            }

            var d = (EndParameter - StartParameter) % TwoPi;
            if (d < 0)
            {
                d += TwoPi;
            }

            return d == 0 ? TwoPi : d;
        }
    }

    /// <summary>Točka na elipsi za parametar t (radijani).</summary>
    public CadPoint PointAt(double t)
    {
        var ax = MajorAxisEnd.X;
        var ay = MajorAxisEnd.Y;
        var bx = -ay * Ratio;
        var by = ax * Ratio;
        var c = Math.Cos(t);
        var s = Math.Sin(t);
        return new CadPoint(Center.X + (ax * c) + (bx * s), Center.Y + (ay * c) + (by * s));
    }

    public override CadBounds Bounds
    {
        get
        {
            var sweep = SweepRadians;
            var p0 = PointAt(StartParameter);
            var p1 = PointAt(StartParameter + sweep);
            var box = new CadBounds(Math.Min(p0.X, p1.X), Math.Min(p0.Y, p1.Y), Math.Max(p0.X, p1.X), Math.Max(p0.Y, p1.Y));
            var bx = -MajorAxisEnd.Y * Ratio;
            var by = MajorAxisEnd.X * Ratio;
            var tx = Math.Atan2(bx, MajorAxisEnd.X); // dx/dt = 0
            var ty = Math.Atan2(by, MajorAxisEnd.Y); // dy/dt = 0
            foreach (var t in new[] { tx, tx + Math.PI, ty, ty + Math.PI })
            {
                if (CadArcMath.InSweep(Normalize(t), Normalize(StartParameter), sweep))
                {
                    var p = PointAt(t);
                    box = box.Union(new CadBounds(p.X, p.Y, p.X, p.Y));
                }
            }

            return box;
        }
    }

    /// <summary>
    /// Udaljenost točke od elipse: gruba pretraga (180 uzoraka po rasponu) pa fina (ternarno traženje oko najboljeg uzorka).
    /// Numerička, točnost bolja od 1e-6 jedinica za uobičajene omjere osi; služi odabiru, ne mjerenju.
    /// </summary>
    public override double DistanceTo(CadPoint point)
    {
        const int Samples = 180;
        var sweep = SweepRadians;
        var best = double.PositiveInfinity;
        var bestIndex = 0;
        for (var i = 0; i <= Samples; i++)
        {
            var d = Dist(PointAt(StartParameter + (sweep * i / Samples)), point);
            if (d < best)
            {
                best = d;
                bestIndex = i;
            }
        }

        var lo = StartParameter + (sweep * Math.Max(0, bestIndex - 1) / Samples);
        var hi = StartParameter + (sweep * Math.Min(Samples, bestIndex + 1) / Samples);
        for (var k = 0; k < 60; k++)
        {
            var m1 = lo + ((hi - lo) / 3);
            var m2 = hi - ((hi - lo) / 3);
            if (Dist(PointAt(m1), point) < Dist(PointAt(m2), point))
            {
                hi = m2;
            }
            else
            {
                lo = m1;
            }
        }

        return Math.Min(best, Dist(PointAt((lo + hi) / 2), point));
    }

    private static double Normalize(double angle)
    {
        var a = angle % TwoPi;
        return a < 0 ? a + TwoPi : a;
    }

    private static double Dist(CadPoint a, CadPoint b)
        => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));
}
