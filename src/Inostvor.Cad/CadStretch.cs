namespace Inostvor.Cad;

/// <summary>
/// STRETCH kao u AutoCAD-u: točke objekta unutar prozora (crossing) se pomiču, ostale ostaju. Dužina: pomiče se kraj u prozoru; polilinija:
/// vrhovi u prozoru (zaobljenja se čuvaju); luk: krajevi u prozoru uz očuvan obuhvaćeni kut; kružnica, elipsa i točka: pomiču se cijeli
/// ako im je središte (točka) u prozoru; blokovi i kote: pomiču se cijeli samo ako su cijeli u prozoru. Bez prozora pomiče se cijeli objekt (kao MOVE).
/// </summary>
public static class CadStretch
{
    private const double Tolerance = 1e-9;

    /// <summary>
    /// Novi oblik entiteta, ISTA instanca ako se ništa ne pomiče, ili <c>null</c> kad tip nije podržan (npr. SPLINE) a pomak bi ga pogodio.
    /// </summary>
    public static CadEntity? Stretch(CadEntity entity, IReadOnlyList<CadBounds> windows, double dx, double dy)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(windows);
        if (windows.Count == 0)
        {
            return CadTransforms.Move(entity, dx, dy);
        }

        bool In(CadPoint p) => windows.Any(w => p.X >= w.MinX - Tolerance && p.X <= w.MaxX + Tolerance && p.Y >= w.MinY - Tolerance && p.Y <= w.MaxY + Tolerance);
        CadPoint Shift(CadPoint p) => new(p.X + dx, p.Y + dy);

        switch (entity)
        {
            case CadLine line:
            {
                var start = In(line.Start);
                var end = In(line.End);
                if (!start && !end)
                {
                    return entity;
                }

                return line with { Start = start ? Shift(line.Start) : line.Start, End = end ? Shift(line.End) : line.End };
            }

            case CadPointMark point:
                return In(point.Position) ? point with { Position = Shift(point.Position) } : entity;
            case CadCircle circle:
                return In(circle.Center) ? circle with { Center = Shift(circle.Center) } : entity;
            case CadEllipse ellipse:
                return In(ellipse.Center) ? ellipse with { Center = Shift(ellipse.Center) } : entity;
            case CadArc arc:
                return StretchArc(arc, In, Shift);
            case CadSpline spline when CadSplineFit.IsWritable(spline):
            {
                // Kontrolne točke u prozoru se pomiču (kao fit točke u AutoCAD-u); krivulja slijedi.
                var control = new List<CadPoint>(spline.ControlPoints.Count);
                var anyMoved = false;
                foreach (var point in spline.ControlPoints)
                {
                    if (In(point))
                    {
                        control.Add(Shift(point));
                        anyMoved = true;
                    }
                    else
                    {
                        control.Add(point);
                    }
                }

                if (!anyMoved)
                {
                    return entity;
                }

                var rebuilt = CadSplineFit.FromParts(spline.Layer, spline.Knots, control) with { Id = spline.Id, Closed = spline.Closed };
                return CadEntityStyle.CopyFrom(rebuilt, spline);
            }
            case CadPolyline polyline:
            {
                var moved = false;
                var vertices = new List<CadVertex>(polyline.Vertices.Count);
                foreach (var v in polyline.Vertices)
                {
                    if (In(new CadPoint(v.X, v.Y)))
                    {
                        vertices.Add(v with { X = v.X + dx, Y = v.Y + dy });
                        moved = true;
                    }
                    else
                    {
                        vertices.Add(v);
                    }
                }

                return moved ? CadEntityStyle.CopyFrom(new CadPolyline(polyline.Id, polyline.Layer, vertices, polyline.Closed), polyline) : entity;
            }

            default:
            {
                var b = entity.Bounds;
                var whole = windows.Any(w => b.MinX >= w.MinX - Tolerance && b.MaxX <= w.MaxX + Tolerance && b.MinY >= w.MinY - Tolerance && b.MaxY <= w.MaxY + Tolerance);
                return whole ? CadTransforms.Move(entity, dx, dy) : entity;
            }
        }
    }

    private static CadArc StretchArc(CadArc arc, Func<CadPoint, bool> inside, Func<CadPoint, CadPoint> shift)
    {
        var startRadians = arc.StartAngle * Math.PI / 180.0;
        var sweep = arc.SweepRadians;
        var s = new CadPoint(arc.Center.X + (arc.Radius * Math.Cos(startRadians)), arc.Center.Y + (arc.Radius * Math.Sin(startRadians)));
        var e = new CadPoint(arc.Center.X + (arc.Radius * Math.Cos(startRadians + sweep)), arc.Center.Y + (arc.Radius * Math.Sin(startRadians + sweep)));
        var movesStart = inside(s);
        var movesEnd = inside(e);
        if (!movesStart && !movesEnd)
        {
            return arc;
        }

        if (movesStart && movesEnd)
        {
            return arc with { Center = shift(arc.Center) };
        }

        // Jedan kraj se pomiče: luk zadržava obuhvaćeni kut, a središte i polumjer slijede novu tetivu.
        var ns = movesStart ? shift(s) : s;
        var ne = movesEnd ? shift(e) : e;
        if (sweep >= (2 * Math.PI) - 1e-9
            || !CadArcMath.TryBulgeArc(ns, ne, Math.Tan(sweep / 4), out var cx, out var cy, out var r, out var start, out var sw))
        {
            return arc;
        }

        var startDegrees = Normalize(start * 180.0 / Math.PI);
        var endDegrees = Normalize((start + sw) * 180.0 / Math.PI);
        return arc with { Center = new CadPoint(cx, cy), Radius = r, StartAngle = startDegrees, EndAngle = endDegrees };
    }

    private static double Normalize(double degrees)
    {
        var d = degrees % 360.0;
        return d < 0 ? d + 360.0 : d;
    }
}
