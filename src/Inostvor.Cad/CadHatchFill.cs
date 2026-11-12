namespace Inostvor.Cad;

/// <summary>
/// Zapamćena šrafura: područja (svako je skup prstenova, prvi je vanjski) i postavke. Omogućuje ponovno računanje linija pri promjeni vrste,
/// kuta ili razmaka. Pomak, zrcaljenje i zakret preslikavaju i područja, ali kut u postavkama ostaje prvotni.
/// </summary>
public sealed record CadHatchDefinition(IReadOnlyList<IReadOnlyList<IReadOnlyList<CadPoint>>> Regions, CadHatchSettings Settings)
{
    /// <summary>Kopija s preslikanim područjima.</summary>
    public CadHatchDefinition Map(Func<CadPoint, CadPoint> transform)
    {
        ArgumentNullException.ThrowIfNull(transform);
        return this with
        {
            Regions = [.. Regions.Select(region => (IReadOnlyList<IReadOnlyList<CadPoint>>)[.. region.Select(ring => (IReadOnlyList<CadPoint>)[.. ring.Select(transform)])])],
        };
    }

    /// <summary>Linije šrafure za ova područja i postavke (vrsta 1 dodaje drugi smjer, zakrenut za 90°).</summary>
    public IReadOnlyList<IReadOnlyList<CadPoint>> Generate()
    {
        var lines = new List<IReadOnlyList<CadPoint>>();
        foreach (var rings in Regions)
        {
            lines.AddRange(CadHatchPatterns.Generate(rings, Settings.Pattern, Settings.AngleDegrees, Settings.Spacing));
        }

        return lines;
    }
}

/// <summary>Otoci (konture unutar konture) kod šrafiranja po točki: Normal = izmjenjivo (rupa, otok u rupi...), Outer = samo prva razina rupa, Ignore = bez rupa.</summary>
public enum CadHatchIslands
{
    Normal,
    Outer,
    Ignore,
}

/// <summary>Postavke šrafure iz prozora: vrsta (0 = paralelne linije, 1 = križna), kut, razmak, otoci i način odabira (točka ili objekti).</summary>
public sealed record CadHatchSettings(int Pattern, double AngleDegrees, double Spacing, CadHatchIslands Islands, bool PickPoint, bool IgnoreAxisLayer = true)
{
    public static CadHatchSettings Default { get; } = new(0, 45.0, 3.0, CadHatchIslands.Normal, true);
}

/// <summary>
/// Šrafura: paralelne dužine zadanog kuta i razmaka unutar zatvorenih kontura. Pravilo parno-neparno (kao AutoCAD „Normal”): rupa
/// unutar konture ostaje prazna, otok unutar rupe se šrafira. Luk (bulge) i kružnica aproksimiraju se tetivama.
/// </summary>
public static class CadHatchFill
{
    private const int CircleSegments = 96;

    private const int MaxLines = 20000;

    /// <summary>Prsten (zatvorena kontura) entiteta ili <c>null</c> kad entitet nije zatvorena kontura.</summary>
    public static IReadOnlyList<CadPoint>? RingOf(CadEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        switch (entity)
        {
            case CadCircle c when c.Radius > 0:
            {
                var ring = new List<CadPoint>(CircleSegments);
                for (var i = 0; i < CircleSegments; i++)
                {
                    var a = 2.0 * Math.PI * i / CircleSegments;
                    ring.Add(new CadPoint(c.Center.X + (c.Radius * Math.Cos(a)), c.Center.Y + (c.Radius * Math.Sin(a))));
                }

                return ring;
            }

            case CadSpline { Closed: true } s when s.Approximation.Count >= 3:
                return DropRepeatedEnd([.. s.Approximation]);
            case CadSpline s2 when s2.Approximation.Count >= 4 && IsSamePoint(s2.Approximation[0], s2.Approximation[^1]):
                return DropRepeatedEnd([.. s2.Approximation]);
            case CadEllipse { IsFull: true } el:
            {
                var ring = new List<CadPoint>(CircleSegments);
                for (var i = 0; i < CircleSegments; i++)
                {
                    ring.Add(el.PointAt(el.StartParameter + (el.SweepRadians * i / CircleSegments)));
                }

                return ring;
            }

            case CadPolyline p when p.Vertices.Count >= 3 && (p.Closed || IsSamePoint(new CadPoint(p.Vertices[0].X, p.Vertices[0].Y), new CadPoint(p.Vertices[^1].X, p.Vertices[^1].Y))):
            {
                var ring = new List<CadPoint>();
                var v = p.Closed ? p.Vertices : [.. p.Vertices.Take(p.Vertices.Count - 1)]; // otvorena s istim početkom i krajem = zatvorena kontura
                if (v.Count < 3)
                {
                    return null;
                }

                for (var i = 0; i < v.Count; i++)
                {
                    var a = v[i];
                    var b = v[(i + 1) % v.Count];
                    ring.Add(new CadPoint(a.X, a.Y));
                    if (Math.Abs(a.Bulge) < 1e-12)
                    {
                        continue;
                    }

                    var dx = b.X - a.X;
                    var dy = b.Y - a.Y;
                    var chord = Math.Sqrt((dx * dx) + (dy * dy));
                    if (chord < 1e-12)
                    {
                        continue;
                    }

                    // Luk između a i b: središte iz bulgea (pozitivan = suprotno od kazaljke).
                    var theta = 4.0 * Math.Atan(a.Bulge);
                    var radius = chord / (2.0 * Math.Sin(theta / 2.0));
                    var h = chord / 2.0 / Math.Tan(theta / 2.0);
                    var cx = ((a.X + b.X) / 2.0) - (dy / chord * h);
                    var cy = ((a.Y + b.Y) / 2.0) + (dx / chord * h);
                    var start = Math.Atan2(a.Y - cy, a.X - cx);
                    var steps = Math.Max(2, (int)Math.Ceiling(Math.Abs(theta) / (Math.PI / 24.0)));
                    for (var k = 1; k < steps; k++)
                    {
                        var ang = start + (theta * k / steps);
                        ring.Add(new CadPoint(cx + (Math.Abs(radius) * Math.Cos(ang)), cy + (Math.Abs(radius) * Math.Sin(ang))));
                    }
                }

                return ring;
            }

            default:
                return null;
        }
    }

    /// <summary>Svi prsteni entiteta: jedan za zatvorenu konturu, a Vector Text daje prsten za svaku zatvorenu konturu slova. Prazno ako ih nema.</summary>
    public static IReadOnlyList<IReadOnlyList<CadPoint>> RingsOf(CadEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (entity is CadVectorTextObject text)
        {
            return text.ContoursClosed
                ? [.. text.Contours.Where(c => c.Count >= Math.Max(3, text.MinContourPoints)).Select(c => (IReadOnlyList<CadPoint>)c)]
                : [];
        }

        return RingOf(entity) is { } ring ? [ring] : [];
    }

    private static bool IsSamePoint(CadPoint a, CadPoint b)
        => Math.Abs(a.X - b.X) <= 1e-6 && Math.Abs(a.Y - b.Y) <= 1e-6;

    private static List<CadPoint>? DropRepeatedEnd(List<CadPoint> points)
    {
        if (points.Count > 1 && IsSamePoint(points[0], points[^1]))
        {
            points.RemoveAt(points.Count - 1);
        }

        return points.Count >= 3 ? points : null;
    }

    /// <summary>Točka je unutar prstena (parno-neparno).</summary>
    public static bool Contains(IReadOnlyList<CadPoint> ring, CadPoint point)
    {
        ArgumentNullException.ThrowIfNull(ring);
        var inside = false;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
        {
            var a = ring[i];
            var b = ring[j];
            if ((a.Y > point.Y) != (b.Y > point.Y)
                && point.X < ((b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y)) + a.X)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    /// <summary>Apsolutna površina prstena.</summary>
    public static double Area(IReadOnlyList<CadPoint> ring)
    {
        ArgumentNullException.ThrowIfNull(ring);
        var sum = 0.0;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
        {
            sum += (ring[j].X * ring[i].Y) - (ring[i].X * ring[j].Y);
        }

        return Math.Abs(sum) / 2.0;
    }

    /// <summary>
    /// Područje oko točke: najmanja zatvorena kontura koja je sadrži (vanjska) i, prema <paramref name="islands"/>, konture unutar nje (rupe).
    /// Prvi prsten je vanjski. <c>null</c> kad točka nije unutar nijedne zatvorene konture.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<CadPoint>>? RegionAt(IEnumerable<CadEntity> entities, CadPoint point, CadHatchIslands islands)
    {
        ArgumentNullException.ThrowIfNull(entities);
        var all = entities as IReadOnlyCollection<CadEntity> ?? entities.ToList();
        var rings = all.SelectMany(RingsOf).Concat(CadHatchBoundary.ClosedChains(all)).ToList(); // + zatvoreni lanci više objekata (npr. dva luka kao leća)

        // Rub iz presjecišta svih objekata (područje omeđeno s više linija/lukova); ako ga nema, najmanja zatvorena kontura koja sadrži točku.
        var outer = CadHatchBoundary.Find(all, point) ?? rings.Where(r => Contains(r, point)).OrderBy(Area).FirstOrDefault();
        if (outer is null)
        {
            return null;
        }

        var result = new List<IReadOnlyList<CadPoint>> { outer };
        if (islands == CadHatchIslands.Ignore)
        {
            return result;
        }

        var outerArea = Area(outer);
        var inside = rings
            .Where(r => !ReferenceEquals(r, outer) && Area(r) < outerArea * 0.98 && r.All(p => Contains(outer, p)))
            .ToList();
        foreach (var ring in inside)
        {
            // Razina ugniježđenja unutar vanjske konture: parna = rupa (Normal), samo najplića za Outer.
            var depth = inside.Count(o => !ReferenceEquals(o, ring) && Area(o) > Area(ring) && Contains(o, ring[0]));
            if (islands == CadHatchIslands.Normal || depth == 0)
            {
                result.Add(ring);
            }
        }

        return result;
    }

    /// <summary>
    /// Dužine šrafure (svaka kao potez od dvije točke). Prazno ako nema prstena, razmak nije pozitivan ili bi dužina bilo preko
    /// ograničenja (razmak je premalen za veličinu crteža).
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<CadPoint>> Lines(
        IReadOnlyList<IReadOnlyList<CadPoint>> rings, double angleDegrees, double spacing, double periodFactor = 1.0, double phase = 0.0)
    {
        ArgumentNullException.ThrowIfNull(rings);
        var result = new List<IReadOnlyList<CadPoint>>();
        if (!(spacing > 0) || !double.IsFinite(spacing) || !double.IsFinite(angleDegrees) || rings.Count == 0)
        {
            return result;
        }

        var a = -angleDegrees * Math.PI / 180.0;
        var cos = Math.Cos(a);
        var sin = Math.Sin(a);
        var rotated = rings.Select(r => r.Select(p => new CadPoint((p.X * cos) - (p.Y * sin), (p.X * sin) + (p.Y * cos))).ToArray()).ToList();

        var minY = rotated.SelectMany(r => r).Min(p => p.Y);
        var maxY = rotated.SelectMany(r => r).Max(p => p.Y);
        var step = spacing * Math.Max(0.1, periodFactor);
        if ((maxY - minY) / step > MaxLines)
        {
            return result;
        }

        // Pomak od vrhova da vodoravna linija ne padne točno na vrh konture (degenerirana presjecišta).
        var y = minY + (spacing / 2.0) + (phase * spacing);
        var back = -a;
        var bc = Math.Cos(back);
        var bs = Math.Sin(back);
        var xs = new List<double>();
        for (; y < maxY; y += step)
        {
            xs.Clear();
            foreach (var ring in rotated)
            {
                for (var i = 0; i < ring.Length; i++)
                {
                    var p = ring[i];
                    var q = ring[(i + 1) % ring.Length];
                    if ((p.Y <= y && q.Y > y) || (q.Y <= y && p.Y > y))
                    {
                        xs.Add(p.X + ((y - p.Y) / (q.Y - p.Y) * (q.X - p.X)));
                    }
                }
            }

            xs.Sort();
            for (var i = 0; i + 1 < xs.Count; i += 2)
            {
                if (xs[i + 1] - xs[i] < 1e-9)
                {
                    continue;
                }

                var p0 = new CadPoint((xs[i] * bc) - (y * bs), (xs[i] * bs) + (y * bc));
                var p1 = new CadPoint((xs[i + 1] * bc) - (y * bs), (xs[i + 1] * bs) + (y * bc));
                result.Add([p0, p1]);
            }
        }

        return result;
    }
}
