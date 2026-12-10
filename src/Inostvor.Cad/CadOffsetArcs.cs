namespace Inostvor.Cad;

/// <summary>
/// OFFSET polilinije s lukovima: svaki segment (dužina ili luk) pomakne se zasebno (luk zadržava središte, polumjer se mijenja za
/// odmak), a susjedni pomaknuti segmenti spajaju se u sjecištu njihovih (produženih) krivulja. Ako se ne sijeku (vanjski kut koji
/// se ne može produžiti), umeće se ravna spojnica. Odmak koji bi poništio luk (polumjer ≤ 0) ili preokrenuo segment je greška.
/// </summary>
public static partial class CadOffset
{
    private sealed record Seg(bool IsArc, CadPoint P0, CadPoint P1, CadPoint Center, double Radius, bool Ccw, double Sweep);

    private static CadPolyline? OffsetPolylineArcs(CadPolyline p, CadPoint side, double distance, out string reason)
    {
        reason = string.Empty;
        var n = p.Vertices.Count;
        if (n < 2 || (p.Closed && n < 3))
        {
            reason = "Polilinija nema dovoljno vrhova.";
            return null;
        }

        var m = p.Closed ? n : n - 1;
        var segs = new Seg[m];
        for (var i = 0; i < m; i++)
        {
            var v0 = p.Vertices[i];
            var v1 = p.Vertices[(i + 1) % n];
            var a = new CadPoint(v0.X, v0.Y);
            var b = new CadPoint(v1.X, v1.Y);
            var chord = Dist(a, b);
            if (chord < Eps)
            {
                reason = "Polilinija ima segment nulte duljine.";
                return null;
            }

            segs[i] = Math.Abs(v0.Bulge) < 1e-12 ? new Seg(false, a, b, default, 0, false, 0) : MakeArc(a, b, v0.Bulge, chord);
        }

        // Strana: određuje je najbliži segment.
        var nearest = 0;
        var best = double.PositiveInfinity;
        for (var i = 0; i < m; i++)
        {
            var d = SegDistance(segs[i], side);
            if (d < best)
            {
                best = d;
                nearest = i;
            }
        }

        var ns = segs[nearest];
        double sign;
        if (ns.IsArc)
        {
            var inside = Dist(ns.Center, side) < ns.Radius;
            sign = inside == ns.Ccw ? 1.0 : -1.0;
        }
        else
        {
            var dx = ns.P1.X - ns.P0.X;
            var dy = ns.P1.Y - ns.P0.Y;
            sign = (((side.X - ns.P0.X) * -dy) + ((side.Y - ns.P0.Y) * dx)) >= 0 ? 1.0 : -1.0;
        }

        // Luk koji bi odmakom prema unutra nestao (odmak ≥ polumjera) postaje oštar kut (r = 0), a ne greška:
        // zaobljenje se uklanja, a susjedne dužine se spajaju u sjecištu. Ponavlja se dok ima takvih lukova.
        for (var i = 0; i < m; i++)
        {
            if (!segs[i].IsArc || !((sign > 0) == segs[i].Ccw ? segs[i].Radius - distance <= Eps : false))
            {
                continue;
            }

            var prevIndex = p.Closed ? (i - 1 + m) % m : i - 1;
            var nextIndex = p.Closed ? (i + 1) % m : i + 1;
            if (prevIndex < 0 || nextIndex >= m || segs[prevIndex].IsArc || segs[nextIndex].IsArc || prevIndex == nextIndex)
            {
                break;   // luk na kraju otvorene polilinije ili uz drugi luk: ostaje stara greška
            }

            var corners = Cross(segs[prevIndex], segs[nextIndex]);
            if (corners.Count == 0)
            {
                break;
            }

            var corner = corners[0];
            var list = p.Vertices.ToList();
            var start = list[i];
            list[i] = new CadVertex(corner.X, corner.Y, 0, start.StartWidth, start.EndWidth);
            list.RemoveAt((i + 1) % n);
            var reduced = CadEntityStyle.CopyFrom(new CadPolyline(p.Id, p.Layer, list, p.Closed), p);
            return OffsetPolylineArcs(reduced, side, distance, out reason);
        }

        var shifted = new Seg[m];
        for (var i = 0; i < m; i++)
        {
            var s = ShiftSeg(segs[i], sign, distance);
            if (s is null)
            {
                reason = "Odmak je veći od polumjera luka.";
                return null;
            }

            shifted[i] = s;
        }

        // Spojevi: (kraj prethodnog, početak sljedećeg) za svaki vrh k.
        var ends = new CadPoint[m]; // novi kraj segmenta i
        var starts = new CadPoint[m]; // novi početak segmenta i
        for (var i = 0; i < m; i++)
        {
            starts[i] = shifted[i].P0;
            ends[i] = shifted[i].P1;
        }

        for (var k = 0; k < m; k++)
        {
            var prev = p.Closed ? (k - 1 + m) % m : k - 1;
            if (prev < 0)
            {
                continue;
            }

            var a = shifted[prev].P1;
            var b = shifted[k].P0;
            if (Dist(a, b) < 1e-7)
            {
                continue;
            }

            var mid = new CadPoint((a.X + b.X) / 2, (a.Y + b.Y) / 2);
            CadPoint? pick = null;
            var bestD = double.PositiveInfinity;
            foreach (var q in Cross(shifted[prev], shifted[k]))
            {
                var d = Dist(q, mid);
                if (d < bestD)
                {
                    bestD = d;
                    pick = q;
                }
            }

            if (pick is { } hit)
            {
                ends[prev] = hit;
                starts[k] = hit;
            }
        }

        var vertices = new List<CadVertex>();
        for (var i = 0; i < m; i++)
        {
            var s = starts[i];
            var e = ends[i];
            var orig = segs[i];
            double bulge = 0;
            if (orig.IsArc)
            {
                var c = shifted[i].Center;
                var a1 = Math.Atan2(s.Y - c.Y, s.X - c.X);
                var a2 = Math.Atan2(e.Y - c.Y, e.X - c.X);
                var w = orig.Ccw ? Wrap(a2 - a1) : -Wrap(a1 - a2);
                if (Math.Abs(w) < 1e-9 || Math.Abs(w) > Math.Abs(orig.Sweep) + Math.PI)
                {
                    reason = "Odmak je prevelik za ovu polilineju (luk bi nestao ili se preokrenuo).";
                    return null;
                }

                bulge = Math.Tan(w / 4);
            }
            else
            {
                var dx = orig.P1.X - orig.P0.X;
                var dy = orig.P1.Y - orig.P0.Y;
                if (((e.X - s.X) * dx) + ((e.Y - s.Y) * dy) <= Eps)
                {
                    reason = "Odmak je prevelik za ovu polilineju (segment bi nestao ili se preokrenuo).";
                    return null;
                }
            }

            vertices.Add(new CadVertex(s.X, s.Y, bulge, p.Vertices[i].StartWidth, p.Vertices[i].EndWidth));
            var nextIndex = p.Closed ? (i + 1) % m : i + 1;
            var last = !p.Closed && i == m - 1;
            if (last)
            {
                vertices.Add(new CadVertex(e.X, e.Y, 0));
            }
            else if (Dist(e, starts[nextIndex]) > 1e-7)
            {
                // Ravna spojnica na vanjskom kutu: širina prelazi s kraja prethodnog na početak sljedećeg segmenta (bez skoka).
                vertices.Add(new CadVertex(e.X, e.Y, 0, p.Vertices[i].EndWidth, p.Vertices[nextIndex].StartWidth));
            }
        }

        return CadEntityStyle.CopyFrom(new CadPolyline(p.Id, p.Layer, vertices, p.Closed), p);
    }

    private static Seg MakeArc(CadPoint a, CadPoint b, double bulge, double chord)
    {
        var theta = 4 * Math.Atan(bulge);
        var half = Math.Abs(theta) / 2;
        var radius = chord / (2 * Math.Sin(half));
        var nx = -(b.Y - a.Y) / chord;
        var ny = (b.X - a.X) / chord;
        var h = radius * Math.Cos(half) * (bulge > 0 ? 1 : -1);
        var center = new CadPoint(((a.X + b.X) / 2) + (nx * h), ((a.Y + b.Y) / 2) + (ny * h));
        return new Seg(true, a, b, center, radius, bulge > 0, theta);
    }

    private static Seg? ShiftSeg(Seg s, double sign, double distance)
    {
        if (!s.IsArc)
        {
            var dx = s.P1.X - s.P0.X;
            var dy = s.P1.Y - s.P0.Y;
            var len = Math.Sqrt((dx * dx) + (dy * dy));
            var ox = sign * distance * -dy / len;
            var oy = sign * distance * dx / len;
            return s with { P0 = new CadPoint(s.P0.X + ox, s.P0.Y + oy), P1 = new CadPoint(s.P1.X + ox, s.P1.Y + oy) };
        }

        var radius = (sign > 0) == s.Ccw ? s.Radius - distance : s.Radius + distance;
        if (radius <= Eps)
        {
            return null;
        }

        var k = radius / s.Radius;
        CadPoint Scale(CadPoint q) => new(s.Center.X + ((q.X - s.Center.X) * k), s.Center.Y + ((q.Y - s.Center.Y) * k));
        return s with { P0 = Scale(s.P0), P1 = Scale(s.P1), Radius = radius };
    }

    private static double SegDistance(Seg s, CadPoint q)
    {
        if (!s.IsArc)
        {
            return CadArcMath.DistanceToSegment(s.P0, s.P1, q);
        }

        var a1 = Math.Atan2(s.P0.Y - s.Center.Y, s.P0.X - s.Center.X);
        var phi = Math.Atan2(q.Y - s.Center.Y, q.X - s.Center.X);
        var within = s.Ccw ? Wrap(phi - a1) <= Math.Abs(s.Sweep) : Wrap(a1 - phi) <= Math.Abs(s.Sweep);
        return within
            ? Math.Abs(Dist(q, s.Center) - s.Radius)
            : Math.Min(Dist(q, s.P0), Dist(q, s.P1));
    }

    private static double Wrap(double angle)
    {
        var a = angle % (2 * Math.PI);
        return a < 0 ? a + (2 * Math.PI) : a;
    }

    private static List<CadPoint> Cross(Seg a, Seg b)
    {
        if (!a.IsArc && !b.IsArc)
        {
            var d1x = a.P1.X - a.P0.X;
            var d1y = a.P1.Y - a.P0.Y;
            var d2x = b.P1.X - b.P0.X;
            var d2y = b.P1.Y - b.P0.Y;
            var cross = (d1x * d2y) - (d1y * d2x);
            if (Math.Abs(cross) < 1e-12 * Math.Max(1, Math.Abs(d1x * d2x) + Math.Abs(d1y * d2y)))
            {
                return [];
            }

            var t = (((b.P0.X - a.P0.X) * d2y) - ((b.P0.Y - a.P0.Y) * d2x)) / cross;
            return [new CadPoint(a.P0.X + (t * d1x), a.P0.Y + (t * d1y))];
        }

        if (!a.IsArc)
        {
            return LineCircle(a.P0, a.P1, b.Center, b.Radius);
        }

        if (!b.IsArc)
        {
            return LineCircle(b.P0, b.P1, a.Center, a.Radius);
        }

        return CircleCircle(a.Center, a.Radius, b.Center, b.Radius);
    }

    private static List<CadPoint> LineCircle(CadPoint p0, CadPoint p1, CadPoint c, double r)
    {
        var dx = p1.X - p0.X;
        var dy = p1.Y - p0.Y;
        var len = Math.Sqrt((dx * dx) + (dy * dy));
        var ux = dx / len;
        var uy = dy / len;
        var fx = p0.X - c.X;
        var fy = p0.Y - c.Y;
        var b = (fx * ux) + (fy * uy);
        var disc = (b * b) - ((fx * fx) + (fy * fy) - (r * r));
        if (disc < 0)
        {
            return [];
        }

        var root = Math.Sqrt(disc);
        return
        [
            new CadPoint(p0.X + ((-b + root) * ux), p0.Y + ((-b + root) * uy)),
            new CadPoint(p0.X + ((-b - root) * ux), p0.Y + ((-b - root) * uy)),
        ];
    }

    private static List<CadPoint> CircleCircle(CadPoint c1, double r1, CadPoint c2, double r2)
    {
        var d = Dist(c1, c2);
        if (d < Eps || d > r1 + r2 + Eps || d < Math.Abs(r1 - r2) - Eps)
        {
            return [];
        }

        var a = ((r1 * r1) - (r2 * r2) + (d * d)) / (2 * d);
        var h = Math.Sqrt(Math.Max(0, (r1 * r1) - (a * a)));
        var ux = (c2.X - c1.X) / d;
        var uy = (c2.Y - c1.Y) / d;
        var px = c1.X + (a * ux);
        var py = c1.Y + (a * uy);
        return [new CadPoint(px - (h * uy), py + (h * ux)), new CadPoint(px + (h * uy), py - (h * ux))];
    }
}
