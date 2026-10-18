using Inostvor.Kernel.Primitives;

namespace Inostvor.Kernel.Transforms;

/// <summary>
/// Transformacija segmenata afinom matricom. Lukovi ostaju lukovi za KONFORMNE matrice
/// (uniformna skala + rotacija + translacija ± zrcaljenje); za neuniformnu skalu luk
/// prelazi u elipsu koju eksplicitno tesselliramo (uz signal pozivatelju).
/// </summary>
public static class SegmentTransform
{
    /// <summary>
    /// Je li matrica konformna (čuva oblik: kutovi i omjeri duljina).
    /// <paramref name="scale"/> vraća apsolutni uniformni faktor skale.
    /// </summary>
    public static bool IsConformal(in Matrix3x2d m, out double scale)
    {
        var basisX = new Vector2(m.M11, m.M12);
        var basisY = new Vector2(m.M21, m.M22);
        var lenX = basisX.Length;
        var lenY = basisY.Length;
        scale = (lenX + lenY) / 2.0;

        if (lenX < Tolerance.Geometric || lenY < Tolerance.Geometric)
        {
            return false; // degenerirana (kolaps u pravac/točku)
        }

        var maxLen = Math.Max(lenX, lenY);
        return Math.Abs(lenX - lenY) <= Tolerance.Relative * maxLen
            && Math.Abs(basisX.Dot(basisY)) <= Tolerance.Relative * lenX * lenY;
    }

    /// <summary>
    /// Transformira segment. Za lukove pod nekonformnom matricom vraća tessellirane
    /// linijske segmente (<paramref name="tessellated"/> = true). Vraća PRAZNU listu
    /// ako je rezultat degeneriran (npr. luk kolabiran skalom ~0) — pozivatelj odlučuje
    /// o upozorenju.
    /// </summary>
    public static IReadOnlyList<ISegment> Transform(ISegment segment, in Matrix3x2d m, double tessellationTolerance, out bool tessellated)
    {
        ArgumentNullException.ThrowIfNull(segment);
        tessellated = false;

        switch (segment)
        {
            case LineSeg line:
            {
                var p1 = m.TransformPoint(line.StartPoint);
                var p2 = m.TransformPoint(line.EndPoint);
                return p1.DistanceTo(p2) < Tolerance.Geometric ? [] : [new LineSeg(p1, p2)];
            }

            case ArcSeg arc when IsConformal(m, out var scale):
            {
                if (arc.Radius * scale < Tolerance.Geometric)
                {
                    return [];
                }

                var ccw = arc.IsCcw ^ (m.Determinant < 0.0); // zrcaljenje obrće smjer
                var center = m.TransformPoint(arc.Center);

                if (arc.IsFullCircle)
                {
                    var onCircle = m.TransformPoint(arc.StartPoint);
                    return [ArcSeg.FromStartEndCenter(onCircle, onCircle, center, ccw)];
                }

                var start = m.TransformPoint(arc.StartPoint);
                var end = m.TransformPoint(arc.EndPoint);
                return [ArcSeg.FromStartEndCenter(start, end, center, ccw)];
            }

            case ArcSeg arc:
            {
                // Common v5.1 (docs/design/R3-DWG-PLAN.md §16.19.4, I-3): tolerancija je SVJETSKA. Slika luka je elipsa
                // r(φ) = c + M·r·(cos φ, sin φ), pa je |r″| ≤ σ_M·r i odstupanje tetive ≤ σ_M·r·Δφ²/8 (§16.19.2).
                // Broj tetiva je siguran broj iz §16.19.5.2; tiho ograničavanje na 4096 više ne postoji.
                tessellated = true;
                var chords = SafeChordCount(arc, m, tessellationTolerance);
                var result = new List<ISegment>(chords);
                var previous = m.TransformPoint(arc.PointAt(0.0));
                for (var i = 1; i <= chords; i++)
                {
                    var current = m.TransformPoint(arc.PointAt((double)i / chords));
                    if (previous.DistanceTo(current) >= Tolerance.Geometric)
                    {
                        result.Add(new LineSeg(previous, current));
                        previous = current;
                    }
                }

                return result;
            }

            default:
                throw new NotSupportedException(
                    FormattableString.Invariant($"Nepodržan tip segmenta za transformaciju: {segment.GetType().Name}."));
        }
    }

    /// <summary>
    /// Common v5.1 §16.19.5.2: siguran broj tetiva za luk pod nekonformnom matricom. σ̄ = (Q + R)·(1 + 2⁻⁴⁸) +
    /// 4,5·10⁻¹³·‖|M|‖ (razina 2: procjena, §16.19.9); d₁ = 8ε, d₂ = σ̄·r, Δφ = √(d₁/d₂), m = (|sweep|/Δφ)·(1 + 2⁻⁵⁰),
    /// N = max(1, ⌈m⌉). Isti izraz istim redoslijedom računa i pred-provjera u Import.Common (SafeTessellation), koja
    /// entitet s N &gt; 4096 odbija PRIJE poziva; ovdje takav ulaz baca iznimku umjesto tihog ograničavanja.
    /// </summary>
    private static int SafeChordCount(ArcSeg arc, in Matrix3x2d m, double tolerance)
    {
        var e = (m.M11 + m.M22) * 0.5;
        var f = (m.M11 - m.M22) * 0.5;
        var g = (m.M21 + m.M12) * 0.5;
        var h = (m.M21 - m.M12) * 0.5;
        var q = Math.Sqrt((e * e) + (h * h));
        var r = Math.Sqrt((f * f) + (g * g));
        var sigma = ((q + r) * SigmaRelativeSlack) + (KappaTimesRotationNorm * LinearNorm(m));

        var d1 = 8.0 * tolerance;
        var d2 = sigma * arc.Radius;
        var d3 = d1 / d2;
        var dt = Math.Sqrt(d3);
        var quotient = Math.Abs(arc.SweepAngle) / dt;
        var needed = quotient * SafetyFactor;
        if (!(needed <= Tessellation.MaxChordsPerArc))
        {
            throw new ArgumentOutOfRangeException(
                nameof(tolerance),
                FormattableString.Invariant($"Luk pod neuniformnom skalom zahtijeva {Math.Ceiling(needed)} tetiva (najviše {Tessellation.MaxChordsPerArc})."));
        }

        return Math.Max(1, (int)Math.Ceiling(needed));
    }

    private const double KappaTimesRotationNorm = 3.0e-13 * 1.5;

    private static readonly double SigmaRelativeSlack = 1.0 + Math.ScaleB(1.0, -48);

    private static readonly double SafetyFactor = 1.0 + Math.ScaleB(1.0, -50);

    private static double LinearNorm(in Matrix3x2d m)
    {
        var a = Math.Abs(m.M11);
        var b = Math.Abs(m.M12);
        var c = Math.Abs(m.M21);
        var d = Math.Abs(m.M22);
        return Math.Max(Math.Max(a + b, c + d), Math.Max(a + c, b + d));
    }
}
