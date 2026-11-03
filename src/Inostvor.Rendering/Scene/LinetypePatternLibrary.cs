namespace Inostvor.Rendering.Scene;

/// <summary>
/// Uzorci tipova linije u jedinicama crteža pri LTSCALE 1: naizmjenično crta i razmak, počevši crtom (točka ≈ 0,5). Continuous nema uzorka
/// (puna linija). Nazivi i uzorci moraju odgovarati <c>CadLinetypeLibrary</c> (provjerava test u ViewModels.Tests).
/// </summary>
public static class LinetypePatternLibrary
{
    public static IReadOnlyDictionary<string, float[]> Patterns { get; } = new Dictionary<string, float[]>(StringComparer.OrdinalIgnoreCase)
    {
        ["Dashed"] = [12f, 6f],
        ["Dashed2"] = [6f, 3f],
        ["DashedX2"] = [24f, 12f],
        ["Hidden"] = [9f, 4f],
        ["Hidden2"] = [4.5f, 2f],
        ["HiddenX2"] = [18f, 8f],
        ["Center"] = [32f, 6f, 6f, 6f],
        ["Center2"] = [16f, 3f, 3f, 3f],
        ["CenterX2"] = [64f, 12f, 12f, 12f],
        ["DashDot"] = [12f, 6f, 0.5f, 6f],
        ["DashDot2"] = [6f, 3f, 0.5f, 3f],
        ["DashDotX2"] = [24f, 12f, 0.5f, 12f],
        ["Dot"] = [0.5f, 6f],
        ["Dot2"] = [0.5f, 3f],
        ["DotX2"] = [0.5f, 12f],
        ["Divide"] = [12f, 6f, 0.5f, 6f, 0.5f, 6f],
        ["Divide2"] = [6f, 3f, 0.5f, 3f, 0.5f, 3f],
        ["DivideX2"] = [24f, 12f, 0.5f, 12f, 0.5f, 12f],
        ["Phantom"] = [32f, 6f, 6f, 6f, 6f, 6f],
        ["Phantom2"] = [16f, 3f, 3f, 3f, 3f, 3f],
        ["PhantomX2"] = [64f, 12f, 12f, 12f, 12f, 12f],
        ["Border"] = [12f, 6f, 12f, 6f, 0.5f, 6f],
        ["Border2"] = [6f, 3f, 6f, 3f, 0.5f, 3f],
        ["BorderX2"] = [24f, 12f, 24f, 12f, 0.5f, 12f],
    };
}
