namespace Inostvor.Cad;

/// <summary>
/// Ključne točke entiteta kojima se kote vežu na geometriju (asocijativnost): uređen popis koji je za isti tip entiteta uvijek istog
/// poretka, pa indeks nakon izmjene geometrije (pomak, rotacija, produženje) opet pokazuje na istu značajku.
/// LINE: početak, kraj, sredina · CIRCLE: središte, kvadranti (0°, 90°, 180°, 270°) · ARC: središte, početak, kraj, sredina ·
/// LWPOLYLINE: vrhovi, pa sredine tetiva segmenata · ELLIPSE: središte i četiri točke (kraj velike osi, mala os, …).
/// </summary>
public static class CadKeyPoints
{
    /// <summary>Ključne točke entiteta; prazno za tipove koji ih nemaju.</summary>
    public static IReadOnlyList<CadPoint> Of(CadEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        switch (entity)
        {
            case CadLine line:
                return [line.Start, line.End, Mid(line.Start, line.End)];
            case CadPointMark mark:
                return [mark.Position];
            case CadConstructionLine guide:
                return [guide.Origin];
            case CadText text:
                return [text.Insertion];
            case CadInsert insert:
                return [insert.Insertion];
            case CadCircle circle:
                return
                [
                    circle.Center,
                    new CadPoint(circle.Center.X + circle.Radius, circle.Center.Y),
                    new CadPoint(circle.Center.X, circle.Center.Y + circle.Radius),
                    new CadPoint(circle.Center.X - circle.Radius, circle.Center.Y),
                    new CadPoint(circle.Center.X, circle.Center.Y - circle.Radius),
                ];
            case CadArc arc:
            {
                var a0 = arc.StartAngle * Math.PI / 180.0;
                var sweep = arc.SweepRadians;
                return
                [
                    arc.Center,
                    OnCircle(arc.Center, arc.Radius, a0),
                    OnCircle(arc.Center, arc.Radius, a0 + sweep),
                    OnCircle(arc.Center, arc.Radius, a0 + (sweep / 2)),
                ];
            }

            case CadPolyline poly:
            {
                var points = new List<CadPoint>(poly.Vertices.Count * 2);
                foreach (var v in poly.Vertices)
                {
                    points.Add(new CadPoint(v.X, v.Y));
                }

                var segments = poly.Vertices.Count < 2 ? 0 : (poly.Closed ? poly.Vertices.Count : poly.Vertices.Count - 1);
                for (var i = 0; i < segments; i++)
                {
                    var a = poly.Vertices[i];
                    var b = poly.Vertices[(i + 1) % poly.Vertices.Count];
                    points.Add(new CadPoint((a.X + b.X) / 2, (a.Y + b.Y) / 2));
                }

                return points;
            }

            case CadEllipse ellipse:
                return ellipse.IsFull
                    ?
                    [
                        ellipse.Center,
                        ellipse.PointAt(0),
                        ellipse.PointAt(Math.PI / 2),
                        ellipse.PointAt(Math.PI),
                        ellipse.PointAt(3 * Math.PI / 2),
                    ]
                    :
                    [
                        ellipse.Center,
                        ellipse.PointAt(ellipse.StartParameter),
                        ellipse.PointAt(ellipse.StartParameter + ellipse.SweepRadians),
                        ellipse.PointAt(ellipse.StartParameter + (ellipse.SweepRadians / 2)),
                    ];
            default:
                return [];
        }
    }

    /// <summary>Indeks ključne točke entiteta najbliže zadanoj točki unutar tolerancije, ili -1.</summary>
    public static int IndexNear(CadEntity entity, CadPoint point, double tolerance)
    {
        var keys = Of(entity);
        var best = -1;
        var bestDistance = tolerance;
        for (var i = 0; i < keys.Count; i++)
        {
            var dx = keys[i].X - point.X;
            var dy = keys[i].Y - point.Y;
            var d = Math.Sqrt((dx * dx) + (dy * dy));
            if (d <= bestDistance)
            {
                best = i;
                bestDistance = d;
            }
        }

        return best;
    }

    private static CadPoint Mid(CadPoint a, CadPoint b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2);

    private static CadPoint OnCircle(CadPoint center, double radius, double angle)
        => new(center.X + (radius * Math.Cos(angle)), center.Y + (radius * Math.Sin(angle)));
}
