namespace Inostvor.Cad;

/// <summary>
/// Operacije nad SPLINE-om bilo kojeg valjanog (neperiodičnog) oblika — vidi <see cref="CadNurbs.TryValidate"/>: uzorkovanje s parametrima,
/// izdvajanje dijela umetanjem čvorova, obrtanje smjera, spajanje preko šava zatvorene krivulje i produženje prirodnim nastavkom
/// krajnjeg polinoma. Služe za TRIM, EXTEND i FILLET. Rezultat je uvijek stegnuti spline istog stupnja (racionalan ako je izvornik).
/// </summary>
internal static class CadSplineOps
{
    private const double Eps = 1e-12;

    /// <summary>Lomljena linija unutar tolerancije od krivulje s parametrom svake točke.</summary>
    public static List<(CadPoint P, double U)> SampleWithParams(CadSpline s)
        => CadNurbs.Sample(s.Degree, s.Knots.ToArray(), CadNurbs.ToHp(s), Math.Max(1e-9, s.Tolerance));

    public static double DomainStart(CadSpline s) => CadNurbs.DomainStart(s);

    public static double DomainEnd(CadSpline s) => CadNurbs.DomainEnd(s);

    public static CadPoint PointAt(CadSpline s, double u)
        => CadNurbs.Evaluate(s.Degree, s.Knots.ToArray(), CadNurbs.ToHp(s), Math.Clamp(u, DomainStart(s), DomainEnd(s)));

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
        var piece = CadNurbs.Extract(CadNurbs.Canon(s), a, b);
        return piece is null ? null : CadNurbs.ToSpline(s.Layer, piece);
    }

    /// <summary>
    /// Dio zatvorene krivulje koji ide od <paramref name="fromU"/> naprijed preko šava (kraj domene → početak) do <paramref name="toU"/>
    /// (<paramref name="toU"/> &lt; <paramref name="fromU"/>): jedan spline, spojen u točki šava.
    /// </summary>
    public static CadSpline? ExtractWrapped(CadSpline s, double fromU, double toU)
    {
        var work = CadNurbs.Canon(s);
        var tail = CadNurbs.Extract(work, fromU, work.Knots[^1]);
        var head = CadNurbs.Extract(work, work.Knots[0], toU);
        if (tail is null && head is null)
        {
            return null;
        }

        if (tail is null)
        {
            return CadNurbs.ToSpline(s.Layer, head!);
        }

        if (head is null)
        {
            return CadNurbs.ToSpline(s.Layer, tail);
        }

        return CadNurbs.ToSpline(s.Layer, CadNurbs.Join(tail, head));
    }

    /// <summary>Isti spline u suprotnom smjeru (početak i kraj zamijenjeni).</summary>
    public static CadSpline Reverse(CadSpline s)
        => CadNurbs.ToSpline(s.Layer, CadNurbs.Reverse(CadNurbs.Canon(s)));

    /// <summary>
    /// Produžuje kraj splinea prirodnim nastavkom zadnjeg polinoma (racionalnog polinoma za racionalne splineove) do najbližeg presjeka s
    /// rubom. <c>null</c> = nema ruba u smjeru nastavka.
    /// </summary>
    public static CadSpline? ExtendEnd(CadSpline s, IReadOnlyList<CadSnap.Prim> boundaries)
    {
        var work = CadNurbs.Canon(s);
        var p = work.Degree;
        var u0 = work.Knots[0];
        var u1 = work.Knots[^1];
        var range = u1 - u0;
        var a = u0;
        foreach (var k in work.Knots)
        {
            if (k < u1 - (range * 1e-9) && k > a)
            {
                a = k;
            }
        }

        var last = CadNurbs.Extract(work, a, u1);
        if (last is null || last.Points.Length != p + 1)
        {
            return null;
        }

        var b = last.Points;
        const double maxT = 8.0;
        const int steps = 800;
        var previous = new CadPoint(b[p].X / b[p].W, b[p].Y / b[p].W);
        var previousT = 1.0;
        var points = new List<CadPoint>();
        double? hit = null;
        for (var i = 1; i <= steps && hit is null; i++)
        {
            var t = 1.0 + ((maxT - 1.0) * i / steps);
            if (CadNurbs.BezierPoint(b, t) is not { } current)
            {
                break;
            }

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

        // Lijevi dio polinoma [0, th] kao Bezierov segment (de Casteljau u homogenim koordinatama).
        var left = CadNurbs.BezierLeft(b, th);
        var end = a + ((u1 - a) * th);

        double[] knots;
        CadNurbs.Hp[] control;
        var prefix = a > u0 + (range * 1e-9) ? CadNurbs.Extract(work, u0, a) : null;
        if (prefix is null)
        {
            knots = new double[2 * (p + 1)];
            for (var i = 0; i <= p; i++)
            {
                knots[i] = a;
                knots[p + 1 + i] = end;
            }

            control = left;
        }
        else
        {
            var kept = prefix.Knots.Length - 1;
            knots = new double[kept + p + 1];
            Array.Copy(prefix.Knots, knots, kept);
            for (var i = 0; i <= p; i++)
            {
                knots[kept + i] = end;
            }

            control = new CadNurbs.Hp[prefix.Points.Length + p];
            Array.Copy(prefix.Points, control, prefix.Points.Length);
            for (var i = 1; i <= p; i++)
            {
                control[prefix.Points.Length + i - 1] = left[i];
            }
        }

        return CadNurbs.ToSpline(s.Layer, new CadNurbs.Work(p, knots, control));
    }
}
