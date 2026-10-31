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

    /// <summary>Tvorničke postavke.</summary>
    public static CadUserOptions Defaults { get; } = new(FactorySnapKinds);

    /// <summary>Pojedinačne vrste snapa (zastavice bez None i All).</summary>
    public static IReadOnlyList<CadSnapKinds> AllKinds { get; } =
        [.. Enum.GetValues<CadSnapKinds>().Where(k => k != CadSnapKinds.None && k != CadSnapKinds.All && BitOperations.IsPow2((int)k))];

    /// <summary>JSON ovih postavki.</summary>
    public string ToJson()
    {
        var names = AllKinds.Where(k => (DefaultSnapKinds & k) == k).Select(k => k.ToString()).ToArray();
        return JsonSerializer.Serialize(new Dictionary<string, string[]> { ["defaultSnapKinds"] = names }, WriteOptions);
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

            return new CadUserOptions(kinds);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            problems?.Add(ex.Message);
            return Defaults;
        }
    }
}
