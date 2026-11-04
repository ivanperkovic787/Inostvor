namespace Inostvor.Cad;

/// <summary>
/// Operacije nad kubičnim neracionalnim splineom sa stegnutim čvorovima (<see cref="CadSplineFit.IsWritable"/>): razdvajanje i izdvajanje
/// dijela umetanjem čvorova (Boehm), obrtanje smjera, uzorkovanje s parametrima i produženje prirodnim nastavkom krivulje.
/// Služe za TRIM, EXTEND i FILLET splinea.
/// </summary>
internal static class CadSplineOps
{
    private const int Degree = 3;
    private const double Eps = 1e-12;

    /// <summary>Lomljena linija unutar tolerancije od krivulje s parametrom svake točke.</summary>
    public static List<(CadPoint P, double U)> SampleWithParams(CadSpline s)
    {
        var knots = s.Knots.ToArray();
        var control = s.ControlPoints.ToArray();
        var tolerance = Math.Max(1e-9, s.Tolerance);
        var list = new List<(CadPoint, double)> { (CadSplineFit.Evaluate(knots, control, knots[0]), knots[0]) };
        for (var span = Degree; span < control.Length; span++)
        {
            var a = knots[span];
            var b = knots[span + 1];
            if (b - a < 1e-15)
            {
                continue;
            }

            const int initial = 4;
            for (var i = 0; i < initial; i++)
            {
                var ua = a + ((b - a) * i / initial);
                var ub = a + ((b - a) * (i + 1) / initial);
                Subdivide(knots, control, ua, ub, list[^1].Item1, CadSplineFit.Evaluate(knots, control, ub), tolerance, 0, list);
            }
        }

        return list;
    }

    private static void Subdivide(double[] knots, CadPoint[] control, double ua, double ub, CadPoint pa, CadPoint pb, double tolerance, int depth, List<(CadPoint, double)> into)
    {
        var um = 0.5 * (ua + ub);
        var pm = CadSplineFit.Evaluate(knots, control, um);
        if (depth < 12 && CadArcMath.DistanceToSegment(pa, pb, pm) > tolerance)
        {
            Subdivide(knots, control, ua, um, pa, pm, tolerance, depth + 1, into);
            Subdivide(knots, control, um, ub, pm, pb, tolerance, depth + 1, into);
            return;
        }

        into.Add((pb, ub));
    }

    public static double DomainStart(CadSpline s) => s.Knots[0];

    public static double DomainEnd(CadSpline s) => s.Knots[s.Knots.Count - 1];

    public static CadPoint PointAt(CadSpline s, double u) => CadSplineFit.Evaluate(s.Knots, s.ControlPoints, Math.Clamp(u, DomainStart(s), DomainEnd(s)));

    /// <summary>Parametar točke krivulje najbliže točki <paramref name="p"/>.</summary>
    public static double ParamOf(CadSpline s, CadPoint p)
    {
        var samples = SampleWithParams(s);
        return ParamOf(samples, p);
    }

    public static double ParamOf(List<(CadPoint P, double U)> samples, CadPoint p)
    {
        var best = double.PositiveInfinity;
        var bestU = samples[0].U;
        for (var i = 1; i < samples.Count; i++)
        {
            var a = samples[i - 1].P;
            var b = samples[i].P;
            var dx = b.X - a.X;
            var dy = b.Y - a.Y;
            var len2 = (dx * dx) + (dy * dy);
            var t = len2 < Eps ? 0 : Math.Clamp((((p.X - a.X) * dx) + ((p.Y - a.Y) * dy)) / len2, 0, 1);
            var qx = a.X + (t * dx);
            var qy = a.Y + (t * dy);
            var d = ((qx - p.X) * (qx - p.X)) + ((qy - p.Y) * (qy - p.Y));
            if (d < best)
            {
                best = d;
                bestU = samples[i - 1].U + (t * (samples[i].U - samples[i - 1].U));
            }
        }

        return bestU;
    }

    /// <summary>Dio krivulje za parametre od <paramref name="a"/> do <paramref name="b"/>; <c>null</c> kad je dio (gotovo) nulte duljine.</summary>
    public static CadSpline? Extract(CadSpline s, double a, double b)
    {
        var u0 = DomainStart(s);
        var u1 = DomainEnd(s);
        a = Math.Max(a, u0);
        b = Math.Min(b, u1);
        var range = u1 - u0;
        if (b - a < range * 1e-7)
        {
            return null;
        }

        var knots = s.Knots.ToList();
        var control = s.ControlPoints.ToList();
        if (b < u1 - (range * 1e-9))
        {
            (knots, control, _, _) = SplitLists(knots, control, b);
        }

        if (a > u0 + (range * 1e-9))
        {
            (_, _, knots, control) = SplitLists(knots, control, a);
        }

        return CadSplineFit.FromParts(s.Layer, knots, control);
    }

    /// <summary>Razdvaja u parametru <paramref name="u"/>: lijevi i desni dio (oba stegnuta, domene [početak, u] i [u, kraj]).</summary>
    private static (List<double> LeftKnots, List<CadPoint> LeftControl, List<double> RightKnots, List<CadPoint> RightControl) SplitLists(
        List<double> knots, List<CadPoint> control, double u)
    {
        var multiplicity = knots.Count(k => Math.Abs(k - u) < 1e-12);
        for (var i = multiplicity; i < Degree; i++)
        {
            (knots, control) = Insert(knots, control, u);
        }

        var m = knots.FindIndex(k => Math.Abs(k - u) < 1e-12);
        var leftKnots = knots.Take(m + Degree).ToList();
        leftKnots.Add(u);
        var leftControl = control.Take(m).ToList();
        var rightKnots = new List<double> { u };
        rightKnots.AddRange(knots.Skip(m));
        var rightControl = control.Skip(m - 1).ToList();
        return (leftKnots, leftControl, rightKnots, rightControl);
    }

    private static (List<double> Knots, List<CadPoint> Control) Insert(List<double> knots, List<CadPoint> control, double u)
    {
        var n = control.Count;
        var k = Degree;
        while (k < n - 1 && u >= knots[k + 1])
        {
            k++;
        }

        var q = new List<CadPoint>(n + 1);
        for (var i = 0; i <= k - Degree; i++)
        {
            q.Add(control[i]);
        }

        for (var i = k - Degree + 1; i <= k; i++)
        {
            var denominator = knots[i + Degree] - knots[i];
            var alpha = denominator < 1e-15 ? 0 : (u - knots[i]) / denominator;
            q.Add(new CadPoint((alpha * control[i].X) + ((1 - alpha) * control[i - 1].X), (alpha * control[i].Y) + ((1 - alpha) * control[i - 1].Y)));
        }

        for (var i = k + 1; i <= n; i++)
        {
            q.Add(control[i - 1]);
        }

        var inserted = new List<double>(knots.Count + 1);
        inserted.AddRange(knots.Take(k + 1));
        inserted.Add(u);
        inserted.AddRange(knots.Skip(k + 1));
        return (inserted, q);
    }

    /// <summary>Isti spline u suprotnom smjeru (početak i kraj zamijenjeni).</summary>
    public static CadSpline Reverse(CadSpline s)
    {
        var u0 = DomainStart(s);
        var u1 = DomainEnd(s);
        var knots = s.Knots.Reverse().Select(k => u0 + u1 - k).ToList();
        var control = s.ControlPoints.Reverse().ToList();
        return CadSplineFit.FromParts(s.Layer, knots, control);
    }

    /// <summary>
    /// Produžuje kraj splinea prirodnim nastavkom zadnjeg kubičnog polinoma do najbližeg presjeka s rubom. <c>null</c> = nema ruba u smjeru nastavka.
    /// </summary>
    public static CadSpline? ExtendEnd(CadSpline s, IReadOnlyList<CadSnap.Prim> boundaries)
    {
        var u0 = DomainStart(s);
        var u1 = DomainEnd(s);
        var a = s.Knots.Where(k => k < u1 - ((u1 - u0) * 1e-9)).DefaultIfEmpty(u0).Max();
        var last = Extract(s, a, u1);
        if (last is null || last.ControlPoints.Count != 4)
        {
            return null;
        }

        var b = last.ControlPoints;
        const double maxT = 8.0;
        const int steps = 800;
        var previous = b[3];
        var previousT = 1.0;
        var points = new List<CadPoint>();
        double? hit = null;
        for (var i = 1; i <= steps && hit is null; i++)
        {
            var t = 1.0 + ((maxT - 1.0) * i / steps);
            var current = Bezier(b, t);
            var segment = CadSnap.Prim.Seg(previous, current);
            var bestFraction = double.PositiveInfinity;
            var dx = current.X - previous.X;
            var dy = current.Y - previous.Y;
            var len2 = (dx * dx) + (dy * dy);
            foreach (var boundary in boundaries)
            {
                points.Clear();
                CadSnap.Intersect(segment, boundary, points);
                foreach (var q in points)
                {
                    var fraction = len2 < Eps ? 0 : (((q.X - previous.X) * dx) + ((q.Y - previous.Y) * dy)) / len2;
                    if (fraction >= 0 && fraction <= 1 && fraction < bestFraction && (previousT + (fraction * (t - previousT))) > 1 + 1e-7)
                    {
                        bestFraction = fraction;
                    }
                }
            }

            if (!double.IsPositiveInfinity(bestFraction))
            {
                hit = previousT + (bestFraction * (t - previousT));
            }

            previous = current;
            previousT = t;
        }

        if (hit is not { } th)
        {
            return null;
        }

        // Lijevi dio polinoma [0, th] kao Bezierov segment: de Casteljau u th.
        var p01 = Lerp(b[0], b[1], th);
        var p12 = Lerp(b[1], b[2], th);
        var p23 = Lerp(b[2], b[3], th);
        var p012 = Lerp(p01, p12, th);
        var p123 = Lerp(p12, p23, th);
        var tip = Lerp(p012, p123, th);
        var end = a + ((u1 - a) * th);

        List<double> knots;
        List<CadPoint> control;
        var left = a > u0 + ((u1 - u0) * 1e-9) ? Extract(s, u0, a) : null;
        if (left is null)
        {
            knots = [a, a, a, a, end, end, end, end];
            control = [b[0], p01, p012, tip];
        }
        else
        {
            knots = left.Knots.Take(left.Knots.Count - 1).ToList();
            knots.AddRange([end, end, end, end]);
            control = left.ControlPoints.ToList();
            control.AddRange([p01, p012, tip]);
        }

        return CadSplineFit.FromParts(s.Layer, knots, control);
    }

    private static CadPoint Lerp(CadPoint a, CadPoint b, double t) => new(a.X + ((b.X - a.X) * t), a.Y + ((b.Y - a.Y) * t));

    private static CadPoint Bezier(IReadOnlyList<CadPoint> b, double t)
    {
        var p01 = Lerp(b[0], b[1], t);
        var p12 = Lerp(b[1], b[2], t);
        var p23 = Lerp(b[2], b[3], t);
        return Lerp(Lerp(p01, p12, t), Lerp(p12, p23, t), t);
    }
}
