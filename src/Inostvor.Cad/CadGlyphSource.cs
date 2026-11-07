namespace Inostvor.Cad;

/// <summary>
/// Obris jednog znaka sistemskog (TrueType) fonta. Jedinice su em-ovi skalirani tako da je visina velikog slova 1,
/// ishodište je na početku znaka na baznoj liniji. Konture su zatvorene (prva točka ponovljena na kraju).
/// </summary>
public sealed record CadGlyphOutline(IReadOnlyList<IReadOnlyList<CadPoint>> Contours, double Advance);

/// <summary>Izvor obrisa znakova sistemskih fontova (implementira ga sloj koji poznaje grafičku biblioteku).</summary>
public interface ICadGlyphSource
{
    /// <summary>Obris znaka ili <c>null</c> kad font ili znak nisu dostupni.</summary>
    CadGlyphOutline? GetOutline(string family, char ch);

    /// <summary>Nazivi dostupnih obitelji fontova (za popis u dijalogu).</summary>
    IReadOnlyList<string> Families { get; }

    /// <summary>
    /// Font crta slova jednom crtom (konture su otvoreni potezi, ne zatvoreni obrisi): koristi se za rezanje tankih slova po sredini linije.
    /// Zadano <c>false</c>.
    /// </summary>
    bool IsSingleLine(string family) => false;
}

/// <summary>Zajednički izvor obrisa; postavlja ga aplikacija pri pokretanju. Bez njega se uvijek koristi ugrađeni jednolinijski font.</summary>
public static class CadGlyphs
{
    /// <summary>Trenutni izvor (može biti <c>null</c>).</summary>
    public static ICadGlyphSource? Source { get; set; }

    internal static bool TryLayout(string text, string? family, double height, CadPoint center, double angleRadians, double slant, double widthFactor, out List<IReadOnlyList<CadPoint>> result, out double width)
    {
        result = [];
        width = 0;
        if (string.IsNullOrWhiteSpace(family) || Source is not { } source || text.Length == 0)
        {
            return false;
        }

        var glyphs = new List<(CadGlyphOutline Glyph, double Offset)>();
        var cursor = 0.0;
        foreach (var ch in text)
        {
            var g = source.GetOutline(family, ch);
            if (g is null)
            {
                return false;
            }

            glyphs.Add((g, cursor));
            cursor += g.Advance;
        }

        width = cursor * height * widthFactor;
        var cos = Math.Cos(angleRadians);
        var sin = Math.Sin(angleRadians);
        foreach (var (glyph, offset) in glyphs)
        {
            foreach (var contour in glyph.Contours)
            {
                var points = new List<CadPoint>(contour.Count);
                foreach (var p in contour)
                {
                    var lx = ((offset + p.X + (slant * p.Y)) * height * widthFactor) - (width / 2.0);
                    var ly = (p.Y * height) - (height / 2.0);
                    points.Add(new CadPoint(center.X + (lx * cos) - (ly * sin), center.Y + (lx * sin) + (ly * cos)));
                }

                result.Add(points);
            }
        }

        return true;
    }

    internal static bool TryWidth(string text, string? family, double height, double widthFactor, out double width)
        => TryLayout(text, family, height, default, 0, 0, widthFactor, out _, out width);
}
