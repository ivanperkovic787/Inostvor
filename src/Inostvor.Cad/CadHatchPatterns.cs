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
        "Kružići",
        "Valovi",
        "Cik-cak",
        "Romb",
        "Riblja kost",
        "Ljuske",
        "Plusići",
        "Beton",
        "Zemlja",
        "Izolacija",
        "Trava",
        "Šahovnica",
        "Zvjezdice",
        "Križići",
        "Isprekidane",
        "Točke (mreža)",
        "Gradijent",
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
        "Šljunak, ukras",
        "Voda, tekućina",
        "Oštri valovi, izolacija",
        "Dijamantna mreža, rešetka",
        "Parket, tkanje",
        "Krljušt, crijep",
        "Mreža križića, ukras",
        "Beton (zrnca i trokuti)",
        "Zemlja, nasip",
        "Toplinska izolacija",
        "Trava, zelenilo",
        "Pločice, šahovsko polje",
        "Zvjezdasti ukras",
        "Kosi križići",
        "Crtkane linije",
        "Pravilna mreža točaka",
        "Linije koje se gase: gusto prema rijetko (kut = smjer)",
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
            case 11:
                result.AddRange(CadHatchFill.Lines(rings, angleDegrees + 45.0, spacing));
                result.AddRange(CadHatchFill.Lines(rings, angleDegrees - 45.0, spacing));
                break;
            case 16:
                result.AddRange(CadHatchFill.Lines(rings, angleDegrees, spacing));
                Cells(rings, angleDegrees, spacing, spacing, false, 1, result, (x, y, _, j, emit) =>
                {
                    var tx = x + (spacing * ((j & 1) == 0 ? 0.3 : 0.7));
                    emit(tx, y + (spacing * 0.2), tx, y + (spacing * 0.6));
                });
                break;
            case 24:
                Gradient(rings, angleDegrees, spacing, result);
                break;
            case >= 8 and <= 23:
                Shapes(rings, pattern, angleDegrees, spacing, result);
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

    /// <summary>
    /// Mreža ćelija w×h u zakrenutom okviru (svaki drugi red pomaknut za pola širine kad je <paramref name="stagger"/>); <paramref name="cell"/> crta
    /// dužine ćelije pozivom <c>emit</c>, a one se režu na područje. <paramref name="segmentsPerCell"/> čuva ograničenje ukupnog broja dijelova.
    /// </summary>
    private static void Cells(
        IReadOnlyList<IReadOnlyList<CadPoint>> source,
        double angle,
        double w,
        double h,
        bool stagger,
        int segmentsPerCell,
        List<IReadOnlyList<CadPoint>> output,
        Action<double, double, int, int, Action<double, double, double, double>> cell)
    {
        var rings = Rotate(source, angle);
        var (minX, minY, maxX, maxY) = Extent(rings);
        var cols = (int)Math.Ceiling((maxX - minX) / w) + 3;
        var rows = (int)Math.Ceiling((maxY - minY) / h) + 3;
        if ((long)cols * rows * segmentsPerCell > MaxPieces)
        {
            return;
        }

        void Emit(double x1, double y1, double x2, double y2) => Clip(rings, new CadPoint(x1, y1), new CadPoint(x2, y2), angle, output);

        for (var j = -1; j < rows - 1; j++)
        {
            var shift = stagger && (j & 1) != 0 ? w / 2.0 : 0.0;
            for (var i = -1; i < cols - 1; i++)
            {
                cell(minX + (i * w) + shift, minY + (j * h), i, j, Emit);
            }
        }
    }

    private static void Circle(Action<double, double, double, double> emit, double cx, double cy, double r, int steps, double from = 0.0, double to = 2.0 * Math.PI)
    {
        for (var k = 0; k < steps; k++)
        {
            var a1 = from + ((to - from) * k / steps);
            var a2 = from + ((to - from) * (k + 1) / steps);
            emit(cx + (r * Math.Cos(a1)), cy + (r * Math.Sin(a1)), cx + (r * Math.Cos(a2)), cy + (r * Math.Sin(a2)));
        }
    }

    private static uint Hash(int i, int j)
    {
        var h = unchecked((uint)((i * 73856093) ^ (j * 19349663)));
        h = unchecked((h ^ (h >> 13)) * 0x5bd1e995u);
        return h ^ (h >> 15);
    }

    private static void Shapes(IReadOnlyList<IReadOnlyList<CadPoint>> source, int pattern, double angle, double s, List<IReadOnlyList<CadPoint>> output)
    {
        switch (pattern)
        {
            case 8: // kružići
                Cells(source, angle, s, s, false, 12, output, (x, y, _, _, emit) => Circle(emit, x + (s / 2), y + (s / 2), s * 0.3, 12));
                break;
            case 9: // valovi
                Cells(source, angle, 2 * s, s, false, 8, output, (x, y, _, _, emit) =>
                {
                    for (var k = 0; k < 8; k++)
                    {
                        var x1 = x + (k * s / 4.0);
                        var x2 = x + ((k + 1) * s / 4.0);
                        emit(x1, y + (0.25 * s * Math.Sin(2 * Math.PI * k / 8.0)), x2, y + (0.25 * s * Math.Sin(2 * Math.PI * (k + 1) / 8.0)));
                    }
                });
                break;
            case 10: // cik-cak
                Cells(source, angle, s, s, false, 2, output, (x, y, _, _, emit) =>
                {
                    emit(x, y, x + (s / 2), y + (0.4 * s));
                    emit(x + (s / 2), y + (0.4 * s), x + s, y);
                });
                break;
            case 12: // riblja kost
                Cells(source, angle, s, s, false, 1, output, (x, y, i, _, emit) =>
                {
                    if ((i & 1) == 0)
                    {
                        emit(x, y, x + (0.9 * s), y + (0.9 * s));
                    }
                    else
                    {
                        emit(x, y + (0.9 * s), x + (0.9 * s), y);
                    }
                });
                break;
            case 13: // ljuske
                Cells(source, angle, s, s / 2, true, 8, output, (x, y, _, _, emit) => Circle(emit, x + (s / 2), y + (s / 2), s / 2, 8, Math.PI, 2 * Math.PI));
                break;
            case 14: // plusići
                Cells(source, angle, s, s, false, 2, output, (x, y, _, _, emit) =>
                {
                    var cx = x + (s / 2);
                    var cy = y + (s / 2);
                    emit(cx - (0.3 * s), cy, cx + (0.3 * s), cy);
                    emit(cx, cy - (0.3 * s), cx, cy + (0.3 * s));
                });
                break;
            case 15: // beton: zrnca i trokuti na ponovljivim mjestima
                Cells(source, angle, 1.5 * s, 1.5 * s, false, 3, output, (x, y, i, j, emit) =>
                {
                    var h = Hash(i, j);
                    var px = x + ((0.2 + (0.6 * ((h & 0xFF) / 255.0))) * 1.5 * s);
                    var py = y + ((0.2 + (0.6 * (((h >> 8) & 0xFF) / 255.0))) * 1.5 * s);
                    if ((h & 0x10000) == 0)
                    {
                        emit(px, py, px + (0.12 * s), py);
                    }
                    else
                    {
                        var r = 0.25 * s;
                        emit(px, py, px + r, py);
                        emit(px + r, py, px + (r / 2), py + (r * 0.87));
                        emit(px + (r / 2), py + (r * 0.87), px, py);
                    }
                });
                break;
            case 17: // izolacija: dvije linije i cik-cak među njima
                Cells(source, angle, s, 1.5 * s, false, 4, output, (x, y, _, _, emit) =>
                {
                    emit(x, y, x + s, y);
                    emit(x, y + (0.6 * s), x + s, y + (0.6 * s));
                    emit(x, y, x + (s / 2), y + (0.6 * s));
                    emit(x + (s / 2), y + (0.6 * s), x + s, y);
                });
                break;
            case 18: // trava
                Cells(source, angle, s, s, true, 2, output, (x, y, _, _, emit) =>
                {
                    var cx = x + (s / 2);
                    emit(cx - (0.2 * s), y + (0.35 * s), cx, y);
                    emit(cx, y, cx + (0.2 * s), y + (0.35 * s));
                });
                break;
            case 19: // šahovnica
                Cells(source, angle, s, s, false, 3, output, (x, y, i, j, emit) =>
                {
                    emit(x, y, x + s, y);
                    emit(x, y, x, y + s);
                    if (((i + j) & 1) == 0)
                    {
                        emit(x, y, x + s, y + s);
                    }
                });
                break;
            case 20: // zvjezdice
                Cells(source, angle, s, s, false, 3, output, (x, y, _, _, emit) =>
                {
                    var cx = x + (s / 2);
                    var cy = y + (s / 2);
                    var r = 0.3 * s;
                    for (var k = 0; k < 3; k++)
                    {
                        var a = k * Math.PI / 3.0;
                        emit(cx - (r * Math.Cos(a)), cy - (r * Math.Sin(a)), cx + (r * Math.Cos(a)), cy + (r * Math.Sin(a)));
                    }
                });
                break;
            case 21: // križići
                Cells(source, angle, s, s, false, 2, output, (x, y, _, _, emit) =>
                {
                    var cx = x + (s / 2);
                    var cy = y + (s / 2);
                    var r = 0.22 * s;
                    emit(cx - r, cy - r, cx + r, cy + r);
                    emit(cx - r, cy + r, cx + r, cy - r);
                });
                break;
            case 22: // crtkane linije
                Cells(source, angle, 2 * s, s, true, 1, output, (x, y, _, _, emit) => emit(x, y, x + (1.4 * s), y));
                break;
            case 23: // točke u pravilnoj mreži
                Cells(source, angle, s, s, false, 1, output, (x, y, _, _, emit) => emit(x + (s / 2), y + (s / 2), x + (s / 2) + (0.08 * s), y + (s / 2)));
                break;
        }
    }

    private static void Gradient(IReadOnlyList<IReadOnlyList<CadPoint>> source, double angle, double s, List<IReadOnlyList<CadPoint>> output)
    {
        // Gradijent od linija: razmak raste od 0,3·s na dnu (u smjeru kuta) do 3·s na vrhu, pa je „tamno” dolje, a „svijetlo” gore.
        var rings = Rotate(source, angle);
        var (minX, minY, maxX, maxY) = Extent(rings);
        var height = maxY - minY;
        if (!(height > 0))
        {
            return;
        }

        var y = minY + (0.15 * s);
        var count = 0;
        while (y < maxY && count < MaxPieces)
        {
            Clip(rings, new CadPoint(minX - 1.0, y), new CadPoint(maxX + 1.0, y), angle, output);
            var t = (y - minY) / height;
            y += s * (0.3 + (2.7 * t));
            count++;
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
