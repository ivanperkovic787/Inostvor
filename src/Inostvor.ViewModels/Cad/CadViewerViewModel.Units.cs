using Inostvor.Cad;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// UNITS: vrsta i točnost prikaza duljina i kutova (koordinate pokazivača, DIST). Samo prikaz: geometrija se ne mijenja.
/// Postavke vrijede za sesiju i ne spremaju se u crtež; jedinice crteža (INSUNITS) mijenja <see cref="SetDrawingUnits"/>.
/// </summary>
public sealed partial class CadViewerViewModel
{
    private CadUnitSettings _unitSettings = CadUnitSettings.Default;

    private CadHatchSettings _hatchSettings = CadHatchSettings.Default;

    /// <summary>Zadnje postavke šrafure iz prozora HATCH (prozor ih nudi kao zadane).</summary>
    public CadHatchSettings HatchSettings => _hatchSettings;

    /// <summary>
    /// Pokreće HATCH s postavkama iz prozora: zadaje se samo područje (klik unutar konture ili odabir kontura), pa Enter. Vrijednosti se svode
    /// na dopuštene (razmak &gt; 0). <c>false</c> = naredba nije pokrenuta.
    /// </summary>
    public bool StartHatch(CadHatchSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!(settings.Spacing > 0) || !double.IsFinite(settings.Spacing) || !double.IsFinite(settings.AngleDegrees))
        {
            Log("HATCH: razmak mora biti veći od nule, a kut broj.");
            return false;
        }

        _hatchSettings = settings;
        return StartTool("HATCH");
    }

    /// <summary>Trenutne postavke prikaza mjera.</summary>
    public CadUnitSettings UnitSettings => _unitSettings;

    /// <summary>Mijenja prikaz mjera (točnost se svodi na 0–8). <c>false</c> ako se ništa nije promijenilo.</summary>
    public bool SetUnitSettings(CadUnitSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var normalized = settings.Normalized();
        if (normalized == _unitSettings)
        {
            return false;
        }

        _unitSettings = normalized;
        Raise(nameof(UnitSettings));
        Log("UNITS: " + normalized.LengthFormat + " " + normalized.LengthPrecision + ", kutovi " + normalized.AngleFormat + " " + normalized.AnglePrecision);
        return true;
    }
}
