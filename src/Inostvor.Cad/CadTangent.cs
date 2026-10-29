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
