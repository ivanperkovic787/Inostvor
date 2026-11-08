using System.Globalization;
using System.Numerics;
using System.Text.Json;

namespace Inostvor.Cad;

/// <summary>
/// Korisničke postavke CAD-a koje se čuvaju između pokretanja: zadane vrste object snapa, koje se primjenjuju pri otvaranju
/// svakog crteža. Datoteka je JSON <c>{ "defaultSnapKinds": [ "Endpoint", "Midpoint" ] }</c>.
/// </summary>
public sealed record CadUserOptions(CadSnapKinds DefaultSnapKinds)
{
    /// <summary>Tvorničke zadane vrste snapa (END, MID, CEN, INT).</summary>
    public const CadSnapKinds FactorySnapKinds = CadSnapKinds.Endpoint | CadSnapKinds.Midpoint | CadSnapKinds.Center | CadSnapKinds.Intersection;

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    /// <summary>Zadani stil prikaza točaka (naredba POINT).</summary>
    public CadPointStyle PointStyle { get; init; } = CadPointStyle.Default;

    /// <summary>Zadani stil teksta (TEXT/MTEXT) koji dobiva svaki novi crtež bez vlastitog stila.</summary>
    public CadTextStyle TextStyle { get; init; } = CadTextStyle.Default;

    /// <summary>Tvorničke postavke.</summary>
    public static CadUserOptions Defaults { get; } = new(FactorySnapKinds);

    /// <summary>Pojedinačne vrste snapa (zastavice bez None i All).</summary>
    public static IReadOnlyList<CadSnapKinds> AllKinds { get; } =
        [.. Enum.GetValues<CadSnapKinds>().Where(k => k != CadSnapKinds.None && k != CadSnapKinds.All && BitOperations.IsPow2((int)k))];

    /// <summary>JSON ovih postavki.</summary>
    public string ToJson()
    {
        var names = AllKinds.Where(k => (DefaultSnapKinds & k) == k).Select(k => k.ToString()).ToArray();
        var root = new Dictionary<string, object> { ["defaultSnapKinds"] = names };
        if (PointStyle != CadPointStyle.Default)
        {
            root["pointStyle"] = new Dictionary<string, object>
            {
                ["shape"] = PointStyle.Shape.ToString(),
                ["circle"] = PointStyle.Circle,
                ["square"] = PointStyle.Square,
                ["size"] = PointStyle.Size,
            };
        }

        if (TextStyle != CadTextStyle.Default)
        {
            root["textStyle"] = new Dictionary<string, object>
            {
                ["family"] = TextStyle.Family,
                ["height"] = TextStyle.Height,
                ["widthFactor"] = TextStyle.WidthFactor,
                ["obliqueDegrees"] = TextStyle.ObliqueDegrees,
            };
        }

        return JsonSerializer.Serialize(root, WriteOptions);
    }

    /// <summary>Sprema postavke u <paramref name="path"/> (privremena datoteka pa premještanje).</summary>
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

    /// <summary>Učitaj postavke; bez datoteke stvara je s tvorničkim vrijednostima. Neispravna datoteka ne ruši ništa: vrijede tvorničke postavke, razlog je u <paramref name="problems"/>.</summary>
    public static CadUserOptions LoadOrCreate(string path, ICollection<string>? problems = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        try
        {
            if (!File.Exists(path))
            {
                Defaults.Save(path);
                return Defaults;
            }

            using var doc = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("defaultSnapKinds", out var list) || list.ValueKind != JsonValueKind.Array)
            {
                problems?.Add("nedostaje popis \"defaultSnapKinds\"; vrijede tvorničke postavke");
                return Defaults;
            }

            var kinds = CadSnapKinds.None;
            foreach (var item in list.EnumerateArray())
            {
                var name = item.ValueKind == JsonValueKind.String ? item.GetString() : null;
                if (name is not null && Enum.TryParse<CadSnapKinds>(name, true, out var kind) && AllKinds.Contains(kind))
                {
                    kinds |= kind;
                }
                else
                {
                    problems?.Add(string.Create(CultureInfo.InvariantCulture, $"nepoznata vrsta snapa \"{name}\""));
                }
            }

            var style = CadPointStyle.Default;
            if (doc.RootElement.TryGetProperty("pointStyle", out var ps) && ps.ValueKind == JsonValueKind.Object)
            {
                var shape = ps.TryGetProperty("shape", out var sh) && sh.ValueKind == JsonValueKind.String && Enum.TryParse<CadPointShape>(sh.GetString(), true, out var parsed)
                    ? parsed
                    : style.Shape;
                var circle = ps.TryGetProperty("circle", out var ci) && ci.ValueKind is JsonValueKind.True or JsonValueKind.False ? ci.GetBoolean() : style.Circle;
                var square = ps.TryGetProperty("square", out var sq) && sq.ValueKind is JsonValueKind.True or JsonValueKind.False ? sq.GetBoolean() : style.Square;
                var size = ps.TryGetProperty("size", out var sz) && sz.ValueKind == JsonValueKind.Number && sz.TryGetDouble(out var d) ? d : style.Size;
                var candidate = new CadPointStyle(shape, circle, square, size);
                if (candidate.IsValid)
                {
                    style = candidate;
                }
                else
                {
                    problems?.Add("neispravan \"pointStyle\"; vrijedi zadani stil točaka");
                }
            }

            var textStyle = CadTextStyle.Default;
            if (doc.RootElement.TryGetProperty("textStyle", out var ts) && ts.ValueKind == JsonValueKind.Object)
            {
                var family = ts.TryGetProperty("family", out var fa) && fa.ValueKind == JsonValueKind.String ? fa.GetString() ?? string.Empty : textStyle.Family;
                var height = ts.TryGetProperty("height", out var he) && he.ValueKind == JsonValueKind.Number && he.TryGetDouble(out var hd) ? hd : textStyle.Height;
                var widthFactor = ts.TryGetProperty("widthFactor", out var wf) && wf.ValueKind == JsonValueKind.Number && wf.TryGetDouble(out var wd) ? wd : textStyle.WidthFactor;
                var oblique = ts.TryGetProperty("obliqueDegrees", out var ob) && ob.ValueKind == JsonValueKind.Number && ob.TryGetDouble(out var od) ? od : textStyle.ObliqueDegrees;
                var candidate = new CadTextStyle(family, height, widthFactor, oblique);
                if (candidate.IsValid)
                {
                    textStyle = candidate;
                }
                else
                {
                    problems?.Add("neispravan \"textStyle\"; vrijedi zadani stil teksta");
                }
            }

            return new CadUserOptions(kinds) { PointStyle = style, TextStyle = textStyle };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            problems?.Add(ex.Message);
            return Defaults;
        }
    }
}
