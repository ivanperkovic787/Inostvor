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
    /// Najkraća udaljenost točke od elipse (ili luka). Računa se u koordinatnom sustavu elipse (u = duž velike osi, v = duž
    /// male): točka na elipsi je (a·cos t, b·sin t), a stacionarne točke kvadrata udaljenosti su nultočke
    /// f(t) = (b² − a²)·sin t·cos t + a·u·sin t − b·v·cos t. Raspon parametra uzorkuje se (do 720 uzoraka); u SVAKOM
    /// intervalu u kojem f mijenja predznak nultočka se pronalazi raspolavljanjem, a rezultat je najmanja udaljenost
    /// među nultočkama i svim uzorcima (uključujući krajeve luka). Time se pokrivaju i šav t = t0 / t0 + 2π pune elipse
    /// i obje strane tanke elipse; prijašnje traženje oko JEDNOG najboljeg uzorka je na šavu gledalo samo jednu stranu.
    /// Rezultat je uvijek stvarna udaljenost do neke točke elipse (nikad manji od prave); nenumerički ulaz daje NaN.
    /// </summary>
    public override double DistanceTo(CadPoint point)
    {
        const int Samples = 720;
        const int Bisections = 60;

        var a = MajorRadius;
        var b = a * Ratio;
        if (!double.IsFinite(point.X) || !double.IsFinite(point.Y) || !double.IsFinite(a) || !double.IsFinite(b))
        {
            return double.NaN;
        }

        var dx = point.X - Center.X;
        var dy = point.Y - Center.Y;
        if (a == 0)
        {
            return Math.Sqrt((dx * dx) + (dy * dy)); // degenerirana elipsa: sve točke su središte
        }

        var e1x = MajorAxisEnd.X / a;
        var e1y = MajorAxisEnd.Y / a;
        var u = (dx * e1x) + (dy * e1y);
        var v = (-dx * e1y) + (dy * e1x);
        var sweep = SweepRadians;
        var n = Math.Clamp((int)Math.Ceiling(Samples * sweep / TwoPi), 16, Samples);
        var best = double.PositiveInfinity;
        var prevT = 0.0;
        var prevF = 0.0;
        for (var i = 0; i <= n; i++)
        {
            var t = StartParameter + (sweep * i / n);
            best = Math.Min(best, DistSq(a, b, u, v, t));
            var f = Stationary(a, b, u, v, t);
            if (i > 0 && prevF * f <= 0)
            {
                var lo = prevT;
                var hi = t;
                var flo = prevF;
                for (var j = 0; j < Bisections; j++)
                {
                    var mid = (lo + hi) / 2;
                    var fm = Stationary(a, b, u, v, mid);
                    if (flo * fm <= 0)
                    {
                        hi = mid;
                    }
                    else
                    {
                        lo = mid;
                        flo = fm;
                    }
                }

                best = Math.Min(best, DistSq(a, b, u, v, (lo + hi) / 2));
            }

            prevT = t;
            prevF = f;
        }

        return Math.Sqrt(best);
    }

    /// <summary>f(t) = (b² − a²)·sin t·cos t + a·u·sin t − b·v·cos t: polovina derivacije kvadrata udaljenosti po t.</summary>
    private static double Stationary(double a, double b, double u, double v, double t)
    {
        var s = Math.Sin(t);
        var c = Math.Cos(t);
        return (((b * b) - (a * a)) * s * c) + (a * u * s) - (b * v * c);
    }

    /// <summary>Kvadrat udaljenosti točke (u, v) od točke elipse (a·cos t, b·sin t) u koordinatama elipse.</summary>
    private static double DistSq(double a, double b, double u, double v, double t)
    {
        var px = (a * Math.Cos(t)) - u;
        var py = (b * Math.Sin(t)) - v;
        return (px * px) + (py * py);
    }

    private static double Normalize(double angle)
    {
        var a = angle % TwoPi;
        return a < 0 ? a + TwoPi : a;
    }
}
