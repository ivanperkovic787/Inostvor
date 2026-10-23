namespace Inostvor.Cad;

/// <summary>Sloj crteža (ADR-048 §4): naziv, boja (ACI), vidljivost, zaključanost, zamrznutost.</summary>
public sealed record CadLayer(string Name, int ColorIndex = 7, bool Visible = true, bool Locked = false, bool Frozen = false)
{
    /// <summary>Crta se samo ako je sloj uključen i nije zamrznut.</summary>
    public bool IsDrawn => Visible && !Frozen;

    /// <summary>Entiteti sloja mogu se odabrati samo ako su nacrtani i sloj nije zaključan.</summary>
    public bool IsSelectable => IsDrawn && !Locked;
}
