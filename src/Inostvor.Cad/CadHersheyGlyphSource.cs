using System.Globalization;

namespace Inostvor.Cad;

/// <summary>
/// Ugrađeni jednolinijski (Hershey) fontovi za Vector Text: svako slovo je jedna crta (otvoreni potezi), za rezanje tankih slova po sredini linije.
/// Uz sistemske fontove iz <c>inner</c> nudi šest stilova (Simplex, Complex, Italic, Times, Script, Gothic). Hrvatski dijakritici (č ć š ž đ i velika slova)
/// slažu se iz osnovnog slova i vlastitog znaka, jer Hershey skup nema takva slova. Podaci: <see cref="CadHersheyData"/>.
/// </summary>
public sealed class CadHersheyGlyphSource(ICadGlyphSource? inner) : ICadGlyphSource
{
    private static readonly Dictionary<string, HersheyFont> Parsed = Load();

    private enum Mark
    {
        Caron,
        Acute,
        Stroke,
    }

    /// <summary>Nazivi ugrađenih jednolinijskih fontova.</summary>
    public static IReadOnlyList<string> FontNames { get; } = [.. CadHersheyData.Fonts.Select(f => f.Name)];

    public IReadOnlyList<string> Families { get; } = [.. inner?.Families ?? [], .. FontNames];

    public bool IsSingleLine(string family) => Parsed.ContainsKey(family) || (inner?.IsSingleLine(family) ?? false);

    public CadGlyphOutline? GetOutline(string family, char ch)
        => Parsed.TryGetValue(family, out var font) ? font.Outline(ch) : inner?.GetOutline(family, ch);

    private static Dictionary<string, HersheyFont> Load()
    {
        var fonts = new Dictionary<string, HersheyFont>(StringComparer.Ordinal);
        foreach (var data in CadHersheyData.Fonts)
        {
            var glyphs = new Dictionary<char, HersheyGlyph>();
            foreach (var row in data.Glyphs)
            {
                var parts = row.Split('|', 4);
                var strokes = new List<List<CadPoint>>();
                foreach (var stroke in parts[3].Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    var points = new List<CadPoint>();
                    foreach (var pair in stroke.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var xy = pair.Split(',');
                        points.Add(new CadPoint(Number(xy[0]), Number(xy[1])));
                    }

                    if (points.Count >= 2)
                    {
                        strokes.Add(points);
                    }
                }

                glyphs[(char)int.Parse(parts[0], CultureInfo.InvariantCulture)] = new HersheyGlyph(Number(parts[1]), Number(parts[2]), strokes);
            }

            fonts[data.Name] = new HersheyFont(data.Cap, data.Base, glyphs);
        }

        return fonts;
    }

    private static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);

    private sealed record HersheyGlyph(double Left, double Right, List<List<CadPoint>> Strokes);

    private sealed class HersheyFont(int cap, int baseLine, Dictionary<char, HersheyGlyph> glyphs)
    {
        // Slova s kvačicama: osnovno slovo i znak.
        private static readonly Dictionary<char, (char Base, Mark Mark)> Accented = new()
        {
            ['č'] = ('c', Mark.Caron),
            ['Č'] = ('C', Mark.Caron),
            ['ć'] = ('c', Mark.Acute),
            ['Ć'] = ('C', Mark.Acute),
            ['š'] = ('s', Mark.Caron),
            ['Š'] = ('S', Mark.Caron),
            ['ž'] = ('z', Mark.Caron),
            ['Ž'] = ('Z', Mark.Caron),
            ['đ'] = ('d', Mark.Stroke),
            ['Đ'] = ('D', Mark.Stroke),
        };

        private double Scale => 1.0 / (cap + baseLine);

        public CadGlyphOutline? Outline(char ch)
        {
            if (glyphs.TryGetValue(ch, out var glyph))
            {
                return Build(glyph);
            }

            if (Accented.TryGetValue(ch, out var accent) && glyphs.TryGetValue(accent.Base, out var baseGlyph))
            {
                var outline = Build(baseGlyph);
                return new CadGlyphOutline([.. outline.Contours, .. MarkStrokes(outline, accent.Mark, char.IsUpper(ch))], outline.Advance);
            }

            return null;
        }

        private CadGlyphOutline Build(HersheyGlyph glyph)
        {
            var contours = new List<IReadOnlyList<CadPoint>>(glyph.Strokes.Count);
            foreach (var stroke in glyph.Strokes)
            {
                contours.Add([.. stroke.Select(p => new CadPoint((p.X - glyph.Left) * Scale, (baseLine - p.Y) * Scale))]);
            }

            return new CadGlyphOutline(contours, (glyph.Right - glyph.Left) * Scale);
        }

        private static List<IReadOnlyList<CadPoint>> MarkStrokes(CadGlyphOutline outline, Mark mark, bool upper)
        {
            var top = outline.Contours.SelectMany(c => c).Select(p => p.Y).DefaultIfEmpty(0).Max();
            var cx = outline.Advance / 2.0;
            const double Width = 0.24;
            const double Height = 0.14;
            switch (mark)
            {
                case Mark.Caron:
                {
                    var y0 = top + 0.08;
                    return [[new CadPoint(cx - (Width / 2), y0 + Height), new CadPoint(cx, y0), new CadPoint(cx + (Width / 2), y0 + Height)]];
                }

                case Mark.Acute:
                {
                    var y0 = top + 0.08;
                    return [[new CadPoint(cx - 0.06, y0), new CadPoint(cx + 0.08, y0 + Height)]];
                }

                default:
                {
                    // Prekriženo slovo: vodoravna crtica kroz gornji dio (uspravno slovo D) odnosno kroz nastavak slova d.
                    var y = upper ? top * 0.5 : top * 0.72;
                    var x0 = upper ? 0.0 : outline.Advance * 0.3;
                    var x1 = upper ? outline.Advance * 0.55 : outline.Advance;
                    return [[new CadPoint(x0, y), new CadPoint(x1, y)]];
                }
            }
        }
    }
}
