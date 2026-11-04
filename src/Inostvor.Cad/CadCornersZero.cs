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
