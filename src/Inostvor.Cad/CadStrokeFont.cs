using System.Globalization;
using System.Text;

namespace Inostvor.Cad;

/// <summary>
/// Ugrađeni jednolinijski (vektorski) font za tekst kota. Renderer nema tekstualni primitiv, pa se tekst kote crta kao niz dužina:
/// tako se tekst pomiče, zakreće i zrcali kao i ostala geometrija i identično je zapisan u svakom prikazu. Podržane su znamenke,
/// velika slova (mala se crtaju kao velika; dijakritici se odbacuju) i znakovi koji se pojavljuju u kotama (. , - + ± ° Ø R / ( ) = : %).
/// Visina je visina velikog slova. Nepoznat znak crta se kao pravokutnik.
/// </summary>
public static class CadStrokeFont
{
    private const double CapHeight = 7.0;
    private const double Spacing = 2.0;

    // Svaki zapis: poteze razdvaja ';', točke u potezu razmak, a koordinata je "x,y" (x 0..4, y 0..7 za veliko slovo).
    private static readonly Dictionary<char, Glyph> Glyphs = BuildGlyphs();

    private static readonly Glyph Fallback = Parse("0,0 4,0 4,7 0,7 0,0");

    /// <summary>Širina teksta u jedinicama crteža za zadanu visinu slova.</summary>
    public static double Width(string text, double height) => Width(text, height, CadDimFont.Standard);

    /// <summary>Širina teksta u jedinicama crteža za zadanu visinu slova i izvedbu fonta.</summary>
    public static double Width(string text, double height, CadDimFont font)
    {
        ArgumentNullException.ThrowIfNull(text);
        var advance = 0.0;
        foreach (var ch in Normalize(text))
        {
            advance += GlyphOf(ch).Advance;
        }

        // Zadnji razmak iza posljednjeg slova ne ulazi u širinu.
        return text.Length == 0 ? 0.0 : (advance - Spacing) * (height / CapHeight) * WidthFactor(font);
    }

    /// <summary>Širina teksta; sa zadanom obitelji koristi sistemski font ako je dostupan, inače ugrađeni.</summary>
    public static double Width(string text, double height, CadDimFont font, string? family)
        => CadGlyphs.TryWidth(text, family, height, WidthFactor(font), out var w) ? w : Width(text, height, font);

    /// <summary>Raspored teksta; sa zadanom obitelji koristi obrise sistemskog fonta ako je dostupan, inače ugrađeni font.</summary>
    public static IReadOnlyList<IReadOnlyList<CadPoint>> Layout(string text, double height, CadPoint center, double angleRadians, CadDimFont font, string? family)
        => CadGlyphs.TryLayout(text, family, height, center, angleRadians, Slant(font), WidthFactor(font), out var r, out _)
            ? r
            : Layout(text, height, center, angleRadians, font);

    /// <summary>Faktor širine slova izvedbe fonta (Standard 1).</summary>
    public static double WidthFactor(CadDimFont font) => font switch
    {
        CadDimFont.Wide => 1.3,
        CadDimFont.Narrow => 0.75,
        _ => 1.0,
    };

    /// <summary>Nagib slova izvedbe fonta: pomak u x po jedinici visine (Italic = tan 15°).</summary>
    public static double Slant(CadDimFont font) => font == CadDimFont.Italic ? 0.2679 : 0.0;

    /// <summary>
    /// Potezi teksta: središte bloka (po širini i visini velikog slova) je u <paramref name="center"/>, a blok je zakrenut za
    /// <paramref name="angleRadians"/> oko tog središta.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<CadPoint>> Layout(string text, double height, CadPoint center, double angleRadians)
        => Layout(text, height, center, angleRadians, CadDimFont.Standard);

    /// <summary>Kao <see cref="Layout(string, double, CadPoint, double)"/>, uz izvedbu fonta (nagib i širina slova).</summary>
    public static IReadOnlyList<IReadOnlyList<CadPoint>> Layout(string text, double height, CadPoint center, double angleRadians, CadDimFont font)
    {
        ArgumentNullException.ThrowIfNull(text);
        var result = new List<IReadOnlyList<CadPoint>>();
        if (text.Length == 0 || !(height > 0))
        {
            return result;
        }

        var scale = height / CapHeight;
        var widthFactor = WidthFactor(font);
        var slant = Slant(font);
        var total = Width(text, height, font);
        var cos = Math.Cos(angleRadians);
        var sin = Math.Sin(angleRadians);
        var cursor = 0.0;
        foreach (var ch in Normalize(text))
        {
            var glyph = GlyphOf(ch);
            foreach (var stroke in glyph.Strokes)
            {
                var points = new List<CadPoint>(stroke.Count);
                foreach (var (gx, gy) in stroke)
                {
                    var lx = (((cursor + gx + (slant * gy)) * scale) * widthFactor) - (total / 2.0);
                    var ly = (gy * scale) - (height / 2.0);
                    points.Add(new CadPoint(center.X + (lx * cos) - (ly * sin), center.Y + (lx * sin) + (ly * cos)));
                }

                result.Add(points);
            }

            cursor += glyph.Advance;
        }

        return result;
    }

    /// <summary>
    /// Potezi jednog znaka u jedinicama visine velikog slova (za Vector Text „Single Line”): otvorene polilinije, bez zatvorenih obrisa.
    /// Mala slova su kao velika, dijakritici se odbacuju; <c>null</c> za znak kojeg font nema (nema nadomjeska pravokutnikom).
    /// </summary>
    public static CadGlyphOutline? Outline(char ch)
    {
        var normalized = Normalize(ch.ToString());
        if (normalized.Length != 1 || !Glyphs.TryGetValue(normalized[0], out var glyph))
        {
            return null;
        }

        IReadOnlyList<IReadOnlyList<CadPoint>> contours =
        [
            .. glyph.Strokes.Where(s => s.Count >= 2).Select(s => (IReadOnlyList<CadPoint>)[.. s.Select(p => new CadPoint(p.X / CapHeight, p.Y / CapHeight))]),
        ];
        return new CadGlyphOutline(contours, glyph.Advance / CapHeight);
    }

    private static Glyph GlyphOf(char ch) => Glyphs.TryGetValue(ch, out var glyph) ? glyph : Fallback;

    private static string Normalize(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            builder.Append(ch switch
            {
                'Đ' or 'đ' => 'D',
                _ => char.ToUpperInvariant(ch),
            });
        }

        return builder.ToString();
    }

    private static Dictionary<char, Glyph> BuildGlyphs()
    {
        var map = new Dictionary<char, Glyph>
        {
            ['0'] = Parse("1,0 3,0 4,1 4,6 3,7 1,7 0,6 0,1 1,0;0,1 4,6"),
            ['1'] = Parse("1,6 2,7 2,0;1,0 3,0"),
            ['2'] = Parse("0,6 1,7 3,7 4,6 4,5 0,0 4,0"),
            ['3'] = Parse("0,6 1,7 3,7 4,6 4,5 3,4 1,4;3,4 4,3 4,1 3,0 1,0 0,1"),
            ['4'] = Parse("3,0 3,7 0,2 4,2"),
            ['5'] = Parse("4,7 0,7 0,4 3,4 4,3 4,1 3,0 1,0 0,1"),
            ['6'] = Parse("4,6 3,7 1,7 0,6 0,1 1,0 3,0 4,1 4,3 3,4 1,4 0,3"),
            ['7'] = Parse("0,7 4,7 1,0"),
            ['8'] = Parse("1,4 0,5 0,6 1,7 3,7 4,6 4,5 3,4 1,4 0,3 0,1 1,0 3,0 4,1 4,3 3,4"),
            ['9'] = Parse("0,1 1,0 3,0 4,1 4,6 3,7 1,7 0,6 0,4 1,3 4,3"),
            ['.'] = Parse("0,0 1,0 1,1 0,1 0,0"),
            [','] = Parse("1,1 1,0 0,-1"),
            [':'] = Parse("0,0 1,0 1,1 0,1 0,0;0,4 1,4 1,5 0,5 0,4"),
            ['-'] = Parse("0,3.5 4,3.5"),
            ['+'] = Parse("0,3.5 4,3.5;2,1.5 2,5.5"),
            ['±'] = Parse("0,4.5 4,4.5;2,2.5 2,6.5;0,0.5 4,0.5"),
            ['°'] = Parse("0,5.5 1.5,7 3,5.5 1.5,4 0,5.5"),
            ['Ø'] = Parse("1,0 3,0 4,1 4,6 3,7 1,7 0,6 0,1 1,0;0,0 4,7"),
            ['/'] = Parse("0,0 4,7"),
            ['('] = Parse("2,-1 0,2 0,5 2,8"),
            [')'] = Parse("0,-1 2,2 2,5 0,8"),
            ['='] = Parse("0,2.5 4,2.5;0,4.5 4,4.5"),
            ['%'] = Parse("0,0 4,7;0,6 1,6 1,7 0,7 0,6;3,0 4,0 4,1 3,1 3,0"),
            ['⌒'] = Parse("0,2 1,4 2,4.8 3,4 4,2"), // znak luka ⌒ ispred duljine luka (DIMARC)
            ['<'] = Parse("4,6 0,3.5 4,1"),
            ['>'] = Parse("0,6 4,3.5 0,1"),
            ['*'] = Parse("0,2 4,6;0,6 4,2;2,1.5 2,6.5"),
            ['\''] = Parse("1,7 1,5"),
            ['"'] = Parse("0,7 0,5;2,7 2,5"),
            ['_'] = Parse("0,-1 4,-1"),
            [' '] = new Glyph([], 3.0),
            ['A'] = Parse("0,0 0,5 2,7 4,5 4,0;0,3 4,3"),
            ['B'] = Parse("0,0 0,7 3,7 4,6 4,5 3,4 0,4;3,4 4,3 4,1 3,0 0,0"),
            ['C'] = Parse("4,6 3,7 1,7 0,6 0,1 1,0 3,0 4,1"),
            ['D'] = Parse("0,0 0,7 3,7 4,6 4,1 3,0 0,0"),
            ['E'] = Parse("4,7 0,7 0,0 4,0;0,4 3,4"),
            ['F'] = Parse("4,7 0,7 0,0;0,4 3,4"),
            ['G'] = Parse("4,6 3,7 1,7 0,6 0,1 1,0 3,0 4,1 4,3 2,3"),
            ['H'] = Parse("0,0 0,7;4,0 4,7;0,4 4,4"),
            ['I'] = Parse("1,0 3,0;1,7 3,7;2,0 2,7"),
            ['J'] = Parse("4,7 4,1 3,0 1,0 0,1"),
            ['K'] = Parse("0,0 0,7;4,7 0,3;1,4 4,0"),
            ['L'] = Parse("0,7 0,0 4,0"),
            ['M'] = Parse("0,0 0,7 2,4 4,7 4,0"),
            ['N'] = Parse("0,0 0,7 4,0 4,7"),
            ['O'] = Parse("1,0 3,0 4,1 4,6 3,7 1,7 0,6 0,1 1,0"),
            ['P'] = Parse("0,0 0,7 3,7 4,6 4,5 3,4 0,4"),
            ['Q'] = Parse("1,0 3,0 4,1 4,6 3,7 1,7 0,6 0,1 1,0;2,2 4,0"),
            ['R'] = Parse("0,0 0,7 3,7 4,6 4,5 3,4 0,4;2,4 4,0"),
            ['S'] = Parse("4,6 3,7 1,7 0,6 0,5 1,4 3,3 4,2 4,1 3,0 1,0 0,1"),
            ['T'] = Parse("0,7 4,7;2,7 2,0"),
            ['U'] = Parse("0,7 0,1 1,0 3,0 4,1 4,7"),
            ['V'] = Parse("0,7 2,0 4,7"),
            ['W'] = Parse("0,7 1,0 2,4 3,0 4,7"),
            ['X'] = Parse("0,0 4,7;0,7 4,0"),
            ['Y'] = Parse("0,7 2,4 4,7;2,4 2,0"),
            ['Z'] = Parse("0,7 4,7 0,0 4,0"),
        };
        return map;
    }

    private static Glyph Parse(string definition)
    {
        var strokes = new List<IReadOnlyList<(double X, double Y)>>();
        var maxX = 0.0;
        foreach (var strokeText in definition.Split(';'))
        {
            var points = new List<(double X, double Y)>();
            foreach (var pointText in strokeText.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = pointText.Split(',');
                var x = double.Parse(parts[0], CultureInfo.InvariantCulture);
                var y = double.Parse(parts[1], CultureInfo.InvariantCulture);
                points.Add((x, y));
                maxX = Math.Max(maxX, x);
            }

            strokes.Add(points);
        }

        return new Glyph(strokes, maxX + Spacing);
    }

    private sealed record Glyph(IReadOnlyList<IReadOnlyList<(double X, double Y)>> Strokes, double Advance);
}
