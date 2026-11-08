namespace Inostvor.Cad;

/// <summary>Slojevi koji nastaju sami pri prvoj uporabi (kao POINTS): TEXT (ACI 30, narančasta) i HATCH (ACI 8, tamnosiva).</summary>
public static class CadAutoLayers
{
    public const string TextLayerName = "TEXT";

    public const int TextLayerColor = 30;

    public const string HatchLayerName = "HATCH";

    public const int HatchLayerColor = 8;

    public static CadLayer TextLayer => new(TextLayerName, TextLayerColor);

    public static CadLayer HatchLayer => new(HatchLayerName, HatchLayerColor);
}
