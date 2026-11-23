namespace Inostvor.Cad;

/// <summary>
/// Definicija tipa linije: naziv (kao u AutoCAD-u), opis i uzorak u jedinicama crteža pri LTSCALE 1 — naizmjenično crta i razmak,
/// počevši crtom; točka je vrlo kratka crta (0,5). Prazan uzorak = puna linija.
/// </summary>
public sealed record CadLinetypeDef(string Name, string Description, IReadOnlyList<double> Pattern);

/// <summary>
/// Biblioteka tipova linije koje CAD zna crtati, ispisati i zapisati u DXF (25 uobičajenih za strojarstvo i građevinu).
/// Isti uzorci nalaze se u <c>Inostvor.Rendering.Scene.LinetypePatternLibrary</c> (usklađenost čuva test).
/// </summary>
public static class CadLinetypeLibrary
{
    public static IReadOnlyList<CadLinetypeDef> All { get; } =
    [
        new("Continuous", "Puna linija ________", []),
        new("Dashed", "Crtkana __ __ __ __", [12, 6]),
        new("Dashed2", "Crtkana (½) _ _ _ _", [6, 3]),
        new("DashedX2", "Crtkana (2×) ____  ____", [24, 12]),
        new("Hidden", "Skrivena - - - -", [9, 4]),
        new("Hidden2", "Skrivena (½) - - - -", [4.5, 2]),
        new("HiddenX2", "Skrivena (2×) --  --", [18, 8]),
        new("Center", "Osna __ _ __ _ __", [32, 6, 6, 6]),
        new("Center2", "Osna (½) _ . _ . _", [16, 3, 3, 3]),
        new("CenterX2", "Osna (2×) ____ __ ____", [64, 12, 12, 12]),
        new("DashDot", "Crta-točka __ . __ .", [12, 6, 0.5, 6]),
        new("DashDot2", "Crta-točka (½) _ . _ .", [6, 3, 0.5, 3]),
        new("DashDotX2", "Crta-točka (2×) ____ .  ____ .", [24, 12, 0.5, 12]),
        new("Dot", "Točkasta . . . . .", [0.5, 6]),
        new("Dot2", "Točkasta (½) ........", [0.5, 3]),
        new("DotX2", "Točkasta (2×) .  .  .", [0.5, 12]),
        new("Divide", "Dvije točke __ . . __ . .", [12, 6, 0.5, 6, 0.5, 6]),
        new("Divide2", "Dvije točke (½) _ . . _ . .", [6, 3, 0.5, 3, 0.5, 3]),
        new("DivideX2", "Dvije točke (2×) ____ . .  ____", [24, 12, 0.5, 12, 0.5, 12]),
        new("Phantom", "Fantomska __ _ _ __ _ _", [32, 6, 6, 6, 6, 6]),
        new("Phantom2", "Fantomska (½) _ . . _ . .", [16, 3, 3, 3, 3, 3]),
        new("PhantomX2", "Fantomska (2×) ____ __ __", [64, 12, 12, 12, 12, 12]),
        new("Border", "Rub __ __ . __ __ .", [12, 6, 12, 6, 0.5, 6]),
        new("Border2", "Rub (½) _ _ . _ _ .", [6, 3, 6, 3, 0.5, 3]),
        new("BorderX2", "Rub (2×) ____ ____ .", [24, 12, 24, 12, 0.5, 12]),
    ];

    private static volatile IReadOnlyList<CadLinetypeDef> _userDefined = [];

    /// <summary>Korisnički tipovi linije (uvezeni iz .lin ili dodani ručno); nikad ne sadrže naziv ugrađenog tipa.</summary>
    public static IReadOnlyList<CadLinetypeDef> UserDefined => _userDefined;

    /// <summary>Ugrađeni i korisnički tipovi linije (ugrađeni prvi).</summary>
    public static IReadOnlyList<CadLinetypeDef> Available => [.. All, .. _userDefined];

    /// <summary>Je li naziv ugrađeni tip linije (neovisno o velikim/malim slovima).</summary>
    public static bool IsBuiltIn(string? name)
        => All.Any(d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Zamjenjuje korisničke tipove linije. Preskaču se neispravni nazivi, nazivi ugrađenih tipova i duplikati (prvi pobjeđuje).
    /// </summary>
    public static void SetUserDefined(IEnumerable<CadLinetypeDef> definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        var accepted = new List<CadLinetypeDef>();
        foreach (var def in definitions)
        {
            if (CadLinetypeFile.IsValidName(def.Name) && !IsBuiltIn(def.Name)
                && !accepted.Any(d => string.Equals(d.Name, def.Name, StringComparison.OrdinalIgnoreCase)))
            {
                accepted.Add(def);
            }
        }

        _userDefined = accepted;
    }

    /// <summary>Definicija po nazivu (ugrađena ili korisnička, neovisno o velikim/malim slovima) ili <c>null</c>.</summary>
    public static CadLinetypeDef? Find(string? name)
        => All.FirstOrDefault(d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? _userDefined.FirstOrDefault(d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase));
}
