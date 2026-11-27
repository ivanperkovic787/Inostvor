using System.Globalization;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Inostvor.App.Services;

/// <summary>
/// Boje CAD sučelja koje korisnik može mijenjati (Alati → Opcije → Boje sučelja). Za sada jedna: akcent ikona (zadano narančasta).
/// Sve ikone koriste istu kist <c>CadAccentBrush</c> iz App.xaml pa promjena njezine boje odmah mijenja sve ikone.
/// </summary>
internal static class CadUiColors
{
    public const string DefaultAccentHex = "#FFFF9F1C";

    private const string AccentKey = "CadAccentBrush";

    public static string Path { get; } = System.IO.Path.Combine(CadUserSettings.Directory, "cad-ui-colors.json");

    /// <summary>Zadane boje za izbor u Opcijama (naziv, #AARRGGBB).</summary>
    public static IReadOnlyList<(string Name, string Hex)> Presets { get; } =
    [
        ("Narančasta (zadano)", DefaultAccentHex),
        ("Plava", "#FF3C8DFF"),
        ("Zelena", "#FF3DBE6B"),
        ("Žuta", "#FFFFD400"),
        ("Crvena", "#FFFF5A4F"),
        ("Ljubičasta", "#FFB07CFF"),
    ];

    /// <summary>Učitava spremljenu boju (ili zadanu) i primjenjuje je na kist. Nikad ne baca: oštećena datoteka = zadana boja.</summary>
    public static void LoadAndApply()
    {
        var hex = DefaultAccentHex;
        try
        {
            if (File.Exists(Path))
            {
                using var document = JsonDocument.Parse(File.ReadAllText(Path));
                if (document.RootElement.TryGetProperty("accent", out var value) && value.GetString() is { } text && TryParse(text, out _))
                {
                    hex = text;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            hex = DefaultAccentHex;
        }

        ApplyAccent(hex);
        LoadBackground();
        LoadElements();
        LoadJob();
    }

    public static string CurrentAccentHex
    {
        get
        {
            if (Application.Current.Resources.TryGetValue(AccentKey, out var value) && value is SolidColorBrush brush)
            {
                var c = brush.Color;
                return string.Create(CultureInfo.InvariantCulture, $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}");
            }

            return DefaultAccentHex;
        }
    }

    public static bool TryParse(string text, out Windows.UI.Color color)
    {
        color = default;
        var s = text.Trim().TrimStart('#');
        if (s.Length is not (6 or 8) || !uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var raw))
        {
            return false;
        }

        if (s.Length == 6)
        {
            raw |= 0xFF000000;
        }

        color = Windows.UI.Color.FromArgb((byte)(raw >> 24), (byte)(raw >> 16), (byte)(raw >> 8), (byte)raw);
        return true;
    }

    public static void ApplyAccent(string hex)
    {
        if (TryParse(hex, out var color)
            && Application.Current.Resources.TryGetValue(AccentKey, out var value) && value is SolidColorBrush brush)
        {
            brush.Color = color;
        }
    }

    /// <summary>Sprema boju u datoteku postavki (obični JSON) i primjenjuje je.</summary>
    public static void SaveAndApply(string hex) => SaveAndApply(hex, CurrentBackgroundHex);

    /// <summary>Zadana pozadina CAD zaslona: crna.</summary>
    public const string DefaultBackgroundHex = "#FF000000";

    private static string _backgroundHex = DefaultBackgroundHex;

    /// <summary>Javlja novu boju pozadine CAD zaslona (0xRRGGBB).</summary>
    public static event Action<int>? BackgroundChanged;

    public static string CurrentBackgroundHex => _backgroundHex;

    /// <summary>Pozadina CAD zaslona kao 0xRRGGBB.</summary>
    public static int BackgroundRgb => TryParse(_backgroundHex, out var c) ? (c.R << 16) | (c.G << 8) | c.B : 0;

    /// <summary>Učitava spremljenu pozadinu CAD-a (zadano crna).</summary>
    public static void LoadBackground()
    {
        try
        {
            if (File.Exists(Path))
            {
                using var document = JsonDocument.Parse(File.ReadAllText(Path));
                if (document.RootElement.TryGetProperty("background", out var value) && value.GetString() is { } text && TryParse(text, out _))
                {
                    _backgroundHex = text;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _backgroundHex = DefaultBackgroundHex;
        }
    }

    /// <summary>Sprema akcent i pozadinu CAD-a (elementi prikaza ostaju kakvi jesu) i primjenjuje ih.</summary>
    public static void SaveAndApply(string accentHex, string backgroundHex)
        => SaveAndApply(accentHex, backgroundHex, new Dictionary<string, string>(_elementHex, StringComparer.Ordinal));

    /// <summary>Elementi prikaza čije boje korisnik može mijenjati (ključ, naziv, zadana boja #AARRGGBB).</summary>
    public static IReadOnlyList<(string Key, string Name, string DefaultHex)> Elements { get; } =
    [
        ("crosshair", "Križić (crosshair)", "#FFEBEBEB"),
        ("grid", "Točke GRID-a", "#FF6A6A6A"),
        ("selWindow", "Okvir odabira — Window (puna linija)", "#FF7AC6FF"),
        ("selCrossing", "Okvir odabira — Crossing (isprekidana)", "#FF7AC6FF"),
        ("preview", "Pregled naredbe (preview)", "#FF5FE0FF"),
        ("grip", "Gripovi", "#FF00FFFF"),
        ("gripHot", "Aktivni grip", "#FFFF2020"),
        ("cadToolbar", "Trake CAD-a (izbornik, ikone, sloj, status)", DefaultCadToolbarHex),
        ("cadSide", "Bočni paneli CAD-a (paleta, Svojstva, kartice)", DefaultCadSideHex),
        ("cadConsole", "Naredbeni redak", DefaultCadConsoleHex),
    ];

    /// <summary>Zadane boje okvira CAD-a: dok je vrijednost zadana, okvir ostaje u boji teme aplikacije (ne bojimo ga).</summary>
    public const string DefaultCadToolbarHex = "#FFEFEFEF";

    /// <inheritdoc cref="DefaultCadToolbarHex"/>
    public const string DefaultCadSideHex = "#FFEFEFEF";

    /// <inheritdoc cref="DefaultCadToolbarHex"/>
    public const string DefaultCadConsoleHex = "#FF141414";

    /// <summary>Boja okvira CAD-a ili <c>null</c> kad je zadana (ostaje boja teme); <paramref name="dark"/> = tamna pozadina.</summary>
    public static Windows.UI.Color? CadChromeColor(string key, out bool dark)
    {
        dark = false;
        var hex = ElementHex(key);
        var def = Elements.First(e => e.Key == key).DefaultHex;
        if (string.Equals(hex, def, StringComparison.OrdinalIgnoreCase) || !TryParse(hex, out var c))
        {
            return null;
        }

        dark = ((0.299 * c.R) + (0.587 * c.G) + (0.114 * c.B)) < 140;
        return c;
    }

    private static Dictionary<string, string> _elementHex = new(StringComparer.Ordinal);

    /// <summary>Javlja da su se boje elemenata prikaza promijenile.</summary>
    public static event Action? ElementsChanged;

    /// <summary>Trenutna boja elementa (korisnička ili zadana) kao #AARRGGBB.</summary>
    public static string ElementHex(string key)
        => _elementHex.TryGetValue(key, out var hex) && TryParse(hex, out _)
            ? hex
            : Elements.First(e => e.Key == key).DefaultHex;

    private static int? Rgb(string key) => TryParse(ElementHex(key), out var c) ? (c.R << 16) | (c.G << 8) | c.B : null;

    /// <summary>Boje za renderer (zadane boje se prenose kao zadane vrijednosti).</summary>
    public static Inostvor.Rendering.Skia.SceneElementColors SceneColors => new()
    {
        Grid = Rgb("grid"),
        SelectionWindow = Rgb("selWindow"),
        SelectionCrossing = Rgb("selCrossing"),
        Preview = Rgb("preview"),
        Grip = Rgb("grip"),
        GripHot = Rgb("gripHot"),
    };

    /// <summary>Boja križića kao 0xRRGGBB.</summary>
    public static Windows.UI.Color CrosshairColor => TryParse(ElementHex("crosshair"), out var c) ? c : Windows.UI.Color.FromArgb(255, 0xEB, 0xEB, 0xEB);

    /// <summary>Učitava boje elemenata prikaza (nikad ne baca: oštećena datoteka = zadane boje).</summary>
    public static void LoadElements()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            if (File.Exists(Path))
            {
                using var document = JsonDocument.Parse(File.ReadAllText(Path));
                foreach (var (key, _, _) in Elements)
                {
                    if (document.RootElement.TryGetProperty("el." + key, out var value) && value.GetString() is { } text && TryParse(text, out _))
                    {
                        map[key] = text;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            map.Clear();
        }

        _elementHex = map;
    }

    /// <summary>Boje JOB prikaza (ključ, naziv, zadana boja #AARRGGBB): pozadina platna i lim.</summary>
    public static IReadOnlyList<(string Key, string Name, string DefaultHex)> JobElements { get; } =
    [
        ("background", "Pozadina platna", "#FF000000"),
        ("sheetFill", "Ispuna lima", "#FF2D2D2D"),
        ("sheetEdge", "Rub lima", "#FF555555"),
        ("toolbar", "Gornja traka (izbornici i ikone)", "#FF34373C"),
        ("side", "Bočni paneli (Pozicije, Properties)", "#FF2B2D31"),
        ("gallery", "Galerija pozicija (pikogrami)", "#FF2B2D31"),
        ("console", "Output konzola", "#FF26282C"),
    ];

    /// <summary>
    /// Gotove teme: akcent ikona + sve boje JOB prikaza odjednom. Platno ostaje tamno u svim temama (kontura rezanja se najbolje vidi na tamnom).
    /// Tema samo popuni polja u Opcijama; pojedinu boju je poslije moguće ručno promijeniti.
    /// </summary>
    public static IReadOnlyList<(string Name, string Accent, IReadOnlyDictionary<string, string> Job)> Themes { get; } =
    [
        ("Grafit (zadano)", "#FFFF9F1C", Theme("000000", "2D2D2D", "555555", "34373C", "2B2D31", "2B2D31", "26282C")),
        ("Ponoćno plava", "#FFF5A04A", Theme("05070F", "1A2236", "3C4A70", "1F2A48", "151D33", "151D33", "111830")),
        ("Topla svijetla", "#FFD9650F", Theme("14110E", "2E2822", "6A5E50", "EFE4D6", "F7F0E6", "F2E8DA", "E9DCCB")),
        ("Hladna svijetla", "#FF2F6FDB", Theme("0D1117", "222A33", "55616F", "E6EBF1", "F3F6FA", "EAF0F6", "DDE5EE")),
        ("Visoki kontrast", "#FFFFD400", Theme("000000", "1A1A1A", "FFFFFF", "000000", "000000", "000000", "000000")),
        ("Šuma", "#FFF2A93B", Theme("060B08", "1C2A22", "4C6A58", "24362B", "1B2A21", "1B2A21", "16231B")),
        ("Ljubičasti sumrak", "#FFFFB454", Theme("0A0712", "241B33", "5B4A80", "2E2342", "211A31", "211A31", "1A1428")),
    ];

    /// <summary>
    /// Gotove CAD teme: pozadina CAD zaslona + boje elemenata prikaza (križić, GRID, okviri odabira, pregled, gripovi).
    /// Tema samo popuni polja u Opcijama; primjenjuje se po „U redu".
    /// </summary>
    public static IReadOnlyList<(string Name, string Background, IReadOnlyDictionary<string, string> Elements)> CadThemes { get; } =
    [
        ("Crna (zadano)", "#FF000000", CadTheme("EBEBEB", "6A6A6A", "7AC6FF", "7AC6FF", "5FE0FF", "00FFFF", "FF2020", "EFEFEF", "EFEFEF", "141414")),
        ("AutoCAD tamno siva", "#FF212830", CadTheme("FFFFFF", "3C4654", "6FA8FF", "6FE08A", "FFD24A", "3D8BFF", "FF3B30", "2B3440", "343E4C", "1A2028")),
        ("Ponoćno plava", "#FF0B1426", CadTheme("DDE6F5", "2E3D5C", "7AC6FF", "9BE37A", "5FE0FF", "4FB3FF", "FF5A4F", "1F2A48", "151D33", "0B1220")),
        ("Bijela (papir)", "#FFFFFFFF", CadTheme("202020", "C8C8C8", "1E6FD9", "1E9E4A", "C25E00", "1E6FD9", "E02020", "F7F7F7", "FAFAFA", "202020")),
        ("Visoki kontrast", "#FF000000", CadTheme("FFFFFF", "808080", "00FFFF", "00FF00", "FFFF00", "00FFFF", "FF0000", "000000", "000000", "000000")),
        ("Zelena konzola", "#FF06100A", CadTheme("C8FFD0", "1F4A2A", "6CFF9A", "B8FF6C", "6CFFD8", "3CFF7A", "FF5A4F", "0E1F14", "0B1A10", "040A06")),
    ];

    private static Dictionary<string, string> CadTheme(
        string crosshair, string grid, string selWindow, string selCrossing, string preview, string grip, string gripHot,
        string toolbar, string side, string console)
        => new(StringComparer.Ordinal)
        {
            ["cadToolbar"] = "#FF" + toolbar,
            ["cadSide"] = "#FF" + side,
            ["cadConsole"] = "#FF" + console,
            ["crosshair"] = "#FF" + crosshair,
            ["grid"] = "#FF" + grid,
            ["selWindow"] = "#FF" + selWindow,
            ["selCrossing"] = "#FF" + selCrossing,
            ["preview"] = "#FF" + preview,
            ["grip"] = "#FF" + grip,
            ["gripHot"] = "#FF" + gripHot,
        };

    private static Dictionary<string, string> Theme(string background, string sheetFill, string sheetEdge, string toolbar, string side, string gallery, string console)
        => new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["background"] = "#FF" + background,
            ["sheetFill"] = "#FF" + sheetFill,
            ["sheetEdge"] = "#FF" + sheetEdge,
            ["toolbar"] = "#FF" + toolbar,
            ["side"] = "#FF" + side,
            ["gallery"] = "#FF" + gallery,
            ["console"] = "#FF" + console,
        };

    /// <summary>Boja panela kao boja; <paramref name="dark"/> je istina kad je pozadina tamna (tekst i ikone postaju svijetli).</summary>
    public static Windows.UI.Color PanelColor(string key, out bool dark)
    {
        if (!TryParse(JobHex(key), out var c))
        {
            c = Windows.UI.Color.FromArgb(255, 0x2B, 0x2D, 0x31);
        }

        dark = ((0.299 * c.R) + (0.587 * c.G) + (0.114 * c.B)) < 140;
        return c;
    }

    private static Dictionary<string, string> _jobHex = new(StringComparer.Ordinal);

    /// <summary>Javlja da su se boje JOB prikaza promijenile.</summary>
    public static event Action? JobColorsChanged;

    /// <summary>Trenutna boja JOB elementa (korisnička ili zadana) kao #AARRGGBB.</summary>
    public static string JobHex(string key)
        => _jobHex.TryGetValue(key, out var hex) && TryParse(hex, out _)
            ? hex
            : JobElements.First(e => e.Key == key).DefaultHex;

    private static int JobRgb(string key) => TryParse(JobHex(key), out var c) ? (c.R << 16) | (c.G << 8) | c.B : 0;

    /// <summary>Pozadina JOB platna kao 0xRRGGBB (zadano crna).</summary>
    public static int JobBackgroundRgb => JobRgb("background");

    /// <summary>Ispuna lima kao 0xRRGGBB.</summary>
    public static int JobSheetFillRgb => JobRgb("sheetFill");

    /// <summary>Rub lima kao 0xRRGGBB.</summary>
    public static int JobSheetEdgeRgb => JobRgb("sheetEdge");

    /// <summary>Učitava boje JOB prikaza (nikad ne baca: oštećena datoteka = zadane boje).</summary>
    public static void LoadJob()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            if (File.Exists(Path))
            {
                using var document = JsonDocument.Parse(File.ReadAllText(Path));
                foreach (var (key, _, _) in JobElements)
                {
                    if (document.RootElement.TryGetProperty("job." + key, out var value) && value.GetString() is { } text && TryParse(text, out _))
                    {
                        map[key] = text;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            map.Clear();
        }

        _jobHex = map;
    }

    private static Dictionary<string, string>? _jobHexBeforePreview;
    private static string? _accentBeforePreview;

    /// <summary>
    /// ŽIVI PREVIEW (Opcije): privremeno primijeni boje JOB-a (i akcent, ako je zadan) BEZ spremanja. „U redu" potom sprema
    /// (<see cref="SaveJobAndApply"/>), „Odustani" vraća staro (<see cref="RevertPreview"/>).
    /// </summary>
    public static void PreviewJob(IReadOnlyDictionary<string, string> job, string? accentHex)
    {
        if (_jobHexBeforePreview is null)
        {
            _jobHexBeforePreview = new Dictionary<string, string>(_jobHex, StringComparer.Ordinal);
            _accentBeforePreview = CurrentAccentHex;
        }

        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, _, defaultHex) in JobElements)
        {
            if (job.TryGetValue(key, out var hex) && TryParse(hex, out _)
                && !string.Equals(hex, defaultHex, StringComparison.OrdinalIgnoreCase))
            {
                map[key] = hex;
            }
        }

        _jobHex = map;
        if (accentHex is not null)
        {
            ApplyAccent(accentHex);
        }

        JobColorsChanged?.Invoke();
    }

    private static string? _backgroundBeforePreview;
    private static Dictionary<string, string>? _elementsBeforePreview;

    /// <summary>
    /// ŽIVI PREVIEW CAD teme (Opcije): privremeno primijeni pozadinu CAD-a i boje elemenata prikaza BEZ spremanja.
    /// „U redu" sprema (<see cref="SaveAndApply(string, string, IReadOnlyDictionary{string, string})"/>), „Odustani" vraća staro.
    /// </summary>
    public static void PreviewCad(string? backgroundHex, IReadOnlyDictionary<string, string> elements)
    {
        if (_elementsBeforePreview is null)
        {
            _elementsBeforePreview = new Dictionary<string, string>(_elementHex, StringComparer.Ordinal);
            _backgroundBeforePreview = _backgroundHex;
        }

        if (backgroundHex is not null && TryParse(backgroundHex, out _))
        {
            _backgroundHex = backgroundHex;
        }

        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, _, defaultHex) in Elements)
        {
            if (elements.TryGetValue(key, out var hex) && TryParse(hex, out _)
                && !string.Equals(hex, defaultHex, StringComparison.OrdinalIgnoreCase))
            {
                map[key] = hex;
            }
        }

        _elementHex = map;
        BackgroundChanged?.Invoke(BackgroundRgb);
        ElementsChanged?.Invoke();
    }

    /// <summary>Poništava živi preview: vraća spremljene boje JOB-a, akcent te pozadinu i elemente CAD-a. Bez učinka ako preview nije bio aktivan.</summary>
    public static void RevertPreview()
    {
        if (_elementsBeforePreview is not null)
        {
            _elementHex = _elementsBeforePreview;
            _backgroundHex = _backgroundBeforePreview ?? _backgroundHex;
            _elementsBeforePreview = null;
            _backgroundBeforePreview = null;
            BackgroundChanged?.Invoke(BackgroundRgb);
            ElementsChanged?.Invoke();
        }

        if (_jobHexBeforePreview is null)
        {
            return;
        }

        _jobHex = _jobHexBeforePreview;
        _jobHexBeforePreview = null;
        if (_accentBeforePreview is not null)
        {
            ApplyAccent(_accentBeforePreview);
            _accentBeforePreview = null;
        }

        JobColorsChanged?.Invoke();
    }

    /// <summary>Sprema boje JOB prikaza (ostale postavke ostaju) i primjenjuje ih.</summary>
    public static void SaveJobAndApply(IReadOnlyDictionary<string, string> job)
    {
        _jobHexBeforePreview = null; // preview postaje stvarno stanje
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, _, defaultHex) in JobElements)
        {
            if (job.TryGetValue(key, out var hex) && TryParse(hex, out _)
                && !string.Equals(hex, defaultHex, StringComparison.OrdinalIgnoreCase))
            {
                map[key] = hex;
            }
        }

        _jobHex = map;
        SaveAndApply(CurrentAccentHex, CurrentBackgroundHex, new Dictionary<string, string>(_elementHex, StringComparer.Ordinal));
        JobColorsChanged?.Invoke();
    }

    /// <summary>Sprema akcent, pozadinu i boje elemenata prikaza i primjenjuje ih.</summary>
    public static void SaveAndApply(string accentHex, string backgroundHex, IReadOnlyDictionary<string, string> elements)
    {
        _elementsBeforePreview = null; // CAD preview postaje stvarno stanje
        _backgroundBeforePreview = null;
        Directory.CreateDirectory(CadUserSettings.Directory);
        var data = new Dictionary<string, string> { ["accent"] = accentHex, ["background"] = backgroundHex };
        foreach (var (key, hex) in _jobHex)
        {
            data["job." + key] = hex;
        }

        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, _, defaultHex) in Elements)
        {
            if (elements.TryGetValue(key, out var hex) && TryParse(hex, out _)
                && !string.Equals(hex, defaultHex, StringComparison.OrdinalIgnoreCase))
            {
                map[key] = hex;
                data["el." + key] = hex;
            }
        }

        File.WriteAllText(Path, JsonSerializer.Serialize(data));
        ApplyAccent(accentHex);
        _backgroundHex = backgroundHex;
        _elementHex = map;
        BackgroundChanged?.Invoke(BackgroundRgb);
        ElementsChanged?.Invoke();
    }
}
