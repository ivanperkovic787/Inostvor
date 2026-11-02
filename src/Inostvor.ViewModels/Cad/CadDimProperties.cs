using System.Globalization;
using Inostvor.Cad;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// Jedan redak svojstava kote u Properties: ključ svojstva, grupa (kao u AutoCAD-u), naziv, zajednička vrijednost odabranih kota,
/// mjerna jedinica te način uređivanja (tekst, izbor iz popisa ili samo za čitanje).
/// </summary>
public sealed class CadDimPropertyRow(string key, string label, string value, string hint, string group = "", IReadOnlyList<string>? options = null, bool readOnly = false, bool mixed = false)
{
    /// <summary>Ključ svojstva (npr. DIMSCALE).</summary>
    public string Key { get; } = key;

    /// <summary>Naziv za prikaz.</summary>
    public string Label { get; } = label;

    /// <summary>Zajednička vrijednost odabranih kota; prazno = kote se razlikuju (vidi <see cref="IsMixed"/>) ili je vrijednost prazna.</summary>
    public string Value { get; } = value;

    /// <summary>Kratka oznaka mjere (npr. ×); može biti prazna.</summary>
    public string Hint { get; } = hint;

    /// <summary>Grupa u Properties (Razno, Geometrija, Linije i strelice, Tekst, Prilagodba, Primarne jedinice).</summary>
    public string Group { get; } = group;

    /// <summary>Dopuštene vrijednosti; prazno = slobodan unos.</summary>
    public IReadOnlyList<string> Options { get; } = options ?? [];

    /// <summary>Samo za čitanje (izvedena vrijednost).</summary>
    public bool ReadOnly { get; } = readOnly;

    /// <summary>Odabrane kote imaju različite vrijednosti.</summary>
    public bool IsMixed { get; } = mixed;
}

/// <summary>
/// Svojstva KOTE koja se mogu mijenjati pojedinačno (kota nosi vlastitu kopiju stila, pa se jedna kota može razlikovati od zadanih
/// postavki stila), složena u grupe kao u AutoCAD-u. Promjena mijenja samo odabrane kote, kao jedan korak Undo-a.
/// Novo svojstvo = jedan redak u <see cref="All"/>.
/// </summary>
internal static class CadDimProperties
{
    internal const string GroupGeneral = "Mjerilo";
    internal const string GroupMisc = "Razno";
    internal const string GroupGeometry = "Geometrija";
    internal const string GroupLines = "Linije i strelice";
    internal const string GroupText = "Tekst";
    internal const string GroupFit = "Prilagodba";
    internal const string GroupUnits = "Primarne jedinice";

    private const string Yes = "Da";
    private const string No = "Ne";

    internal sealed record Def(
        string Key,
        string Group,
        string Label,
        string Hint,
        IReadOnlyList<string> Options,
        bool ReadOnly,
        Func<CadDimension, string> Get,
        Func<CadDimension, string, (CadDimension? Dim, string? Error)> Set);

    private static readonly string[] YesNo = [Yes, No];
    private static readonly string[] ArrowNames = ["Zatvorena puna", "Zatvorena prazna", "Otvorena", "Kosa crtica", "Bez strelice", "Točka", "Točka prazna", "Kvadrat prazan", "Kvadrat pun"];
    private static readonly string[] FontNames = ["Standardni", "Kurziv", "Široki", "Uski"];
    private const string BuiltInFamily = "(ugrađeni jednolinijski)";

    // Ugrađeni font i svi sistemski fontovi koje poznaje izvor glifova (isti popis kao u DIMSTYLE dijalogu).
    private static readonly string[] FamilyNames = [BuiltInFamily, .. CadGlyphs.Source?.Families ?? []];

    private static readonly string[] TextPositions = ["Iznad kotne linije", "U kotnoj liniji"];
    private static readonly string[] TextAlignments = ["S kotnom linijom", "Vodoravno"];
    private static readonly string[] Separators = ["Točka", "Zarez"];

    internal static IReadOnlyList<Def> All { get; } =
    [
        // Mjerilo (u Svojstvima odmah ispod Stila kote, iznad bloka Općenito; nije sklopiva grupa)
        Number("DIMSCALE", GroupGeneral, "Opće mjerilo (DIMSCALE)", "×", s => s.OverallScale, (s, v) => s with { OverallScale = v }, positive: true),
        Number("DIMLFAC", GroupGeneral, "Faktor mjerila (DIMLFAC)", "×", s => s.LinearScale, (s, v) => s with { LinearScale = v }, nonZero: true),

        // Razno
        Info("DIMKIND", GroupMisc, "Vrsta kote", d => KindName(d.Kind)),
        Info("DIMSTYLENAME", GroupMisc, "Stil kote", d => d.Style.Name),

        // Geometrija (izvedeno; točke se uređuju gripovima)
        Info("DIMMEASURE", GroupGeometry, "Izmjera", d => Format(d.Measurement)),
        Info("DIMROTATION", GroupGeometry, "Rotacija", d => d.Kind == CadDimKind.Linear ? Format(d.Rotation) : "-"),

        // Linije i strelice
        Toggle("DIMSD1", GroupLines, "Kotna linija 1", s => !s.SuppressDimLine1, (s, on) => s with { SuppressDimLine1 = !on }),
        Toggle("DIMSD2", GroupLines, "Kotna linija 2", s => !s.SuppressDimLine2, (s, on) => s with { SuppressDimLine2 = !on }),
        Number("DIMDLE", GroupLines, "Produžetak kotne linije (DIMDLE)", string.Empty, s => s.DimLineExtend, (s, v) => s with { DimLineExtend = v }),
        Choice("DIMBLK", GroupLines, "Strelica", ArrowNames, s => ArrowNames[(int)s.Arrow], (s, i) => s with { Arrow = (CadDimArrow)i }),
        Number("DIMASZ", GroupLines, "Veličina strelice (DIMASZ)", string.Empty, s => s.ArrowSize, (s, v) => s with { ArrowSize = v }),
        Toggle("DIMSE1", GroupLines, "Pomoćna linija 1", s => !s.SuppressExtension1, (s, on) => s with { SuppressExtension1 = !on }),
        Toggle("DIMSE2", GroupLines, "Pomoćna linija 2", s => !s.SuppressExtension2, (s, on) => s with { SuppressExtension2 = !on }),
        Number("DIMEXO", GroupLines, "Razmak pomoćne linije (DIMEXO)", string.Empty, s => s.ExtensionOffset, (s, v) => s with { ExtensionOffset = v }),
        Number("DIMEXE", GroupLines, "Produžetak pomoćne linije (DIMEXE)", string.Empty, s => s.ExtensionExtend, (s, v) => s with { ExtensionExtend = v }),
        Number("DIMCEN", GroupLines, "Oznaka središta (DIMCEN)", string.Empty, s => s.CenterMarkSize, (s, v) => s with { CenterMarkSize = v }),
        Number("DIMDLI", GroupLines, "Razmak baznih kota (DIMDLI)", string.Empty, s => s.BaselineSpacing, (s, v) => s with { BaselineSpacing = v }),

        // Tekst
        Info("DIMMEASTEXT", GroupText, "Tekst kote", d => d.DisplayText),
        new Def("DIMTEXTOVR", GroupText, "Zamjenski tekst", string.Empty, [], false, d => d.TextOverride ?? string.Empty,
            (d, text) => (d with { TextOverride = string.IsNullOrEmpty(text) ? null : text }, null)),
        Number("DIMTXT", GroupText, "Visina teksta (DIMTXT)", string.Empty, s => s.TextHeight, (s, v) => s with { TextHeight = v }, positive: true),
        Number("DIMGAP", GroupText, "Razmak teksta (DIMGAP)", string.Empty, s => s.TextGap, (s, v) => s with { TextGap = v }),
        Choice("DIMTAD", GroupText, "Položaj teksta", TextPositions, s => s.TextAbove ? TextPositions[0] : TextPositions[1], (s, i) => s with { TextAbove = i == 0 }),
        Choice("DIMTIH", GroupText, "Poravnanje teksta", TextAlignments, s => s.TextAligned ? TextAlignments[0] : TextAlignments[1], (s, i) => s with { TextAligned = i == 0 }),
        Choice("DIMFONT", GroupText, "Izvedba fonta", FontNames, s => FontNames[(int)s.Font], (s, i) => s with { Font = (CadDimFont)i }),
        Choice("DIMFONTFAMILY", GroupText, "Font (obitelj)", FamilyNames, s => string.IsNullOrEmpty(s.FontFamily) ? BuiltInFamily : s.FontFamily,
            (s, i) => s with { FontFamily = i == 0 ? string.Empty : FamilyNames[i] }),

        // Prilagodba
        Number("DIMBRKGAP", GroupFit, "Veličina prekida (DIMBRKGAP)", string.Empty, s => s.BreakSize, (s, v) => s with { BreakSize = v }),

        // Primarne jedinice
        Integer("DIMDEC", GroupUnits, "Decimale mjere (DIMDEC)", s => s.Decimals, (s, v) => s with { Decimals = v }),
        Integer("DIMADEC", GroupUnits, "Decimale kuta (DIMADEC)", s => s.AngularDecimals, (s, v) => s with { AngularDecimals = v }),
        Choice("DIMDSEP", GroupUnits, "Decimalni znak", Separators, s => s.DecimalSeparator == ',' ? Separators[1] : Separators[0], (s, i) => s with { DecimalSeparator = i == 1 ? ',' : '.' }),
        Toggle("DIMZIN", GroupUnits, "Izostavi završne nule", s => s.SuppressTrailingZeros, (s, on) => s with { SuppressTrailingZeros = on }),
        TextValue("DIMPREFIX", GroupUnits, "Tekst ispred mjere", s => s.Prefix, (s, v) => s with { Prefix = v }),
        TextValue("DIMSUFFIX", GroupUnits, "Tekst iza mjere", s => s.Suffix, (s, v) => s with { Suffix = v }),
    ];

    internal static Def? Find(string key) => All.FirstOrDefault(d => string.Equals(d.Key, key, StringComparison.OrdinalIgnoreCase));

    private static string KindName(CadDimKind kind) => kind switch
    {
        CadDimKind.Linear => "Linearna",
        CadDimKind.Aligned => "Poravnata",
        CadDimKind.Radius => "Polumjer",
        CadDimKind.Diameter => "Promjer",
        CadDimKind.Angular => "Kutna",
        CadDimKind.Ordinate => "Ordinatna",
        CadDimKind.Arc => "Duljina luka",
        _ => kind.ToString(),
    };

    private static Def Info(string key, string group, string label, Func<CadDimension, string> get)
        => new(key, group, label, string.Empty, [], true, get, (d, _) => (null, label + ": samo za čitanje."));

    private static Def StyleDef(string key, string group, string label, string hint, IReadOnlyList<string> options, Func<CadDimStyle, string> get, Func<CadDimStyle, string, (CadDimStyle? Style, string? Error)> set)
        => new(key, group, label, hint, options, false, d => get(d.Style), (d, text) =>
        {
            var (style, error) = set(d.Style, text);
            return (style is null ? null : d with { Style = style }, error);
        });

    private static Def Number(string key, string group, string label, string hint, Func<CadDimStyle, double> get, Func<CadDimStyle, double, CadDimStyle> set, bool positive = false, bool nonZero = false)
        => StyleDef(key, group, label, hint, [], s => Format(get(s)), (s, text) =>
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

    private static Def Integer(string key, string group, string label, Func<CadDimStyle, int> get, Func<CadDimStyle, int, CadDimStyle> set)
        => StyleDef(key, group, label, string.Empty, [], s => get(s).ToString(CultureInfo.InvariantCulture), (s, text) =>
        {
            if (!int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value is < 0 or > 8)
            {
                return (null, label + ": cijeli broj od 0 do 8.");
            }

            return (set(s, value), null);
        });

    private static Def TextValue(string key, string group, string label, Func<CadDimStyle, string> get, Func<CadDimStyle, string, CadDimStyle> set)
        => StyleDef(key, group, label, string.Empty, [], get, (s, text) => (set(s, text), null));

    private static Def Choice(string key, string group, string label, string[] options, Func<CadDimStyle, string> get, Func<CadDimStyle, int, CadDimStyle> set)
        => StyleDef(key, group, label, string.Empty, options, get, (s, text) =>
        {
            var index = Array.FindIndex(options, o => string.Equals(o, text.Trim(), StringComparison.OrdinalIgnoreCase));
            return index < 0 ? (null, label + ": nepoznata vrijednost.") : (set(s, index), null);
        });

    private static Def Toggle(string key, string group, string label, Func<CadDimStyle, bool> get, Func<CadDimStyle, bool, CadDimStyle> set)
        => StyleDef(key, group, label, string.Empty, YesNo, s => get(s) ? Yes : No, (s, text) =>
        {
            var t = text.Trim();
            if (string.Equals(t, Yes, StringComparison.OrdinalIgnoreCase))
            {
                return (set(s, true), null);
            }

            return string.Equals(t, No, StringComparison.OrdinalIgnoreCase) ? (set(s, false), null) : (null, label + ": Da ili Ne.");
        });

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
