#pragma warning disable CS1591, RS0016 // zajednički PLOT za cijeli Inostvor; javni API se ne bilježi u PublicAPI dok se ne stabilizira
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Inostvor.Rendering.Plot;

/// <summary>
/// Što se događa s jednom bojom objekta pri ispisu. Prazno (<c>null</c>) = zadrži svojstvo objekta.
/// Screening 100 = puna boja, manje = svjetlije (miješanje s bijelim papirom). Grayscale = pretvori u sivu.
/// </summary>
public sealed record PlotStyleEntry(uint? Color = null, double? LineweightMm = null, int Screening = 100, bool Grayscale = false, string? Linetype = null);

/// <summary>
/// Tablica stilova ispisa (poput AutoCAD-ova CTB-a, ali Inostvorova): po boji objekta (RGB) zadaje boju ispisa, debljinu, tip linije,
/// screening i sivo. Boje koje nisu navedene dobivaju <see cref="Default"/>. Ugrađene tablice se ne mijenjaju; korisničke se spremaju u JSON.
/// </summary>
public sealed class PlotStyleTable
{
    public PlotStyleTable(string name, string description, PlotStyleEntry defaultEntry, IReadOnlyDictionary<uint, PlotStyleEntry>? byColor = null, bool isBuiltIn = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(defaultEntry);
        Name = name.Trim();
        Description = description ?? string.Empty;
        Default = defaultEntry;
        ByColor = byColor is null
            ? new Dictionary<uint, PlotStyleEntry>()
            : byColor.ToDictionary(p => p.Key & 0xFFFFFF, p => p.Value);
        IsBuiltIn = isBuiltIn;
    }

    public string Name { get; }

    public string Description { get; }

    /// <summary>Stil za sve boje koje nemaju vlastiti redak.</summary>
    public PlotStyleEntry Default { get; }

    public IReadOnlyDictionary<uint, PlotStyleEntry> ByColor { get; }

    public bool IsBuiltIn { get; }

    public PlotStyleEntry Resolve(uint rgb) => ByColor.TryGetValue(rgb & 0xFFFFFF, out var entry) ? entry : Default;

    /// <summary>Kopija pod drugim imenom (uvijek korisnička).</summary>
    public PlotStyleTable Copy(string name) => new(name, Description, Default, ByColor, isBuiltIn: false);
}

/// <summary>Ugrađene tablice stilova ispisa.</summary>
public static class PlotStyleTables
{
    public static PlotStyleTable Color { get; } = new("Boje objekata", "Boje kakve su na crtežu (bijela se ispisuje crno).", new PlotStyleEntry(), null, true);

    public static PlotStyleTable Monochrome { get; } = new("Crno-bijelo", "Sve crno.", new PlotStyleEntry(Color: 0x000000), null, true);

    public static PlotStyleTable Grayscale { get; } = new("Sivi tonovi", "Boje pretvorene u sive tonove.", new PlotStyleEntry(Grayscale: true), null, true);

    public static PlotStyleTable Screening50 { get; } = new("Svjetlije (screening 50 %)", "Sve boje na pola jakosti.", new PlotStyleEntry(Screening: 50), null, true);

    public static PlotStyleTable ThinLines { get; } = new("Tanke linije 0,18 mm", "Sve linije jednako tanke, boje objekata.", new PlotStyleEntry(LineweightMm: 0.18), null, true);

    /// <summary>Tehnički crno-bijeli ispis: debljina ovisi o boji (crvena najdeblja, cijan = kote najtanje).</summary>
    public static PlotStyleTable TechnicalByColor { get; } = new(
        "Tehnički crno-bijeli (debljine po boji)",
        "Crno; crvena 0,50, žuta 0,35, zelena 0,25, cijan (kote) 0,18, plava 0,13, ostalo 0,25 mm.",
        new PlotStyleEntry(Color: 0x000000, LineweightMm: 0.25),
        new Dictionary<uint, PlotStyleEntry>
        {
            [0xFF0000] = new(Color: 0x000000, LineweightMm: 0.50),
            [0xFFFF00] = new(Color: 0x000000, LineweightMm: 0.35),
            [0x00FF00] = new(Color: 0x000000, LineweightMm: 0.25),
            [0x00FFFF] = new(Color: 0x000000, LineweightMm: 0.18),
            [0x0000FF] = new(Color: 0x000000, LineweightMm: 0.13),
        },
        true);

    public static IReadOnlyList<PlotStyleTable> BuiltIn { get; } = [Color, Monochrome, Grayscale, Screening50, ThinLines, TechnicalByColor];
}

/// <summary>Ugrađene + korisničke tablice (JSON datoteke u jednoj mapi). Nečitljive datoteke se preskaču.</summary>
public sealed class PlotStyleLibrary
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public PlotStyleLibrary(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        Directory = directory;
    }

    /// <summary>Zadana mapa korisničkih tablica: %AppData%\Inostvor\PlotStyles.</summary>
    public static string DefaultDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Inostvor", "PlotStyles");

    public string Directory { get; }

    /// <summary>Ugrađene tablice, zatim korisničke po imenu.</summary>
    public IReadOnlyList<PlotStyleTable> All()
    {
        var list = new List<PlotStyleTable>(PlotStyleTables.BuiltIn);
        if (System.IO.Directory.Exists(Directory))
        {
            var user = new List<PlotStyleTable>();
            foreach (var file in System.IO.Directory.EnumerateFiles(Directory, "*.json"))
            {
                if (TryRead(file, out var table) && !list.Any(t => string.Equals(t.Name, table.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    user.Add(table);
                }
            }

            list.AddRange(user.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase));
        }

        return list;
    }

    public PlotStyleTable? Find(string? name) => name is null ? null : All().FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Sprema korisničku tablicu. Ime ugrađene tablice nije dopušteno.</summary>
    public void Save(PlotStyleTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        if (PlotStyleTables.BuiltIn.Any(t => string.Equals(t.Name, table.Name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Ime pripada ugrađenoj tablici: " + table.Name);
        }

        _ = System.IO.Directory.CreateDirectory(Directory);
        File.WriteAllText(PathFor(table.Name), JsonSerializer.Serialize(ToDto(table), Json));
    }

    public bool Delete(string name)
    {
        var path = PathFor(name);
        if (!File.Exists(path))
        {
            return false;
        }

        File.Delete(path);
        return true;
    }

    private string PathFor(string name)
    {
        var safe = string.Concat(name.Select(c => Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 ? '_' : c)).Trim();
        return Path.Combine(Directory, safe + ".json");
    }

    private static bool TryRead(string file, out PlotStyleTable table)
    {
        table = PlotStyleTables.Color;
        try
        {
            var dto = JsonSerializer.Deserialize<TableDto>(File.ReadAllText(file), Json);
            if (dto is null || string.IsNullOrWhiteSpace(dto.Name))
            {
                return false;
            }

            var byColor = new Dictionary<uint, PlotStyleEntry>();
            foreach (var (key, value) in dto.Colors ?? [])
            {
                if (TryParseHex(key, out var rgb))
                {
                    byColor[rgb] = FromDto(value);
                }
            }

            table = new PlotStyleTable(dto.Name, dto.Description ?? string.Empty, FromDto(dto.Default ?? new EntryDto()), byColor);
            return true;
        }
#pragma warning disable CA1031 // oštećena korisnička datoteka ne smije srušiti dijalog ispisa
        catch (Exception)
#pragma warning restore CA1031
        {
            return false;
        }
    }

    public static bool TryParseHex(string? text, out uint rgb)
    {
        rgb = 0;
        var t = (text ?? string.Empty).Trim().TrimStart('#');
        return t.Length == 6 && uint.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rgb);
    }

    public static string ToHex(uint rgb) => "#" + (rgb & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture);

    private static PlotStyleEntry FromDto(EntryDto d)
        => new(
            TryParseHex(d.Color, out var c) ? c : null,
            d.Lineweight is > 0 ? d.Lineweight : null,
            Math.Clamp(d.Screening ?? 100, 0, 100),
            d.Grayscale ?? false,
            string.IsNullOrWhiteSpace(d.Linetype) ? null : d.Linetype);

    private static EntryDto ToDto(PlotStyleEntry e)
        => new() { Color = e.Color is { } c ? ToHex(c) : null, Lineweight = e.LineweightMm, Screening = e.Screening, Grayscale = e.Grayscale, Linetype = e.Linetype };

    private static TableDto ToDto(PlotStyleTable t)
        => new()
        {
            Name = t.Name,
            Description = t.Description,
            Default = ToDto(t.Default),
            Colors = t.ByColor.ToDictionary(p => ToHex(p.Key), p => ToDto(p.Value)),
        };

    private sealed class EntryDto
    {
        public string? Color { get; set; }

        public double? Lineweight { get; set; }

        public int? Screening { get; set; }

        public bool? Grayscale { get; set; }

        public string? Linetype { get; set; }
    }

    private sealed class TableDto
    {
        public string Name { get; set; } = string.Empty;

        public string? Description { get; set; }

        public EntryDto? Default { get; set; }

        public Dictionary<string, EntryDto>? Colors { get; set; }
    }
}
