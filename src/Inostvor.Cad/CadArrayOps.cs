namespace Inostvor.Cad;

/// <summary>Način rasporeda stavki duž putanje (ARRAY → PAth → Method).</summary>
public enum CadPathMethod
{
    /// <summary>Zadan broj stavki raspoređen jednako po duljini putanje.</summary>
    Divide,

    /// <summary>Zadan razmak između stavki.</summary>
    Measure,
}

/// <summary>Ishod operacije niza: nove stavke (Id 0), napomena o preskočenim tipovima i razlog neuspjeha.</summary>
public sealed record CadArrayResult(bool Success, string? Failure, IReadOnlyList<CadEntity> Items, string? Note)
{
    public static CadArrayResult Fail(string reason) => new(false, reason, [], null);
}

/// <summary>
/// ARRAY (pravokutni, polarni i po putanji) i ALIGN kao čiste funkcije nad <see cref="CadTransforms"/>. Rezultat je NEPOVEZAN niz
/// (kao ARRAYCLASSIC / ARRAY s ASsociative = No): model nema asocijativni objekt niza, pa se niz ne može naknadno uređivati kao cjelina.
/// Izvorni objekti su stavka (0,0) / prva stavka i NISU uključeni u <see cref="CadArrayResult.Items"/> (osim path niza, vidi <see cref="Path"/>).
/// </summary>
public static class CadArrayOps
{
    private const int MaxItems = 100_000;

    /// <summary>Pravokutni niz: stavka (r, c) je pomaknuta za c·<paramref name="columnSpacing"/> po osi X i r·<paramref name="rowSpacing"/> po osi Y, zakrenuto za <paramref name="angleDegrees"/> oko prve točke baze.</summary>
    public static CadArrayResult Rectangular(
        IReadOnlyList<CadEntity> items, int rows, int columns, double rowSpacing, double columnSpacing, double angleDegrees = 0, bool rotateItems = false)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (rows < 1 || columns < 1)
        {
            return CadArrayResult.Fail("Broj redaka i stupaca mora biti barem 1.");
        }

        if ((long)rows * columns > MaxItems)
        {
            return CadArrayResult.Fail("Niz bi imao više od 100000 stavki.");
        }

        var rad = angleDegrees * Math.PI / 180.0;
        var cos = Math.Cos(rad);
        var sin = Math.Sin(rad);
        // Uz rotateItems se cijelo polje (i stavke) zakreće kruto oko središta izvornika; tada se i izvornik zakreće
        // (vraća se s istim Id-jem pa ga pozivatelj zamjenjuje), inače samo mreža redaka i stupaca ima kut.
        var rigid = rotateItems && Math.Abs(rad) > 1e-12;
        var pivot = Centroid(items);
        var result = new List<CadEntity>();
        var skipped = new SortedSet<string>(StringComparer.Ordinal);
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < columns; c++)
            {
                var original = r == 0 && c == 0;
                if (original && !rigid)
                {
                    continue;
                }

                var ox = c * columnSpacing;
                var oy = r * rowSpacing;
                var dx = (ox * cos) - (oy * sin);
                var dy = (ox * sin) + (oy * cos);
                foreach (var item in items)
                {
                    CadEntity? placed;
                    if (rigid)
                    {
                        var shifted = CadTransforms.Move(item, ox, oy);
                        placed = shifted is null ? null : CadTransforms.Rotate(shifted, pivot, rad);
                    }
                    else
                    {
                        placed = CadTransforms.Move(item, dx, dy);
                    }

                    if (placed is not null)
                    {
                        result.Add(original ? placed : placed with { Id = 0 });
                    }
                    else
                    {
                        skipped.Add(item.TypeName);
                    }
                }
            }
        }

        return new CadArrayResult(true, null, result, Note(skipped));
    }

    /// <summary>
    /// Polarni niz oko <paramref name="center"/>: <paramref name="count"/> stavki (uključujući izvornu) u rasponu <paramref name="fillAngleDegrees"/>
    /// (360 = puni krug, korak = raspon/broj; inače korak = raspon/(broj−1)); pozitivan kut = suprotno od kazaljke na satu. Uz
    /// <paramref name="rotateItems"/> = false stavke zadržavaju orijentaciju (samo im se baza kreće po kružnici). Reci (<paramref name="rows"/>)
    /// su dodatne koncentrične kopije na radijalnom razmaku <paramref name="rowSpacing"/> u smjeru od središta kroz <paramref name="basePoint"/>.
    /// </summary>
    public static CadArrayResult Polar(
        IReadOnlyList<CadEntity> items, CadPoint center, CadPoint basePoint, int count, double fillAngleDegrees, bool rotateItems,
        int rows = 1, double rowSpacing = 0)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (count < 1 || rows < 1)
        {
            return CadArrayResult.Fail("Broj stavki i redaka mora biti barem 1.");
        }

        if ((long)count * rows > MaxItems)
        {
            return CadArrayResult.Fail("Niz bi imao više od 100000 stavki.");
        }

        if (Math.Abs(fillAngleDegrees) < 1e-12)
        {
            return CadArrayResult.Fail("Kut popunjavanja ne smije biti nula.");
        }

        var full = Math.Abs(Math.Abs(fillAngleDegrees) - 360.0) < 1e-9;
        var step = count == 1 ? 0 : fillAngleDegrees / (full ? count : count - 1);
        var radial = (X: basePoint.X - center.X, Y: basePoint.Y - center.Y);
        var radialLength = Math.Sqrt((radial.X * radial.X) + (radial.Y * radial.Y));
        if (rows > 1 && radialLength < 1e-12)
        {
            return CadArrayResult.Fail("Reci polarnog niza traže baznu točku različitu od središta.");
        }

        var result = new List<CadEntity>();
        var skipped = new SortedSet<string>(StringComparer.Ordinal);
        for (var r = 0; r < rows; r++)
        {
            var shiftX = rows > 1 ? radial.X / radialLength * r * rowSpacing : 0;
            var shiftY = rows > 1 ? radial.Y / radialLength * r * rowSpacing : 0;
            var rowBase = new CadPoint(basePoint.X + shiftX, basePoint.Y + shiftY);
            for (var i = 0; i < count; i++)
            {
                if (r == 0 && i == 0)
                {
                    continue;
                }

                var radians = step * i * Math.PI / 180.0;
                var movedBase = Rotated(rowBase, center, radians);
                foreach (var item in items)
                {
                    var shifted = r == 0 ? item : CadTransforms.Move(item, shiftX, shiftY);
                    var turned = shifted is null ? null : CadTransforms.Rotate(shifted, center, radians);
                    if (turned is not null && !rotateItems)
                    {
                        turned = CadTransforms.Rotate(turned, movedBase, -radians);
                    }

                    if (turned is null)
                    {
                        skipped.Add(item.TypeName);
                    }
                    else
                    {
                        result.Add(turned with { Id = 0 });
                    }
                }
            }
        }

        return new CadArrayResult(true, null, result, Note(skipped));
    }

    /// <summary>
    /// Niz po putanji: baza svake stavke dolazi na točku putanje; uz <paramref name="alignItems"/> stavka se zakreće tako da njezin smjer
    /// <paramref name="itemDirectionDegrees"/> (zadano 0 = os X) prati tangentu. Prva stavka je na početku putanje — IZVORNI objekti se zato
    /// vraćaju u <see cref="CadArrayResult.Items"/> kao prva stavka i pozivatelj ih MORA zamijeniti (isti Id), a ostale dodati.
    /// </summary>
    public static CadArrayResult Path(
        IReadOnlyList<CadEntity> items, CadCurvePath path, CadPoint basePoint, CadPathMethod method, double value, bool alignItems,
        double itemDirectionDegrees = 0, int? itemCount = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(path);
        IReadOnlyList<double> distances;
        if (method == CadPathMethod.Divide)
        {
            var n = (int)Math.Round(value);
            if (n < 1 || n > MaxItems)
            {
                return CadArrayResult.Fail("Broj stavki mora biti između 1 i 100000.");
            }

            var d = new List<double>(n);
            var spacing = n == 1 ? 0 : path.Length / (path.Closed ? n : n - 1);
            for (var i = 0; i < n; i++)
            {
                d.Add(spacing * i);
            }

            distances = d;
        }
        else
        {
            if (!(value > 0) || !double.IsFinite(value))
            {
                return CadArrayResult.Fail("Razmak između stavki mora biti pozitivan.");
            }

            var count = (int)Math.Floor((path.Length / value) + 1e-9) + 1;
            if (itemCount is { } wanted)
            {
                count = Math.Min(count, Math.Max(1, wanted));
            }

            if (count > MaxItems)
            {
                return CadArrayResult.Fail("Niz bi imao više od 100000 stavki.");
            }

            var d = new List<double>(count);
            for (var i = 0; i < count; i++)
            {
                d.Add(i * value);
            }

            distances = d;
        }

        var result = new List<CadEntity>();
        var skipped = new SortedSet<string>(StringComparer.Ordinal);
        var itemRad = itemDirectionDegrees * Math.PI / 180.0;
        var first = true;
        foreach (var distance in distances)
        {
            var sample = path.At(distance);
            var dx = sample.Point.X - basePoint.X;
            var dy = sample.Point.Y - basePoint.Y;
            foreach (var item in items)
            {
                var placed = CadTransforms.Move(item, dx, dy);
                if (placed is not null && alignItems)
                {
                    placed = CadTransforms.Rotate(placed, sample.Point, sample.TangentRadians - itemRad);
                }

                if (placed is null)
                {
                    skipped.Add(item.TypeName);
                }
                else
                {
                    result.Add(placed with { Id = first ? item.Id : 0 });
                }
            }

            first = false;
        }

        return new CadArrayResult(true, null, result, Note(skipped));
    }

    /// <summary>
    /// ALIGN u 2D: jedan par točaka = pomak; dva para = pomak + zakretanje (+ jednoliko mjerilo ako <paramref name="scale"/>). Treći par
    /// (3D poravnanje) nije podržan jer model je ravninski. Vraća <c>null</c> za nepodržane tipove (npr. ordinatna kota pri zakretanju).
    /// </summary>
    public static CadEntity? Align(CadEntity entity, CadPoint source1, CadPoint destination1, CadPoint? source2, CadPoint? destination2, bool scale)
    {
        ArgumentNullException.ThrowIfNull(entity);
        var moved = CadTransforms.Move(entity, destination1.X - source1.X, destination1.Y - source1.Y);
        if (moved is null || source2 is not { } s2 || destination2 is not { } d2)
        {
            return moved;
        }

        var sa = Math.Atan2(s2.Y - source1.Y, s2.X - source1.X);
        var da = Math.Atan2(d2.Y - destination1.Y, d2.X - destination1.X);
        var rotated = CadTransforms.Rotate(moved, destination1, da - sa);
        if (rotated is null || !scale)
        {
            return rotated;
        }

        var sl = Math.Sqrt(((s2.X - source1.X) * (s2.X - source1.X)) + ((s2.Y - source1.Y) * (s2.Y - source1.Y)));
        var dl = Math.Sqrt(((d2.X - destination1.X) * (d2.X - destination1.X)) + ((d2.Y - destination1.Y) * (d2.Y - destination1.Y)));
        return sl > 1e-12 && dl > 1e-12 ? CadTransforms.Scale(rotated, destination1, dl / sl) : null;
    }

    /// <summary>Središte okvira objekata (zadana bazna točka polarnog niza).</summary>
    public static CadPoint Centroid(IReadOnlyList<CadEntity> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count == 0)
        {
            return new CadPoint(0, 0);
        }

        var box = items[0].Bounds;
        foreach (var e in items.Skip(1))
        {
            box = box.Union(e.Bounds);
        }

        return new CadPoint((box.MinX + box.MaxX) / 2, (box.MinY + box.MaxY) / 2);
    }

    private static CadPoint Rotated(CadPoint p, CadPoint pivot, double radians)
    {
        var cos = Math.Cos(radians);
        var sin = Math.Sin(radians);
        var x = p.X - pivot.X;
        var y = p.Y - pivot.Y;
        return new CadPoint(pivot.X + (x * cos) - (y * sin), pivot.Y + (x * sin) + (y * cos));
    }

    private static string? Note(SortedSet<string> skipped)
        => skipped.Count == 0 ? null : "Preskočeno (nije podržano): " + string.Join(", ", skipped);
}
