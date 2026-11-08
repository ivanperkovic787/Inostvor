namespace Inostvor.Cad;

/// <summary>Otoci (konture unutar konture) kod šrafiranja po točki: Normal = izmjenjivo (rupa, otok u rupi...), Outer = samo prva razina rupa, Ignore = bez rupa.</summary>
public enum CadHatchIslands
{
    Normal,
    Outer,
    Ignore,
}

/// <summary>Postavke šrafure iz prozora: vrsta (0 = paralelne linije, 1 = križna), kut, razmak, otoci i način odabira (točka ili objekti).</summary>
public sealed record CadHatchSettings(int Pattern, double AngleDegrees, double Spacing, CadHatchIslands Islands, bool PickPoint)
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

            case CadPolyline { Closed: true } p when p.Vertices.Count >= 3:
            {
                var ring = new List<CadPoint>();
                var v = p.Vertices;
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
        var rings = entities.Select(RingOf).OfType<IReadOnlyList<CadPoint>>().ToList();
        var outer = rings.Where(r => Contains(r, point)).OrderBy(Area).FirstOrDefault();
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
            .Where(r => !ReferenceEquals(r, outer) && Area(r) < outerArea && Contains(outer, r[0]))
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
    public static IReadOnlyList<IReadOnlyList<CadPoint>> Lines(IReadOnlyList<IReadOnlyList<CadPoint>> rings, double angleDegrees, double spacing)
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
        if ((maxY - minY) / spacing > MaxLines)
        {
            return result;
        }

        // Pomak od vrhova da vodoravna linija ne padne točno na vrh konture (degenerirana presjecišta).
        var y = minY + (spacing / 2.0);
        var back = -a;
        var bc = Math.Cos(back);
        var bs = Math.Sin(back);
        var xs = new List<double>();
        for (; y < maxY; y += spacing)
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
