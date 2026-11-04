namespace Inostvor.Cad;

/// <summary>
/// SPLINE kroz fit točke (kao AutoCAD): kubična B-spline krivulja koja prolazi kroz zadane točke (globalna interpolacija, parametrizacija
/// duljinom tetive, stegnuti vektor čvorova). Početna i završna tangenta zadaju se smjerom ili se procjenjuju iz susjednih točaka;
/// zatvorena krivulja ima jednaku tangentu na spoju (C1). Rezultat je neracionalni <see cref="CadSpline"/> koji se može zapisati u DXF.
/// </summary>
public static class CadSplineFit
{
    /// <summary>Najveći broj fit točaka (gusti sustav jednadžbi).</summary>
    public const int MaxFitPoints = 500;

    private const double Eps = 1e-9;

    /// <summary>Zapisuju se samo čisti kubični neracionalni neperiodični splineovi sa stegnutim čvorovima (tvori ih naredba SPLINE).</summary>
    public static bool IsWritable(CadSpline spline)
    {
        ArgumentNullException.ThrowIfNull(spline);
        if (spline.Degree != 3 || spline.IsRational || spline.Periodic)
        {
            return false;
        }

        var n = spline.ControlPoints.Count;
        var knots = spline.Knots;
        if (n < 4 || knots.Count != n + 4)
        {
            return false;
        }

        for (var i = 0; i < 3; i++)
        {
            if (Math.Abs(knots[i] - knots[i + 1]) > Eps || Math.Abs(knots[knots.Count - 1 - i] - knots[knots.Count - 2 - i]) > Eps)
            {
                return false;
            }
        }

        for (var i = 1; i < knots.Count; i++)
        {
            if (knots[i] < knots[i - 1] - Eps)
            {
                return false;
            }
        }

        return knots[^1] - knots[0] > Eps;
    }

    /// <summary>
    /// Gradi spline kroz <paramref name="fit"/> točke. <paramref name="startTangent"/> i <paramref name="endTangent"/> su smjerovi (duljina se
    /// ne koristi); <c>null</c> = procjena iz susjednih točaka. Kod zatvorene krivulje koristi se samo <paramref name="startTangent"/> (na spoju).
    /// </summary>
    public static bool TryFit(
        string layer,
        IReadOnlyList<CadPoint> fit,
        bool closed,
        CadPoint? startTangent,
        CadPoint? endTangent,
        out CadSpline? spline,
        out string? error)
    {
        ArgumentNullException.ThrowIfNull(layer);
        ArgumentNullException.ThrowIfNull(fit);
        spline = null;
        error = null;

        var q = new List<CadPoint>(fit.Count + 1);
        foreach (var p in fit)
        {
            if (!double.IsFinite(p.X) || !double.IsFinite(p.Y))
            {
                error = "Točka nije konačan broj.";
                return false;
            }

            if (q.Count == 0 || Distance(q[^1], p) > Eps)
            {
                q.Add(p);
            }
        }

        if (closed && q.Count > 1 && Distance(q[0], q[^1]) <= Eps)
        {
            q.RemoveAt(q.Count - 1);
        }

        if (q.Count < 2 || (closed && q.Count < 3))
        {
            error = closed ? "Zatvoreni spline traži najmanje tri različite točke." : "Spline traži najmanje dvije različite točke.";
            return false;
        }

        if (q.Count > MaxFitPoints)
        {
            error = $"Najviše {MaxFitPoints} točaka po splineu.";
            return false;
        }

        if (closed)
        {
            q.Add(q[0]);
        }

        var n = q.Count - 1; // Q_0..Q_n
        var chord = new double[n + 1];
        var total = 0.0;
        for (var i = 1; i <= n; i++)
        {
            total += Distance(q[i - 1], q[i]);
            chord[i] = total;
        }

        var u = new double[n + 1];
        for (var i = 0; i <= n; i++)
        {
            u[i] = chord[i] / total;
        }

        // Derivacije na krajevima (po parametru u iz [0,1]).
        CadPoint d0;
        CadPoint dn;
        if (closed)
        {
            var back = q[n - 1];
            var forward = q[1];
            var dir = UnitOrNull(startTangent) ?? UnitOrNull(new CadPoint(forward.X - back.X, forward.Y - back.Y)) ?? new CadPoint(1, 0);
            var speed = 0.5 * (((u[1] - u[0]) > Eps ? Distance(q[0], q[1]) / (u[1] - u[0]) : total) + ((u[n] - u[n - 1]) > Eps ? Distance(q[n - 1], q[n]) / (u[n] - u[n - 1]) : total));
            d0 = new CadPoint(dir.X * speed, dir.Y * speed);
            dn = d0;
        }
        else
        {
            d0 = EndDerivative(q, u, atStart: true, startTangent, total);
            dn = EndDerivative(q, u, atStart: false, endTangent, total);
        }

        // Stegnuti vektor čvorova: 4 nule, n-1 prosjeka tri susjedna parametra, 4 jedinice (Piegl–Tiller 9.2).
        var count = n + 3; // broj kontrolnih točaka
        var knots = new double[count + 4];
        for (var i = 0; i < 4; i++)
        {
            knots[i] = 0;
            knots[count + i] = 1;
        }

        for (var j = 0; j <= n - 2; j++)
        {
            knots[j + 4] = (u[j] + u[j + 1] + u[j + 2]) / 3.0;
        }

        var cx = new double[count];
        var cy = new double[count];
        cx[0] = q[0].X;
        cy[0] = q[0].Y;
        cx[count - 1] = q[n].X;
        cy[count - 1] = q[n].Y;
        cx[1] = cx[0] + (knots[4] / 3.0 * d0.X);
        cy[1] = cy[0] + (knots[4] / 3.0 * d0.Y);
        cx[count - 2] = cx[count - 1] - ((1.0 - knots[count - 1]) / 3.0 * dn.X);
        cy[count - 2] = cy[count - 1] - ((1.0 - knots[count - 1]) / 3.0 * dn.Y);

        // Nepoznanice P_2..P_n (n-1 komada) iz C(u_k) = Q_k, k = 1..n-1.
        var m = n - 1;
        if (m > 0)
        {
            var a = new double[m][];
            for (var i = 0; i < m; i++)
            {
                a[i] = new double[m];
            }

            var bx = new double[m];
            var by = new double[m];
            for (var k = 1; k <= n - 1; k++)
            {
                var span = FindSpan(knots, count, u[k]);
                var basis = BasisFunctions(knots, span, u[k]);
                var rx = q[k].X;
                var ry = q[k].Y;
                for (var r = 0; r < 4; r++)
                {
                    var index = span - 3 + r;
                    if (index == 0)
                    {
                        rx -= basis[r] * cx[0];
                        ry -= basis[r] * cy[0];
                    }
                    else if (index == 1)
                    {
                        rx -= basis[r] * cx[1];
                        ry -= basis[r] * cy[1];
                    }
                    else if (index == count - 2)
                    {
                        rx -= basis[r] * cx[count - 2];
                        ry -= basis[r] * cy[count - 2];
                    }
                    else if (index == count - 1)
                    {
                        rx -= basis[r] * cx[count - 1];
                        ry -= basis[r] * cy[count - 1];
                    }
                    else
                    {
                        a[k - 1][index - 2] += basis[r];
                    }
                }

                bx[k - 1] = rx;
                by[k - 1] = ry;
            }

            if (!Solve(a, bx, by, m, out var sx, out var sy))
            {
                error = "Spline kroz ove točke nije moguće izračunati.";
                return false;
            }

            for (var i = 0; i < m; i++)
            {
                cx[i + 2] = sx[i];
                cy[i + 2] = sy[i];
            }
        }

        var control = new CadPoint[count];
        for (var i = 0; i < count; i++)
        {
            if (!double.IsFinite(cx[i]) || !double.IsFinite(cy[i]))
            {
                error = "Spline kroz ove točke nije moguće izračunati.";
                return false;
            }

            control[i] = new CadPoint(cx[i], cy[i]);
        }

        var tolerance = Math.Max(1e-9, total * 1e-5);
        var approximation = Sample(knots, control, tolerance);
        spline = new CadSpline(0, layer, 3, knots, control, null, closed, approximation, tolerance);
        return true;
    }

    /// <summary>Spline iz kubičnih čvorova i kontrolnih točaka (rezultat rezanja/produženja); aproksimacija se računa iznova.</summary>
    internal static CadSpline FromParts(string layer, IReadOnlyList<double> knots, IReadOnlyList<CadPoint> control)
    {
        var k = knots.ToArray();
        var c = control.ToArray();
        var length = 0.0;
        for (var i = 1; i < c.Length; i++)
        {
            length += Distance(c[i - 1], c[i]);
        }

        var tolerance = Math.Max(1e-9, length * 1e-5);
        return new CadSpline(0, layer, 3, k, c, null, false, Sample(k, c, tolerance), tolerance);
    }

    private static CadPoint EndDerivative(List<CadPoint> q, double[] u, bool atStart, CadPoint? given, double total)
    {
        var n = q.Count - 1;
        var i0 = atStart ? 0 : n;
        var i1 = atStart ? 1 : n - 1;
        var i2 = atStart ? 2 : n - 2;
        var du = Math.Abs(u[i1] - u[i0]);
        var firstChord = Distance(q[i0], q[i1]);
        var speed = du > Eps ? firstChord / du : total;
        if (UnitOrNull(given) is { } dir)
        {
            return new CadPoint(dir.X * speed, dir.Y * speed);
        }

        if (n < 2)
        {
            return new CadPoint(q[n].X - q[0].X, q[n].Y - q[0].Y);
        }

        // Derivacija interpolacijskog polinoma drugog stupnja kroz tri krajnje točke (po parametru u).
        double t0 = u[i0];
        double t1 = u[i1];
        double t2 = u[i2];
        var c0 = ((t0 - t1) + (t0 - t2)) / ((t0 - t1) * (t0 - t2));
        var c1 = (t0 - t2) / ((t1 - t0) * (t1 - t2));
        var c2 = (t0 - t1) / ((t2 - t0) * (t2 - t1));
        return new CadPoint(
            (c0 * q[i0].X) + (c1 * q[i1].X) + (c2 * q[i2].X),
            (c0 * q[i0].Y) + (c1 * q[i1].Y) + (c2 * q[i2].Y));
    }

    private static CadPoint? UnitOrNull(CadPoint? v)
    {
        if (v is not { } p)
        {
            return null;
        }

        var len = Math.Sqrt((p.X * p.X) + (p.Y * p.Y));
        return len < Eps ? null : new CadPoint(p.X / len, p.Y / len);
    }

    private static int FindSpan(double[] knots, int controlCount, double u)
    {
        // Indeks span-a i takav da knots[i] <= u < knots[i+1]; kraj domene pripada zadnjem nenultom span-u.
        var high = controlCount; // knots[controlCount] = 1
        if (u >= knots[high] - 1e-15)
        {
            return high - 1;
        }

        var low = 3;
        var mid = (low + high) / 2;
        while (u < knots[mid] || u >= knots[mid + 1])
        {
            if (u < knots[mid])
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

    private static double[] BasisFunctions(double[] knots, int span, double u)
    {
        var n = new double[4];
        var left = new double[4];
        var right = new double[4];
        n[0] = 1.0;
        for (var j = 1; j <= 3; j++)
        {
            left[j] = u - knots[span + 1 - j];
            right[j] = knots[span + j] - u;
            var saved = 0.0;
            for (var r = 0; r < j; r++)
            {
                var denominator = right[r + 1] + left[j - r];
                var temp = Math.Abs(denominator) < 1e-300 ? 0.0 : n[r] / denominator;
                n[r] = saved + (right[r + 1] * temp);
                saved = left[j - r] * temp;
            }

            n[j] = saved;
        }

        return n;
    }

    private static bool Solve(double[][] a, double[] bx, double[] by, int size, out double[] x, out double[] y)
    {
        for (var col = 0; col < size; col++)
        {
            var pivot = col;
            for (var row = col + 1; row < size; row++)
            {
                if (Math.Abs(a[row][col]) > Math.Abs(a[pivot][col]))
                {
                    pivot = row;
                }
            }

            if (Math.Abs(a[pivot][col]) < 1e-14)
            {
                x = [];
                y = [];
                return false;
            }

            if (pivot != col)
            {
                (a[col], a[pivot]) = (a[pivot], a[col]);
                (bx[col], bx[pivot]) = (bx[pivot], bx[col]);
                (by[col], by[pivot]) = (by[pivot], by[col]);
            }

            for (var row = col + 1; row < size; row++)
            {
                var factor = a[row][col] / a[col][col];
                if (factor == 0)
                {
                    continue;
                }

                for (var k = col; k < size; k++)
                {
                    a[row][k] -= factor * a[col][k];
                }

                bx[row] -= factor * bx[col];
                by[row] -= factor * by[col];
            }
        }

        x = new double[size];
        y = new double[size];
        for (var row = size - 1; row >= 0; row--)
        {
            var sx = bx[row];
            var sy = by[row];
            for (var k = row + 1; k < size; k++)
            {
                sx -= a[row][k] * x[k];
                sy -= a[row][k] * y[k];
            }

            x[row] = sx / a[row][row];
            y[row] = sy / a[row][row];
        }

        return true;
    }

    /// <summary>Točka kubične B-spline krivulje u parametru <paramref name="u"/> (neracionalna, stegnuti čvorovi).</summary>
    public static CadPoint Evaluate(IReadOnlyList<double> knots, IReadOnlyList<CadPoint> control, double u)
    {
        ArgumentNullException.ThrowIfNull(knots);
        ArgumentNullException.ThrowIfNull(control);
        var k = knots as double[] ?? [.. knots];
        var span = FindSpan(k, control.Count, u);
        var basis = BasisFunctions(k, span, u);
        var x = 0.0;
        var y = 0.0;
        for (var r = 0; r < 4; r++)
        {
            var p = control[span - 3 + r];
            x += basis[r] * p.X;
            y += basis[r] * p.Y;
        }

        return new CadPoint(x, y);
    }

    /// <summary>Lomljena linija unutar <paramref name="tolerance"/> od krivulje (adaptivno raspolavljanje svakog raspona čvorova).</summary>
    private static List<CadPoint> Sample(double[] knots, CadPoint[] control, double tolerance)
    {
        var points = new List<CadPoint> { Evaluate(knots, control, knots[0]) };
        for (var s = 3; s < control.Length; s++)
        {
            var a = knots[s];
            var b = knots[s + 1];
            if (b - a < 1e-15)
            {
                continue;
            }

            const int initial = 4;
            for (var i = 0; i < initial; i++)
            {
                var ua = a + ((b - a) * i / initial);
                var ub = a + ((b - a) * (i + 1) / initial);
                Subdivide(knots, control, ua, ub, points[^1], Evaluate(knots, control, ub), tolerance, 0, points);
            }
        }

        return points;
    }

    private static void Subdivide(double[] knots, CadPoint[] control, double ua, double ub, CadPoint pa, CadPoint pb, double tolerance, int depth, List<CadPoint> into)
    {
        var um = 0.5 * (ua + ub);
        var pm = Evaluate(knots, control, um);
        if (depth < 12 && CadArcMath.DistanceToSegment(pa, pb, pm) > tolerance)
        {
            Subdivide(knots, control, ua, um, pa, pm, tolerance, depth + 1, into);
            Subdivide(knots, control, um, ub, pm, pb, tolerance, depth + 1, into);
            return;
        }

        into.Add(pb);
    }

    private static double Distance(CadPoint a, CadPoint b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return Math.Sqrt((dx * dx) + (dy * dy));
    }
}
