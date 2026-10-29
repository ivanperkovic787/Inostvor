namespace Inostvor.Cad;

/// <summary>
/// Sloj crteža: naziv, boja (ACI), vidljivost (On), zaključanost (Lock), zamrznutost (Freeze), tip linije, debljina linije
/// (stotinke mm; -3 = zadana), stil ispisa i prekidač ispisa (Plot). Stil ispisa se čuva u modelu, ali ga DXF ne nosi.
/// </summary>
public sealed record CadLayer(
    string Name,
    int ColorIndex = 7,
    bool Visible = true,
    bool Locked = false,
    bool Frozen = false,
    string Linetype = CadLayer.ContinuousLinetype,
    int LineweightHundredths = CadLayer.DefaultLineweight,
    bool Plot = true,
    string PlotStyle = CadLayer.NormalPlotStyle)
{
    public const string ContinuousLinetype = "Continuous";

    public const int DefaultLineweight = -3;

    public const string NormalPlotStyle = "Normal";

    /// <summary>Crta se samo ako je sloj uključen i nije zamrznut.</summary>
    public bool IsDrawn => Visible && !Frozen;

    /// <summary>Entiteti sloja mogu se odabrati samo ako su nacrtani i sloj nije zaključan.</summary>
    public bool IsSelectable => IsDrawn && !Locked;
}
