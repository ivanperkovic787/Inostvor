namespace Inostvor.Cad;

/// <summary>
/// Asocijativnost kota: kota koja je vezana na geometriju (<see cref="CadDimLink"/>) nakon izmjene te geometrije dobiva nove
/// definicijske točke. Vezana točka prati ključnu točku entiteta (<see cref="CadKeyPoints"/>); polumjer i promjer prate cijelu
/// kružnicu/luk (središte i polumjer, smjer ostaje); kut vezan na dvije dužine prati njihovo sjecište. Točka na kotnoj liniji i
/// položaj teksta ostaju gdje jesu (kao u AutoCAD-u). Čista funkcija nad podacima, pa je i DIMREGEN samo njezin poziv.
/// </summary>
public static class CadDimAssociation
{
    private const double Eps = 1e-9;

    /// <summary>Kota s osvježenim definicijskim točkama; ista instanca ako se ništa nije promijenilo (ili veze više ne vrijede).</summary>
    public static CadDimension Update(CadDimension dim, Func<int, CadEntity?> find)
    {
        ArgumentNullException.ThrowIfNull(dim);
        ArgumentNullException.ThrowIfNull(find);

        var result = dim;
        switch (dim.Kind)
        {
            case CadDimKind.Radius:
            case CadDimKind.Diameter:
                result = UpdateRound(dim, find);
                break;
            case CadDimKind.Angular:
                result = UpdateAngular(dim, find);
                break;
            default:
                result = UpdateByKeyPoints(dim, find);
                break;
        }

        return result == dim ? dim : result;
    }

    /// <summary>
    /// Osvježene kote za cijeli skup entiteta: svaka kota čije su veze pokazuju na postojeći entitet koji ima drukčiju geometriju od
    /// zapisane. Vraća samo kote koje su se stvarno promijenile (za <see cref="CadDocument.ApplyEdit"/> i DIMREGEN).
    /// </summary>
    public static IReadOnlyList<CadDimension> Refresh(IEnumerable<CadEntity> entities)
    {
        ArgumentNullException.ThrowIfNull(entities);
        var all = entities as IReadOnlyList<CadEntity> ?? [.. entities];
        var byId = new Dictionary<int, CadEntity>(all.Count);
        foreach (var e in all)
        {
            byId[e.Id] = e;
        }

        CadEntity? Find(int id) => byId.TryGetValue(id, out var found) ? found : null;
        var changed = new List<CadDimension>();
        foreach (var e in all)
        {
            if (e is CadDimension dim && dim.Links().Any())
            {
                var updated = Update(dim, Find);
                if (!ReferenceEquals(updated, dim))
                {
                    changed.Add(updated);
                }
            }
        }

        return changed;
    }

    private static CadDimension UpdateByKeyPoints(CadDimension dim, Func<int, CadEntity?> find)
    {
        var points = new[] { dim.P1, dim.P2, dim.P3, dim.P4 };
        var any = false;
        foreach (var (index, link) in dim.Links())
        {
            if (link.KeyIndex < 0 || find(link.EntityId) is not { } target)
            {
                continue;
            }

            var keys = CadKeyPoints.Of(target);
            if (link.KeyIndex >= keys.Count)
            {
                continue;
            }

            var key = keys[link.KeyIndex];
            if (Math.Abs(points[index - 1].X - key.X) > Eps || Math.Abs(points[index - 1].Y - key.Y) > Eps)
            {
                // Ordinata: vodilica prati značajku (zadržava svoj odmak).
                if (dim.Kind == CadDimKind.Ordinate && index == 1)
                {
                    var delta = new CadPoint(key.X - dim.P1.X, key.Y - dim.P1.Y);
                    points[1] = new CadPoint(dim.P2.X + delta.X, dim.P2.Y + delta.Y);
                }

                points[index - 1] = key;
                any = true;
            }
        }

        return any ? dim with { P1 = points[0], P2 = points[1], P3 = points[2], P4 = points[3] } : dim;
    }

    private static CadDimension UpdateRound(CadDimension dim, Func<int, CadEntity?> find)
    {
        if (dim.Link1 is not { KeyIndex: CadDimLink.WholeEntity } link || find(link.EntityId) is not { } target)
        {
            return dim;
        }

        CadPoint center;
        double radius;
        switch (target)
        {
            case CadCircle circle:
                center = circle.Center;
                radius = circle.Radius;
                break;
            case CadArc arc:
                center = arc.Center;
                radius = arc.Radius;
                break;
            default:
                return dim;
        }

        var dx = dim.P2.X - dim.P1.X;
        var dy = dim.P2.Y - dim.P1.Y;
        var len = Math.Sqrt((dx * dx) + (dy * dy));
        var ux = len > Eps ? dx / len : 1.0;
        var uy = len > Eps ? dy / len : 0.0;
        var through = new CadPoint(center.X + (ux * radius), center.Y + (uy * radius));
        if (Math.Abs(center.X - dim.P1.X) <= Eps && Math.Abs(center.Y - dim.P1.Y) <= Eps
            && Math.Abs(through.X - dim.P2.X) <= Eps && Math.Abs(through.Y - dim.P2.Y) <= Eps)
        {
            return dim;
        }

        return dim with { P1 = center, P2 = through };
    }

    private static CadDimension UpdateAngular(CadDimension dim, Func<int, CadEntity?> find)
    {
        // Kut vezan na dvije dužine (cijele): vrh je sjecište pravaca, a točke krakova su udaljeniji krajevi dužina.
        if (dim.Link2 is { KeyIndex: CadDimLink.WholeEntity } l2 && dim.Link3 is { KeyIndex: CadDimLink.WholeEntity } l3)
        {
            if (find(l2.EntityId) is CadLine a && find(l3.EntityId) is CadLine b && TryIntersect(a, b, out var vertex))
            {
                var p2 = RayPoint(a, vertex, dim.P2.X - dim.P1.X, dim.P2.Y - dim.P1.Y);
                var p3 = RayPoint(b, vertex, dim.P3.X - dim.P1.X, dim.P3.Y - dim.P1.Y);
                if (Same(vertex, dim.P1) && Same(p2, dim.P2) && Same(p3, dim.P3))
                {
                    return dim;
                }

                return dim with { P1 = vertex, P2 = p2, P3 = p3 };
            }

            return dim;
        }

        return UpdateByKeyPoints(dim, find);
    }

    private static bool Same(CadPoint a, CadPoint b) => Math.Abs(a.X - b.X) <= Eps && Math.Abs(a.Y - b.Y) <= Eps;

    /// <summary>
    /// Točka kraka kuta na pravcu dužine: iz vrha <paramref name="vertex"/> u smjeru koji je bliži željenom smjeru
    /// (<paramref name="preferX"/>, <paramref name="preferY"/>), do najudaljenijeg kraja dužine u tom smjeru. Zato kut zadržava
    /// kvadrant u kojem je zadan i nakon pomaka dužina.
    /// </summary>
    public static CadPoint RayPoint(CadLine line, CadPoint vertex, double preferX, double preferY)
    {
        var dx = line.End.X - line.Start.X;
        var dy = line.End.Y - line.Start.Y;
        var length = Math.Sqrt((dx * dx) + (dy * dy));
        if (length < Eps)
        {
            return line.Start;
        }

        var ux = dx / length;
        var uy = dy / length;
        if ((ux * preferX) + (uy * preferY) < 0)
        {
            ux = -ux;
            uy = -uy;
        }

        var d1 = ((line.Start.X - vertex.X) * ux) + ((line.Start.Y - vertex.Y) * uy);
        var d2 = ((line.End.X - vertex.X) * ux) + ((line.End.Y - vertex.Y) * uy);
        var reach = Math.Max(Math.Max(d1, d2), 0.0);
        if (reach < Eps)
        {
            reach = length;
        }

        return new CadPoint(vertex.X + (ux * reach), vertex.Y + (uy * reach));
    }

    /// <summary>
    /// Veže definicijske točke nove kote na ključne točke postojećih entiteta ako se poklapaju (točka zadana snapom na krajnju točku,
    /// sredinu, središte ili kvadrant). Linearna/poravnata: P1, P2; ordinata: P1; kut zadan točkama: P1, P2, P3. Polumjer, promjer
    /// i kut na dužinama vežu se pri odabiru objekta (cijeli entitet), ne ovdje.
    /// </summary>
    public static CadDimension AutoLink(CadDimension dim, IEnumerable<CadEntity> entities, double tolerance = 1e-6)
    {
        ArgumentNullException.ThrowIfNull(dim);
        ArgumentNullException.ThrowIfNull(entities);
        var targets = entities.Where(e => e is not CadDimension).ToList();
        CadDimLink? Find(CadPoint p)
        {
            foreach (var e in targets)
            {
                var index = CadKeyPoints.IndexNear(e, p, tolerance);
                if (index >= 0)
                {
                    return new CadDimLink(e.Id, index);
                }
            }

            return null;
        }

        var result = dim;
        switch (dim.Kind)
        {
            case CadDimKind.Linear:
            case CadDimKind.Aligned:
                result = result with { Link1 = result.Link1 ?? Find(dim.P1), Link2 = result.Link2 ?? Find(dim.P2) };
                break;
            case CadDimKind.Ordinate:
                result = result with { Link1 = result.Link1 ?? Find(dim.P1) };
                break;
            case CadDimKind.Angular:
                result = result with { Link1 = result.Link1 ?? Find(dim.P1), Link2 = result.Link2 ?? Find(dim.P2), Link3 = result.Link3 ?? Find(dim.P3) };
                break;
            default:
                break;
        }

        return result;
    }

    /// <summary>Sjecište pravaca kroz dvije dužine; <c>false</c> kad su usporedni.</summary>
    public static bool TryIntersect(CadLine a, CadLine b, out CadPoint point)
    {
        point = default;
        var rx = a.End.X - a.Start.X;
        var ry = a.End.Y - a.Start.Y;
        var sx = b.End.X - b.Start.X;
        var sy = b.End.Y - b.Start.Y;
        var denominator = (rx * sy) - (ry * sx);
        if (Math.Abs(denominator) < 1e-12)
        {
            return false;
        }

        var qpx = b.Start.X - a.Start.X;
        var qpy = b.Start.Y - a.Start.Y;
        var t = ((qpx * sy) - (qpy * sx)) / denominator;
        point = new CadPoint(a.Start.X + (t * rx), a.Start.Y + (t * ry));
        return true;
    }
}
