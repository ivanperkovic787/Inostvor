using Inostvor.Kernel.Primitives;

namespace Inostvor.Import.Common;

/// <summary>
/// R2 (docs/design/R2-TESELACIJA-PLAN.md, R2-D2): JEDAN evaluator krivulja B-spline/NURBS za sve izvore (DXF SPLINE, DWG
/// u R3, SAT intcurve iz RG-a). Puni vektor čvorova, domena [k_p, k_n].
/// <list type="bullet">
/// <item>Neracionalno (bez težina ili sve težine 1): de Boor u kartezijskim koordinatama — ISTA aritmetika kao RG-ov
/// <c>AcisBSpline</c> do R2, pa se izlaz REGION-a ne mijenja ni u zadnjem bitu.</item>
/// <item>Racionalno: de Boor u homogenim koordinatama (w·x, w·y, w·z, w), zatim dijeljenje s w.</item>
/// </list>
/// Tvrdnja podrške je točno ono što testovi dokazuju: evaluacija prema zadanim čvorovima i težinama. Periodični splineovi
/// računaju se nad zadanim čvorovima (kakvi su zapisani), bez dodatne „periodične" interpretacije.
/// </summary>
internal sealed class NurbsCurve
{
    private readonly double[] _knots;
    private readonly CadPoint3[] _points;
    private readonly double[]? _weights;

    private NurbsCurve(int degree, double[] knots, CadPoint3[] points, double[]? weights)
    {
        Degree = degree;
        _knots = knots;
        _points = points;
        _weights = weights;
    }

    public int Degree { get; }

    public double Start => _knots[Degree];

    public double End => _knots[_points.Length];

    public bool IsRational => _weights is not null;

    /// <summary>B1 (§16.20.10): puni vektor čvorova (nakon eventualnog periodičnog proširenja) — samo za ogradu zakrivljenosti.</summary>
    internal IReadOnlyList<double> Knots => _knots;

    /// <summary>B1: kontrolne točke kakve koristi evaluator.</summary>
    internal IReadOnlyList<CadPoint3> ControlPoints => _points;

    /// <summary>B1: težine kakve koristi evaluator; <c>null</c> = neracionalno.</summary>
    internal IReadOnlyList<double>? Weights => _weights;

    /// <summary>Valjana krivulja ili opis razloga (za <c>DEGENERATE_ENTITY</c>, R2-D3). Nikad ne baca zbog podataka.</summary>
    public static bool TryCreate(
        int degree,
        IReadOnlyList<double> knots,
        IReadOnlyList<CadPoint3> controlPoints,
        IReadOnlyList<double>? weights,
        out NurbsCurve? curve,
        out string? problem)
    {
        ArgumentNullException.ThrowIfNull(knots);
        ArgumentNullException.ThrowIfNull(controlPoints);
        curve = null;
        problem = Validate(degree, knots, controlPoints, weights);
        if (problem is not null)
        {
            return false;
        }

        // Sve težine 1 = neracionalno (ista aritmetika kao bez težina).
        double[]? w = weights is null || weights.Count == 0 || weights.All(x => x == 1.0) ? null : [.. weights];
        curve = new NurbsCurve(degree, [.. knots], [.. controlPoints], w);
        return true;
    }

    public static NurbsCurve Create(int degree, IReadOnlyList<double> knots, IReadOnlyList<CadPoint3> controlPoints, IReadOnlyList<double>? weights = null)
        => TryCreate(degree, knots, controlPoints, weights, out var curve, out var problem)
            ? curve!
            : throw new ArgumentException("Neispravan B-spline: " + problem, nameof(knots));

    /// <summary>
    /// R3 P-B (docs/design/R3-DWG-PLAN.md §12.14, §12.14a): periodični zapis „jedan period" (n točaka, n + 1 čvorova
    /// t0 … tn) → ista parametarska krivulja kao standardni NURBS, BEZ aproksimacije: zadnjih p točaka (i njihovih težina)
    /// ide ispred svih n, čvorovi se periodično proširuju (E[j] = t[(j − p) mod n] + ⌊(j − p)/n⌋·T), domena [t0, tn].
    /// Provjerava samo MATEMATIČKU valjanost (V2–V8, stupanj 1 … 10); podržani opseg (R3-D10) provodi DWG adapter.
    /// Oznaku zatvorenosti (V1) provjerava pretvorba. Nikad ne baca zbog podataka.
    /// </summary>
    public static bool TryCreatePeriodic(
        int degree,
        IReadOnlyList<double> knots,
        IReadOnlyList<CadPoint3> controlPoints,
        IReadOnlyList<double>? weights,
        out NurbsCurve? curve,
        out string? problem)
    {
        ArgumentNullException.ThrowIfNull(knots);
        ArgumentNullException.ThrowIfNull(controlPoints);
        curve = null;
        problem = ValidatePeriodic(degree, knots, controlPoints, weights);
        if (problem is not null)
        {
            return false;
        }

        var (q, w, e) = ExtendPeriodic(degree, knots, controlPoints, weights);
        return TryCreate(degree, e, q, w, out curve, out problem);
    }

    /// <summary>
    /// Periodično proširenje (bez provjera; ulaz mora proći <see cref="ValidatePeriodic"/>). <c>internal</c> da testovi
    /// izravno provjere poravnanje točaka, težina i čvorova (§12.14b B5d).
    /// Q[i] = P[(i + s) mod n], W[i] = w[(i + s) mod n], s = (n − p) mod n, i = 0 … n + p − 1;
    /// E[j] = t[m − q·n] + q·T, m = j − p, q = ⌊m / n⌋, j = 0 … n + 2p (za 0 ≤ m ≤ n doslovno t[m]).
    /// </summary>
    internal static (CadPoint3[] Points, double[]? Weights, double[] Knots) ExtendPeriodic(
        int degree, IReadOnlyList<double> knots, IReadOnlyList<CadPoint3> controlPoints, IReadOnlyList<double>? weights)
    {
        var n = controlPoints.Count;
        var p = degree;
        var s = ((n - p) % n + n) % n;
        var period = knots[n] - knots[0];
        var hasWeights = weights is not null && weights.Count > 0;

        var q = new CadPoint3[n + p];
        var w = hasWeights ? new double[n + p] : null;
        for (var i = 0; i < n + p; i++)
        {
            var k = (i + s) % n;
            q[i] = controlPoints[k];
            if (w is not null)
            {
                w[i] = weights![k];
            }
        }

        var e = new double[n + (2 * p) + 1];
        for (var j = 0; j < e.Length; j++)
        {
            var m = j - p;
            if (m >= 0 && m <= n)
            {
                e[j] = knots[m]; // izvorni period doslovno (E[p … p+n] = t[0 … n]); bez zaokruživanja t0 + T
                continue;
            }

            var wrap = (int)Math.Floor((double)m / n);
            e[j] = knots[m - (wrap * n)] + (wrap * period);
        }

        return (q, w, e);
    }

    public CadPoint3 Evaluate(double u)
    {
        var p = Degree;
        var n = _points.Length;
        u = Math.Clamp(u, Start, End);
        var k = p;
        while (k < n - 1 && _knots[k + 1] <= u)
        {
            k++;
        }

        return _weights is null ? DeBoor(u, k) : DeBoorRational(u, k, _weights);
    }

    /// <summary>
    /// n točaka jednoliko po parametru. Otvoreno: obje krajnje točke (korak (b − a)/(n − 1)). Zatvoreno (R2-D6, kao netDxf
    /// za <c>IsClosed</c>): korak (b − a)/n, BEZ ponovljene krajnje točke — segment zatvaranja dodaje pretvorba.
    /// </summary>
    public List<Point2> Sample(int count, bool closed)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, closed ? 1 : 2);
        var a = Start;
        var b = End;
        var points = new List<Point2>(count);
        for (var j = 0; j < count; j++)
        {
            var u = closed ? a + ((b - a) * j / count) : a + ((b - a) * j / (count - 1));
            var p = Evaluate(u);
            points.Add(new Point2(p.X, p.Y));
        }

        return points;
    }

    private CadPoint3 DeBoor(double u, int k)
    {
        // Doslovno RG AcisBSpline.Evaluate (do R2) — bit-identičan izlaz.
        var p = Degree;
        var d = new CadPoint3[p + 1];
        for (var j = 0; j <= p; j++)
        {
            d[j] = _points[j + k - p];
        }

        for (var r = 1; r <= p; r++)
        {
            for (var j = p; j >= r; j--)
            {
                var i = j + k - p;
                var span = _knots[i + p - r + 1] - _knots[i];
                var alpha = span > 0.0 ? (u - _knots[i]) / span : 0.0;
                d[j] = new CadPoint3(
                    ((1.0 - alpha) * d[j - 1].X) + (alpha * d[j].X),
                    ((1.0 - alpha) * d[j - 1].Y) + (alpha * d[j].Y),
                    ((1.0 - alpha) * d[j - 1].Z) + (alpha * d[j].Z));
            }
        }

        return d[p];
    }

    private CadPoint3 DeBoorRational(double u, int k, double[] weights)
    {
        var p = Degree;
        var x = new double[p + 1];
        var y = new double[p + 1];
        var z = new double[p + 1];
        var w = new double[p + 1];
        for (var j = 0; j <= p; j++)
        {
            var c = _points[j + k - p];
            var wj = weights[j + k - p];
            x[j] = c.X * wj;
            y[j] = c.Y * wj;
            z[j] = c.Z * wj;
            w[j] = wj;
        }

        for (var r = 1; r <= p; r++)
        {
            for (var j = p; j >= r; j--)
            {
                var i = j + k - p;
                var span = _knots[i + p - r + 1] - _knots[i];
                var alpha = span > 0.0 ? (u - _knots[i]) / span : 0.0;
                x[j] = ((1.0 - alpha) * x[j - 1]) + (alpha * x[j]);
                y[j] = ((1.0 - alpha) * y[j - 1]) + (alpha * y[j]);
                z[j] = ((1.0 - alpha) * z[j - 1]) + (alpha * z[j]);
                w[j] = ((1.0 - alpha) * w[j - 1]) + (alpha * w[j]);
            }
        }

        return new CadPoint3(x[p] / w[p], y[p] / w[p], z[p] / w[p]);
    }

    /// <summary>R3 P-B: provjere V2–V8 iz §12.14, redom; prva koja padne daje razlog.</summary>
    private static string? ValidatePeriodic(int degree, IReadOnlyList<double> knots, IReadOnlyList<CadPoint3> points, IReadOnlyList<double>? weights)
    {
        var n = points.Count;
        if (degree < 1 || degree > 10)
        {
            return "stupanj izvan 1 … 10";
        }

        if (n < degree + 1)
        {
            return "premalo kontrolnih točaka za stupanj";
        }

        if (knots.Count != n + 1)
        {
            return "broj čvorova nije n + 1";
        }

        for (var i = 0; i < knots.Count; i++)
        {
            if (!double.IsFinite(knots[i]) || (i > 0 && !(knots[i] >= knots[i - 1])))
            {
                return "nekonačne vrijednosti ili opadajući čvorovi";
            }
        }

        if (points.Any(c => !double.IsFinite(c.X) || !double.IsFinite(c.Y) || !double.IsFinite(c.Z)))
        {
            return "nekonačne vrijednosti ili opadajući čvorovi";
        }

        if (!(knots[n] - knots[0] > 0.0))
        {
            return "prazan period";
        }

        // V7: višestrukost čvora (ciklički, t0 ≡ tn) = 1 + najdulji niz uzastopnih praznih intervala; mora biti ≤ p.
        var longestRun = 0;
        for (var start = 0; start < n; start++)
        {
            var run = 0;
            while (run < n && knots[((start + run) % n) + 1] - knots[(start + run) % n] == 0.0)
            {
                run++;
            }

            longestRun = Math.Max(longestRun, run);
        }

        if (longestRun + 1 > degree)
        {
            return "višestrukost čvora veća od stupnja (neprovjereno)";
        }

        if (weights is not null && weights.Count > 0
            && (weights.Count != n || weights.Any(w => !double.IsFinite(w) || !(w > 0.0))))
        {
            return "neispravne težine";
        }

        return null;
    }

    private static string? Validate(int degree, IReadOnlyList<double> knots, IReadOnlyList<CadPoint3> points, IReadOnlyList<double>? weights)
    {
        if (degree < 1)
        {
            return "stupanj manji od 1";
        }

        if (points.Count < degree + 1)
        {
            return "premalo kontrolnih točaka za stupanj";
        }

        if (knots.Count != points.Count + degree + 1)
        {
            return "broj čvorova nije broj kontrolnih točaka + stupanj + 1";
        }

        for (var i = 0; i < knots.Count; i++)
        {
            if (!double.IsFinite(knots[i]) || (i > 0 && !(knots[i] >= knots[i - 1])))
            {
                return "čvorovi nisu konačni i neopadajući";
            }
        }

        if (!(knots[points.Count] > knots[degree]))
        {
            return "prazna domena";
        }

        if (points.Any(c => !double.IsFinite(c.X) || !double.IsFinite(c.Y) || !double.IsFinite(c.Z)))
        {
            return "kontrolna točka nije konačna";
        }

        if (weights is not null && weights.Count > 0)
        {
            if (weights.Count != points.Count)
            {
                return "broj težina nije broj kontrolnih točaka";
            }

            if (weights.Any(w => !double.IsFinite(w) || !(w > 0.0)))
            {
                return "težina nije konačna i pozitivna";
            }
        }

        return null;
    }
}
