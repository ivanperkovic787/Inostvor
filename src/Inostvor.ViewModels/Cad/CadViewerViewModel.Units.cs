using Inostvor.Cad;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// UNITS: vrsta i točnost prikaza duljina i kutova (koordinate pokazivača, DIST). Samo prikaz: geometrija se ne mijenja.
/// Postavke vrijede za sesiju i ne spremaju se u crtež; jedinice crteža (INSUNITS) mijenja <see cref="SetDrawingUnits"/>.
/// </summary>
public sealed partial class CadViewerViewModel
{
    private CadUnitSettings _unitSettings = CadUnitSettings.Default;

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
