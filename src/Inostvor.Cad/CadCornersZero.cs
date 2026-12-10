namespace Inostvor.Cad;

/// <summary>
/// FILLET s polumjerom 0 za kombinacije u kojima je elipsa ili spline: nema luka, objekti se skraćuju ili produžuju do zajedničkog
/// sjecišta, ovisno o strani odabira. Dužina se prima kao beskonačni pravac, luk i kružnica kao puna kružnica, elipsa kao puna elipsa,
/// spline samo svojom stvarnom krivuljom (spline se ne produžuje). Od više sjecišta bira se ono najbliže odabranim točkama.
/// Ako sjecišta nema, objekti ostaju netaknuti i vraća se jasna poruka.
/// </summary>
public static partial class CadCorners
{
    private const double ReachLength = 1e7;

    private static List<CadSnap.Prim>? ReachPrims(CadEntity entity)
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
                return
                [
                    CadSnap.Prim.Seg(
                        new CadPoint(line.Start.X - (d.X * ReachLength), line.Start.Y - (d.Y * ReachLength)),
                        new CadPoint(line.End.X + (d.X * ReachLength), line.End.Y + (d.Y * ReachLength))),
                ];
            }

            case CadArc arc:
                return [CadSnap.Prim.Arc(arc.Center, arc.Radius, 0, 2 * Math.PI)];
            case CadCircle circle:
                return [CadSnap.Prim.Arc(circle.Center, circle.Radius, 0, 2 * Math.PI)];
            case CadEllipse ellipse when ellipse.MajorRadius > Eps && ellipse.MinorRadius > Eps:
                return CadSnap.PrimsOf(ellipse with { StartParameter = 0, EndParameter = 2 * Math.PI });
            case CadSpline spline when CadNurbs.TryValidate(spline, out _):
                return CadSnap.PrimsOf(spline);
            default:
                return null;
        }
    }

    /// <summary>
    /// FILLET s R = 0 nad polilinijom: svaki luk između dvije dužine (zaobljenje) zamjenjuje se oštrim kutom u sjecištu
    /// susjednih dužina. Lukovi uz drugi luk ili na kraju otvorene polilinije ostaju. <paramref name="count"/> je broj uklonjenih lukova.
    /// </summary>
    internal static CadCornerResult SharpenPolyline(CadPolyline polyline, out int count)
    {
        count = 0;
        var v = polyline.Vertices.ToList();
        var closed = polyline.Closed;
        bool again;
        do
        {
            again = false;
            var n = v.Count;
            var segments = closed ? n : n - 1;
            for (var i = 0; i < segments && n > (closed ? 3 : 2); i++)
            {
                if (Math.Abs(v[i].Bulge) <= 1e-12)
                {
                    continue;
                }

                if (!closed && (i == 0 || i == segments - 1))
                {
                    continue;   // luk na kraju otvorene polilinije nema dvije susjedne dužine
                }

                var prev = (i - 1 + n) % n;
                var nextSeg = (i + 1) % n;
                if (Math.Abs(v[prev].Bulge) > 1e-12 || Math.Abs(v[nextSeg].Bulge) > 1e-12)
                {
                    continue;
                }

                var a0 = new CadPoint(v[prev].X, v[prev].Y);
                var a1 = new CadPoint(v[i].X, v[i].Y);
                var b0 = new CadPoint(v[(i + 1) % n].X, v[(i + 1) % n].Y);
                var b1 = new CadPoint(v[(i + 2) % n].X, v[(i + 2) % n].Y);
                var d1x = a1.X - a0.X;
                var d1y = a1.Y - a0.Y;
                var d2x = b1.X - b0.X;
                var d2y = b1.Y - b0.Y;
                var cross = (d1x * d2y) - (d1y * d2x);
                if (Math.Abs(cross) < 1e-12 * Math.Max(1, Math.Abs(d1x * d2x) + Math.Abs(d1y * d2y)))
                {
                    continue;
                }

                var t = (((b0.X - a0.X) * d2y) - ((b0.Y - a0.Y) * d2x)) / cross;
                var corner = new CadPoint(a0.X + (t * d1x), a0.Y + (t * d1y));
                var start = v[i];
                v[i] = new CadVertex(corner.X, corner.Y, 0, start.StartWidth, start.EndWidth);
                v.RemoveAt((i + 1) % n);
                count++;
                again = true;
                break;
            }
        }
        while (again);

        if (count == 0)
        {
            return CadCornerResult.Fail("Polilinija nema zaobljenja koja se mogu ukloniti.");
        }

        return new CadCornerResult(true, null, [CadEntityStyle.CopyFrom(new CadPolyline(polyline.Id, polyline.Layer, v, closed), polyline)], []);
    }

    private static CadCornerResult FilletZero(CadEntity first, CadPoint pickFirst, CadEntity second, CadPoint pickSecond, bool trim)
    {
        if (first.Id != 0 && first.Id == second.Id)
        {
            return CadCornerResult.Fail("Odaberite dva različita objekta.");
        }

        var primsA = ReachPrims(first);
        var primsB = ReachPrims(second);
        if (primsA is null || primsB is null)
        {
            return CadCornerResult.Fail("Zaobljenje podržava dužine, lukove, kružnice, elipse i splineove. Objekti nisu promijenjeni.");
        }

        var best = double.MaxValue;
        var found = false;
        var hit = default(CadPoint);
        var scratch = new List<CadPoint>();
        foreach (var a in primsA)
        {
            foreach (var b in primsB)
            {
                scratch.Clear();
                CadSnap.Intersect(a, b, scratch);
                foreach (var q in scratch)
                {
                    var score = Distance(q, pickFirst) + Distance(q, pickSecond);
                    if (score < best)
                    {
                        best = score;
                        hit = q;
                        found = true;
                    }
                }
            }
        }

        if (!found)
        {
            return CadCornerResult.Fail("Objekti se ne sijeku (ni njihovi produžeci), pa R = 0 nije moguć. Objekti nisu promijenjeni.");
        }

        hit = Refine(first, hit);
        hit = Refine(second, hit);

        var replace = new List<CadEntity>();
        if (trim)
        {
            var na = TrimAt(first, pickFirst, hit);
            var nb = TrimAt(second, pickSecond, hit);
            if (na is null || nb is null)
            {
                return CadCornerResult.Fail("Sjecište pada izvan objekta koji se može skratiti. Objekti nisu promijenjeni.");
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

        return new CadCornerResult(true, null, replace, []);
    }

    /// <summary>Sjecište je nađeno na tetivama; za spline i elipsu ga pomiče na stvarnu krivulju.</summary>
    private static CadPoint Refine(CadEntity entity, CadPoint point)
    {
        switch (entity)
        {
            case CadSpline spline:
            {
                var samples = CadSplineOps.SampleWithParams(spline);
                return CadSplineOps.PointAt(spline, CadSplineOps.ParamOf(samples, point));
            }

            case CadEllipse ellipse:
            {
                var full = ellipse with { StartParameter = 0, EndParameter = 2 * Math.PI };
                const int count = 720;
                var samples = new List<(CadPoint P, double U)>(count + 1);
                for (var i = 0; i <= count; i++)
                {
                    var t = 2 * Math.PI * i / count;
                    samples.Add((full.PointAt(t), t));
                }

                return EllipseNearest(full, samples, point);
            }

            default:
                return point;
        }
    }
}
