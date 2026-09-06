namespace Inostvor.Core.Model.Review;

/// <summary>
/// Nalaz 7.5: razlikuje nalaze koji mijenjaju TOPOLOGIJU rezultata od onih koji upozoravaju na rizik kvalitete.
///
/// Razlika je proizvodna, ne tehnička:
/// <list type="bullet">
/// <item><c>KERF_REMOVES_CONTOUR</c> — detalj se uopće ne izreže; komad neće biti ono što crtež kaže.</item>
/// <item><c>KERF_SPLITS_CONTOUR</c> — ostaje most materijala kojeg u DXF-u nema; isto odstupanje.</item>
/// <item>lead nalazi — geometrija je ispravna, postoji samo rizik oštećenja ruba.</item>
/// </list>
///
/// <see cref="ManufacturingFinding.Severity"/> se NAMJERNO ne dira i ostaje <c>Warning</c> (ADR-007: „operater
/// odlučuje"). Gejt spremnosti je ZASEBNA odluka nad klasom nalaza, a ne posljedica težine — miješanje to dvoje
/// pomiješalo bi RC1 model dijagnostike s poslovnom odlukom o izvozu.
/// </summary>
public static class FindingClassification
{
    /// <summary>Detalj se neće izrezati — offset nestaje (uža geometrija od kerfa).</summary>
    public const string KerfRemovesContour = "KERF_REMOVES_CONTOUR";

    /// <summary>Kerf razdvaja konturu — ostaje neizrezani most materijala.</summary>
    public const string KerfSplitsContour = "KERF_SPLITS_CONTOUR";

    /// <summary>
    /// Znači li ovaj nalaz da rezultat NEĆE odgovarati DXF-u. Klasifikacija ide po STABILNOM KODU, ne po tekstu
    /// poruke — poruke se mijenjaju, kodovi su ugovor.
    /// </summary>
    public static bool ChangesResultTopology(ManufacturingFinding finding)
    {
        ArgumentNullException.ThrowIfNull(finding);
        return IsTopologyCode(finding.Code);
    }

    /// <summary>Koliko nalaza u skupu mijenja topologiju rezultata (0 = rezultat odgovara DXF-u).</summary>
    public static int CountTopologyChanging(IReadOnlyList<ManufacturingFinding> findings)
    {
        ArgumentNullException.ThrowIfNull(findings);

        var count = 0;
        foreach (var finding in findings)
        {
            if (IsTopologyCode(finding.Code))
            {
                count++;
            }
        }

        return count;
    }

    private static bool IsTopologyCode(string code)
        => string.Equals(code, KerfRemovesContour, StringComparison.Ordinal)
           || string.Equals(code, KerfSplitsContour, StringComparison.Ordinal);
}
