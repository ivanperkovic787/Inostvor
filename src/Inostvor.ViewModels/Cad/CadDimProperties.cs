using System.Globalization;
using Inostvor.Cad;

namespace Inostvor.ViewModels.Cad;

/// <summary>Jedan redak svojstava kote u Properties: ključ svojstva, naziv, zajednička vrijednost odabranih kota (prazno = različite) i mjerna jedinica.</summary>
public sealed class CadDimPropertyRow(string key, string label, string value, string hint)
{
    /// <summary>Ključ svojstva (npr. DIMSCALE).</summary>
    public string Key { get; } = key;

    /// <summary>Naziv za prikaz.</summary>
    public string Label { get; } = label;

    /// <summary>Zajednička vrijednost odabranih kota; prazno = kote se razlikuju.</summary>
    public string Value { get; } = value;

    /// <summary>Kratka oznaka mjere (npr. ×); može biti prazna.</summary>
    public string Hint { get; } = hint;
}

/// <summary>
/// Svojstva KOTE koja se mogu mijenjati pojedinačno (kota nosi vlastitu kopiju stila, pa se jedna kota može razlikovati od zadanih
/// postavki stila). Nova kota dobiva vrijednosti trenutnog stila; promjena ovdje mijenja samo odabrane kote, kao jedan korak Undo-a.
/// Novo svojstvo = jedan redak u <see cref="All"/>.
/// </summary>
internal static class CadDimProperties
{
    internal sealed record Def(string Key, string Label, string Hint, Func<CadDimStyle, string> Get, Func<CadDimStyle, string, (CadDimStyle? Style, string? Error)> Set);

    internal static IReadOnlyList<Def> All { get; } =
    [
        Number("DIMSCALE", "Opće mjerilo (DIMSCALE)", "×", s => s.OverallScale, (s, v) => s with { OverallScale = v }, positive: true),
        Number("DIMLFAC", "Faktor mjerila (DIMLFAC)", "×", s => s.LinearScale, (s, v) => s with { LinearScale = v }, nonZero: true),
        Number("DIMTXT", "Visina teksta (DIMTXT)", "", s => s.TextHeight, (s, v) => s with { TextHeight = v }, positive: true),
        Number("DIMASZ", "Veličina strelice (DIMASZ)", "", s => s.ArrowSize, (s, v) => s with { ArrowSize = v }),
        Number("DIMEXO", "Razmak pomoćne linije (DIMEXO)", "", s => s.ExtensionOffset, (s, v) => s with { ExtensionOffset = v }),
        Number("DIMEXE", "Produžetak pomoćne linije (DIMEXE)", "", s => s.ExtensionExtend, (s, v) => s with { ExtensionExtend = v }),
        Number("DIMGAP", "Razmak teksta (DIMGAP)", "", s => s.TextGap, (s, v) => s with { TextGap = v }),
        Number("DIMDLI", "Razmak baznih kota (DIMDLI)", "", s => s.BaselineSpacing, (s, v) => s with { BaselineSpacing = v }),
        Number("DIMCEN", "Oznaka središta (DIMCEN)", "", s => s.CenterMarkSize, (s, v) => s with { CenterMarkSize = v }),
        Integer("DIMDEC", "Decimale mjere (DIMDEC)", s => s.Decimals, (s, v) => s with { Decimals = v }),
        Integer("DIMADEC", "Decimale kuta (DIMADEC)", s => s.AngularDecimals, (s, v) => s with { AngularDecimals = v }),
        Text("DIMPREFIX", "Tekst ispred mjere", s => s.Prefix, (s, v) => s with { Prefix = v }),
        Text("DIMSUFFIX", "Tekst iza mjere", s => s.Suffix, (s, v) => s with { Suffix = v }),
    ];

    internal static Def? Find(string key) => All.FirstOrDefault(d => string.Equals(d.Key, key, StringComparison.OrdinalIgnoreCase));

    private static Def Number(string key, string label, string hint, Func<CadDimStyle, double> get, Func<CadDimStyle, double, CadDimStyle> set, bool positive = false, bool nonZero = false)
        => new(key, label, hint, s => Format(get(s)), (s, text) =>
        {
            if (!TryParse(text, out var value))
            {
                return (null, label + ": upišite broj.");
            }

            if (positive && !(value > 0))
            {
                return (null, label + ": vrijednost mora biti veća od nule.");
            }

            if (nonZero && value == 0)
            {
                return (null, label + ": vrijednost ne smije biti nula.");
            }

            if (!positive && !nonZero && value < 0)
            {
                return (null, label + ": vrijednost ne smije biti negativna.");
            }

            return (set(s, value), null);
        });

    private static Def Integer(string key, string label, Func<CadDimStyle, int> get, Func<CadDimStyle, int, CadDimStyle> set)
        => new(key, label, string.Empty, s => get(s).ToString(CultureInfo.InvariantCulture), (s, text) =>
        {
            if (!int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value is < 0 or > 8)
            {
                return (null, label + ": cijeli broj od 0 do 8.");
            }

            return (set(s, value), null);
        });

    private static Def Text(string key, string label, Func<CadDimStyle, string> get, Func<CadDimStyle, string, CadDimStyle> set)
        => new(key, label, string.Empty, get, (s, text) => (set(s, text), null));

    private static string Format(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    private static bool TryParse(string text, out double value)
    {
        var normalized = text.Trim().Replace(',', '.');
        return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
    }

    /// <summary>Broj iz naredbenog retka ili polja (zarez i točka su decimalni znak).</summary>
    internal static bool TryParseNumber(string text, out double value) => TryParse(text, out value);

    internal static string FormatNumber(double value) => Format(value);
}
