namespace Inostvor.Cad;

/// <summary>
/// OFFSET: paralelna kopija entiteta na zadanoj udaljenosti, na strani točke <c>side</c>. Podržano: dužina, kružnica, luk i polilinija
/// (i s lukovima, vidi CadOffsetArcs: susjedni pomaknuti segmenti se sijeku, inače ravna spojnica). Elipsa (i eliptični luk) se pomiče kao u AutoCAD-u: nova elipsa istog središta i smjera osi s poluosima ±odmak. SPLINE se pomiče kao novi spline kroz točke pomaknute po normali. Polilinija s lukovima nije podržana; razlog
/// se vraća kao tekst, a rezultat je <c>null</c>. Rezultat zadržava Id i sloj izvora (naredba ga dodaje kao novi entitet).
/// </summary>
public static partial class CadOffset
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

            case CadConstructionLine g:
            {
                var u = g.Unit;
                var s = (((side.X - g.Origin.X) * -u.Y) + ((side.Y - g.Origin.Y) * u.X)) >= 0 ? 1.0 : -1.0;
                return g with { Origin = new CadPoint(g.Origin.X - (s * distance * u.Y), g.Origin.Y + (s * distance * u.X)) };
            }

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

            case CadEllipse el:
                return OffsetEllipse(el, side, distance, out reason);

            case CadSpline sp:
                return OffsetSpline(sp, side, distance, out reason);

            default:
                reason = "OFFSET ne podržava entitet " + entity.TypeName + ".";
                return null;
        }
    }

    /// <summary>
    /// SPLINE: paralelna krivulja je opet spline kroz točke pomaknute po normali (kao u AutoCAD-u, približno): krivulja se uzorkuje po duljini,
    /// svaka točka pomakne za odmak na strani <paramref name="side"/>, a kroz njih se provlači novi kubični spline s istim tangentama na krajevima.
    /// </summary>
    private static CadSpline? OffsetSpline(CadSpline sp, CadPoint side, double distance, out string reason)
    {
        reason = string.Empty;
        if (!CadNurbs.TryValidate(sp, out var invalid))
        {
            reason = invalid + " Objekt je ostao nepromijenjen.";
            return null;
        }

        var ring = CadNurbs.IsGeometricallyClosed(sp);
        var source = sp.Approximation;
        if (source.Count < 2)
        {
            reason = "Spline nema dovoljno točaka.";
            return null;
        }

        var cumulative = new double[source.Count];
        for (var i = 1; i < source.Count; i++)
        {
            cumulative[i] = cumulative[i - 1] + Dist(source[i - 1], source[i]);
        }

        var total = cumulative[^1];
        if (total < Eps)
        {
            reason = "Spline nulte duljine ne može se pomaknuti.";
            return null;
        }

        var count = Math.Clamp(source.Count, 8, 120);
        var samples = new List<CadPoint>(count + 1);
        var cursor = 1;
        for (var k = 0; k <= (ring ? count - 1 : count); k++)
        {
            var target = total * k / count;
            while (cursor < source.Count - 1 && cumulative[cursor] < target)
            {
                cursor++;
            }

            var span = cumulative[cursor] - cumulative[cursor - 1];
            var t = span < Eps ? 0 : Math.Clamp((target - cumulative[cursor - 1]) / span, 0, 1);
            samples.Add(new CadPoint(
                source[cursor - 1].X + (t * (source[cursor].X - source[cursor - 1].X)),
                source[cursor - 1].Y + (t * (source[cursor].Y - source[cursor - 1].Y))));
        }

        CadPoint Tangent(int i)
        {
            var a = samples[ring ? (i - 1 + samples.Count) % samples.Count : Math.Max(i - 1, 0)];
            var b = samples[ring ? (i + 1) % samples.Count : Math.Min(i + 1, samples.Count - 1)];
            var len = Dist(a, b);
            return len < Eps ? new CadPoint(1, 0) : new CadPoint((b.X - a.X) / len, (b.Y - a.Y) / len);
        }

        // Strana: predznak prema najbližoj točki uzorka.
        var nearest = 0;
        for (var i = 1; i < samples.Count; i++)
        {
            if (Dist(samples[i], side) < Dist(samples[nearest], side))
            {
                nearest = i;
            }
        }

        var tn = Tangent(nearest);
        var sign = (((side.X - samples[nearest].X) * -tn.Y) + ((side.Y - samples[nearest].Y) * tn.X)) >= 0 ? 1.0 : -1.0;
        var shifted = new List<CadPoint>(samples.Count);
        for (var i = 0; i < samples.Count; i++)
        {
            var tg = Tangent(i);
            shifted.Add(new CadPoint(samples[i].X + (sign * distance * -tg.Y), samples[i].Y + (sign * distance * tg.X)));
        }

        if (!CadSplineFit.TryFit(sp.Layer, shifted, ring, Tangent(0), ring ? null : Tangent(samples.Count - 1), out var result, out var error) || result is null)
        {
            reason = error ?? "Paralelna krivulja nije moguća.";
            return null;
        }

        return CadEntityStyle.CopyFrom(result with { Id = sp.Id }, sp);
    }

    private static CadEllipse? OffsetEllipse(CadEllipse el, CadPoint side, double distance, out string reason)
    {
        reason = string.Empty;
        var a = el.MajorRadius;
        var b = el.MinorRadius;
        if (!(a > Eps) || !(b > Eps))
        {
            reason = "Elipsa nulte veličine ne može se pomaknuti.";
            return null;
        }

        var dx = side.X - el.Center.X;
        var dy = side.Y - el.Center.Y;
        var u = ((dx * el.MajorAxisEnd.X) + (dy * el.MajorAxisEnd.Y)) / a;
        var v = ((-dx * el.MajorAxisEnd.Y) + (dy * el.MajorAxisEnd.X)) / a;
        var inside = ((u * u) / (a * a)) + ((v * v) / (b * b)) < 1;
        var newA = inside ? a - distance : a + distance;
        var newB = inside ? b - distance : b + distance;
        if (newA <= Eps || newB <= Eps)
        {
            reason = "Odmak je veći od poluosi elipse.";
            return null;
        }

        var k = newA / a;
        return el with { MajorAxisEnd = new CadPoint(el.MajorAxisEnd.X * k, el.MajorAxisEnd.Y * k), Ratio = newB / newA };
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
            return OffsetPolylineArcs(p, side, distance, out reason);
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

            // Širine segmenta prenose se nepromijenjene (os se pomiče, debljina ostaje).
            result[k] = new CadVertex(point.X, point.Y, 0, p.Vertices[k].StartWidth, p.Vertices[k].EndWidth);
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

        return CadEntityStyle.CopyFrom(new CadPolyline(p.Id, p.Layer, result, p.Closed), p);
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
