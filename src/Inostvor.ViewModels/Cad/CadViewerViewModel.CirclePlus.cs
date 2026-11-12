using Inostvor.Cad;

namespace Inostvor.ViewModels.Cad;

/// <summary>CIRCLE+ (CIRCLEP): zadnje postavke iz dijaloga i pokretanje naredbe.</summary>
public sealed partial class CadViewerViewModel
{
    private CadCirclePlusSettings _circlePlusSettings = new();

    /// <summary>Zadnje postavke CIRCLE+ iz dijaloga (dijalog ih nudi kao zadane; vrijede za sesiju).</summary>
    public CadCirclePlusSettings CirclePlusSettings => _circlePlusSettings;

    /// <summary>
    /// Pokreće CIRCLEP s postavkama iz dijaloga. Sloj AXIS (magenta, CENTER) stvara se pri prvom korištenju.
    /// <c>false</c> = postavke nisu valjane ili naredba nije pokrenuta.
    /// </summary>
    public bool StartCirclePlus(CadCirclePlusSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (_document is null
            || !double.IsFinite(settings.Overshoot) || settings.Overshoot < 0
            || !double.IsFinite(settings.CenterGap) || settings.CenterGap < 0)
        {
            Log("CIRCLEP: produžetak i praznina osi moraju biti brojevi, najmanje nula.");
            return false;
        }

        if (_document.FindLayer(CadDimension.AxisLayerName) is null)
        {
            _document.AddLayer(CadDimension.AxisLayer, "Sloj " + CadDimension.AxisLayerName);
            AfterLayerChange();
        }

        _circlePlusSettings = settings;
        if (ActiveToolName == "CIRCLEP")
        {
            ResetInquiry(); // ponovni poziv bi prekinuo naredbu; nove postavke vrijede odmah
        }

        return StartTool("CIRCLEP");
    }
}
