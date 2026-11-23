using System.Globalization;
using System.Text.Json;

namespace Inostvor.Cad;

/// <summary>
/// Tablica naredbi i aliasa naredbenog retka. Naredbe su engleske (kao u AutoCAD-u); zadani aliasi su iz acad.pgp. Datoteka
/// <c>{ "aliases": { "L": "LINE", "KR": "CIRCLE" } }</c> je POTPUNA tablica (stvara se sa zadanim aliasima; što u njoj nema, ne
/// postoji, pa se alias može i obrisati). Ključ i vrijednost se ne razlikuju po veličini slova. Cijeli naziv naredbe uvijek radi.
/// </summary>
public sealed class CadAliasTable
{
    /// <summary>Naredbe naredbenog retka (kanonski nazivi; RECT je AutoCAD-ov RECTANG).</summary>
    public static IReadOnlyList<string> Commands { get; } =
    [
        "LINE", "PLINE", "CIRCLE", "ARC", "RECT", "RECTP", "CIRCLEP", "POLYGON", "ELLIPSE", "SPLINE", "POINT", "XLINE", "RAY", "MOVE", "COPY", "ROTATE", "SCALE", "STRETCH", "MIRROR", "OFFSET", "TRIM", "EXTEND",
        "FILLET", "CHAMFER", "ERASE", "EXPLODE", "PEDIT", "JOIN", "BREAK", "LENGTHEN", "ARRAY", "ALIGN", "DIVIDE", "MEASURE", "DONUT", "VTEXT", "TEXT", "MTEXT", "DDEDIT", "BLOCK", "INSERT", "WBLOCK", "WBLOCKP", "-BLOCK", "-INSERT", "-WBLOCK", "-ARRAY", "QSELECT", "HATCH", "HATCHEDIT", "COPYCLIP", "PASTECLIP", "ZOOM", "PAN", "OSNAP", "SNAP", "GRID", "ORTHO", "POLAR", "POLARANG", "POLARADDANG", "LAYER", "OPTIONS", "UNITS", "ALIASEDIT", "DSETTINGS", "SSSETTINGS", "LINETYPE",
        "DIST", "AREA", "LIST", "MASSPROP", "UNDO", "REDO",
        "DIMLINEAR", "DIMALIGNED", "DIMCONTINUE", "DIMBASELINE", "DIMRADIUS", "DIMDIAMETER", "DIMCENTER", "DIMANGULAR", "DIMORDINATE", "DIMARC",
        "DIMSTYLE", "DIMREGEN", "DIMBREAK", "DIMSCALE", "DIMLFAC", "DIMUPDATE",
        "PROPERTIES", "MATCHPROP", "PLOT",
        "GROUP", "UNGROUP", "UNGROUPALL", "ALIGNGROUP", "OVERKILL", "BOUNDARY", "REGION", "FLATTEN", "PURGE", "SELECTSIMILAR", "CORRECTOR", "BRIDGEAUTO", "BRIDGE", "CENTERAXES", "CENTERMARK", "MECH_ZIGZAG", "TEMPLATE", "MECH_DIM_FIT", "MECH_SURF_TEXT", "MECH_BALLOON", "MECH_BOM",
    ];

    /// <summary>Zadani aliasi (acad.pgp) za naredbe koje postoje.</summary>
    public static IReadOnlyDictionary<string, string> DefaultAliases { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["L"] = "LINE",
        ["PL"] = "PLINE",
        ["C"] = "CIRCLE",
        ["A"] = "ARC",
        ["REC"] = "RECT",
        ["RECTANG"] = "RECT",
        ["EL"] = "ELLIPSE",
        ["SPL"] = "SPLINE",
        ["PO"] = "POINT",
        ["M"] = "MOVE",
        ["CO"] = "COPY",
        ["CP"] = "COPY",
        ["RO"] = "ROTATE",
        ["SC"] = "SCALE",
        ["Z"] = "ZOOM",
        ["MI"] = "MIRROR",
        ["O"] = "OFFSET",
        ["TR"] = "TRIM",
        ["EX"] = "EXTEND",
        ["POL"] = "POLYGON",
        ["F"] = "FILLET",
        ["S"] = "STRETCH",
        ["CHA"] = "CHAMFER",
        ["E"] = "ERASE",
        ["X"] = "EXPLODE",
        ["PE"] = "PEDIT",
        ["P"] = "PAN",
        ["OS"] = "OSNAP",
        ["SN"] = "SNAP",
        ["LA"] = "LAYER",
        ["OP"] = "OPTIONS",
        ["ALI"] = "ALIASEDIT",
        ["DS"] = "DSETTINGS",
        ["SE"] = "DSETTINGS",
        ["SSS"] = "SSSETTINGS",
        ["LT"] = "LINETYPE",
        ["LTYPE"] = "LINETYPE",
        ["UN"] = "UNITS",
        ["J"] = "JOIN",
        ["BR"] = "BREAK",
        ["ED"] = "DDEDIT",
        ["B"] = "BLOCK",
        ["I"] = "INSERT",
        ["W"] = "WBLOCK",
        ["WBP"] = "WBLOCKP",
        ["G"] = "GROUP",
        ["UG"] = "UNGROUP",
        ["UGA"] = "UNGROUPALL",
        ["AG"] = "ALIGNGROUP",
        ["OK"] = "OVERKILL",
        ["BO"] = "BOUNDARY",
        ["REG"] = "REGION",
        ["PU"] = "PURGE",
        ["SS"] = "SELECTSIMILAR",
        ["COR"] = "CORRECTOR",
        ["CAX"] = "CENTERAXES",
        ["CMK"] = "CENTERMARK",
        ["ZZ"] = "MECH_ZIGZAG",
        ["FIT"] = "MECH_DIM_FIT",
        ["SRF"] = "MECH_SURF_TEXT",
        ["BAL"] = "MECH_BALLOON",
        ["BOM"] = "MECH_BOM",
        ["TPL"] = "TEMPLATE",
        ["BRA"] = "BRIDGEAUTO",
        ["BRG"] = "BRIDGE",
        ["XL"] = "XLINE",
        ["LEN"] = "LENGTHEN",
        ["AR"] = "ARRAY",
        ["AL"] = "ALIGN",
        ["DIV"] = "DIVIDE",
        ["ME"] = "MEASURE",
        ["DO"] = "DONUT",
        ["VT"] = "VTEXT",
        ["DT"] = "TEXT",
        ["H"] = "HATCH",
        ["HE"] = "HATCHEDIT",
        ["BH"] = "HATCH",
        ["T"] = "MTEXT",
        ["MT"] = "MTEXT",
        ["DI"] = "DIST",
        ["AA"] = "AREA",
        ["LI"] = "LIST",
        ["LS"] = "LIST",
        ["U"] = "UNDO",
        ["MA"] = "MATCHPROP",
        ["MATCHPROPERTIES"] = "MATCHPROP",
        ["PRINT"] = "PLOT",
        ["PR"] = "PROPERTIES",
        ["PROPS"] = "PROPERTIES",
        ["DIMLIN"] = "DIMLINEAR",
        ["DLI"] = "DIMLINEAR",
        ["DIMALI"] = "DIMALIGNED",
        ["DAL"] = "DIMALIGNED",
        ["DIMCONT"] = "DIMCONTINUE",
        ["DCO"] = "DIMCONTINUE",
        ["DIMBASE"] = "DIMBASELINE",
        ["DBA"] = "DIMBASELINE",
        ["DIMRAD"] = "DIMRADIUS",
        ["DRA"] = "DIMRADIUS",
        ["DIMDIA"] = "DIMDIAMETER",
        ["DDI"] = "DIMDIAMETER",
        ["DCE"] = "DIMCENTER",
        ["DAR"] = "DIMARC",
        ["DIMANG"] = "DIMANGULAR",
        ["DAN"] = "DIMANGULAR",
        ["DIMORD"] = "DIMORDINATE",
        ["DOR"] = "DIMORDINATE",
        ["D"] = "DIMSTYLE",
        ["DIMSTY"] = "DIMSTYLE",
    };

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    private readonly Dictionary<string, string> _map;

    private CadAliasTable(Dictionary<string, string> map) => _map = map;

    /// <summary>Samo zadani aliasi.</summary>
    public static CadAliasTable Defaults { get; } = new(new Dictionary<string, string>(DefaultAliases, StringComparer.OrdinalIgnoreCase));

    /// <summary>Svi aliasi (alias → naredba), abecedno.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Entries
        => [.. _map.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase)];

    /// <summary>
    /// Provjera jednog unosa aliasa; <c>null</c> = ispravno, inače tekst greške. <paramref name="otherAliases"/> su ostali aliasi u
    /// tablici (za provjeru duplikata). Alias smije imati samo slova, brojke i _, a ne smije biti naziv naredbe.
    /// </summary>
    public static string? ValidateEntry(string? alias, string? command, IEnumerable<string> otherAliases)
    {
        ArgumentNullException.ThrowIfNull(otherAliases);
        var a = alias?.Trim() ?? string.Empty;
        if (a.Length == 0)
        {
            return "Alias ne smije biti prazan.";
        }

        if (!a.All(c => char.IsLetterOrDigit(c) || c == '_'))
        {
            return string.Create(CultureInfo.InvariantCulture, $"Alias \"{a}\" smije sadržavati samo slova, brojke i _.");
        }

        if (Commands.Contains(a.ToUpperInvariant()))
        {
            return string.Create(CultureInfo.InvariantCulture, $"\"{a}\" je naziv naredbe i ne može biti alias.");
        }

        if (!Commands.Contains(command?.Trim().ToUpperInvariant() ?? string.Empty))
        {
            return string.Create(CultureInfo.InvariantCulture, $"Alias \"{a}\": odaberite naredbu.");
        }

        return otherAliases.Any(o => string.Equals(o?.Trim(), a, StringComparison.OrdinalIgnoreCase))
            ? string.Create(CultureInfo.InvariantCulture, $"Alias \"{a}\" već postoji.")
            : null;
    }

    /// <summary>Potpuna tablica iz zadanih unosa (bez dodavanja zadanih). Neispravni i dvostruki unosi se preskaču i idu u <paramref name="problems"/>.</summary>
    public static CadAliasTable FromEntries(IEnumerable<KeyValuePair<string, string>> entries, ICollection<string>? problems = null)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (alias, command) in entries)
        {
            var error = ValidateEntry(alias, command, map.Keys);
            if (error is null)
            {
                map[alias.Trim()] = command.Trim().ToUpperInvariant();
            }
            else
            {
                problems?.Add(error);
            }
        }

        return new CadAliasTable(map);
    }

    /// <summary>Zadani aliasi + korisnički (nadjačavaju). Nepoznata naredba u korisničkom unosu se preskače i ide u <paramref name="problems"/>.</summary>
    public static CadAliasTable WithUser(IReadOnlyDictionary<string, string>? user, ICollection<string>? problems = null)
    {
        var map = new Dictionary<string, string>(DefaultAliases, StringComparer.OrdinalIgnoreCase);
        if (user is not null)
        {
            foreach (var (alias, command) in user)
            {
                var a = alias?.Trim() ?? string.Empty;
                var c = command?.Trim().ToUpperInvariant() ?? string.Empty;
                if (a.Length == 0 || a.Any(char.IsWhiteSpace))
                {
                    problems?.Add(string.Create(CultureInfo.InvariantCulture, $"alias \"{alias}\" nije valjan"));
                }
                else if (!Commands.Contains(c))
                {
                    problems?.Add(string.Create(CultureInfo.InvariantCulture, $"alias \"{a}\": nepoznata naredba \"{command}\""));
                }
                else
                {
                    map[a] = c;
                }
            }
        }

        return new CadAliasTable(map);
    }

    /// <summary>Kanonski naziv naredbe za upisani tekst (alias ili cijeli naziv); <c>null</c> ako je nepoznat.</summary>
    public string? Resolve(string? text)
    {
        var t = text?.Trim() ?? string.Empty;
        if (t.Length == 0)
        {
            return null;
        }

        if (_map.TryGetValue(t, out var command))
        {
            return command;
        }

        var upper = t.ToUpperInvariant();
        return Commands.Contains(upper) ? upper : null;
    }

    /// <summary>JSON ove tablice ({ "aliases": { ... } }, abecedno).</summary>
    public string ToJson()
        => JsonSerializer.Serialize(
            new Dictionary<string, SortedDictionary<string, string>> { ["aliases"] = new(_map.ToDictionary(p => p.Key, p => p.Value), StringComparer.Ordinal) },
            WriteOptions);

    /// <summary>Sprema tablicu u <paramref name="path"/> (stvara mapu); piše u privremenu datoteku pa je premješta, da prekid ne ostavi pola datoteke.</summary>
    public void Save(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var temp = path + ".tmp";
        File.WriteAllText(temp, ToJson());
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Datoteka aliasa u JSON-u (zadani aliasi, abecedno) — polazište koje korisnik uređuje.</summary>
    public static string DefaultJson()
        => JsonSerializer.Serialize(
            new Dictionary<string, SortedDictionary<string, string>> { ["aliases"] = new(DefaultAliases.ToDictionary(p => p.Key, p => p.Value), StringComparer.Ordinal) },
            WriteOptions);

    /// <summary>
    /// Učitaj aliase iz <paramref name="path"/>; ako datoteke nema, stvori je sa zadanim aliasima (da je korisnik lako uredi).
    /// Neispravna datoteka ne ruši ništa: vrijede zadani aliasi, a razlog je u <paramref name="problems"/>.
    /// </summary>
    public static CadAliasTable LoadOrCreate(string path, ICollection<string>? problems = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        try
        {
            if (!File.Exists(path))
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                File.WriteAllText(path, DefaultJson());
                return Defaults;
            }

            using var doc = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("aliases", out var aliases) || aliases.ValueKind != JsonValueKind.Object)
            {
                problems?.Add("nedostaje objekt \"aliases\"; vrijede zadani aliasi");
                return Defaults;
            }

            var entries = new List<KeyValuePair<string, string>>();
            foreach (var p in aliases.EnumerateObject())
            {
                entries.Add(new(p.Name, p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() ?? string.Empty : string.Empty));
            }

            return FromEntries(entries, problems);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            problems?.Add(ex.Message);
            return Defaults;
        }
    }
}
