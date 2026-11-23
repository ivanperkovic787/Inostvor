namespace Inostvor.Rendering.Skia;

/// <summary>
/// Boje elemenata CAD prikaza koje korisnik može mijenjati (kao AutoCAD Options → Display → Colors). Svaka vrijednost je
/// 0xRRGGBB; <c>null</c> = zadana boja renderera.
/// </summary>
public sealed class SceneElementColors
{
    /// <summary>Točke GRID-a.</summary>
    public int? Grid { get; init; }

    /// <summary>Okvir odabira Window (puna linija).</summary>
    public int? SelectionWindow { get; init; }

    /// <summary>Okvir odabira Crossing (isprekidana linija).</summary>
    public int? SelectionCrossing { get; init; }

    /// <summary>Pregled rezultata naredbe (crtkana linija).</summary>
    public int? Preview { get; init; }

    /// <summary>Gripovi odabranih objekata.</summary>
    public int? Grip { get; init; }

    /// <summary>Aktivni (vruć) grip.</summary>
    public int? GripHot { get; init; }
}
