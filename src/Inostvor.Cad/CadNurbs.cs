namespace Inostvor.Cad;

/// <summary>
/// Zajednička jezgra za SPLINE (B-spline/NURBS) bilo kojeg stupnja, racionalne i neracionalne, sa stegnutim ili nestegnutim čvorovima:
/// provjera valjanosti, izračun točke (de Boor u homogenim koordinatama), umetanje čvorova, razdvajanje, spajanje i uzorkovanje.
/// Sve naredbe (TRIM, EXTEND, FILLET, OFFSET, STRETCH) koriste ovu jezgru preko <see cref="CadSplineOps"/>. NEPERIODIČNI spline
/// koji ne prođe <see cref="TryValidate"/> NIKAD se ne obrađuje (naredba javlja razlog, izvornik ostaje netaknut).
/// </summary>
internal static class CadNurbs
{
    /// <summary>Homogena kontrolna točka: (x·w, y·w, w).</summary>
    internal readonly record struct Hp(double X, double Y, double W);

    /// <summary>Stegnuti (clamped) oblik krivulje: čvorovi s p+1 jednakih na oba kraja, homogene kontrolne točke.</summary>
    internal sealed record Work(int Degree, double[] Knots, Hp[] Points);

    private const double Eps = 1e-12;
    private const int MaxDegree = 25;

    /// <summary>
    /// Je li spline moguće sigurno obraditi. Odbija: periodične (DXF oznaka 2), neispravan stupanj / broj čvorova / težine, čvorove koji
    /// padaju, prekinute krivulje (čvor višestruk više od stupnja) i nultu domenu. <paramref name="reason"/> je razlog za korisnika.
    /// </summary>
    public static bool TryValidate(CadSpline spline, out string? reason)
    {
        ArgumentNullException.ThrowIfNull(spline);
        reason = null;
        if (spline.Periodic)
        {
            reason = "Periodički SPLINE (DXF oznaka periodičnosti) još nije podržan: nastavak preko šava ne može se pouzdano izračunati.";
            return false;
        }

        var p = spline.Degree;
        var n = spline.ControlPoints.Count;
        if (p < 1 || p > MaxDegree)
        {
            reason = $"Stupanj splinea ({p}) nije podržan.";
            return false;
        }

        if (n < p + 1)
        {
            reason = "Spline ima premalo kontrolnih točaka za svoj stupanj.";
            return false;
        }

        if (spline.Knots.Count != n + p + 1)
        {
            reason = "Spline ima neispravan broj čvorova.";
            return false;
        }

        foreach (var c in spline.ControlPoints)
        {
            if (!double.IsFinite(c.X) || !double.IsFinite(c.Y))
            {
                reason = "Spline ima kontrolnu točku koja nije konačan broj.";
                return false;
            }
        }

        var knots = spline.Knots;
        for (var i = 0; i < knots.Count; i++)
        {
            if (!double.IsFinite(knots[i]) || (i > 0 && knots[i] < knots[i - 1]))
            {
                reason = "Vektor čvorova splinea nije neopadajući niz konačnih brojeva.";
                return false;
            }
        }

        if (spline.Weights is { } weights)
        {
            if (weights.Count != n)
            {
                reason = "Broj težina splinea ne odgovara broju kontrolnih točaka.";
                return false;
            }

            foreach (var w in weights)
            {
                if (!double.IsFinite(w) || !(w > 0))
                {
                    reason = "Spline ima težinu koja nije pozitivna; takav racionalni spline nije podržan.";
                    return false;
                }
            }
        }

        var u0 = knots[p];
        var u1 = knots[n];
        if (!(u1 - u0 > Math.Max(Eps, Eps * Math.Abs(u1))))
        {
            reason = "Domena splinea je nulte duljine.";
            return false;
        }

        var run = 1;
        for (var i = 1; i < knots.Count; i++)
        {
            run = Math.Abs(knots[i] - knots[i - 1]) <= Tolerance(u0, u1) ? run + 1 : 1;
            if (run > p + 1 || (run > p && knots[i] > u0 + Tolerance(u0, u1) && knots[i] < u1 - Tolerance(u0, u1)))
            {
                reason = "Spline je prekinut (čvor je višestruk više nego što stupanj dopušta).";
                return false;
            }
        }

        return true;
    }

    /// <summary>Zatvorena geometrija: oznaka zatvorenosti I početak i kraj krivulje se poklapaju (oznaka sama nije dovoljna).</summary>
    public static bool IsGeometricallyClosed(CadSpline spline)
    {
        ArgumentNullException.ThrowIfNull(spline);
        if (!spline.Closed || spline.Periodic || spline.Approximation.Count < 3)
        {
            return false;
        }

        var a = spline.Approximation[0];
        var b = spline.Approximation[^1];
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return Math.Sqrt((dx * dx) + (dy * dy)) <= Math.Max(2 * spline.Tolerance, 1e-9);
    }

    public static Hp[] ToHp(CadSpline s)
    {
        var result = new Hp[s.ControlPoints.Count];
        for (var i = 0; i < result.Length; i++)
        {
            var w = s.Weights is { } weights ? weights[i] : 1.0;
            result[i] = new Hp(s.ControlPoints[i].X * w, s.ControlPoints[i].Y * w, w);
        }

        return result;
    }

    public static double DomainStart(CadSpline s) => s.Knots[s.Degree];

    public static double DomainEnd(CadSpline s) => s.Knots[s.ControlPoints.Count];

    /// <summary>Točka krivulje u parametru <paramref name="u"/> (de Boor, homogeno); funkcionira za sve valjane čvorove.</summary>
    public static CadPoint Evaluate(int degree, double[] knots, Hp[] points, double u)
    {
        var n = points.Length;
        var span = FindSpan(knots, n, degree, u);
        var d = new Hp[degree + 1];
        for (var j = 0; j <= degree; j++)
        {
            d[j] = points[span - degree + j];
        }

        for (var r = 1; r <= degree; r++)
        {
            for (var j = degree; j >= r; j--)
            {
                var left = knots[span - degree + j];
                var denominator = knots[span + 1 + j - r] - left;
                var alpha = denominator < 1e-300 ? 0.0 : (u - left) / denominator;
                d[j] = new Hp(
                    ((1 - alpha) * d[j - 1].X) + (alpha * d[j].X),
                    ((1 - alpha) * d[j - 1].Y) + (alpha * d[j].Y),
                    ((1 - alpha) * d[j - 1].W) + (alpha * d[j].W));
            }
        }

        var h = d[degree];
        return new CadPoint(h.X / h.W, h.Y / h.W);
    }

    /// <summary>Lomljena linija unutar <paramref name="tolerance"/> od krivulje, s parametrom svake točke (adaptivno raspolavljanje).</summary>
    public static List<(CadPoint P, double U)> Sample(int degree, double[] knots, Hp[] points, double tolerance)
    {
        var n = points.Length;
        var start = knots[degree];
        var list = new List<(CadPoint P, double U)> { (Evaluate(degree, knots, points, start), start) };
        for (var span = degree; span < n; span++)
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
                Subdivide(degree, knots, points, ua, ub, list[^1].P, Evaluate(degree, knots, points, ub), tolerance, 0, list);
            }
        }

        return list;
    }

    private static void Subdivide(int degree, double[] knots, Hp[] points, double ua, double ub, CadPoint pa, CadPoint pb, double tolerance, int depth, List<(CadPoint P, double U)> into)
    {
        var um = 0.5 * (ua + ub);
        var pm = Evaluate(degree, knots, points, um);
        if (depth < 12 && CadArcMath.DistanceToSegment(pa, pb, pm) > tolerance)
        {
            Subdivide(degree, knots, points, ua, um, pa, pm, tolerance, depth + 1, into);
            Subdivide(degree, knots, points, um, ub, pm, pb, tolerance, depth + 1, into);
            return;
        }

        into.Add((pb, ub));
    }

    /// <summary>Isti spline u stegnutom obliku (umetanjem čvorova na krajevima domene); geometrija i parametrizacija se ne mijenjaju.</summary>
    public static Work Canon(CadSpline s)
    {
        var p = s.Degree;
        var knots = s.Knots.ToArray();
        var points = ToHp(s);
        var n = points.Length;
        var ua = knots[p];
        var ub = knots[n];
        var tol = Tolerance(knots[0], knots[^1]);

        var mult = Multiplicity(knots, ua, tol);
        for (var i = mult; i < p + 1; i++)
        {
            (knots, points) = InsertKnot(p, knots, points, ua, tol);
        }

        var first = Array.FindIndex(knots, v => Math.Abs(v - ua) <= tol);
        if (first > 0)
        {
            knots = knots[first..];
            points = points[first..];
        }

        mult = Multiplicity(knots, ub, tol);
        for (var i = mult; i < p + 1; i++)
        {
            (knots, points) = InsertKnot(p, knots, points, ub, tol);
        }

        var last = Array.FindLastIndex(knots, v => Math.Abs(v - ub) <= tol);
        var drop = knots.Length - 1 - last;
        if (drop > 0)
        {
            knots = knots[..(knots.Length - drop)];
            points = points[..(points.Length - drop)];
        }

        return new Work(p, knots, points);
    }

    public static CadPoint PointAt(Work w, double u)
        => Evaluate(w.Degree, w.Knots, w.Points, Math.Clamp(u, w.Knots[0], w.Knots[^1]));

    /// <summary>Dio krivulje [a, b] (stegnut); <c>null</c> kad je dio (gotovo) nulte duljine.</summary>
    public static Work? Extract(Work w, double a, double b)
    {
        var u0 = w.Knots[0];
        var u1 = w.Knots[^1];
        a = Math.Max(a, u0);
        b = Math.Min(b, u1);
        var range = u1 - u0;
        if (b - a < range * 1e-7)
        {
            return null;
        }

        var current = w;
        if (b < u1 - (range * 1e-9))
        {
            current = Split(current, b).Left;
        }

        if (a > u0 + (range * 1e-9))
        {
            current = Split(current, a).Right;
        }

        return current;
    }

    /// <summary>Razdvaja u unutarnjem parametru <paramref name="u"/>: lijevi [početak, u] i desni [u, kraj] dio, oba stegnuta.</summary>
    public static (Work Left, Work Right) Split(Work w, double u)
    {
        var p = w.Degree;
        var knots = w.Knots;
        var points = w.Points;
        var tol = Tolerance(knots[0], knots[^1]);
        var existing = Array.FindIndex(knots, v => Math.Abs(v - u) <= tol);
        if (existing >= 0)
        {
            u = knots[existing];
        }

        var mult = Multiplicity(knots, u, tol);
        for (var i = mult; i < p; i++)
        {
            (knots, points) = InsertKnot(p, knots, points, u, tol);
        }

        var k = Array.FindLastIndex(knots, v => Math.Abs(v - u) <= tol);
        var leftKnots = new double[k + 2];
        Array.Copy(knots, leftKnots, k + 1);
        leftKnots[k + 1] = u;
        var leftPoints = points[..(k - p + 1)];

        var rightKnots = new double[knots.Length - (k - p + 1) + 1];
        rightKnots[0] = u;
        Array.Copy(knots, k - p + 1, rightKnots, 1, knots.Length - (k - p + 1));
        var rightPoints = points[(k - p)..];
        return (new Work(p, leftKnots, leftPoints), new Work(p, rightKnots, rightPoints));
    }

    /// <summary>Spaja dvije krivulje (kraj prve = početak druge) u jednu s C0 spojem; težine druge se skaliraju radi jednakih težina u spoju.</summary>
    public static Work Join(Work first, Work second)
    {
        var p = first.Degree;
        var f = first.Points[^1].W / second.Points[0].W;
        var knots = new List<double>(first.Knots.Length + second.Knots.Length);
        for (var i = 0; i < first.Knots.Length - 1; i++)
        {
            knots.Add(first.Knots[i]);
        }

        var shift = first.Knots[^1] - second.Knots[0];
        for (var i = p + 1; i < second.Knots.Length; i++)
        {
            knots.Add(second.Knots[i] + shift);
        }

        var points = new List<Hp>(first.Points.Length + second.Points.Length);
        points.AddRange(first.Points);
        for (var i = 1; i < second.Points.Length; i++)
        {
            var h = second.Points[i];
            points.Add(new Hp(h.X * f, h.Y * f, h.W * f));
        }

        return new Work(p, [.. knots], [.. points]);
    }

    /// <summary>Isti spline u suprotnom smjeru.</summary>
    public static Work Reverse(Work w)
    {
        var u0 = w.Knots[0];
        var u1 = w.Knots[^1];
        var knots = new double[w.Knots.Length];
        for (var i = 0; i < knots.Length; i++)
        {
            knots[i] = u0 + u1 - w.Knots[w.Knots.Length - 1 - i];
        }

        var points = new Hp[w.Points.Length];
        for (var i = 0; i < points.Length; i++)
        {
            points[i] = w.Points[w.Points.Length - 1 - i];
        }

        return new Work(w.Degree, knots, points);
    }

    /// <summary>Gradi spline iz stegnutog oblika; aproksimacija se računa iznova. Težine se izostavljaju kad su sve jednake.</summary>
    public static CadSpline ToSpline(string layer, Work w)
    {
        var control = new CadPoint[w.Points.Length];
        var weights = new double[w.Points.Length];
        var minW = double.PositiveInfinity;
        var maxW = 0.0;
        var length = 0.0;
        for (var i = 0; i < control.Length; i++)
        {
            var h = w.Points[i];
            control[i] = new CadPoint(h.X / h.W, h.Y / h.W);
            weights[i] = h.W;
            minW = Math.Min(minW, h.W);
            maxW = Math.Max(maxW, h.W);
            if (i > 0)
            {
                var dx = control[i].X - control[i - 1].X;
                var dy = control[i].Y - control[i - 1].Y;
                length += Math.Sqrt((dx * dx) + (dy * dy));
            }
        }

        var rational = maxW - minW > 1e-12 * maxW;
        var tolerance = Math.Max(1e-9, length * 1e-5);
        var approximation = Sample(w.Degree, w.Knots, w.Points, tolerance).Select(t => t.P).ToList();
        return new CadSpline(0, layer, w.Degree, w.Knots, control, rational ? weights : null, false, approximation, tolerance);
    }

    /// <summary>Isti spline (stupanj, čvorovi, težine, oznaka zatvorenosti, Id) s novim kontrolnim točkama; aproksimacija se računa iznova.</summary>
    public static CadSpline WithControl(CadSpline s, IReadOnlyList<CadPoint> control)
    {
        var probe = new CadSpline(s.Id, s.Layer, s.Degree, s.Knots, control, s.Weights, s.Closed, s.Approximation, s.Tolerance, s.Periodic);
        var length = 0.0;
        for (var i = 1; i < control.Count; i++)
        {
            var dx = control[i].X - control[i - 1].X;
            var dy = control[i].Y - control[i - 1].Y;
            length += Math.Sqrt((dx * dx) + (dy * dy));
        }

        var tolerance = Math.Max(1e-9, length * 1e-5);
        var approximation = Sample(probe.Degree, probe.Knots.ToArray(), ToHp(probe), tolerance).Select(t => t.P).ToList();
        return new CadSpline(s.Id, s.Layer, s.Degree, s.Knots, control, s.Weights, s.Closed, approximation, tolerance, s.Periodic);
    }

    public static Hp Lerp(Hp a, Hp b, double t)
        => new(a.X + ((b.X - a.X) * t), a.Y + ((b.Y - a.Y) * t), a.W + ((b.W - a.W) * t));

    /// <summary>Točka Bezierove (racionalne) krivulje, i za t izvan [0, 1] (ekstrapolacija); <c>null</c> kad težina padne na nulu.</summary>
    public static CadPoint? BezierPoint(Hp[] b, double t)
    {
        var d = (Hp[])b.Clone();
        for (var r = 1; r < d.Length; r++)
        {
            for (var j = 0; j < d.Length - r; j++)
            {
                d[j] = Lerp(d[j], d[j + 1], t);
            }
        }

        return d[0].W > 1e-12 ? new CadPoint(d[0].X / d[0].W, d[0].Y / d[0].W) : null;
    }

    /// <summary>Kontrolne točke lijevog dijela Bezierove krivulje [0, t] (de Casteljau).</summary>
    public static Hp[] BezierLeft(Hp[] b, double t)
    {
        var d = (Hp[])b.Clone();
        var left = new Hp[b.Length];
        left[0] = d[0];
        for (var r = 1; r < d.Length; r++)
        {
            for (var j = 0; j < d.Length - r; j++)
            {
                d[j] = Lerp(d[j], d[j + 1], t);
            }

            left[r] = d[0];
        }

        return left;
    }

    private static double Tolerance(double u0, double u1) => 1e-12 * Math.Max(1.0, Math.Abs(u1 - u0));

    private static int Multiplicity(double[] knots, double u, double tol)
    {
        var count = 0;
        foreach (var k in knots)
        {
            if (Math.Abs(k - u) <= tol)
            {
                count++;
            }
        }

        return count;
    }

    private static int FindSpan(double[] k, int n, int p, double u)
    {
        if (u >= k[n])
        {
            var s = n - 1;
            while (s > p && k[s] >= k[s + 1])
            {
                s--;
            }

            return s;
        }

        if (u <= k[p])
        {
            var s = p;
            while (s < n - 1 && k[s + 1] <= k[p])
            {
                s++;
            }

            return s;
        }

        var low = p;
        var high = n;
        var mid = (low + high) / 2;
        while (u < k[mid] || u >= k[mid + 1])
        {
            if (u < k[mid])
            {
                high = mid;
            }
            else
            {
                low = mid;
            }

            mid = (low + high) / 2;
        }

        return mid;
    }

    /// <summary>Umetanje jednog čvora <paramref name="u"/> (Piegl–Tiller A5.1) u homogenim koordinatama.</summary>
    private static (double[] Knots, Hp[] Points) InsertKnot(int p, double[] knots, Hp[] points, double u, double tol)
    {
        var n = points.Length;
        var existing = Array.FindIndex(knots, v => Math.Abs(v - u) <= tol);
        if (existing >= 0)
        {
            u = knots[existing];
        }

        var s = Multiplicity(knots, u, tol);
        var k = p;
        while (k < knots.Length - 2 && knots[k + 1] <= u + tol)
        {
            k++;
        }

        var q = new Hp[n + 1];
        for (var i = 0; i <= k - p; i++)
        {
            q[i] = points[i];
        }

        for (var i = k - s; i < n; i++)
        {
            q[i + 1] = points[i];
        }

        for (var i = k - p + 1; i <= k - s; i++)
        {
            var denominator = knots[i + p] - knots[i];
            var alpha = denominator < 1e-15 ? 0.0 : (u - knots[i]) / denominator;
            q[i] = new Hp(
                (alpha * points[i].X) + ((1 - alpha) * points[i - 1].X),
                (alpha * points[i].Y) + ((1 - alpha) * points[i - 1].Y),
                (alpha * points[i].W) + ((1 - alpha) * points[i - 1].W));
        }

        var inserted = new double[knots.Length + 1];
        Array.Copy(knots, inserted, k + 1);
        inserted[k + 1] = u;
        Array.Copy(knots, k + 1, inserted, k + 2, knots.Length - (k + 1));
        return (inserted, q);
    }
}
