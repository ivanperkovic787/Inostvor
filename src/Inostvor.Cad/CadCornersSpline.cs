namespace Inostvor.Cad;

/// <summary>
/// FILLET sa SPLINE-om: središte zaobljenja traži se numerički kao točka na paraleli (± polumjer) jedne krivulje koja je od druge udaljena
/// točno polumjer; od rješenja bira se ono čije su dodirne točke najbliže klikovima. Spline se reže na dodirnoj točki (strana klika),
/// ostali objekti kao i inače.
/// </summary>
public static partial class CadCorners
{
    private sealed record Offsettable(Func<double, List<List<CadPoint>>> Paths, Func<CadPoint, double> Distance, Func<CadPoint, CadPoint> Nearest);

    private static Offsettable? ToOffsettable(CadEntity entity, double extent)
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
                return new Offsettable(
                    r =>
                    [
                        Straight(line.Start, d, -(extent), extent, -d.Y * r, d.X * r),
                        Straight(line.Start, d, -(extent), extent, d.Y * r, -d.X * r),
                    ],
                    c => Math.Abs(((c.X - line.Start.X) * d.Y) - ((c.Y - line.Start.Y) * d.X)),
                    c =>
                    {
                        var t = ((c.X - line.Start.X) * d.X) + ((c.Y - line.Start.Y) * d.Y);
                        return new CadPoint(line.Start.X + (d.X * t), line.Start.Y + (d.Y * t));
                    });
            }

            case CadCircle or CadArc:
            {
                var center = entity is CadCircle ci ? ci.Center : ((CadArc)entity).Center;
                var radius = entity is CadCircle cc ? cc.Radius : ((CadArc)entity).Radius;
                return new Offsettable(
                    r => [Ring(center, radius + r), Ring(center, Math.Abs(radius - r))],
                    c => Math.Abs(Distance(c, center) - radius),
                    c =>
                    {
                        var len = Distance(c, center);
                        return len < 1e-12
                            ? new CadPoint(center.X + radius, center.Y)
                            : new CadPoint(center.X + ((c.X - center.X) / len * radius), center.Y + ((c.Y - center.Y) / len * radius));
                    });
            }

            case CadSpline spline when CadNurbs.TryValidate(spline, out _):
            {
                var samples = CadSplineOps.SampleWithParams(spline);
                return new Offsettable(
                    r => [SplineSide(samples, r, extent), SplineSide(samples, -r, extent)],
                    c => spline.DistanceTo(c),
                    c => CadSplineOps.PointAt(spline, CadSplineOps.ParamOf(samples, c)));
            }

            case CadEllipse ellipse when ellipse.MajorRadius > Eps && ellipse.MinorRadius > Eps:
            {
                var full = ellipse with { StartParameter = 0, EndParameter = 2 * Math.PI };
                const int count = 720;
                var samples = new List<(CadPoint P, double U)>(count + 1);
                for (var i = 0; i <= count; i++)
                {
                    var t = 2 * Math.PI * i / count;
                    samples.Add((full.PointAt(t), t));
                }

                return new Offsettable(
                    r => [SplineSide(samples, r, extent), SplineSide(samples, -r, extent)],
                    c => full.DistanceTo(c),
                    c => EllipseNearest(full, samples, c));
            }

            default:
                return null;
        }
    }

    private static CadPoint EllipseNearest(CadEllipse full, List<(CadPoint P, double U)> samples, CadPoint c)
    {
        var bestIndex = 0;
        for (var i = 1; i < samples.Count; i++)
        {
            if (Distance(samples[i].P, c) < Distance(samples[bestIndex].P, c))
            {
                bestIndex = i;
            }
        }

        var step = 2 * Math.PI / (samples.Count - 1);
        var lo = samples[bestIndex].U - step;
        var hi = samples[bestIndex].U + step;
        for (var iteration = 0; iteration < 60; iteration++)
        {
            var m1 = lo + ((hi - lo) / 3);
            var m2 = hi - ((hi - lo) / 3);
            if (Distance(full.PointAt(m1), c) < Distance(full.PointAt(m2), c))
            {
                hi = m2;
            }
            else
            {
                lo = m1;
            }
        }

        return full.PointAt((lo + hi) / 2);
    }

    private static List<CadPoint> Straight(CadPoint origin, CadPoint dir, double from, double to, double ox, double oy)
    {
        const int steps = 2000;
        var list = new List<CadPoint>(steps + 1);
        for (var i = 0; i <= steps; i++)
        {
            var t = from + ((to - from) * i / steps);
            list.Add(new CadPoint(origin.X + (dir.X * t) + ox, origin.Y + (dir.Y * t) + oy));
        }

        return list;
    }

    private static List<CadPoint> Ring(CadPoint center, double radius)
    {
        const int steps = 1440;
        var list = new List<CadPoint>(steps + 1);
        for (var i = 0; i <= steps; i++)
        {
            var angle = 2 * Math.PI * i / steps;
            list.Add(new CadPoint(center.X + (radius * Math.Cos(angle)), center.Y + (radius * Math.Sin(angle))));
        }

        return list;
    }

    /// <summary>Paralela splinea na udaljenosti <paramref name="offset"/> (predznak = strana), zgusnuta radi traženja nultočaka.</summary>
    private static List<CadPoint> SplineSide(List<(CadPoint P, double U)> samples, double offset, double extent)
    {
        var shifted = new List<CadPoint>(samples.Count);
        for (var i = 0; i < samples.Count; i++)
        {
            var a = samples[Math.Max(i - 1, 0)].P;
            var b = samples[Math.Min(i + 1, samples.Count - 1)].P;
            var len = Distance(a, b);
            var tx = len < Eps ? 1 : (b.X - a.X) / len;
            var ty = len < Eps ? 0 : (b.Y - a.Y) / len;
            shifted.Add(new CadPoint(samples[i].P.X - (ty * offset), samples[i].P.Y + (tx * offset)));
        }

        var dense = new List<CadPoint> { shifted[0] };
        var step = Math.Max(extent / 1500.0, 1e-9);
        for (var i = 1; i < shifted.Count; i++)
        {
            var gap = Distance(shifted[i - 1], shifted[i]);
            var pieces = Math.Max(1, (int)Math.Ceiling(gap / step));
            for (var k = 1; k <= pieces; k++)
            {
                var t = (double)k / pieces;
                dense.Add(new CadPoint(
                    shifted[i - 1].X + ((shifted[i].X - shifted[i - 1].X) * t),
                    shifted[i - 1].Y + ((shifted[i].Y - shifted[i - 1].Y) * t)));
            }
        }

        return dense;
    }

    private static CadCornerResult FilletSpline(CadEntity first, CadPoint pickFirst, CadEntity second, CadPoint pickSecond, double radius, bool trim)
    {
        if (first.Id != 0 && first.Id == second.Id)
        {
            return CadCornerResult.Fail("Odaberite dva različita objekta.");
        }

        if (!(radius > Eps))
        {
            return CadCornerResult.Fail("Zaobljenje splinea traži polumjer veći od nule.");
        }

        var boundsA = first.Bounds;
        var boundsB = second.Bounds;
        var diagonal = Math.Max(
            Math.Sqrt(Math.Pow(boundsA.MaxX - boundsA.MinX, 2) + Math.Pow(boundsA.MaxY - boundsA.MinY, 2)),
            Math.Sqrt(Math.Pow(boundsB.MaxX - boundsB.MinX, 2) + Math.Pow(boundsB.MaxY - boundsB.MinY, 2)));
        var extent = Math.Max(1.0, (diagonal * 3) + (radius * 4));
        var oa = ToOffsettable(first, extent);
        var ob = ToOffsettable(second, extent);
        if (oa is null || ob is null)
        {
            return CadCornerResult.Fail("Zaobljenje podržava dužine, lukove, kružnice, elipse i splineove nacrtane naredbom SPLINE.");
        }

        var candidates = new List<CadPoint>();
        foreach (var path in oa.Paths(radius))
        {
            CollectRoots(path, ob.Distance, radius, candidates);
        }

        var best = double.MaxValue;
        var found = false;
        CadPoint ta = default;
        CadPoint tb = default;
        CadPoint center = default;
        var tolerance = (radius * 1e-3) + (extent * 1e-7);
        foreach (var c in candidates)
        {
            var pa = oa.Nearest(c);
            var pb = ob.Nearest(c);
            if (Math.Abs(Distance(c, pa) - radius) > tolerance || Math.Abs(Distance(c, pb) - radius) > tolerance)
            {
                continue;
            }

            var score = Distance(pa, pickFirst) + Distance(pb, pickSecond);
            if (score < best)
            {
                best = score;
                ta = pa;
                tb = pb;
                center = c;
                found = true;
            }
        }

        if (!found)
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

        var a1 = AngleDegrees(center, ta);
        var a2 = AngleDegrees(center, tb);
        var arc = Wrap360(a2 - a1) <= 180.0
            ? new CadArc(0, first.Layer, center, radius, a1, a2)
            : new CadArc(0, first.Layer, center, radius, a2, a1);
        return new CadCornerResult(true, null, replace, [CadEntityStyle.CopyFrom(arc, first)]);
    }

    /// <summary>Točke na lomljenoj liniji u kojima je udaljenost do druge krivulje jednaka <paramref name="r"/> (promjena predznaka + raspolavljanje).</summary>
    private static void CollectRoots(List<CadPoint> path, Func<CadPoint, double> distance, double r, List<CadPoint> into)
    {
        var previous = distance(path[0]) - r;
        for (var i = 1; i < path.Count; i++)
        {
            var current = distance(path[i]) - r;
            if ((previous < 0) != (current < 0) || Math.Abs(previous) < 1e-12)
            {
                var lo = path[i - 1];
                var hi = path[i];
                var gLo = previous;
                for (var iteration = 0; iteration < 50; iteration++)
                {
                    var mid = new CadPoint((lo.X + hi.X) / 2, (lo.Y + hi.Y) / 2);
                    var gMid = distance(mid) - r;
                    if ((gMid < 0) == (gLo < 0))
                    {
                        lo = mid;
                        gLo = gMid;
                    }
                    else
                    {
                        hi = mid;
                    }
                }

                var root = new CadPoint((lo.X + hi.X) / 2, (lo.Y + hi.Y) / 2);
                if (!into.Any(q => Distance(q, root) < 1e-6))
                {
                    into.Add(root);
                }
            }

            previous = current;
        }
    }

    private static CadSpline? SplineTrimAt(CadSpline sp, CadPoint pick, CadPoint t)
    {
        if (!CadNurbs.TryValidate(sp, out _))
        {
            return null;
        }

        if (CadNurbs.IsGeometricallyClosed(sp))
        {
            return sp; // zatvorena krivulja ostaje cijela (kao kružnica)
        }

        var samples = CadSplineOps.SampleWithParams(sp);
        var uT = CadSplineOps.ParamOf(samples, t);
        var uP = CadSplineOps.ParamOf(samples, pick);
        var piece = uP < uT
            ? CadSplineOps.Extract(sp, CadSplineOps.DomainStart(sp), uT)
            : CadSplineOps.Extract(sp, uT, CadSplineOps.DomainEnd(sp));
        return piece is null ? null : CadEntityStyle.CopyFrom(piece with { Id = sp.Id }, sp);
    }
}
