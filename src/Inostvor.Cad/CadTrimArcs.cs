namespace Inostvor.Cad;

/// <summary>EXTEND za otvorene polilinije s lukovima (kraj-luk se produžuje po svojoj kružnici) i za eliptične lukove.</summary>
public static partial class CadTrim
{
    private static CadTrimResult ExtendPolylineArcs(CadPolyline p, CadPoint click, List<CadSnap.Prim> boundaries)
    {
        var v = p.Vertices;
        var n = v.Count;
        var first = new CadPoint(v[0].X, v[0].Y);
        var last = new CadPoint(v[n - 1].X, v[n - 1].Y);
        var atEnd = Hypot(click, last) < Hypot(click, first);
        var index = atEnd ? n - 2 : 0;
        var a = new CadPoint(v[index].X, v[index].Y);
        var b = new CadPoint(v[index + 1].X, v[index + 1].Y);
        var bulge = v[index].Bulge;
        var vertices = v.ToArray();

        if (Math.Abs(bulge) < 1e-12)
        {
            var anchor = atEnd ? a : b;
            var tip = atEnd ? b : a;
            if (!ExtendTip(anchor, tip, boundaries, out var moved))
            {
                return CadTrimResult.Fail("Nema ruba u smjeru produženja.");
            }

            var target = atEnd ? n - 1 : 0;
            vertices[target] = vertices[target] with { X = moved.X, Y = moved.Y };
            ApplyExtendWidths(vertices, index, Hypot(anchor, moved) / Hypot(anchor, tip), atEnd);
            return new CadTrimResult(true, null, [new CadPolyline(0, p.Layer, vertices, false)]);
        }

        var chord = Hypot(a, b);
        var theta = 4 * Math.Atan(bulge);
        var half = Math.Abs(theta) / 2;
        var radius = chord / (2 * Math.Sin(half));
        var nx = -(b.Y - a.Y) / chord;
        var ny = (b.X - a.X) / chord;
        var h = radius * Math.Cos(half) * (bulge > 0 ? 1 : -1);
        var center = new CadPoint(((a.X + b.X) / 2) + (nx * h), ((a.Y + b.Y) / 2) + (ny * h));
        var ccw = bulge > 0;
        var gap = TwoPi - Math.Abs(theta);
        if (gap < 1e-6)
        {
            return CadTrimResult.Fail("Luk je već pun krug.");
        }

        var a1 = Math.Atan2(a.Y - center.Y, a.X - center.X);
        var a2 = Math.Atan2(b.Y - center.Y, b.X - center.X);
        var circle = CadSnap.Prim.Arc(center, radius, 0, TwoPi);
        var best = double.PositiveInfinity;
        var points = new List<CadPoint>();
        foreach (var boundary in boundaries)
        {
            points.Clear();
            CadSnap.Intersect(circle, boundary, points);
            foreach (var q in points)
            {
                var phi = Math.Atan2(q.Y - center.Y, q.X - center.X);
                var delta = atEnd
                    ? Normalize(ccw ? phi - a2 : a2 - phi)
                    : Normalize(ccw ? a1 - phi : phi - a1);
                if (delta > 1e-7 && delta < gap - 1e-7 && delta < best)
                {
                    best = delta;
                }
            }
        }

        if (double.IsPositiveInfinity(best))
        {
            return CadTrimResult.Fail("Nema ruba u smjeru produženja.");
        }

        var newBulge = (ccw ? 1 : -1) * Math.Tan((Math.Abs(theta) + best) / 4);
        if (atEnd)
        {
            var angle = ccw ? a2 + best : a2 - best;
            vertices[n - 1] = vertices[n - 1] with { X = center.X + (radius * Math.Cos(angle)), Y = center.Y + (radius * Math.Sin(angle)) };
            vertices[n - 2] = vertices[n - 2] with { Bulge = newBulge };
        }
        else
        {
            var angle = ccw ? a1 - best : a1 + best;
            vertices[0] = vertices[0] with { X = center.X + (radius * Math.Cos(angle)), Y = center.Y + (radius * Math.Sin(angle)), Bulge = newBulge };
        }

        ApplyExtendWidths(vertices, index, (Math.Abs(theta) + best) / Math.Abs(theta), atEnd);
        return new CadTrimResult(true, null, [new CadPolyline(0, p.Layer, vertices, false)]);
    }

    /// <summary>
    /// Pravilo širine kod produženja: završni segment zadržava nagib suženja (širina se linearno nastavlja po duljini, kod luka po kutu),
    /// ali nikad ispod 0. Pravilo vrijedi za oba kraja; polilinija bez širine ostaje nepromijenjena.
    /// </summary>
    private static void ApplyExtendWidths(CadVertex[] vertices, int segment, double factor, bool atEnd)
    {
        var s = vertices[segment];
        if (s.StartWidth <= 0 && s.EndWidth <= 0)
        {
            return;
        }

        var (sw, ew) = CadPolylineEdit.ExtendedWidths(s, Math.Max(factor, 1), atEnd);
        vertices[segment] = s with { StartWidth = sw, EndWidth = ew };
    }

    /// <summary>Eliptični luk se produžuje s kraja bližeg kliku po svojoj elipsi do najbližeg ruba (ne preko početka luka).</summary>
    private static CadTrimResult ExtendEllipse(CadEllipse el, CadPoint click, List<CadSnap.Prim> boundaries)
    {
        if (el.IsFull)
        {
            return CadTrimResult.Fail("Elipsa je već puna.");
        }

        var a = el.MajorRadius;
        var b = el.MinorRadius;
        if (!(a > Eps) || !(b > Eps))
        {
            return CadTrimResult.Fail("Elipsa nulte veličine.");
        }

        var e1x = el.MajorAxisEnd.X / a;
        var e1y = el.MajorAxisEnd.Y / a;
        var sweep = el.SweepRadians;
        var start = el.StartParameter;
        var atEnd = Hypot(click, el.PointAt(start + sweep)) < Hypot(click, el.PointAt(start));
        var gap = TwoPi - sweep;
        var anchor = atEnd ? start + sweep : start;
        var direction = atEnd ? 1.0 : -1.0;
        const int Steps = 720;
        var best = double.PositiveInfinity;
        var points = new List<CadPoint>();
        var previous = el.PointAt(anchor);
        for (var i = 1; i <= Steps; i++)
        {
            var next = el.PointAt(anchor + (direction * gap * i / Steps));
            var segment = CadSnap.Prim.Seg(previous, next);
            foreach (var boundary in boundaries)
            {
                points.Clear();
                CadSnap.Intersect(segment, boundary, points);
                foreach (var q in points)
                {
                    var dx = q.X - el.Center.X;
                    var dy = q.Y - el.Center.Y;
                    var u = (dx * e1x) + (dy * e1y);
                    var w = (-dx * e1y) + (dy * e1x);
                    var t = Math.Atan2(w / b, u / a);
                    var delta = Normalize(direction > 0 ? t - anchor : anchor - t);
                    if (delta > 1e-7 && delta < gap - 1e-7 && delta < best)
                    {
                        best = delta;
                    }
                }
            }

            previous = next;
        }

        if (double.IsPositiveInfinity(best))
        {
            return CadTrimResult.Fail("Nema ruba u smjeru produženja.");
        }

        var extended = atEnd
            ? el with { Id = 0, EndParameter = start + sweep + best }
            : el with { Id = 0, StartParameter = start - best, EndParameter = start + sweep };
        return new CadTrimResult(true, null, [extended]);
    }
}
