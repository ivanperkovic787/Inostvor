namespace Inostvor.Cad;

/// <summary>
/// OFFSET: paralelna kopija entiteta na zadanoj udaljenosti, na strani točke <c>side</c>. Podržano: dužina, kružnica, luk i polilinija
/// BEZ lukova (spojevi su oštri — susjedni pomaknuti pravci se sijeku). Elipsa, SPLINE i polilinija s lukovima nisu podržani; razlog
/// se vraća kao tekst, a rezultat je <c>null</c>. Rezultat zadržava Id i sloj izvora (naredba ga dodaje kao novi entitet).
/// </summary>
public static class CadOffset
{
    private const double Eps = 1e-9;

    public static CadEntity? TryOffset(CadEntity entity, CadPoint side, double distance, out string reason)
    {
        ArgumentNullException.ThrowIfNull(entity);
        reason = string.Empty;
        if (!(distance > 0) || !double.IsFinite(distance))
        {
            reason = "Odmak mora biti veći od nule.";
            return null;
        }

        switch (entity)
        {
            case CadLine l:
                return OffsetLine(l, side, distance, out reason);

            case CadCircle c:
            {
                var radius = Dist(c.Center, side) < c.Radius ? c.Radius - distance : c.Radius + distance;
                if (radius <= Eps)
                {
                    reason = "Odmak je veći od polumjera kružnice.";
                    return null;
                }

                return c with { Radius = radius };
            }

            case CadArc a:
            {
                var radius = Dist(a.Center, side) < a.Radius ? a.Radius - distance : a.Radius + distance;
                if (radius <= Eps)
                {
                    reason = "Odmak je veći od polumjera luka.";
                    return null;
                }

                return a with { Radius = radius };
            }

            case CadPolyline p:
                return OffsetPolyline(p, side, distance, out reason);

            case CadEllipse:
                reason = "OFFSET ne podržava elipsu.";
                return null;

            case CadSpline:
                reason = "OFFSET ne podržava SPLINE.";
                return null;

            default:
                reason = "OFFSET ne podržava entitet " + entity.TypeName + ".";
                return null;
        }
    }

    private static CadEntity? OffsetLine(CadLine l, CadPoint side, double distance, out string reason)
    {
        reason = string.Empty;
        var dx = l.End.X - l.Start.X;
        var dy = l.End.Y - l.Start.Y;
        var len = Math.Sqrt((dx * dx) + (dy * dy));
        if (len < Eps)
        {
            reason = "Dužina nulte duljine ne može se pomaknuti.";
            return null;
        }

        var nx = -dy / len;
        var ny = dx / len;
        var s = (((side.X - l.Start.X) * nx) + ((side.Y - l.Start.Y) * ny)) >= 0 ? 1.0 : -1.0;
        var ox = s * distance * nx;
        var oy = s * distance * ny;
        return l with
        {
            Start = new CadPoint(l.Start.X + ox, l.Start.Y + oy),
            End = new CadPoint(l.End.X + ox, l.End.Y + oy),
        };
    }

    private static CadPolyline? OffsetPolyline(CadPolyline p, CadPoint side, double distance, out string reason)
    {
        reason = string.Empty;
        var n = p.Vertices.Count;
        if (n < 2 || (p.Closed && n < 3))
        {
            reason = "Polilinija nema dovoljno vrhova.";
            return null;
        }

        if (p.Vertices.Any(v => Math.Abs(v.Bulge) > 1e-12))
        {
            reason = "OFFSET ne podržava polilinije s lukovima (bulge).";
            return null;
        }

        var m = p.Closed ? n : n - 1;
        var a = new CadPoint[m];
        var b = new CadPoint[m];
        var dir = new CadPoint[m];
        var normal = new CadPoint[m];
        for (var i = 0; i < m; i++)
        {
            a[i] = new CadPoint(p.Vertices[i].X, p.Vertices[i].Y);
            b[i] = new CadPoint(p.Vertices[(i + 1) % n].X, p.Vertices[(i + 1) % n].Y);
            var dx = b[i].X - a[i].X;
            var dy = b[i].Y - a[i].Y;
            var len = Math.Sqrt((dx * dx) + (dy * dy));
            if (len < Eps)
            {
                reason = "Polilinija ima segment nulte duljine.";
                return null;
            }

            dir[i] = new CadPoint(dx / len, dy / len);
            normal[i] = new CadPoint(-dir[i].Y, dir[i].X);
        }

        // Strana: određuje je najbliži segment (lijevo od smjera = +, desno = −), isto za sve segmente.
        var nearest = 0;
        var best = double.PositiveInfinity;
        for (var i = 0; i < m; i++)
        {
            var d = CadArcMath.DistanceToSegment(a[i], b[i], side);
            if (d < best)
            {
                best = d;
                nearest = i;
            }
        }

        var sign = (((side.X - a[nearest].X) * normal[nearest].X) + ((side.Y - a[nearest].Y) * normal[nearest].Y)) >= 0 ? 1.0 : -1.0;
        var shifted = new CadPoint[m]; // početak pomaknutog pravca i
        for (var i = 0; i < m; i++)
        {
            shifted[i] = new CadPoint(a[i].X + (sign * distance * normal[i].X), a[i].Y + (sign * distance * normal[i].Y));
        }

        var result = new CadVertex[n];
        for (var k = 0; k < n; k++)
        {
            CadPoint point;
            if (!p.Closed && k == 0)
            {
                point = shifted[0];
            }
            else if (!p.Closed && k == n - 1)
            {
                var last = m - 1;
                var len = Dist(a[last], b[last]);
                point = new CadPoint(shifted[last].X + (dir[last].X * len), shifted[last].Y + (dir[last].Y * len));
            }
            else
            {
                var previous = (k - 1 + m) % m;
                point = IntersectLines(shifted[previous], dir[previous], shifted[k % m], dir[k % m]);
            }

            result[k] = new CadVertex(point.X, point.Y, 0);
        }

        // Svaki pomaknuti segment mora zadržati smjer; inače se odmak „preklopio" (prevelik za oblik).
        for (var i = 0; i < m; i++)
        {
            var head = result[i];
            var tail = result[(i + 1) % n];
            if (((tail.X - head.X) * dir[i].X) + ((tail.Y - head.Y) * dir[i].Y) <= Eps)
            {
                reason = "Odmak je prevelik za ovu polilineju (segment bi nestao ili se preokrenuo).";
                return null;
            }
        }

        return new CadPolyline(p.Id, p.Layer, result, p.Closed);
    }

    private static CadPoint IntersectLines(CadPoint p1, CadPoint d1, CadPoint p2, CadPoint d2)
    {
        var cross = (d1.X * d2.Y) - (d1.Y * d2.X);
        if (Math.Abs(cross) < Eps)
        {
            return p2; // paralelno (kolinearni segmenti): pomaknuti početak drugog pravca
        }

        var t = (((p2.X - p1.X) * d2.Y) - ((p2.Y - p1.Y) * d2.X)) / cross;
        return new CadPoint(p1.X + (t * d1.X), p1.Y + (t * d1.Y));
    }

    private static double Dist(CadPoint a, CadPoint b)
        => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));
}
