namespace Inostvor.ViewModels.Cad;

/// <summary>Stavka birača slojeva u gornjoj traci CAD-a: stvarni naziv sloja i tekst za prikaz (uz oznake isključen/zamrznut/zaključan).</summary>
public sealed class CadLayerItem
{
    public CadLayerItem(string name, string display)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(display);
        Name = name;
        Display = display;
    }

    public string Name { get; }

    public string Display { get; }
}
