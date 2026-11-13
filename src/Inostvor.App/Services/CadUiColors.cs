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

    /// <summary>Sprema akcent i pozadinu CAD-a i primjenjuje ih.</summary>
    public static void SaveAndApply(string accentHex, string backgroundHex)
    {
        Directory.CreateDirectory(CadUserSettings.Directory);
        File.WriteAllText(Path, JsonSerializer.Serialize(new Dictionary<string, string> { ["accent"] = accentHex, ["background"] = backgroundHex }));
        ApplyAccent(accentHex);
        _backgroundHex = backgroundHex;
        BackgroundChanged?.Invoke(BackgroundRgb);
    }
}
