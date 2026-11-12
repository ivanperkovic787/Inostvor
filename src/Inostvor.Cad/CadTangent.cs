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
    /// Kružnica tangentna na tri objekta (Apollonijev problem): dužine (kao pravci), kružnice i lukovi (kao pune kružnice). Provjeravaju se
    /// svih 8 kombinacija strana dodira; od mogućih rješenja bira se ono čije su točke dodira najbliže mjestima klika. <c>null</c> kad rješenja nema.
    /// </summary>
    public static (CadPoint Center, double Radius)? CircleTangentToThree(
        CadEntity first, CadPoint pickFirst, CadEntity second, CadPoint pickSecond, CadEntity third, CadPoint pickThird)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        ArgumentNullException.ThrowIfNull(third);

        CadEntity[] entities = [first, second, third];
        CadPoint[] picks = [pickFirst, pickSecond, pickThird];
        var gens = new Gen[3];
        for (var i = 0; i < 3; i++)
        {
            if (ToGen(entities[i]) is not { } g)
            {
                return null;
            }

            gens[i] = g;
        }

        (CadPoint Center, double Radius)? best = null;
        var bestCost = double.PositiveInfinity;
        for (var mask = 0; mask < 8; mask++)
        {
            double[] s = [(mask & 1) == 0 ? 1 : -1, (mask & 2) == 0 ? 1 : -1, (mask & 4) == 0 ? 1 : -1];
            foreach (var (x, y, rho) in SolveSigns(gens, s))
            {
                if (!(rho > 1e-9) || !double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(rho))
                {
                    continue;
                }

                var center = new CadPoint(x, y);
                var cost = 0.0;
                for (var i = 0; i < 3; i++)
                {
                    cost += Dist(Contact(gens[i], center, rho), picks[i]);
                }

                if (cost < bestCost)
                {
                    bestCost = cost;
                    best = (center, rho);
                }
            }
        }

        return best;
    }

    private readonly record struct Gen(bool IsLine, double A, double B, double D, double R);

    private static Gen? ToGen(CadEntity entity)
    {
        switch (entity)
        {
            case CadLine l:
                var dx = l.End.X - l.Start.X;
                var dy = l.End.Y - l.Start.Y;
                var len = Math.Sqrt((dx * dx) + (dy * dy));
                if (len < Eps)
                {
                    return null;
                }

                var nx = -dy / len;
                var ny = dx / len;
                return new Gen(true, nx, ny, (nx * l.Start.X) + (ny * l.Start.Y), 0);
            case CadCircle c:
                return new Gen(false, c.Center.X, c.Center.Y, 0, c.Radius);
            case CadArc a:
                return new Gen(false, a.Center.X, a.Center.Y, 0, a.Radius);
            default:
                return null;
        }
    }

    /// <summary>
    /// Rješenja (x, y, ρ) za zadane strane dodira s_i: pravac n·p − s·ρ = d; kružnica |p − c|² = (r + s·ρ)². Razlike jednadžbi kružnica
    /// su linearne, pa ostaje pravac rješenja kojeg siječe preostala kvadratna jednadžba.
    /// </summary>
    private static List<(double X, double Y, double Rho)> SolveSigns(Gen[] g, double[] s)
    {
        var result = new List<(double X, double Y, double Rho)>();
        var rows = new List<(double A, double B, double C, double Rhs)>();
        var circles = new List<int>();
        for (var i = 0; i < 3; i++)
        {
            if (g[i].IsLine)
            {
                rows.Add((g[i].A, g[i].B, -s[i], g[i].D));
            }
            else
            {
                circles.Add(i);
            }
        }

        if (circles.Count == 0)
        {
            var det = Det3(rows[0].A, rows[0].B, rows[0].C, rows[1].A, rows[1].B, rows[1].C, rows[2].A, rows[2].B, rows[2].C);
            if (Math.Abs(det) < 1e-12)
            {
                return result;
            }

            var dx = Det3(rows[0].Rhs, rows[0].B, rows[0].C, rows[1].Rhs, rows[1].B, rows[1].C, rows[2].Rhs, rows[2].B, rows[2].C);
            var dy = Det3(rows[0].A, rows[0].Rhs, rows[0].C, rows[1].A, rows[1].Rhs, rows[1].C, rows[2].A, rows[2].Rhs, rows[2].C);
            var dr = Det3(rows[0].A, rows[0].B, rows[0].Rhs, rows[1].A, rows[1].B, rows[1].Rhs, rows[2].A, rows[2].B, rows[2].Rhs);
            result.Add((dx / det, dy / det, dr / det));
            return result;
        }

        var c1 = g[circles[0]];
        var k1 = (c1.A * c1.A) + (c1.B * c1.B) - (c1.R * c1.R);
        var sr1 = s[circles[0]] * c1.R;
        for (var m = 1; m < circles.Count; m++)
        {
            var j = circles[m];
            var cj = g[j];
            var kj = (cj.A * cj.A) + (cj.B * cj.B) - (cj.R * cj.R);
            rows.Add((-2 * (cj.A - c1.A), -2 * (cj.B - c1.B), -2 * ((s[j] * cj.R) - sr1), -(kj - k1)));
        }

        var r1 = rows[0];
        var r2 = rows[1];
        var vx = (r1.B * r2.C) - (r1.C * r2.B);
        var vy = (r1.C * r2.A) - (r1.A * r2.C);
        var vz = (r1.A * r2.B) - (r1.B * r2.A);
        var vv = (vx * vx) + (vy * vy) + (vz * vz);
        if (vv < 1e-18)
        {
            return result;
        }

        var g11 = (r1.A * r1.A) + (r1.B * r1.B) + (r1.C * r1.C);
        var g12 = (r1.A * r2.A) + (r1.B * r2.B) + (r1.C * r2.C);
        var g22 = (r2.A * r2.A) + (r2.B * r2.B) + (r2.C * r2.C);
        var gd = (g11 * g22) - (g12 * g12);
        var alpha = ((g22 * r1.Rhs) - (g12 * r2.Rhs)) / gd;
        var beta = ((-g12 * r1.Rhs) + (g11 * r2.Rhs)) / gd;
        var px = (alpha * r1.A) + (beta * r2.A);
        var py = (alpha * r1.B) + (beta * r2.B);
        var pz = (alpha * r1.C) + (beta * r2.C);

        var qa = (vx * vx) + (vy * vy) - (vz * vz);
        var qb = (2 * ((px * vx) + (py * vy) - (pz * vz))) - (2 * ((c1.A * vx) + (c1.B * vy) + (sr1 * vz)));
        var qc = ((px * px) + (py * py) - (pz * pz)) - (2 * ((c1.A * px) + (c1.B * py) + (sr1 * pz))) + k1;

        var ts = new List<double>();
        if (Math.Abs(qa) < 1e-12)
        {
            if (Math.Abs(qb) > 1e-12)
            {
                ts.Add(-qc / qb);
            }
        }
        else
        {
            var disc = (qb * qb) - (4 * qa * qc);
            if (disc >= -1e-9)
            {
                var root = Math.Sqrt(Math.Max(0, disc));
                ts.Add((-qb + root) / (2 * qa));
                ts.Add((-qb - root) / (2 * qa));
            }
        }

        foreach (var t in ts)
        {
            result.Add((px + (t * vx), py + (t * vy), pz + (t * vz)));
        }

        return result;
    }

    private static double Det3(double a, double b, double c, double d, double e, double f, double g, double h, double i)
        => (a * ((e * i) - (f * h))) - (b * ((d * i) - (f * g))) + (c * ((d * h) - (e * g)));

    /// <summary>Točka dodira tangentne kružnice (središte, polumjer ρ) s objektom: noga okomice na pravac ili točka na kružnici na pravcu kroz središta.</summary>
    private static CadPoint Contact(Gen g, CadPoint center, double rho)
    {
        if (g.IsLine)
        {
            var signed = (g.A * center.X) + (g.B * center.Y) - g.D;
            return new CadPoint(center.X - (signed * g.A), center.Y - (signed * g.B));
        }

        var dx = center.X - g.A;
        var dy = center.Y - g.B;
        var d = Math.Sqrt((dx * dx) + (dy * dy));
        var ux = d > Eps ? dx / d : 1;
        var uy = d > Eps ? dy / d : 0;
        var enclosing = rho > g.R && Math.Abs(d - (rho - g.R)) < Math.Abs(d - (rho + g.R));
        var sign = enclosing ? -1 : 1;
        return new CadPoint(g.A + (sign * g.R * ux), g.B + (sign * g.R * uy));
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
