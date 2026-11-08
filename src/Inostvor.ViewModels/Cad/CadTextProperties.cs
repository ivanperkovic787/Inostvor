using System.Globalization;
using Inostvor.Cad;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// Svojstva TEXT/MTEXT objekata koja se mogu mijenjati u Properties (sadržaj, font, visina, zakret, širina, nagib, poravnanje,
/// širina okvira, razmak redaka). Redovi dijele sučelje s kotama (<see cref="CadDimPropertyRow"/>); ključevi počinju s <c>TXT_</c>.
/// Promjena je jedan korak Undo-a. Novo svojstvo = jedan redak u <see cref="All"/>.
/// </summary>
internal static class CadTextProperties
{
    internal const string KeyPrefix = "TXT_";
    internal const string BuiltInFamily = "(ugrađeni jednolinijski)";

    private const string LeftText = "Lijevo";
    private const string CenterText = "Sredina";
    private const string RightText = "Desno";

    internal sealed record Def(
        string Key,
        string Label,
        string Hint,
        IReadOnlyList<string> Options,
        bool MultiOnly,
        Func<CadText, string> Get,
        Func<CadText, string, (CadText? Text, string? Error)> Set);

    internal static IReadOnlyList<Def> All { get; } =
    [
        new("TXT_CONTENT", "Sadržaj (\\n = novi redak)", string.Empty, [], false,
            t => t.Content.Replace("\n", "\\n", StringComparison.Ordinal),
            (t, v) => string.IsNullOrWhiteSpace(v) ? (null, "Tekst ne smije biti prazan.") : (t with { Content = v.Replace("\\n", "\n", StringComparison.Ordinal) }, null)),
        new("TXT_FONT", "Font", string.Empty, FamilyOptions(), false,
            t => t.Family.Length == 0 ? BuiltInFamily : t.Family,
            (t, v) => (t with { Family = string.Equals(v, BuiltInFamily, StringComparison.Ordinal) ? string.Empty : v }, null)),
        Number("TXT_HEIGHT", "Visina", "mm", false, t => t.Height, (t, v) => v > 0 ? (t with { Height = v }, null) : (null, "Visina mora biti veća od nule.")),
        Number("TXT_ROTATION", "Zakret", "°", false, t => t.RotationDegrees, (t, v) => (t with { RotationDegrees = v }, null)),
        Number("TXT_WIDTH", "Faktor širine", "×", false, t => t.WidthFactor, (t, v) => v is > 0 and <= 100 ? (t with { WidthFactor = v }, null) : (null, "Faktor širine mora biti između 0 i 100.")),
        Number("TXT_OBLIQUE", "Nagib", "°", false, t => t.ObliqueDegrees, (t, v) => Math.Abs(v) < 85 ? (t with { ObliqueDegrees = v }, null) : (null, "Nagib mora biti između -85° i 85°.")),
        new("TXT_JUSTIFY", "Poravnanje", string.Empty, [LeftText, CenterText, RightText], false,
            t => t.Horizontal switch { CadTextHorizontal.Center => CenterText, CadTextHorizontal.Right => RightText, _ => LeftText },
            (t, v) => (t with { Horizontal = v == CenterText ? CadTextHorizontal.Center : v == RightText ? CadTextHorizontal.Right : CadTextHorizontal.Left }, null)),
        Number("TXT_BOX", "Širina okvira (0 = bez prelamanja)", "mm", true, t => t.BoxWidth, (t, v) => v >= 0 ? (t with { BoxWidth = v }, null) : (null, "Širina okvira ne smije biti negativna.")),
        Number("TXT_SPACING", "Razmak redaka", "×", true, t => t.LineSpacing, (t, v) => v is >= 0.25 and <= 4 ? (t with { LineSpacing = v }, null) : (null, "Razmak redaka mora biti između 0.25 i 4.")),
    ];

    internal static Def? Find(string key) => All.FirstOrDefault(d => string.Equals(d.Key, key, StringComparison.Ordinal));

    internal static string FormatNumber(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    private static string[] FamilyOptions() => [BuiltInFamily, .. CadGlyphs.Source?.Families ?? []];

    private static Def Number(string key, string label, string hint, bool multiOnly, Func<CadText, double> get, Func<CadText, double, (CadText? Text, string? Error)> set)
        => new(key, label, hint, [], multiOnly, t => FormatNumber(get(t)), (t, v) =>
        {
            if (!double.TryParse(v.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number))
            {
                return (null, $"{label}: unesite broj.");
            }

            return set(t, number);
        });
}
