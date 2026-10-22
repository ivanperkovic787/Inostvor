using System.Globalization;
using Inostvor.Kernel;
using Inostvor.Kernel.Transforms;

namespace Inostvor.Import.Common;

/// <summary>
/// Common v5.1 (docs/design/R3-DWG-PLAN.md §16.19): siguran broj tetiva i numerička domena D2–D6 za uzorkovanje
/// elipse. Razina 1 (§16.19.9): ograda segmentacije i pravilo za N dokazani su (§16.19.2, §16.19.5.2). Razina 2:
/// σ̄_M, ovojnica i domena su inženjerska procjena (artifacts/c6/I1-dpt.md), NE dokazana gornja granica.
/// </summary>
internal static class SafeTessellation
{
    /// <summary>§16.19.3: više tetiva od ovoga znači odbijanje, nikad tiho ograničavanje.</summary>
    internal const int MaxChords = Tessellation.MaxChordsPerArc;

    /// <summary>D3 (§16.19.5.1): |parametar elipse| ≤ T.</summary>
    internal const double MaxParameterRad = 64.0;

    /// <summary>D4: ovojnica X ≤ 10⁹ mm.</summary>
    internal const double MaxEnvelopeMm = 1e9;

    /// <summary>D5: 10⁻⁶ mm ≤ σ̄_M·max(a, b) ≤ 10⁶ mm.</summary>
    internal const double MinScaledAxisMm = 1e-6;

    /// <summary>D5: gornja granica.</summary>
    internal const double MaxScaledAxisMm = 1e6;

    /// <summary>
    /// I-1 nacrt §4.4: apsolutni dodatak κ·Π_lin uz σ̄_M (D ≤ 32). Faktor 1,5 pokriva normu rotacije elipse
    /// (|cos| + |sin| ≤ √2) koja nije u ovojnici lanca INSERT-a.
    /// </summary>
    private const double KappaTimesRotationNorm = 3.0e-13 * 1.5;

    /// <summary>§16.19.5.2: c₈ = 1 + 2⁻⁵⁰ (binary64, točno).</summary>
    internal static readonly double SafetyFactor = 1.0 + Math.ScaleB(1.0, -50);

    /// <summary>Relativni dodatak uz izračunati Q + R: 1 + 2⁻⁴⁸.</summary>
    private static readonly double SigmaRelativeSlack = 1.0 + Math.ScaleB(1.0, -48);

    /// <summary>Zaokruživanje ovojnice prema gore po operaciji sastavljanja: 1 + 2⁻⁴⁰.</summary>
    internal static readonly double EnvelopeSlack = 1.0 + Math.ScaleB(1.0, -40);

    /// <summary>D6: najmanji dopušteni operand različit od nule, 2⁻⁵⁰⁰.</summary>
    internal static readonly double MinOperand = Math.ScaleB(1.0, -500);

    /// <summary>D6: najveći dopušteni operand, 2⁵⁰⁰.</summary>
    internal static readonly double MaxOperand = Math.ScaleB(1.0, 500);

    /// <summary>
    /// D6 za kut rotacije elipse u stupnjevima (zamjenski uvjet za operand atan2 u <c>CadEllipseAxisForm</c>):
    /// |kut| ≥ 2⁻⁴⁹⁰ povlači |atan2| = |kut|·π/180·(1 ± 3u) &gt; 2⁻⁵⁰⁰.
    /// </summary>
    internal static readonly double MinRotationDeg = Math.ScaleB(1.0, -490);

    /// <summary>D6: operand je 0 ili |x| ∈ [2⁻⁵⁰⁰, 2⁵⁰⁰] (NaN i ±∞ ne prolaze).</summary>
    internal static bool IsOperand(double x)
    {
        if (x == 0.0)
        {
            return true;
        }

        var abs = Math.Abs(x);
        return abs >= MinOperand && abs <= MaxOperand;
    }

    /// <summary>D6 za svih šest elemenata matrice.</summary>
    internal static bool IsMatrixInDomain(in Matrix3x2d m)
        => IsOperand(m.M11) && IsOperand(m.M12) && IsOperand(m.M21) && IsOperand(m.M22) && IsOperand(m.M31) && IsOperand(m.M32);

    /// <summary>
    /// Konzervativna norma apsolutnog linearnog dijela: najveći zbroj retka ili stupca (pokriva obje konvencije
    /// množenja). Koristi se samo za ovojnicu.
    /// </summary>
    internal static double LinearNorm(in Matrix3x2d m)
    {
        var a = Math.Abs(m.M11);
        var b = Math.Abs(m.M12);
        var c = Math.Abs(m.M21);
        var d = Math.Abs(m.M22);
        return Math.Max(Math.Max(a + b, c + d), Math.Max(a + c, b + d));
    }

    /// <summary>
    /// σ̄_M (I-1 nacrt §4.4): (Q̂ + R̂)·(1 + 2⁻⁴⁸) + κ·Π_lin, uz Q, R iz G1′ (σ ≤ Q + R, ZAKLJUCAK-G.md §4.1).
    /// Razina 2: procjena, nije dokazana gornja granica.
    /// </summary>
    internal static double SigmaUpper(in Matrix3x2d m, double chainLinearNorm)
    {
        var e = (m.M11 + m.M22) * 0.5;
        var f = (m.M11 - m.M22) * 0.5;
        var g = (m.M21 + m.M12) * 0.5;
        var h = (m.M21 - m.M12) * 0.5;
        var q = Math.Sqrt((e * e) + (h * h));
        var r = Math.Sqrt((f * f) + (g * g));
        return ((q + r) * SigmaRelativeSlack) + (KappaTimesRotationNorm * chainLinearNorm);
    }

    /// <summary>
    /// §16.19.5.2 — siguran broj tetiva, točno propisanim redoslijedom: d₁ = 8ε, d₂ = σ̄·a, d₃ = d₁/d₂, Δt̂ = √d₃,
    /// q̂ = raspon/Δt̂, m = q̂·(1 + 2⁻⁵⁰). Ako je m &gt; 4096, vraća false (odbijanje); inače N = max(najmanje, ⌈m⌉).
    /// </summary>
    internal static bool TryChordCount(double range, double sigmaUpper, double axis, double epsilon, int minChords, out int chords, out double required)
    {
        var d1 = 8.0 * epsilon;
        var d2 = sigmaUpper * axis;
        var d3 = d1 / d2;
        var dt = Math.Sqrt(d3);
        var q = range / dt;
        var m = q * SafetyFactor;
        required = Math.Ceiling(m);
        if (!(m <= MaxChords))
        {
            chords = 0;
            return false;
        }

        chords = Math.Max(minChords, (int)required);
        return true;
    }

    /// <summary>Tekst broja za poruke (invariant).</summary>
    internal static string Format(double value) => value.ToString("G6", CultureInfo.InvariantCulture);
}

/// <summary>
/// v5.1 ovojnica lanca transformacija (I-1 nacrt §4.3): za svaku točku p vrijedi |p·M|∞ ≤ |p|∞·LinearNorm + Translation
/// (gornja ograda svih međurezultata, i onih koji se kasnije ponište). <see cref="Violation"/> bilježi prvo kršenje
/// domene D2/D6 u lancu INSERT-a; ono odbija samo entitete za koje se tvrdi ograda (elipse; od B1, §16.20, i SPLINE), ne cijelu granu.
/// </summary>
internal readonly record struct TransformEnvelope(double LinearNorm, double Translation, string? Violation)
{
    /// <summary>Korijen: mjerilo jedinica.</summary>
    public static TransformEnvelope Root(double scale) => new(Math.Abs(scale), 0.0, null);

    /// <summary>Lokalna transformacija primijenjena PRIJE nadređene (total = local · parent).</summary>
    public TransformEnvelope ThenParent(in TransformEnvelope parent)
        => new(
            LinearNorm * parent.LinearNorm * SafeTessellation.EnvelopeSlack,
            ((Translation * parent.LinearNorm) + parent.Translation) * SafeTessellation.EnvelopeSlack,
            parent.Violation ?? Violation);

    /// <summary>Ista ovojnica uz prvo kršenje domene (ako ga još nema).</summary>
    public TransformEnvelope WithViolation(string? violation)
        => Violation is null && violation is not null ? this with { Violation = violation } : this;
}
