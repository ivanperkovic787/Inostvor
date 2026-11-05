namespace Inostvor.Cad;

/// <summary>
/// FILLET s lukovima i kružnicama (kao AutoCAD): središte zaobljenja je sjecište paralela/koncentričnih kružnica pomaknutih za polumjer;
/// od mogućih rješenja bira se ono čije su dodirne točke najbliže klikovima. Dužine se skraćuju/produžuju do dodirne točke, luk se skraćuje
/// na strani klika (ili produžuje), kružnica ostaje cijela. Polilinije s lukovima zaobljuju se vrh po vrh.
/// </summary>
public static partial class CadCorners
{
    private sealed record Curve(bool IsLine, double X, double Y, double Dx, double Dy, double R);

    private sealed record Segment(CadPoint P1, CadPoint P2, double Bulge, Curve Curve, double Length, double StartAngle, double Sweep);

    private static Curve? ToCurve(CadEntity entity)
    {
        switch (entity)
        {
            case CadLine line:
            {
                var u = Unit(line.Start, line.End);
                return u is null ? null : new Curve(true, line.Start.X, line.Start.Y, u.Value.X, u.Value.Y, 0);
            }

            case CadArc arc:
                return new Curve(false, arc.Center.X, arc.Center.Y, 0, 0, arc.Radius);
            case CadCircle circle:
                return new Curve(false, circle.Center.X, circle.Center.Y, 0, 0, circle.Radius);
            default:
                return null;
        }
    }

    private static CadCornerResult FilletCurves(CadEntity first, CadPoint pickFirst, CadEntity second, CadPoint pickSecond, double radius, bool trim)
    {
        if (first.Id != 0 && first.Id == second.Id)
        {
            return CadCornerResult.Fail("Odaberite dva različita objekta.");
        }

        var ca = ToCurve(first);
        var cb = ToCurve(second);
        if (ca is null || cb is null)
        {
            return CadCornerResult.Fail("Zaobljenje podržava dužine, lukove, kružnice i polilinije.");
        }

        if (!TryFilletCenter(ca, pickFirst, cb, pickSecond, radius, out var ta, out var tb, out var center))
        {
            return CadCornerResult.Fail("Zaobljenje nije moguće s ovim objektima i polumjerom.");
        }

        var replace = new List<CadEntity>();
        if (trim)
        {
            var na = TrimAt(first, pickFirst, ta);
            var nb = TrimAt(second, pickSecond, tb);
            if (na is null || nb is null)
            {
                return CadCornerResult.Fail("Dodirna točka pada izvan objekta (polumjer je prevelik).");
            }

            if (!ReferenceEquals(na, first))
            {
                replace.Add(na);
            }

            if (!ReferenceEquals(nb, second))
            {
                replace.Add(nb);
            }
        }

        var add = new List<CadEntity>();
        if (radius > Eps)
        {
            var a1 = AngleDegrees(center, ta);
            var a2 = AngleDegrees(center, tb);
            var ccw = Wrap360(a2 - a1);
            var arc = ccw <= 180.0
                ? new CadArc(0, first.Layer, center, radius, a1, a2)
                : new CadArc(0, first.Layer, center, radius, a2, a1);
            add.Add(CadEntityStyle.CopyFrom(arc, first));
        }

        return new CadCornerResult(true, null, replace, add);
    }

    /// <summary>Pronalazi središte zaobljenja i dodirne točke na obje krivulje (polumjer 0 daje sjecište).</summary>
    private static bool TryFilletCenter(Curve a, CadPoint pickA, Curve b, CadPoint pickB, double r, out CadPoint ta, out CadPoint tb, out CadPoint center)
    {
        ta = default;
        tb = default;
        center = default;
        var candidates = new List<CadPoint>();
        foreach (var oa in Offsets(a, r))
        {
            foreach (var ob in Offsets(b, r))
            {
                Intersections(oa, ob, candidates);
            }
        }

        var best = double.MaxValue;
        var found = false;
        foreach (var c in candidates)
        {
            var pa = TangentPoint(a, c, r);
            var pb = TangentPoint(b, c, r);
            var score = Distance(pa, pickA) + Distance(pb, pickB);
            if (score < best - 1e-12)
            {
                best = score;
                ta = pa;
                tb = pb;
                center = c;
                found = true;
            }
        }

        return found;
    }

    private static IEnumerable<Curve> Offsets(Curve c, double r)
    {
        if (c.IsLine)
        {
            yield return c with { X = c.X - (c.Dy * r), Y = c.Y + (c.Dx * r) };
            yield return c with { X = c.X + (c.Dy * r), Y = c.Y - (c.Dx * r) };
        }
        else
        {
            yield return c with { R = c.R + r };
            yield return c with { R = Math.Abs(c.R - r) };
        }
    }

    private static void Intersections(Curve a, Curve b, List<CadPoint> into)
    {
        if (a.IsLine && b.IsLine)
        {
            var cross = (a.Dx * b.Dy) - (a.Dy * b.Dx);
            if (Math.Abs(cross) < 1e-9)
            {
                return;
            }

            var t = (((b.X - a.X) * b.Dy) - ((b.Y - a.Y) * b.Dx)) / cross;
            into.Add(new CadPoint(a.X + (a.Dx * t), a.Y + (a.Dy * t)));
        }
        else if (a.IsLine)
        {
            LineCircle(a, b, into);
        }
        else if (b.IsLine)
        {
            LineCircle(b, a, into);
        }
        else
        {
            CircleCircle(a, b, into);
        }
    }

    private static void LineCircle(Curve line, Curve circle, List<CadPoint> into)
    {
        var t0 = ((circle.X - line.X) * line.Dx) + ((circle.Y - line.Y) * line.Dy);
        var cx = line.X + (line.Dx * t0);
        var cy = line.Y + (line.Dy * t0);
        var h = Math.Sqrt(((circle.X - cx) * (circle.X - cx)) + ((circle.Y - cy) * (circle.Y - cy)));
        if (h > circle.R + 1e-9)
        {
            return;
        }

        var w = Math.Sqrt(Math.Max(0, (circle.R * circle.R) - (h * h)));
        into.Add(new CadPoint(cx + (line.Dx * w), cy + (line.Dy * w)));
        if (w > 1e-9)
        {
            into.Add(new CadPoint(cx - (line.Dx * w), cy - (line.Dy * w)));
        }
    }

    private static void CircleCircle(Curve a, Curve b, List<CadPoint> into)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var d = Math.Sqrt((dx * dx) + (dy * dy));
        if (d < 1e-9 || d > a.R + b.R + 1e-9 || d < Math.Abs(a.R - b.R) - 1e-9)
        {
            return;
        }

        var along = ((a.R * a.R) - (b.R * b.R) + (d * d)) / (2 * d);
        var h = Math.Sqrt(Math.Max(0, (a.R * a.R) - (along * along)));
        var mx = a.X + (dx / d * along);
        var my = a.Y + (dy / d * along);
        into.Add(new CadPoint(mx - (dy / d * h), my + (dx / d * h)));
        if (h > 1e-9)
        {
            into.Add(new CadPoint(mx + (dy / d * h), my - (dx / d * h)));
        }
    }

    /// <summary>Točka na krivulji u kojoj je dodiruje zaobljenje sa središtem <paramref name="c"/> i polumjerom <paramref name="r"/>.</summary>
    private static CadPoint TangentPoint(Curve curve, CadPoint c, double r)
    {
        if (curve.IsLine)
        {
            var t = ((c.X - curve.X) * curve.Dx) + ((c.Y - curve.Y) * curve.Dy);
            return new CadPoint(curve.X + (curve.Dx * t), curve.Y + (curve.Dy * t));
        }

        var ux = c.X - curve.X;
        var uy = c.Y - curve.Y;
        var len = Math.Sqrt((ux * ux) + (uy * uy));
        if (len < 1e-12)
        {
            return new CadPoint(curve.X + curve.R, curve.Y);
        }

        ux /= len;
        uy /= len;
        var p1 = new CadPoint(curve.X + (ux * curve.R), curve.Y + (uy * curve.R));
        var p2 = new CadPoint(curve.X - (ux * curve.R), curve.Y - (uy * curve.R));
        return Math.Abs(Distance(p1, c) - r) <= Math.Abs(Distance(p2, c) - r) ? p1 : p2;
    }

    /// <summary>Skraćuje/produžuje objekt do točke <paramref name="t"/> zadržavajući stranu klika; kružnica ostaje, <c>null</c> kad točka pada izvan.</summary>
    private static CadEntity? TrimAt(CadEntity entity, CadPoint pick, CadPoint t)
    {
        switch (entity)
        {
            case CadLine line:
            {
                var u = Unit(line.Start, line.End);
                if (u is null)
                {
                    return null;
                }

                var d = u.Value;
                var length = Dot(line.End, line.Start, d);
                var pt = Dot(t, line.Start, d);
                var pp = Dot(pick, line.Start, d);
                var keepEnd = Math.Abs(pp - pt) < Eps ? length - pt >= pt : pp > pt;
                if (keepEnd)
                {
                    return length - pt > Eps ? line with { Start = t } : null;
                }

                return pt > Eps ? line with { End = t } : null;
            }

            case CadArc arc:
            {
                var sweep = arc.SweepRadians * 180.0 / Math.PI;
                var tau = Wrap360(AngleDegrees(arc.Center, t) - arc.StartAngle);
                var pk = Wrap360(AngleDegrees(arc.Center, pick) - arc.StartAngle);
                double from;
                double to;
                if (tau <= sweep + 1e-7)
                {
                    if (pk < tau)
                    {
                        from = 0;
                        to = tau;
                    }
                    else
                    {
                        from = tau;
                        to = sweep;
                    }
                }
                else if (tau - sweep <= 360.0 - tau)
                {
                    from = 0;
                    to = tau;
                }
                else
                {
                    from = tau - 360.0;
                    to = sweep;
                }

                if (to - from < 1e-7)
                {
                    return null;
                }

                return arc with { StartAngle = Wrap360(arc.StartAngle + from), EndAngle = Wrap360(arc.StartAngle + to) };
            }

            case CadSpline spline:
                return SplineTrimAt(spline, pick, t);
            case CadEllipse ellipse:
                return EllipseTrimAt(ellipse, pick, t);
            default:
                return entity;
        }
    }

    /// <summary>Eliptični luk: ostaje dio sa strane klika (ili se produži bliži kraj do dodirne točke); puna elipsa ostaje netaknuta.</summary>
    private static CadEllipse? EllipseTrimAt(CadEllipse el, CadPoint pick, CadPoint t)
    {
        if (el.IsFull)
        {
            return el;
        }

        var a = el.MajorRadius;
        var b = el.MinorRadius;
        if (!(a > Eps) || !(b > Eps))
        {
            return null;
        }

        const double Tau = 2 * Math.PI;
        var e1x = el.MajorAxisEnd.X / a;
        var e1y = el.MajorAxisEnd.Y / a;
        var start = el.StartParameter;
        var sweep = el.SweepRadians;

        double Relative(CadPoint q)
        {
            var dx = q.X - el.Center.X;
            var dy = q.Y - el.Center.Y;
            var u = ((dx * e1x) + (dy * e1y)) / a;
            var w = ((-dx * e1y) + (dy * e1x)) / b;
            var d = (Math.Atan2(w, u) - start) % Tau;
            return d < 0 ? d + Tau : d;
        }

        var tau = Relative(t);
        var pk = Relative(pick);
        double from;
        double to;
        if (tau <= sweep + 1e-7)
        {
            if (pk < tau)
            {
                from = 0;
                to = tau;
            }
            else
            {
                from = tau;
                to = sweep;
            }
        }
        else if (tau - sweep <= Tau - tau)
        {
            from = 0;
            to = tau;
        }
        else
        {
            from = tau - Tau;
            to = sweep;
        }

        return to - from < 1e-7 ? null : el with { StartParameter = start + from, EndParameter = start + to };
    }

    private static double Wrap360(double degrees)
    {
        var d = degrees % 360.0;
        return d < 0 ? d + 360.0 : d;
    }

    // ------------------------------------------------------------------------------------------------ polilinija s lukovima

    private static CadCornerResult FilletPolylineWithArcs(CadPolyline p, double radius, out int count)
    {
        count = 0;
        var v = p.Vertices;
        var n = v.Count;
        if (n < 3)
        {
            return CadCornerResult.Fail("Polilinija nema vrhova za obradu.");
        }

        var segCount = p.Closed ? n : n - 1;
        var segs = new Segment?[segCount];
        for (var s = 0; s < segCount; s++)
        {
            segs[s] = MakeSegment(v[s], v[(s + 1) % n]);
            if (segs[s] is null)
            {
                return CadCornerResult.Fail("Polilinija ima segment nulte duljine.");
            }
        }

        var active = new bool[n];
        var ta = new CadPoint[n];
        var tb = new CadPoint[n];
        var filletBulge = new double[n];
        for (var i = 0; i < n; i++)
        {
            if (!p.Closed && (i == 0 || i == n - 1))
            {
                continue;
            }

            var prev = segs[(i - 1 + segCount) % segCount]!;
            var next = segs[i % segCount]!;
            var pickPrev = PointAt(prev, 0.9);
            var pickNext = PointAt(next, 0.1);
            if (!TryFilletCenter(prev.Curve, pickPrev, next.Curve, pickNext, radius, out var a, out var b, out var c) || Distance(a, b) < 1e-7)
            {
                continue;
            }

            var cross = ((a.X - c.X) * (b.Y - c.Y)) - ((a.Y - c.Y) * (b.X - c.X));
            var dot = ((a.X - c.X) * (b.X - c.X)) + ((a.Y - c.Y) * (b.Y - c.Y));
            var angle = Math.Atan2(Math.Abs(cross), dot);
            ta[i] = a;
            tb[i] = b;
            filletBulge[i] = Math.Tan(angle / 4) * (cross >= 0 ? 1 : -1);
            active[i] = true;
        }

        var startParam = new double[segCount];
        var endParam = new double[segCount];
        for (var guard = 0; guard < n * 2; guard++)
        {
            var changed = false;
            for (var s = 0; s < segCount; s++)
            {
                var i = s;
                var j = (s + 1) % n;
                var seg = segs[s]!;
                startParam[s] = active[i] ? ParamOf(seg, tb[i]) : 0;
                endParam[s] = active[j] ? ParamOf(seg, ta[j]) : 1;
                if (active[i] && (startParam[s] < -1e-7 || startParam[s] > 1 + 1e-7))
                {
                    active[i] = false;
                    changed = true;
                }
                else if (active[j] && (endParam[s] < -1e-7 || endParam[s] > 1 + 1e-7))
                {
                    active[j] = false;
                    changed = true;
                }
                else if (endParam[s] - startParam[s] < 1e-9)
                {
                    active[active[j] ? j : i] = false;
                    changed = true;
                }
            }

            if (!changed)
            {
                break;
            }
        }

        for (var i = 0; i < n; i++)
        {
            if (active[i])
            {
                count++;
            }
        }

        if (count == 0)
        {
            return CadCornerResult.Fail("Nijedan vrh nije zaobljen (polumjer je prevelik ili su vrhovi tangentni).");
        }

        var result = new List<CadVertex>();
        for (var s = 0; s < segCount; s++)
        {
            var i = s;
            var j = (s + 1) % n;
            var seg = segs[s]!;
            var start = active[i] ? tb[i] : seg.P1;
            var bulge = 0.0;
            if (Math.Abs(seg.Bulge) > 1e-12)
            {
                var sign = seg.Bulge > 0 ? 1.0 : -1.0;
                bulge = sign * Math.Tan(Math.Abs(seg.Sweep) * (endParam[s] - startParam[s]) / 4);
            }

            // Širine: segment zadržava svoj raspon skraćen na preostali dio; luk zaobljenja prelazi s njegove završne na početnu širinu sljedećeg segmenta.
            var w0 = CadPolylineEdit.LerpWidth(v[s].StartWidth, v[s].EndWidth, startParam[s]);
            var w1 = CadPolylineEdit.LerpWidth(v[s].StartWidth, v[s].EndWidth, endParam[s]);
            result.Add(new CadVertex(start.X, start.Y, bulge, w0, w1));
            if (active[j])
            {
                var next = (s + 1) % segCount;
                var nextStart = CadPolylineEdit.LerpWidth(v[next].StartWidth, v[next].EndWidth, startParam[next]);
                result.Add(new CadVertex(ta[j].X, ta[j].Y, filletBulge[j], w1, nextStart));
            }
        }

        if (!p.Closed)
        {
            result.Add(new CadVertex(v[n - 1].X, v[n - 1].Y, 0));
        }

        var updated = CadEntityStyle.CopyFrom(new CadPolyline(p.Id, p.Layer, result, p.Closed), p);
        return new CadCornerResult(true, null, [updated], []);
    }

    private static Segment? MakeSegment(CadVertex from, CadVertex to)
    {
        var p1 = new CadPoint(from.X, from.Y);
        var p2 = new CadPoint(to.X, to.Y);
        var length = Distance(p1, p2);
        if (length < Eps)
        {
            return null;
        }

        if (Math.Abs(from.Bulge) <= 1e-12)
        {
            var u = Unit(p1, p2)!.Value;
            return new Segment(p1, p2, 0, new Curve(true, p1.X, p1.Y, u.X, u.Y, 0), length, 0, 0);
        }

        if (!CadArcMath.TryBulgeArc(p1, p2, from.Bulge, out var cx, out var cy, out var r, out _, out _))
        {
            return null;
        }

        var startAngle = Math.Atan2(p1.Y - cy, p1.X - cx);
        var sweep = 4 * Math.Atan(from.Bulge);
        return new Segment(p1, p2, from.Bulge, new Curve(false, cx, cy, 0, 0, r), length, startAngle, sweep);
    }

    /// <summary>Položaj točke na segmentu kao udio 0..1 duž segmenta (luk: udio obuhvaćenog kuta).</summary>
    private static double ParamOf(Segment seg, CadPoint pt)
    {
        if (seg.Curve.IsLine)
        {
            return Dot(pt, seg.P1, new CadPoint(seg.Curve.Dx, seg.Curve.Dy)) / seg.Length;
        }

        var sign = seg.Sweep > 0 ? 1.0 : -1.0;
        var f = (sign * (Math.Atan2(pt.Y - seg.Curve.Y, pt.X - seg.Curve.X) - seg.StartAngle)) % (2 * Math.PI);
        if (f < 0)
        {
            f += 2 * Math.PI;
        }

        return f / Math.Abs(seg.Sweep);
    }

    private static CadPoint PointAt(Segment seg, double fraction)
    {
        if (seg.Curve.IsLine)
        {
            return new CadPoint(seg.P1.X + ((seg.P2.X - seg.P1.X) * fraction), seg.P1.Y + ((seg.P2.Y - seg.P1.Y) * fraction));
        }

        var angle = seg.StartAngle + (seg.Sweep * fraction);
        return new CadPoint(seg.Curve.X + (seg.Curve.R * Math.Cos(angle)), seg.Curve.Y + (seg.Curve.R * Math.Sin(angle)));
    }
}
