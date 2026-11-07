using Inostvor.Cad;
using SkiaSharp;

namespace Inostvor.App;

/// <summary>Obrisi znakova sistemskih fontova preko Skie: konture zatvorene, visina velikog slova = 1.</summary>
internal sealed class SkiaGlyphSource : ICadGlyphSource
{
    private const float ProbeSize = 100f;
    private readonly Dictionary<(string, char), CadGlyphOutline?> _cache = [];
    private readonly Dictionary<string, SKTypeface> _userFaces = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Mapa s korisnikovim fontovima (Favoriti/Stencil): <c>%AppData%\Inostvor\Fonts</c>; Inostvor je samo čita.</summary>
    public static string UserFontFolder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Inostvor", "Fonts");

    public SkiaGlyphSource()
    {
        try
        {
            if (Directory.Exists(UserFontFolder))
            {
                foreach (var file in Directory.EnumerateFiles(UserFontFolder).Where(f => f.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".otf", StringComparison.OrdinalIgnoreCase)))
                {
                    var face = SKTypeface.FromFile(file);
                    if (face is not null && !string.IsNullOrWhiteSpace(face.FamilyName))
                    {
                        _userFaces[face.FamilyName] = face;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nečitljiva mapa: koriste se samo sistemski fontovi.
        }

        Families = [.. SKFontManager.Default.FontFamilies.Concat(_userFaces.Keys).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
    }

    public IReadOnlyList<string> Families { get; }

    /// <summary>Obitelji učitane iz korisničke mape: ulaze među favorite.</summary>
    public IReadOnlyCollection<string> FolderFamilies => _userFaces.Keys;

    public CadGlyphOutline? GetOutline(string family, char ch)
    {
        if (_cache.TryGetValue((family, ch), out var cached))
        {
            return cached;
        }

        var outline = Build(family, ch);
        _cache[(family, ch)] = outline;
        return outline;
    }

    private CadGlyphOutline? Build(string family, char ch)
    {
        var isUser = _userFaces.TryGetValue(family, out var userFace);
        var typeface = isUser ? userFace : SKTypeface.FromFamilyName(family);
        try
        {
            return typeface is null ? null : BuildFrom(typeface, ch);
        }
        finally
        {
            if (!isUser)
            {
                typeface?.Dispose();
            }
        }
    }

    private static CadGlyphOutline? BuildFrom(SKTypeface typeface, char ch)
    {

        using var font = new SKFont(typeface, ProbeSize);
        var capHeight = CapHeight(font);
        if (!(capHeight > 0))
        {
            return null;
        }

        var advance = font.MeasureText(ch.ToString()) / capHeight;
        var contours = new List<IReadOnlyList<CadPoint>>();
        using var path = font.GetGlyphPath(font.GetGlyphs(ch.ToString())[0]);
        if (path is not null)
        {
            using var iterator = path.CreateRawIterator();
            var points = new SKPoint[4];
            var current = new List<CadPoint>();
            SKPathVerb verb;
            while ((verb = iterator.Next(points)) != SKPathVerb.Done)
            {
                switch (verb)
                {
                    case SKPathVerb.Move:
                        Flush(current, contours, closed: false);
                        current = [Pt(points[0], capHeight)];
                        break;
                    case SKPathVerb.Line:
                        current.Add(Pt(points[1], capHeight));
                        break;
                    case SKPathVerb.Quad:
                        for (var i = 1; i <= 8; i++)
                        {
                            var t = i / 8f;
                            var u = 1 - t;
                            current.Add(Pt(new SKPoint((u * u * points[0].X) + (2 * u * t * points[1].X) + (t * t * points[2].X), (u * u * points[0].Y) + (2 * u * t * points[1].Y) + (t * t * points[2].Y)), capHeight));
                        }

                        break;
                    case SKPathVerb.Conic:
                        current.Add(Pt(points[2], capHeight));
                        break;
                    case SKPathVerb.Cubic:
                        for (var i = 1; i <= 10; i++)
                        {
                            var t = i / 10f;
                            var u = 1 - t;
                            current.Add(Pt(new SKPoint(
                                (u * u * u * points[0].X) + (3 * u * u * t * points[1].X) + (3 * u * t * t * points[2].X) + (t * t * t * points[3].X),
                                (u * u * u * points[0].Y) + (3 * u * u * t * points[1].Y) + (3 * u * t * t * points[2].Y) + (t * t * t * points[3].Y)), capHeight));
                        }

                        break;
                    case SKPathVerb.Close:
                        Flush(current, contours, closed: true);
                        current = [];
                        break;
                }
            }

            Flush(current, contours, closed: false); // potez bez Close: otvorena kontura (jednolinijski font)
        }

        return new CadGlyphOutline(contours, advance);
    }

    private static float CapHeight(SKFont font)
    {
        using var h = font.GetGlyphPath(font.GetGlyphs("H")[0]);
        return h is null ? 0f : -h.TightBounds.Top;
    }

    // Skia: y raste prema dolje, pa se okreće.
    private static CadPoint Pt(SKPoint p, float cap) => new(p.X / cap, -p.Y / cap);

    private static void Flush(List<CadPoint> current, List<IReadOnlyList<CadPoint>> contours, bool closed)
    {
        if (current.Count < 2)
        {
            return;
        }

        if (closed && current[0] != current[^1])
        {
            current.Add(current[0]);
        }

        contours.Add(current);
    }

    private readonly Dictionary<string, bool> _singleLine = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Font crta slova jednom crtom: obrisi nekoliko probnih znakova nemaju zatvorene konture (Skia ne daje Close), pa su potezi otvoreni.
    /// Običan TrueType font uvijek zatvara konture, pa se ne prepoznaje.
    /// </summary>
    public bool IsSingleLine(string family)
    {
        if (_singleLine.TryGetValue(family, out var known))
        {
            return known;
        }

        var result = false;
        try
        {
            var isUser = _userFaces.TryGetValue(family, out var userFace);
            var typeface = isUser ? userFace : SKTypeface.FromFamilyName(family);
            try
            {
                result = typeface is not null && ProbeOpen(typeface);
            }
            finally
            {
                if (!isUser)
                {
                    typeface?.Dispose();
                }
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            result = false;
        }

        _singleLine[family] = result;
        return result;
    }

    private static bool ProbeOpen(SKTypeface typeface)
    {
        using var font = new SKFont(typeface, ProbeSize);
        var withContours = 0;
        foreach (var ch in "HEIlo")
        {
            var glyphs = font.GetGlyphs(ch.ToString());
            using var path = glyphs.Length == 0 ? null : font.GetGlyphPath(glyphs[0]);
            if (path is null || path.PointCount == 0)
            {
                continue;
            }

            using var iterator = path.CreateRawIterator();
            var points = new SKPoint[4];
            SKPathVerb verb;
            while ((verb = iterator.Next(points)) != SKPathVerb.Done)
            {
                if (verb == SKPathVerb.Close)
                {
                    return false; // zatvorena kontura: obris slova, ne potez
                }
            }

            withContours++;
        }

        return withContours >= 3;
    }
}
