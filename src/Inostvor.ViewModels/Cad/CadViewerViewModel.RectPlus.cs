using Inostvor.Cad;

namespace Inostvor.ViewModels.Cad;

/// <summary>RECT+ (RECTP): zadnje postavke iz dijaloga i pokretanje naredbe.</summary>
public sealed partial class CadViewerViewModel
{
    private CadRectPlusSettings _rectPlusSettings = new(100, 50);

    /// <summary>Zadnje postavke RECT+ iz dijaloga (dijalog ih nudi kao zadane; vrijede za sesiju).</summary>
    public CadRectPlusSettings RectPlusSettings => _rectPlusSettings;

    /// <summary>
    /// Pokreće RECTP s postavkama iz dijaloga. Ako su osi uključene, sloj AXIS (magenta, CENTER) stvara se pri prvom korištenju.
    /// <c>false</c> = postavke nisu valjane ili naredba nije pokrenuta.
    /// </summary>
    public bool StartRectPlus(CadRectPlusSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (_document is null
            || CadRectPlus.Build(CadDocument.DefaultLayerName, CadDimension.AxisLayerName, new CadPoint(0, 0), settings) is null)
        {
            Log("RECTP: dimenzije ili ukošenje/zaobljenje nisu valjani.");
            return false;
        }

        if ((settings.HorizontalAxis || settings.VerticalAxis) && _document.FindLayer(CadDimension.AxisLayerName) is null)
        {
            _document.AddLayer(CadDimension.AxisLayer, "Sloj " + CadDimension.AxisLayerName);
            AfterLayerChange();
        }

        _rectPlusSettings = settings;
        if (ActiveToolName == "RECTP")
        {
            ResetInquiry(); // ponovni poziv bi prekinuo naredbu; nove postavke vrijede odmah
        }

        return StartTool("RECTP");
    }
}
