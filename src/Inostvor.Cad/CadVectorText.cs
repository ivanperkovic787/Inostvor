namespace Inostvor.Cad;

/// <summary>Položaj teksta u odnosu na krivulju (Vectric: Above / On / Below Curve).</summary>
public enum CadTextPlacement
{
    Above,
    On,
    Below,
}

/// <summary>Poravnanje teksta (Left / Middle / Right).</summary>
public enum CadTextAlignment
{
    Left,
    Middle,
    Right,
}

/// <summary>Zajedničke postavke Vector Texta: obitelj fonta, visina velikog slova i razmak znakova (1 = prirodni, 0.5–4).</summary>
public sealed record CadVectorTextStyle(string Family, double Height, double SpacingFactor = 1.0, double WidthFactor = 1.0)
{
    public bool IsValid => !string.IsNullOrWhiteSpace(Family) && Height > 0 && double.IsFinite(Height)
        && SpacingFactor > 0 && double.IsFinite(SpacingFactor) && WidthFactor > 0 && double.IsFinite(WidthFactor);
}

/// <summary>Rezultat izgradnje teksta: zatvorene konture (svaka počinje i završava istom točkom) ili razlog neuspjeha.</summary>
public sealed record CadVectorTextResult(bool Success, string? Failure, IReadOnlyList<IReadOnlyList<CadPoint>> Contours)
{
    public static CadVectorTextResult Fail(string reason) => new(false, reason, []);
}

/// <summary>
/// VECTOR TEXT (po uzoru na Vectric „Text to Vectors”): tekst se odmah pretvara u zatvorene konture spremne za rezanje, bez entiteta TEXT.
/// Tri rasporeda: ravna linija, tekst u okviru (Bounding Box) i tekst na krivulji. Koristi isti izvor obrisa kao kote
/// (<see cref="ICadGlyphSource"/>), pa nema sudara između kota i teksta: oboje daju obične konture koje se uređuju kao PLINE.
/// </summary>
public static class CadVectorText
{
    /// <summary>Razmak redaka u visinama velikog slova (od bazne linije do bazne linije); prvi redak je na baznoj liniji, sljedeći su ispod njega.</summary>
    public const double LineSpacingFactor = 1.5;

    /// <summary>
    /// Ravna linija ili blok redaka (razdvojeni znakom novog retka): <paramref name="anchor"/> je ishodište poravnanja na baznoj liniji PRVOG retka;
    /// svaki redak se poravnava zasebno prema njemu (lijevo, sredina, desno); rotacija u stupnjevima oko ishodišta.
    /// </summary>
    public static CadVectorTextResult Straight(
        ICadGlyphSource source, string text, CadVectorTextStyle style, CadPoint anchor, CadTextAlignment alignment, double rotationDegrees)
    {
        if (!CheckLines(source, text, style, out var lines, out var failure))
        {
            return CadVectorTextResult.Fail(failure!);
        }

        var a = rotationDegrees * Math.PI / 180.0;
        var cos = Math.Cos(a);
        var sin = Math.Sin(a);
        var contours = new List<IReadOnlyList<CadPoint>>();
        for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            var glyphs = lines[lineIndex];
            var total = TotalAdvance(glyphs, style);
            var shift = alignment switch
            {
                CadTextAlignment.Left => 0.0,
                CadTextAlignment.Middle => -total / 2.0,
                _ => -total,
            };
            var lineY = -lineIndex * style.Height * LineSpacingFactor;
            var cursor = 0.0;
            foreach (var glyph in glyphs)
            {
                foreach (var contour in glyph.Contours)
                {
                    contours.Add([.. contour.Select(p =>
                    {
                        var lx = shift + cursor + (p.X * style.Height * style.WidthFactor);
                        var ly = lineY + (p.Y * style.Height);
                        return new CadPoint(anchor.X + (lx * cos) - (ly * sin), anchor.Y + (lx * sin) + (ly * cos));
                    })]);
                }

                cursor += Advance(glyph, style);
            }
        }

        return new CadVectorTextResult(true, null, contours);
    }

    /// <summary>
    /// Tekst u okviru širine × visine s donjim lijevim kutom u <paramref name="corner"/>. <paramref name="stretch"/> = rastegni neovisno po X i Y
    /// (okvir se ispuni), inače uniformno (stane u okvir, poravnano po <paramref name="alignment"/>). Visina okvira odgovara visini velikog slova.
    /// </summary>
    public static CadVectorTextResult InBox(
        ICadGlyphSource source, string text, CadVectorTextStyle style, CadPoint corner, double width, double height, CadTextAlignment alignment, bool stretch,
        CadBoxMargin margin = CadBoxMargin.None)
    {
        if (!(width > 0) || !(height > 0) || !double.IsFinite(width) || !double.IsFinite(height))
        {
            return CadVectorTextResult.Fail("Okvir mora imati pozitivnu širinu i visinu.");
        }

        // Margina (kao u Vectricu): tekst se smješta u središnji dio okvira — Normal 80%, Wide 60% širine i visine.
        var fill = margin switch
        {
            CadBoxMargin.Normal => 0.8,
            CadBoxMargin.Wide => 0.6,
            _ => 1.0,
        };
        corner = new CadPoint(corner.X + (width * (1.0 - fill) / 2.0), corner.Y + (height * (1.0 - fill) / 2.0));
        width *= fill;
        height *= fill;

        var unit = style with { Height = 1.0 };
        var natural = Straight(source, text, unit, default, CadTextAlignment.Left, 0);
        if (!natural.Success)
        {
            return natural;
        }

        if (natural.Contours.Count == 0)
        {
            return CadVectorTextResult.Fail("Tekst nema vidljivih znakova.");
        }

        var minX = natural.Contours.Min(c => c.Min(p => p.X));
        var maxX = natural.Contours.Max(c => c.Max(p => p.X));
        var naturalWidth = maxX - minX;
        if (!(naturalWidth > 1e-12))
        {
            return CadVectorTextResult.Fail("Tekst nema vidljivih znakova.");
        }

        // Blok od n redaka proteže se od baze zadnjeg retka (y = -(n-1)·razmak) do vrha prvog (y = 1); jedan redak je 0..1 kao i prije.
        var lineCount = Math.Max(1, text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n').Length);
        var blockDrop = (lineCount - 1) * LineSpacingFactor;
        var sx = width / naturalWidth;
        var sy = height / (1.0 + blockDrop);
        if (!stretch)
        {
            sx = sy = Math.Min(sx, sy);
        }

        var used = naturalWidth * sx;
        var offsetX = alignment switch
        {
            CadTextAlignment.Left => 0.0,
            CadTextAlignment.Middle => (width - used) / 2.0,
            _ => width - used,
        };
        var contours = natural.Contours
            .Select(c => (IReadOnlyList<CadPoint>)[.. c.Select(p => new CadPoint(corner.X + offsetX + ((p.X - minX) * sx), corner.Y + ((p.Y + blockDrop) * sy)))])
            .ToList();
        return new CadVectorTextResult(true, null, contours);
    }

    /// <summary>
    /// Tekst na krivulji. <paramref name="offset"/> je razmak od krivulje (Above/Below), <paramref name="otherSide"/> stavlja tekst s druge strane
    /// (obrnut smjer prolaza), <paramref name="alignToCurve"/> okreće znakove prema tangenti (inače ostaju uspravni). Tekst dulji od krivulje se odbija.
    /// </summary>
    public static CadVectorTextResult OnCurve(
        ICadGlyphSource source, string text, CadVectorTextStyle style, CadCurvePath path, CadTextPlacement placement, CadTextAlignment alignment,
        double offset, bool otherSide, bool alignToCurve)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!Check(source, text, style, out var glyphs, out var failure))
        {
            return CadVectorTextResult.Fail(failure!);
        }

        var total = TotalAdvance(glyphs, style);
        if (total > path.Length + (1e-9 * Math.Max(1.0, path.Length)))
        {
            return CadVectorTextResult.Fail(
                string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Tekst ({total:0.###}) je dulji od krivulje ({path.Length:0.###})."));
        }

        var start = alignment switch
        {
            CadTextAlignment.Left => 0.0,
            CadTextAlignment.Middle => (path.Length - total) / 2.0,
            _ => path.Length - total,
        };
        var baseline = placement switch
        {
            CadTextPlacement.Above => offset,
            CadTextPlacement.On => -style.Height / 2.0,
            _ => -style.Height - offset,
        };

        var contours = new List<IReadOnlyList<CadPoint>>();
        var cursor = 0.0;
        foreach (var glyph in glyphs)
        {
            var advance = Advance(glyph, style);
            var centre = start + cursor + (advance / 2.0);
            var sample = path.At(otherSide ? path.Length - centre : centre);
            var theta = sample.TangentRadians + (otherSide ? Math.PI : 0.0);
            var rotation = alignToCurve ? theta : 0.0;
            var cos = Math.Cos(rotation);
            var sin = Math.Sin(rotation);
            var nx = -Math.Sin(theta);
            var ny = Math.Cos(theta);
            var originX = sample.Point.X + (nx * baseline);
            var originY = sample.Point.Y + (ny * baseline);
            foreach (var contour in glyph.Contours)
            {
                contours.Add([.. contour.Select(p =>
                {
                    var lx = ((p.X * style.Height * style.WidthFactor) - (advance / 2.0 / style.SpacingFactor));
                    var ly = p.Y * style.Height;
                    return new CadPoint(originX + (lx * cos) - (ly * sin), originY + (lx * sin) + (ly * cos));
                })]);
            }

            cursor += advance;
        }

        return new CadVectorTextResult(true, null, contours);
    }

    /// <summary>Jedan redak (za tekst na krivulji): više redaka se odbija.</summary>
    private static bool Check(ICadGlyphSource source, string text, CadVectorTextStyle style, out List<CadGlyphOutline> glyphs, out string? failure)
    {
        glyphs = [];
        if (!CheckLines(source, text, style, out var lines, out failure))
        {
            return false;
        }

        if (lines.Count > 1)
        {
            failure = "Tekst na krivulji podržava samo jedan redak.";
            return false;
        }

        glyphs = lines[0];
        return true;
    }

    private static bool CheckLines(ICadGlyphSource source, string text, CadVectorTextStyle style, out List<List<CadGlyphOutline>> lines, out string? failure)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(style);
        lines = [];
        failure = null;
        if (!style.IsValid)
        {
            failure = "Neispravan font, visina ili razmak teksta.";
            return false;
        }

        if (text.Length == 0)
        {
            failure = "Tekst je prazan.";
            return false;
        }

        foreach (var line in text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n'))
        {
            var glyphs = new List<CadGlyphOutline>(line.Length);
            foreach (var ch in line)
            {
                var glyph = source.GetOutline(style.Family, ch);

                // Razmak i tabulator nemaju konture; ako ih izvor ne zna, zamjenjuju se praznim znakom razumne širine (u visinama velikog slova).
                if (glyph is null && char.IsWhiteSpace(ch))
                {
                    glyph = new CadGlyphOutline([], ch == '\t' ? 1.2 : 0.3);
                }

                if (glyph is null)
                {
                    failure = "Font '" + style.Family + "' nema znak '" + ch + "'.";
                    return false;
                }

                glyphs.Add(glyph);
            }

            lines.Add(glyphs);
        }

        return true;
    }

    private static double Advance(CadGlyphOutline glyph, CadVectorTextStyle style) => glyph.Advance * style.Height * style.WidthFactor * style.SpacingFactor;

    private static double TotalAdvance(List<CadGlyphOutline> glyphs, CadVectorTextStyle style) => glyphs.Sum(g => Advance(g, style));
}
