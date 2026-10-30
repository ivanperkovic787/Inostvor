using System.Globalization;
using System.Text.Json;

namespace Inostvor.Cad;

/// <summary>
/// Tablica naredbi i aliasa naredbenog retka. Naredbe su engleske (kao u AutoCAD-u); zadani aliasi su iz acad.pgp. Korisnik ih
/// mijenja u JSON datoteci <c>{ "aliases": { "L": "LINE", "KR": "CIRCLE" } }</c> — korisnički unos nadjačava zadani, a ključ i
/// vrijednost se ne razlikuju po veličini slova. Cijeli naziv naredbe uvijek radi.
/// </summary>
public sealed class CadAliasTable
{
    /// <summary>Naredbe naredbenog retka (kanonski nazivi; RECT je AutoCAD-ov RECTANG).</summary>
    public static IReadOnlyList<string> Commands { get; } =
    [
        "LINE", "PLINE", "CIRCLE", "ARC", "RECT", "ELLIPSE", "MOVE", "COPY", "ROTATE", "MIRROR", "OFFSET", "TRIM", "ERASE",
        "DIST", "AREA", "LIST", "MASSPROP", "UNDO",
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
        ["M"] = "MOVE",
        ["CO"] = "COPY",
        ["CP"] = "COPY",
        ["RO"] = "ROTATE",
        ["MI"] = "MIRROR",
        ["O"] = "OFFSET",
        ["TR"] = "TRIM",
        ["E"] = "ERASE",
        ["DI"] = "DIST",
        ["AA"] = "AREA",
        ["LI"] = "LIST",
        ["LS"] = "LIST",
        ["U"] = "UNDO",
    };

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    private readonly Dictionary<string, string> _map;

    private CadAliasTable(Dictionary<string, string> map) => _map = map;

    /// <summary>Samo zadani aliasi.</summary>
    public static CadAliasTable Defaults { get; } = new(new Dictionary<string, string>(DefaultAliases, StringComparer.OrdinalIgnoreCase));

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
            var user = new Dictionary<string, string>();
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("aliases", out var aliases) && aliases.ValueKind == JsonValueKind.Object)
            {
                foreach (var p in aliases.EnumerateObject())
                {
                    user[p.Name] = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() ?? string.Empty : string.Empty;
                }
            }
            else
            {
                problems?.Add("nedostaje objekt \"aliases\"");
            }

            return WithUser(user, problems);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            problems?.Add(ex.Message);
            return Defaults;
        }
    }
}
