using Inostvor.Kernel.Transforms;

namespace Inostvor.Import.Common;

/// <summary>
/// Izvor CAD pregleda (izrez 6a): jedina javna ulazna tocka u uzorkovanje splinea za CAD. Poziva ISTI evaluator
/// (<c>NurbsCurve</c>) i ISTU ogradu zakrivljenosti (<c>SplineTessellation</c>) kao uvoz POSLA, s jedinicnom matricom.
/// Tipovi <c>NurbsCurve</c> i <c>SplineTessellation</c> ostaju internal; ovdje se izlaze samo ravni nizovi brojeva.
/// Nikad ne baca zbog podataka: neispravan ili nepodrzan ulaz daje <c>false</c> i razlog.
/// </summary>
public static class SplineSampler
{
    /// <summary>Tvrda gornja granica broja tetiva po splineu (ista kao u uvozu).</summary>
    public const int MaxChords = SafeTessellation.MaxChords;

    /// <summary>Najveca dopustena udaljenost lomljene linije od krivulje, u jedinicama crteza (isto kao uvoz: pola tolerancije teselacije).</summary>
    public const double ChordTolerance = CadConversionRules.TessellationToleranceMm * 0.5;

    /// <summary>
    /// Uzorkuje standardni B-spline/NURBS (puni vektor cvorova, n + p + 1). <paramref name="controlPointsXyz"/> su trojke x,y,z;
    /// <paramref name="weights"/> je <c>null</c> ili prazno za neracionalni. Izlaz <paramref name="pointsXy"/> su parovi x,y
    /// od pocetka do kraja krivulje (ukljucuje krajnju tocku); z se ne koristi (pozivatelj provjerava ravninost).
    /// </summary>
    public static bool TrySample(
        int degree,
        IReadOnlyList<double> knots,
        IReadOnlyList<double> controlPointsXyz,
        IReadOnlyList<double>? weights,
        out double[] pointsXy,
        out string? reason,
        bool closed = false)
    {
        ArgumentNullException.ThrowIfNull(knots);
        ArgumentNullException.ThrowIfNull(controlPointsXyz);
        pointsXy = [];
        reason = null;

        if (controlPointsXyz.Count % 3 != 0)
        {
            reason = "SPLINE: kontrolne točke nisu trojke x, y, z.";
            return false;
        }

        var points = new CadPoint3[controlPointsXyz.Count / 3];
        for (var i = 0; i < points.Length; i++)
        {
            points[i] = new CadPoint3(controlPointsXyz[3 * i], controlPointsXyz[(3 * i) + 1], controlPointsXyz[(3 * i) + 2]);
        }

        if (!NurbsCurve.TryCreate(degree, knots, points, weights, out var curve, out var problem))
        {
            reason = "SPLINE: neispravni podaci (" + problem + ").";
            return false;
        }

        if (!CadConversion.TrySampleSpline(
                curve!, closed, Matrix3x2d.CreateScale(1.0, 1.0), TransformEnvelope.Root(1.0), out var sampled, out var rejection))
        {
            reason = rejection ?? "SPLINE: uzorkovanje odbijeno.";
            return false;
        }

        // closed: false vec ukljucuje krajnju tocku. closed: true (kao JOB za zatvoreni spline) NE ponavlja krajnju tocku — segment
        // zatvaranja dodaje pretvorba, pa se ovdje kao zadnja tocka dodaje prva. Granica od 4096 tetiva provedena je u TryParameters.
        var count = closed ? sampled.Count + 1 : sampled.Count;
        if (sampled.Count < (closed ? 3 : 2) || count - 1 > MaxChords)
        {
            reason = $"SPLINE: uzorkovanje nije dalo valjanu lomljenu liniju (najviše {MaxChords} tetiva).";
            return false;
        }

        pointsXy = new double[count * 2];
        for (var i = 0; i < sampled.Count; i++)
        {
            pointsXy[2 * i] = sampled[i].X;
            pointsXy[(2 * i) + 1] = sampled[i].Y;
        }

        if (closed)
        {
            pointsXy[^2] = sampled[0].X;
            pointsXy[^1] = sampled[0].Y;
        }

        return true;
    }
}
