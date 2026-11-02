namespace Inostvor.Cad;

/// <summary>
/// Pogled crteža kakav je bio pri zadnjem spremanju (DXF: VPORT *Active): središte i visina vidljivog područja u jedinicama crteža.
/// Samo informacija za prikaz: ne ulazi u reviziju, stanje „izmijenjeno" ni povijest.
/// </summary>
public sealed record CadSavedView(double CenterX, double CenterY, double Height)
{
    /// <summary>Pogled je upotrebljiv kad su sve vrijednosti konačne, a visina pozitivna.</summary>
    public bool IsValid => double.IsFinite(CenterX) && double.IsFinite(CenterY) && double.IsFinite(Height) && Height > 1e-9;
}
