namespace Inostvor.Cad;

/// <summary>
/// Vrste šrafura. Sve su vlastita matematička geometrija (obitelji paralelnih linija, cigla, saće, točkice), bez ikakvih tuđih datoteka uzoraka
/// (npr. acad.pat), pa nema licencnih ograničenja. Nazivi su opisni; ne tvrde sukladnost s oznakama pojedine norme. Svaka vrsta crta se u
/// zakrenutom okviru (kut šrafure) s razmakom koji zada korisnik; sve linije su rezane na područje (pravilo parno-neparno).
/// </summary>
public static class CadHatchPatterns
{
    private const int MaxPieces = 40000;

    /// <summary>Nazivi vrsta po indeksu (indeks se sprema u <see cref="CadHatchSettings.Pattern"/>).</summary>
    public static IReadOnlyList<string> Names { get; } =
    [
        "Paralelne linije",
        "Križna šrafura",
        "Dvostruke linije",
        "Gusto-rijetko",
        "Tri smjera",
        "Cigla",
        "Saće",
        "Točkice",
    ];

    /// <summary>Kratak opis uz sličicu (npr. za što se obično koristi).</summary>
    public static IReadOnlyList<string> Hints { get; } =
    [
        "Presjek, opći materijal",
        "Presjek, mreža",
        "Parovi linija, metal",
        "Dvije guste, jedna praznina",
        "Trokutasta mreža, izolacija",
        "Zidanje opekom",
        "Šesterokutna mreža, ispuna",
        "Pijesak, beton, zemlja",
    ];

    /// <summary>Linije vrste <paramref name="pattern"/> unutar područja (prvi prsten vanjski, ostali rupe); svaka kao potez od dvije točke.</summary>
    public static IReadOnlyList<IReadOnlyList<CadPoint>> Generate(IReadOnlyList<IReadOnlyList<CadPoint>> rings, int pattern, double angleDegrees, double spacing)
    {
        ArgumentNullException.ThrowIfNull(rings);
        var result = new List<IReadOnlyList<CadPoint>>();
        if (rings.Count == 0 || !(spacing > 0) || !double.IsFinite(spacing) || !double.IsFinite(angleDegrees))
        {
            return result;
        }

        switch (pattern)
        {
            case 1:
                result.AddRange(CadHatchFill.Lines(rings, angleDegrees, spacing));
                result.AddRange(CadHatchFill.Lines(rings, angleDegrees + 90.0, spacing));
                break;
            case 2:
                result.AddRange(CadHatchFill.Lines(rings, angleDegrees, spacing, 2.0, 0.0));
                result.AddRange(CadHatchFill.Lines(rings, angleDegrees, spacing, 2.0, 0.35));
                break;
            case 3:
                result.AddRange(CadHatchFill.Lines(rings, angleDegrees, spacing, 3.0, 0.0));
                result.AddRange(CadHatchFill.Lines(rings, angleDegrees, spacing, 3.0, 1.0));
                break;
            case 4:
                result.AddRange(CadHatchFill.Lines(rings, angleDegrees, spacing));
                result.AddRange(CadHatchFill.Lines(rings, angleDegrees + 60.0, spacing));
                result.AddRange(CadHatchFill.Lines(rings, angleDegrees + 120.0, spacing));
                break;
            case 5:
                Brick(rings, angleDegrees, spacing, result);
                break;
            case 6:
                Honeycomb(rings, angleDegrees, spacing, result);
                break;
            case 7:
                Dots(rings, angleDegrees, spacing, result);
                break;
            default:
                result.AddRange(CadHatchFill.Lines(rings, angleDegrees, spacing));
                break;
        }

        return result;
    }

    // ---- okvir: prstenovi zakrenuti za -kut, rezultat se vraća za +kut

    private static List<CadPoint[]> Rotate(IReadOnlyList<IReadOnlyList<CadPoint>> rings, double angleDegrees)
    {
        var a = -angleDegrees * Math.PI / 180.0;
        var cos = Math.Cos(a);
        var sin = Math.Sin(a);
        return [.. rings.Select(r => r.Select(p => new CadPoint((p.X * cos) - (p.Y * sin), (p.X * sin) + (p.Y * cos))).ToArray())];
    }

    private static CadPoint Back(CadPoint p, double angleDegrees)
    {
        var a = angleDegrees * Math.PI / 180.0;
        return new CadPoint((p.X * Math.Cos(a)) - (p.Y * Math.Sin(a)), (p.X * Math.Sin(a)) + (p.Y * Math.Cos(a)));
    }

    private static bool Inside(List<CadPoint[]> rings, double x, double y)
    {
        var inside = false;
        foreach (var ring in rings)
        {
            if (CadHatchFill.Contains(ring, new CadPoint(x, y)))
            {
                inside = !inside;
            }
        }

        return inside;
    }

    /// <summary>Dio dužine unutar područja (parno-neparno): dužina se siječe sa svim bridovima, a unutarnji odsječci ulaze u rezultat.</summary>
    private static void Clip(List<CadPoint[]> rings, CadPoint a, CadPoint b, double angleDegrees, List<IReadOnlyList<CadPoint>> output)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var ts = new List<double> { 0.0, 1.0 };
        foreach (var ring in rings)
        {
            for (var i = 0; i < ring.Length; i++)
            {
                var p = ring[i];
                var q = ring[(i + 1) % ring.Length];
                var ex = q.X - p.X;
                var ey = q.Y - p.Y;
                var den = (dx * ey) - (dy * ex);
                if (Math.Abs(den) < 1e-14)
                {
                    continue;
                }

                var qx = p.X - a.X;
                var qy = p.Y - a.Y;
                var t = ((qx * ey) - (qy * ex)) / den;
                var u = ((qx * dy) - (qy * dx)) / den;
                if (t > 0 && t < 1 && u >= 0 && u <= 1)
                {
                    ts.Add(t);
                }
            }
        }

        ts.Sort();
        for (var i = 1; i < ts.Count; i++)
        {
            if (ts[i] - ts[i - 1] < 1e-9)
            {
                continue;
            }

            var mid = (ts[i] + ts[i - 1]) / 2.0;
            if (!Inside(rings, a.X + (mid * dx), a.Y + (mid * dy)))
            {
                continue;
            }

            output.Add([
                Back(new CadPoint(a.X + (ts[i - 1] * dx), a.Y + (ts[i - 1] * dy)), angleDegrees),
                Back(new CadPoint(a.X + (ts[i] * dx), a.Y + (ts[i] * dy)), angleDegrees),
            ]);
        }
    }

    private static (double MinX, double MinY, double MaxX, double MaxY) Extent(List<CadPoint[]> rings)
    {
        var all = rings.SelectMany(r => r).ToList();
        return (all.Min(p => p.X), all.Min(p => p.Y), all.Max(p => p.X), all.Max(p => p.Y));
    }

    // ---- vrste

    private static void Brick(IReadOnlyList<IReadOnlyList<CadPoint>> source, double angle, double s, List<IReadOnlyList<CadPoint>> output)
    {
        // Redovi: vodoravne linije svakih s; sljedeće spojnice svakih 2s, svaki drugi red pomaknut za s.
        output.AddRange(CadHatchFill.Lines(source, angle, s));
        var rings = Rotate(source, angle);
        var (minX, minY, maxX, maxY) = Extent(rings);
        var rows = (int)Math.Ceiling((maxY - minY) / s) + 1;
        var perRow = (int)Math.Ceiling((maxX - minX) / (2 * s)) + 2;
        if ((long)rows * perRow > MaxPieces)
        {
            return;
        }

        for (var k = 0; k < rows; k++)
        {
            var y0 = minY + (s / 2.0) + (k * s);
            var shift = (k % 2) * s;
            for (var m = -1; m < perRow; m++)
            {
                var x = minX + shift + (m * 2 * s);
                Clip(rings, new CadPoint(x, y0), new CadPoint(x, y0 + s), angle, output);
            }
        }
    }

    private static void Honeycomb(IReadOnlyList<IReadOnlyList<CadPoint>> source, double angle, double s, List<IReadOnlyList<CadPoint>> output)
    {
        // Šesterokut sa stranicom s (šiljak gore); svaki šesterokut crta 3 brida pa je svaki brid mreže nacrtan jednom.
        var rings = Rotate(source, angle);
        var (minX, minY, maxX, maxY) = Extent(rings);
        var w = Math.Sqrt(3.0) * s;
        var cols = (int)Math.Ceiling((maxX - minX) / w) + 3;
        var rowCount = (int)Math.Ceiling((maxY - minY) / (1.5 * s)) + 3;
        if ((long)cols * rowCount * 3 > MaxPieces)
        {
            return;
        }

        var h = s / 2.0;
        var hw = w / 2.0;
        for (var r = -1; r < rowCount; r++)
        {
            var cy = minY + (r * 1.5 * s);
            var offset = (r & 1) == 0 ? 0.0 : hw;
            for (var c = -1; c < cols; c++)
            {
                var cx = minX + offset + (c * w);
                var top = new CadPoint(cx, cy + s);
                var upperRight = new CadPoint(cx + hw, cy + h);
                var lowerRight = new CadPoint(cx + hw, cy - h);
                var bottom = new CadPoint(cx, cy - s);
                Clip(rings, upperRight, top, angle, output);
                Clip(rings, upperRight, lowerRight, angle, output);
                Clip(rings, lowerRight, bottom, angle, output);
            }
        }
    }

    private static void Dots(IReadOnlyList<IReadOnlyList<CadPoint>> source, double angle, double s, List<IReadOnlyList<CadPoint>> output)
    {
        // Kratke crtice na pseudoslučajnim, ali ponovljivim mjestima (isti ulaz daje istu šrafuru); dužina crtice je 0,25 razmaka.
        var rings = Rotate(source, angle);
        var (minX, minY, maxX, maxY) = Extent(rings);
        var nx = (int)Math.Ceiling((maxX - minX) / s) + 1;
        var ny = (int)Math.Ceiling((maxY - minY) / s) + 1;
        if ((long)nx * ny > MaxPieces)
        {
            return;
        }

        var len = s * 0.25;
        for (var j = 0; j < ny; j++)
        {
            for (var i = 0; i < nx; i++)
            {
                var h = unchecked((uint)((i * 73856093) ^ (j * 19349663)));
                h = unchecked((h ^ (h >> 13)) * 0x5bd1e995u);
                h ^= h >> 15;
                var fx = (h & 0xFF) / 255.0;
                var fy = ((h >> 8) & 0xFF) / 255.0;
                var fa = ((h >> 16) & 0xFF) / 255.0 * Math.PI;
                var x = minX + ((i + (0.1 + (0.8 * fx))) * s);
                var y = minY + ((j + (0.1 + (0.8 * fy))) * s);
                var x2 = x + (len * Math.Cos(fa));
                var y2 = y + (len * Math.Sin(fa));
                if (Inside(rings, x, y) && Inside(rings, x2, y2))
                {
                    output.Add([Back(new CadPoint(x, y), angle), Back(new CadPoint(x2, y2), angle)]);
                }
            }
        }
    }
}
