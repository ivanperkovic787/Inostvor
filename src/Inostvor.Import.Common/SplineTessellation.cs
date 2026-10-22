using Inostvor.Kernel.Primitives;

namespace Inostvor.Import.Common;

/// <summary>
/// B1 (docs/design/R3-DWG-PLAN.md §16.20): uzorkovanje SPLINE-a s ograničenim odstupanjem. Na svakom nenultom rasponu
/// čvorova [k_j, k_{j+1}) računa se gornja ograda M_j za |C″| (neracionalno: konveksna ljuska derivacijskih točaka
/// E_i; racionalno: C = A/w uz pozitivne težine, §16.20.3), a raspon se dijeli na m_j koraka tako da je
/// σ̄_M·M_j·h²/8 ≤ ε (siguran izračun §16.19.5.2). Zbroj m_j &gt; 4096 → odbijanje; nema tihog ograničavanja (§16.20.8).
/// <para>Razina 1 (dokaz): ograda u egzaktnoj aritmetici (§16.20.2/16.20.3). Zaokruživanje u binary64
/// (artifacts/c6/w1/zaokruzivanje-analiza.md): R-1 — svi međurezultati ograde moraju biti 0 ili u [2⁻⁵⁰⁰, 2⁵⁰⁰]
/// (bez podljeva/preljeva; inače odbijanje), pa vrijedi relativni model pogreške; R-2 — racionalna ograda uključuje
/// apsolutni član za zaokruživanje homogenih točaka; R-3 — STVARNI izračunati koraci parametara provjeravaju se a
/// posteriori prema Δ̂_j. Ograda pogreške evaluacije točaka (de Boor) i svjetske transformacije NIJE dio ovoga (R-4,
/// razina 2) — ukupna geometrijska tolerancija se ne tvrdi.</para>
/// </summary>
internal static class SplineTessellation
{
    /// <summary>Stupanj nije ograničen pri čitanju (samo p ≥ 1); veći međuspremnici idu na gomilu.</summary>
    private const int StackLimit = 32;

    /// <summary>R-3: koliko puta se m_j smije povećati za 1 ako izračunati koraci ne prođu provjeru.</summary>
    private const int MaxStepAttempts = 4;

    private static readonly double Unit = Math.ScaleB(1.0, -53);

    /// <summary>Završni relativni faktor ograde; dokaz za neracionalni slučaj troši ≈ 17u od ≈ 8796u (analiza §1).</summary>
    private static readonly double BoundSlack = 1.0 + Math.ScaleB(1.0, -40);

    /// <summary>R-3: fl(x)·(1 + 2⁻⁵⁰) zaokruženo je ≥ x za svaki izračunati korak fl(x) (analiza §3b).</summary>
    private static readonly double StepUpperFactor = 1.0 + Math.ScaleB(1.0, -50);

    /// <summary>Najmanji normalni double (2⁻¹⁰²²): ispod njega relativni model ne vrijedi.</summary>
    private static readonly double MinNormal = Math.ScaleB(1.0, -1022);

    /// <summary>
    /// Gornje ograde |C″| po rasponima: element j (Degree ≤ j &lt; broj kontrolnih točaka) vrijedi za [k_j, k_{j+1});
    /// za raspon nulte duljine je 0. False ako je neki međurezultat izvan domene R-1 ili ograda nije konačna.
    /// </summary>
    internal static bool TrySpanBounds(NurbsCurve curve, out double[] bounds)
    {
        var p = curve.Degree;
        var k = curve.Knots;
        var pts = curve.ControlPoints;
        var w = curve.Weights;
        var n = pts.Count;
        bounds = new double[n];
        if (p < 2)
        {
            return true; // C″ = 0 (stupanj 1: polilinija je točna)
        }

        for (var j = p; j < n; j++)
        {
            if (!(k[j + 1] > k[j]))
            {
                continue;
            }

            var ok = true;
            var m = w is null ? NonRationalBound(p, k, pts, j, ref ok) : RationalBound(p, k, pts, w, j, ref ok);
            if (!ok || !SafeTessellation.IsOperand(m) || m < 0.0)
            {
                return false;
            }

            bounds[j] = m;
        }

        return true;
    }

    /// <summary>
    /// Parametri uzorkovanja (rastući; zatvoreno: bez završnog parametra, segment zatvaranja dodaje pretvorba). False uz
    /// razlog kad je ograda izvan domene, kad je potrebno više od <see cref="SafeTessellation.MaxChords"/> tetiva ili
    /// kad se izračunati koraci ne mogu dokazati unutar ograde (R-3).
    /// </summary>
    internal static bool TryParameters(
        NurbsCurve curve, bool closed, double sigmaUpper, double epsilon, out List<double> parameters, out int chords, out string? rejection)
    {
        parameters = [];
        chords = 0;
        rejection = null;
        if (!TrySpanBounds(curve, out var bounds))
        {
            rejection = "SPLINE: ograda zakrivljenosti izvan podržanog numeričkog raspona, preskočen.";
            return false;
        }

        var p = curve.Degree;
        var k = curve.Knots;
        var n = curve.ControlPoints.Count;
        var counts = new int[n];
        var required = 0.0;
        var ok = true;
        for (var j = p; j < n; j++)
        {
            var a = k[j];
            var b = k[j + 1];
            if (!(b > a))
            {
                continue;
            }

            if (SafeTessellation.TryChordCount(b - a, sigmaUpper, bounds[j], epsilon, minChords: 1, out var m, out var req))
            {
                counts[j] = m;
                required += m;
            }
            else
            {
                ok = false;
                required += double.IsFinite(req) ? req : double.PositiveInfinity;
            }
        }

        if (!ok || !(required <= SafeTessellation.MaxChords))
        {
            rejection = TooMany(required, epsilon);
            return false;
        }

        // R-3: parametri se generiraju po rasponu i STVARNI koraci (razlike izračunatih doubleova) provjeravaju se prema
        // Δ̂_j; ako ne prolaze, m_j se povećava (najviše MaxStepAttempts puta), uz granicu 4096 za zbroj.
        var list = new List<double>((int)required + 1);
        var total = 0;
        for (var j = p; j < n; j++)
        {
            var a = k[j];
            var b = k[j + 1];
            if (!(b > a))
            {
                continue;
            }

            var limit = StepLimit(sigmaUpper, bounds[j], epsilon);
            var start = list.Count;
            var mj = counts[j];
            var accepted = false;
            for (var attempt = 0; attempt <= MaxStepAttempts; attempt++)
            {
                if (total + mj > SafeTessellation.MaxChords)
                {
                    rejection = TooMany(total + mj, epsilon);
                    return false;
                }

                list.RemoveRange(start, list.Count - start);
                if (TryAppendSpan(list, a, b, mj, limit))
                {
                    accepted = true;
                    break;
                }

                mj++;
            }

            if (!accepted)
            {
                rejection = "SPLINE: koraci parametra ne mogu se dokazati unutar ograde tetive, preskočen.";
                return false;
            }

            total += mj;
        }

        if (!closed)
        {
            list.Add(curve.End);
        }

        parameters = list;
        chords = total;
        return true;
    }

    private static string TooMany(double required, double epsilon)
        => "SPLINE zahtijeva " + SafeTessellation.Format(required) + " tetiva za toleranciju "
           + SafeTessellation.Format(epsilon) + " mm (najviše 4096) i preskočen je.";

    /// <summary>
    /// R-3: Δ̂ = √(8ε/(σ̄·M̂)) istim redoslijedom kao <see cref="SafeTessellation.TryChordCount"/>; vrijedi
    /// Δ̂ ≤ Δ·(1 + 3u) uz d₂, d₃ normalne. M̂ = 0 → +∞ (ravni raspon). d₂ ili d₃ ispod normalnog raspona → 0 (provjera tada
    /// pada, raspon se odbija).
    /// </summary>
    internal static double StepLimit(double sigmaUpper, double bound, double epsilon)
    {
        if (bound == 0.0)
        {
            return double.PositiveInfinity;
        }

        var d1 = 8.0 * epsilon;
        var d2 = sigmaUpper * bound;
        if (!(d2 >= MinNormal))
        {
            return 0.0;
        }

        var d3 = d1 / d2;
        return d3 >= MinNormal ? Math.Sqrt(d3) : 0.0;
    }

    /// <summary>
    /// R-3: dodaje u_i = a + (b − a)·i/m (i = 0 … m − 1) i provjerava svaki stvarni korak do sljedećeg parametra
    /// (zadnji do b): fl(fl(korak)·(1 + 2⁻⁵⁰))·(1 + 2⁻⁵⁰) ≤ Δ̂ povlači pravi korak ≤ Δ (analiza §3b, R-3).
    /// Korak ≤ 0 (rezolucija parametra iscrpljena) → false.
    /// </summary>
    internal static bool TryAppendSpan(List<double> list, double a, double b, int m, double limit)
    {
        var previous = a;
        list.Add(a);
        for (var i = 1; i <= m; i++)
        {
            var next = i < m ? a + ((b - a) * i / m) : b;
            var step = next - previous;
            if (!(step > 0.0))
            {
                return false;
            }

            var upper = step * StepUpperFactor;
            if (!(upper * SafeTessellation.SafetyFactor <= limit))
            {
                return false;
            }

            if (i < m)
            {
                list.Add(next);
            }

            previous = next;
        }

        return true;
    }

    /// <summary>R-1: međurezultat mora biti 0 ili u [2⁻⁵⁰⁰, 2⁵⁰⁰]; inače se ograda odbija.</summary>
    private static double G(double x, ref bool ok)
    {
        ok &= SafeTessellation.IsOperand(x);
        return x;
    }

    /// <summary>
    /// Neracionalno: D_i = p·(P_{i+1} − P_i)/(k_{i+p+1} − k_{i+1}), E_i = (p − 1)·(D_{i+1} − D_i)/(k_{i+p+1} − k_{i+2});
    /// na rasponu j vrijedi |C″| ≤ max |E_i|, i = j − p … j − 2. Dodatak 8u(p − 1)·max‖D̂‖₁/min nazivnik E pokriva
    /// pogrešku razlike izračunatih D-ova; uz R-1 izračunati rezultat je ≥ prave ograde (analiza §1, dokaz).
    /// </summary>
    private static double NonRationalBound(int p, IReadOnlyList<double> k, IReadOnlyList<CadPoint3> pts, int j, ref bool ok)
    {
        Span<double> dx = p <= StackLimit ? stackalloc double[p] : new double[p];
        Span<double> dy = p <= StackLimit ? stackalloc double[p] : new double[p];
        var maxD = 0.0;
        for (var t = 0; t < p; t++)
        {
            var i = j - p + t;
            var den = G(k[i + p + 1] - k[i + 1], ref ok);
            if (den > 0.0)
            {
                dx[t] = G(G(p * G(pts[i + 1].X - pts[i].X, ref ok), ref ok) / den, ref ok);
                dy[t] = G(G(p * G(pts[i + 1].Y - pts[i].Y, ref ok), ref ok) / den, ref ok);
            }

            maxD = Math.Max(maxD, G(Math.Abs(dx[t]) + Math.Abs(dy[t]), ref ok));
        }

        var maxE = 0.0;
        var minDen = double.PositiveInfinity;
        for (var t = 0; t < p - 1; t++)
        {
            var i = j - p + t;
            var den = G(k[i + p + 1] - k[i + 2], ref ok);
            if (!(den > 0.0))
            {
                continue;
            }

            minDen = Math.Min(minDen, den);
            var ex = G(G((p - 1) * G(dx[t + 1] - dx[t], ref ok), ref ok) / den, ref ok);
            var ey = G(G((p - 1) * G(dy[t + 1] - dy[t], ref ok), ref ok) / den, ref ok);
            maxE = Math.Max(maxE, G(Math.Sqrt((ex * ex) + (ey * ey)), ref ok));
        }

        var slack = double.IsPositiveInfinity(minDen) ? 0.0 : G(G(G(8.0 * Unit * (p - 1), ref ok) * maxD, ref ok) / minDen, ref ok);
        return G(G(maxE + slack, ref ok) * BoundSlack, ref ok);
    }

    /// <summary>
    /// Racionalno (§16.20.3): homogene točke (w_i·(P_i − O), w_i) uz lokalno ishodište O = P_{j−p}; derivacijske točke kao
    /// gore po komponentama; w ≥ w_min &gt; 0, |C − O| ≤ R; |C′| ≤ (|A′| + |w′|·R)/w_min;
    /// M = (|A″| + 2|w′|·|C′| + |w″|·R)/w_min.
    /// R-2 (analiza §2): zaokruživanje homogenih točaka Ĥ = fl(w·fl(P − O)) daje apsolutnu pogrešku razlika
    /// ≤ γ₂(|Ĥ_{t+1}| + |Ĥ_t|), koja nije razmjerna |D|; zato a1 += 4p·u·max‖Ĥ‖₁/min den1 i
    /// a2 += 8p(p − 1)·u·max‖Ĥ‖₁/(min den1·min den2) (2γ₂ ≤ 4u). Relativne pogreške pokriva završni faktor (formula je
    /// monotona u a1, a2, w1, w2, R i 1/w_min).
    /// </summary>
    private static double RationalBound(
        int p, IReadOnlyList<double> k, IReadOnlyList<CadPoint3> pts, IReadOnlyList<double> w, int j, ref bool ok)
    {
        var ox = pts[j - p].X;
        var oy = pts[j - p].Y;
        Span<double> hx = p + 1 <= StackLimit ? stackalloc double[p + 1] : new double[p + 1];
        Span<double> hy = p + 1 <= StackLimit ? stackalloc double[p + 1] : new double[p + 1];
        Span<double> hw = p + 1 <= StackLimit ? stackalloc double[p + 1] : new double[p + 1];
        var wMin = double.PositiveInfinity;
        var radius = 0.0;
        var maxH = 0.0;
        for (var t = 0; t <= p; t++)
        {
            var i = j - p + t;
            var rx = G(pts[i].X - ox, ref ok);
            var ry = G(pts[i].Y - oy, ref ok);
            hx[t] = G(G(w[i], ref ok) * rx, ref ok);
            hy[t] = G(w[i] * ry, ref ok);
            hw[t] = w[i];
            wMin = Math.Min(wMin, w[i]);
            radius = Math.Max(radius, G(Math.Sqrt((rx * rx) + (ry * ry)), ref ok));
            maxH = Math.Max(maxH, G(Math.Abs(hx[t]) + Math.Abs(hy[t]), ref ok));
        }

        Span<double> dx = p <= StackLimit ? stackalloc double[p] : new double[p];
        Span<double> dy = p <= StackLimit ? stackalloc double[p] : new double[p];
        Span<double> dw = p <= StackLimit ? stackalloc double[p] : new double[p];
        double a1 = 0.0, w1 = 0.0, maxDxy = 0.0, maxDw = 0.0;
        var minDen1 = double.PositiveInfinity;
        for (var t = 0; t < p; t++)
        {
            var i = j - p + t;
            var den = G(k[i + p + 1] - k[i + 1], ref ok);
            if (den > 0.0)
            {
                minDen1 = Math.Min(minDen1, den);
                dx[t] = G(G(p * G(hx[t + 1] - hx[t], ref ok), ref ok) / den, ref ok);
                dy[t] = G(G(p * G(hy[t + 1] - hy[t], ref ok), ref ok) / den, ref ok);
                dw[t] = G(G(p * G(hw[t + 1] - hw[t], ref ok), ref ok) / den, ref ok);
            }

            a1 = Math.Max(a1, G(Math.Sqrt((dx[t] * dx[t]) + (dy[t] * dy[t])), ref ok));
            w1 = Math.Max(w1, Math.Abs(dw[t]));
            maxDxy = Math.Max(maxDxy, G(Math.Abs(dx[t]) + Math.Abs(dy[t]), ref ok));
            maxDw = Math.Max(maxDw, Math.Abs(dw[t]));
        }

        double a2 = 0.0, w2 = 0.0;
        var minDen2 = double.PositiveInfinity;
        for (var t = 0; t < p - 1; t++)
        {
            var i = j - p + t;
            var den = G(k[i + p + 1] - k[i + 2], ref ok);
            if (!(den > 0.0))
            {
                continue;
            }

            minDen2 = Math.Min(minDen2, den);
            var ex = G(G((p - 1) * G(dx[t + 1] - dx[t], ref ok), ref ok) / den, ref ok);
            var ey = G(G((p - 1) * G(dy[t + 1] - dy[t], ref ok), ref ok) / den, ref ok);
            var ew = G(G((p - 1) * G(dw[t + 1] - dw[t], ref ok), ref ok) / den, ref ok);
            a2 = Math.Max(a2, G(Math.Sqrt((ex * ex) + (ey * ey)), ref ok));
            w2 = Math.Max(w2, Math.Abs(ew));
        }

        if (!double.IsPositiveInfinity(minDen2))
        {
            a2 = G(a2 + G(G(G(8.0 * Unit * (p - 1), ref ok) * maxDxy, ref ok) / minDen2, ref ok), ref ok);
            w2 = G(w2 + G(G(G(8.0 * Unit * (p - 1), ref ok) * maxDw, ref ok) / minDen2, ref ok), ref ok);
        }

        if (!double.IsPositiveInfinity(minDen1))
        {
            // R-2: apsolutni član zaokruživanja homogenih točaka.
            var deltaD = G(G(G(4.0 * Unit * p, ref ok) * maxH, ref ok) / minDen1, ref ok);
            a1 = G(a1 + deltaD, ref ok);
            if (!double.IsPositiveInfinity(minDen2))
            {
                a2 = G(a2 + G(G(G(2.0 * (p - 1), ref ok) * deltaD, ref ok) / minDen2, ref ok), ref ok);
            }
        }

        radius = G(radius * BoundSlack, ref ok);
        var c1 = G(G(a1 + G(w1 * radius, ref ok), ref ok) / wMin, ref ok);
        var m = G(G(G(a2 + G(G(2.0 * w1, ref ok) * c1, ref ok), ref ok) + G(w2 * radius, ref ok), ref ok) / wMin, ref ok);
        return G(m * BoundSlack, ref ok);
    }
}
