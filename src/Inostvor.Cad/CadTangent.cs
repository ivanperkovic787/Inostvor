namespace Inostvor.Cad;

/// <summary>
/// Kružnica tangentna na dva objekta s zadanim polumjerom (CIRCLE → Ttr). Podržani objekti: dužina (kao beskonačni pravac), kružnica i
/// luk (kao puna kružnica). Središte leži na presjeku „paralela” (pravac ± polumjer) odnosno koncentričnih kružnica (R ± r); od
/// mogućih rješenja bira se ono čije su točke dodira najbliže mjestima klika.
/// </summary>
public static class CadTangent
{
    private const double Eps = 1e-9;

    public static CadPoint? CircleCenter(CadEntity first, CadPoint pickFirst, CadEntity second, CadPoint pickSecond, double radius)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        if (!(radius > Eps) || !double.IsFinite(radius))
        {
            return null;
        }

        var loci1 = LociOf(first, radius);
        var loci2 = LociOf(second, radius);
        if (loci1 is null || loci2 is null)
        {
            return null;
        }

        CadPoint? best = null;
        var bestCost = double.PositiveInfinity;
        foreach (var a in loci1)
        {
            foreach (var b in loci2)
            {
                foreach (var center in Intersect(a, b))
                {
                    var t1 = TangentPoint(first, center);
                    var t2 = TangentPoint(second, center);
                    if (t1 is null || t2 is null)
                    {
                        continue;
                    }

                    var cost = Dist(t1.Value, pickFirst) + Dist(t2.Value, pickSecond);
                    if (cost < bestCost)
                    {
                        bestCost = cost;
                        best = center;
                    }
                }
            }
        }

        return best;
    }

    /// <summary>
    /// Segment polilinije najbliži kliku kao privremena dužina ili luk (Id 0), za tangentu (Ttr) na stranicu pravokutnika i sl.;
    /// <c>null</c> kad polilinija nema segmenata.
    /// </summary>
    public static CadEntity? PolylineSegmentAt(CadPolyline polyline, CadPoint click)
    {
        ArgumentNullException.ThrowIfNull(polyline);
        var v = polyline.Vertices;
        var count = polyline.Closed ? v.Count : v.Count - 1;
        if (count < 1)
        {
            return null;
        }

        var best = double.PositiveInfinity;
        var index = -1;
        for (var i = 0; i < count; i++)
        {
            var a = new CadPoint(v[i].X, v[i].Y);
            var next = v[(i + 1) % v.Count];
            var b = new CadPoint(next.X, next.Y);
            var d = CadArcMath.TryBulgeArc(a, b, v[i].Bulge, out var cx, out var cy, out var r, out var st, out var sw)
                ? CadArcMath.DistanceToArc(cx, cy, r, st, sw, click)
                : CadArcMath.DistanceToSegment(a, b, click);
            if (d < best)
            {
                best = d;
                index = i;
            }
        }

        var p = new CadPoint(v[index].X, v[index].Y);
        var nextVertex = v[(index + 1) % v.Count];
        var q = new CadPoint(nextVertex.X, nextVertex.Y);
        if (CadArcMath.TryBulgeArc(p, q, v[index].Bulge, out var ccx, out var ccy, out var rr, out var start, out var sweep))
        {
            static double Wrap(double radians)
            {
                var d = radians * 180.0 / Math.PI % 360.0;
                return d < 0 ? d + 360.0 : d;
            }

            return new CadArc(0, polyline.Layer, new CadPoint(ccx, ccy), rr, Wrap(start), Wrap(start + sweep));
        }

        return new CadLine(0, polyline.Layer, p, q);
    }

    /// <summary>Središte i polumjer kružnice ili luka (kao pune kružnice); <c>false</c> za ostale entitete.</summary>
    public static bool TryCircle(CadEntity entity, out CadPoint center, out double radius)
    {
        switch (entity)
        {
            case CadCircle c:
                (center, radius) = (c.Center, c.Radius);
                return true;
            case CadArc a:
                (center, radius) = (a.Center, a.Radius);
                return true;
            default:
                center = default;
                radius = 0;
                return false;
        }
    }

    /// <summary>
    /// Zajedničke tangente dviju kružnica (vanjske i unutarnje): parovi točaka dodira (na prvoj, na drugoj). Prazno kad se kružnice
    /// poklapaju u središtu ili jedna leži unutar druge (nema zajedničke tangente).
    /// </summary>
    public static IReadOnlyList<(CadPoint T1, CadPoint T2)> CommonTangents(CadPoint c1, double r1, CadPoint c2, double r2)
    {
        var result = new List<(CadPoint, CadPoint)>();
        var dx = c2.X - c1.X;
        var dy = c2.Y - c1.Y;
        var d = Math.Sqrt((dx * dx) + (dy * dy));
        if (d < Eps || !(r1 > Eps) || !(r2 > Eps))
        {
            return result;
        }

        var ux = dx / d;
        var uy = dy / d;
        foreach (var s1 in new[] { 1.0, -1.0 })
        {
            foreach (var s2 in new[] { 1.0, -1.0 })
            {
                var a = ((s2 * r2) - (s1 * r1)) / d;
                if (Math.Abs(a) > 1 + Eps)
                {
                    continue;
                }

                var b = Math.Sqrt(Math.Max(1 - (a * a), 0));
                foreach (var sign in new[] { 1.0, -1.0 })
                {
                    var nx = (a * ux) + (sign * b * -uy);
                    var ny = (a * uy) + (sign * b * ux);
                    result.Add((
                        new CadPoint(c1.X - (s1 * r1 * nx), c1.Y - (s1 * r1 * ny)),
                        new CadPoint(c2.X - (s2 * r2 * nx), c2.Y - (s2 * r2 * ny))));
                }
            }
        }

        return result;
    }

    /// <summary>Točka dodira tangente iz vanjske točke <paramref name="from"/> na kružnicu/luk; od dviju bira onu bližu <paramref name="hint"/>.</summary>
    public static CadPoint? TouchFrom(CadEntity circle, CadPoint from, CadPoint hint)
    {
        ArgumentNullException.ThrowIfNull(circle);
        if (!TryCircle(circle, out var c, out var r))
        {
            return null;
        }

        var dx = from.X - c.X;
        var dy = from.Y - c.Y;
        var d = Math.Sqrt((dx * dx) + (dy * dy));
        if (d <= r * (1 + 1e-9))
        {
            return null;
        }

        var theta = Math.Atan2(dy, dx);
        var phi = Math.Acos(r / d);
        var p1 = new CadPoint(c.X + (r * Math.Cos(theta + phi)), c.Y + (r * Math.Sin(theta + phi)));
        var p2 = new CadPoint(c.X + (r * Math.Cos(theta - phi)), c.Y + (r * Math.Sin(theta - phi)));
        return Dist(p1, hint) <= Dist(p2, hint) ? p1 : p2;
    }

    /// <summary>Točka na objektu najbliža pravcu/kružnici tangente iz središta (za odabir rješenja i za provjeru).</summary>
    private static CadPoint? TangentPoint(CadEntity entity, CadPoint center)
    {
        switch (entity)
        {
            case CadLine l:
            {
                var dx = l.End.X - l.Start.X;
                var dy = l.End.Y - l.Start.Y;
                var len2 = (dx * dx) + (dy * dy);
                if (len2 < Eps)
                {
                    return null;
                }

                var t = (((center.X - l.Start.X) * dx) + ((center.Y - l.Start.Y) * dy)) / len2;
                return new CadPoint(l.Start.X + (t * dx), l.Start.Y + (t * dy));
            }

            case CadCircle c:
                return OnCircle(c.Center, c.Radius, center);
            case CadArc a:
                return OnCircle(a.Center, a.Radius, center);
            default:
                return null;
        }
    }

    private static CadPoint? OnCircle(CadPoint c, double radius, CadPoint from)
    {
        var dx = from.X - c.X;
        var dy = from.Y - c.Y;
        var len = Math.Sqrt((dx * dx) + (dy * dy));
        return len < Eps ? null : new CadPoint(c.X + (radius * dx / len), c.Y + (radius * dy / len));
    }

    private readonly record struct Locus(bool IsLine, double X, double Y, double Dx, double Dy, double Radius);

    private static List<Locus>? LociOf(CadEntity entity, double r)
    {
        switch (entity)
        {
            case CadLine l:
            {
                var dx = l.End.X - l.Start.X;
                var dy = l.End.Y - l.Start.Y;
                var len = Math.Sqrt((dx * dx) + (dy * dy));
                if (len < Eps)
                {
                    return null;
                }

                dx /= len;
                dy /= len;
                return
                [
                    new Locus(true, l.Start.X - (dy * r), l.Start.Y + (dx * r), dx, dy, 0),
                    new Locus(true, l.Start.X + (dy * r), l.Start.Y - (dx * r), dx, dy, 0),
                ];
            }

            case CadCircle c:
                return Concentric(c.Center, c.Radius, r);
            case CadArc a:
                return Concentric(a.Center, a.Radius, r);
            default:
                return null;
        }
    }

    private static List<Locus> Concentric(CadPoint c, double radius, double r)
    {
        var loci = new List<Locus> { new(false, c.X, c.Y, 0, 0, radius + r) };
        var inner = Math.Abs(radius - r);
        if (inner > Eps)
        {
            loci.Add(new Locus(false, c.X, c.Y, 0, 0, inner));
        }

        return loci;
    }

    private static List<CadPoint> Intersect(Locus a, Locus b)
    {
        var result = new List<CadPoint>();
        if (a.IsLine && b.IsLine)
        {
            var cross = (a.Dx * b.Dy) - (a.Dy * b.Dx);
            if (Math.Abs(cross) < Eps)
            {
                return result;
            }

            var t = (((b.X - a.X) * b.Dy) - ((b.Y - a.Y) * b.Dx)) / cross;
            result.Add(new CadPoint(a.X + (t * a.Dx), a.Y + (t * a.Dy)));
            return result;
        }

        if (a.IsLine != b.IsLine)
        {
            var line = a.IsLine ? a : b;
            var circle = a.IsLine ? b : a;
            var fx = line.X - circle.X;
            var fy = line.Y - circle.Y;
            var p = (fx * line.Dx) + (fy * line.Dy);
            var q = (fx * fx) + (fy * fy) - (circle.Radius * circle.Radius);
            var disc = (p * p) - q;
            if (disc < -Eps)
            {
                return result;
            }

            var root = Math.Sqrt(Math.Max(disc, 0));
            result.Add(new CadPoint(line.X + ((-p + root) * line.Dx), line.Y + ((-p + root) * line.Dy)));
            if (root > Eps)
            {
                result.Add(new CadPoint(line.X + ((-p - root) * line.Dx), line.Y + ((-p - root) * line.Dy)));
            }

            return result;
        }

        var ddx = b.X - a.X;
        var ddy = b.Y - a.Y;
        var d = Math.Sqrt((ddx * ddx) + (ddy * ddy));
        if (d < Eps || d > a.Radius + b.Radius + Eps || d < Math.Abs(a.Radius - b.Radius) - Eps)
        {
            return result;
        }

        var along = ((a.Radius * a.Radius) - (b.Radius * b.Radius) + (d * d)) / (2 * d);
        var h = Math.Sqrt(Math.Max((a.Radius * a.Radius) - (along * along), 0));
        var mx = a.X + (along * ddx / d);
        var my = a.Y + (along * ddy / d);
        result.Add(new CadPoint(mx - (h * ddy / d), my + (h * ddx / d)));
        if (h > Eps)
        {
            result.Add(new CadPoint(mx + (h * ddy / d), my - (h * ddx / d)));
        }

        return result;
    }

    private static double Dist(CadPoint a, CadPoint b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return Math.Sqrt((dx * dx) + (dy * dy));
    }
}
