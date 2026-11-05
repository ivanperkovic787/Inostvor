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
            // Polinomno produljenje ne dostiže rub (kubik brzo odmiče): produljenje ravno po završnoj tangenti, kao u AutoCAD-u.
            return ExtendLinear(s.Layer, work, b, boundaries);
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

    /// <summary>
    /// Ravno produljenje završetka po tangenti do najbližeg ruba: dodaje se Bezierov segment s kolinearnim kontrolnim točkama
    /// (čvor mnogostrukosti p na spoju, geometrijski G1). Samo za nerac. spline; inače <c>null</c>.
    /// </summary>
    private static CadSpline? ExtendLinear(string layer, CadNurbs.Work work, CadNurbs.Hp[] last, IReadOnlyList<CadSnap.Prim> boundaries)
    {
        var p = work.Degree;
        if (work.Points.Any(h => Math.Abs(h.W - 1) > 1e-12) || p < 1)
        {
            return null;
        }

        var tip = new CadPoint(last[p].X / last[p].W, last[p].Y / last[p].W);
        CadPoint? behind = null;
        for (var i = p - 1; i >= 0 && behind is null; i--)
        {
            var c = new CadPoint(last[i].X / last[i].W, last[i].Y / last[i].W);
            if (Math.Sqrt(Math.Pow(tip.X - c.X, 2) + Math.Pow(tip.Y - c.Y, 2)) > 1e-9)
            {
                behind = c;
            }
        }

        if (behind is not { } back)
        {
            return null;
        }

        var length = Math.Sqrt(Math.Pow(tip.X - back.X, 2) + Math.Pow(tip.Y - back.Y, 2));
        const double reach = 1e7;
        var far = new CadPoint(tip.X + ((tip.X - back.X) / length * reach), tip.Y + ((tip.Y - back.Y) / length * reach));
        var ray = CadSnap.Prim.Seg(tip, far);
        CadPoint? target = null;
        var best = double.PositiveInfinity;
        var found = new List<CadPoint>();
        foreach (var boundary in boundaries)
        {
            found.Clear();
            CadSnap.Intersect(ray, boundary, found);
            foreach (var q in found)
            {
                var d = Math.Sqrt(Math.Pow(q.X - tip.X, 2) + Math.Pow(q.Y - tip.Y, 2));
                if (d > 1e-7 && d < best)
                {
                    best = d;
                    target = q;
                }
            }
        }

        if (target is not { } goal)
        {
            return null;
        }

        return AppendLine(layer, work, tip, goal);
    }

    /// <summary>
    /// Produžuje kraj splinea ravno po završnoj tangenti za zadanu duljinu (LENGTHEN). <c>null</c> = nije moguće (racionalni spline, degenerirana tangenta).
    /// </summary>
    public static CadSpline? ExtendByLength(CadSpline s, bool atEnd, double length)
    {
        ArgumentNullException.ThrowIfNull(s);
        var source = atEnd ? s : Reverse(s);
        var work = CadNurbs.Canon(source);
        var p = work.Degree;
        if (length <= Eps || p < 1 || work.Points.Any(h => Math.Abs(h.W - 1) > 1e-12))
        {
            return null;
        }

        var tip = new CadPoint(work.Points[^1].X, work.Points[^1].Y);
        CadPoint? behind = null;
        for (var i = work.Points.Length - 2; i >= 0 && behind is null; i--)
        {
            var c = new CadPoint(work.Points[i].X, work.Points[i].Y);
            if (Math.Sqrt(Math.Pow(tip.X - c.X, 2) + Math.Pow(tip.Y - c.Y, 2)) > 1e-9)
            {
                behind = c;
            }
        }

        if (behind is not { } back)
        {
            return null;
        }

        var d = Math.Sqrt(Math.Pow(tip.X - back.X, 2) + Math.Pow(tip.Y - back.Y, 2));
        var goal = new CadPoint(tip.X + ((tip.X - back.X) / d * length), tip.Y + ((tip.Y - back.Y) / d * length));
        var extended = AppendLine(s.Layer, work, tip, goal);
        return atEnd ? extended : Reverse(extended);
    }

    private static CadSpline AppendLine(string layer, CadNurbs.Work work, CadPoint tip, CadPoint goal)
    {
        var p = work.Degree;
        var u1 = work.Knots[^1];
        var span = u1 - work.Knots[0];
        var knots = new double[work.Knots.Length + p];
        Array.Copy(work.Knots, knots, work.Knots.Length - (p + 1));
        var offset = work.Knots.Length - (p + 1);
        for (var i = 0; i < p; i++)
        {
            knots[offset + i] = u1;
        }

        for (var i = 0; i <= p; i++)
        {
            knots[offset + p + i] = u1 + (span > 0 ? span : 1.0);
        }

        var control = new CadNurbs.Hp[work.Points.Length + p];
        Array.Copy(work.Points, control, work.Points.Length);
        for (var k = 1; k <= p; k++)
        {
            var f = (double)k / p;
            control[work.Points.Length + k - 1] = new CadNurbs.Hp(tip.X + ((goal.X - tip.X) * f), tip.Y + ((goal.Y - tip.Y) * f), 1.0);
        }

        return CadNurbs.ToSpline(layer, new CadNurbs.Work(p, knots, control));
    }
}
