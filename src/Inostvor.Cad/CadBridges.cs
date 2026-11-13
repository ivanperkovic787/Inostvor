namespace Inostvor.Cad;

/// <summary>Postavke mostića: širina jednog mostića (neprerezani dio konture), broj mostića po rupi i najmanji opseg rupe koja ih dobiva.</summary>
public sealed record CadBridgeSettings(double Width = 2.0, int Count = 2, double MinPerimeter = 0.0);

/// <summary>Ishod: konture koje se mijenjaju (Id-evi), nove otvorene polilinije s razmacima te broj preskočenih.</summary>
public sealed record CadBridgeResult(IReadOnlyList<int> Remove, IReadOnlyList<CadPolyline> Add, int HolesBridged, int Skipped)
{
    /// <summary>Je li išta promijenjeno.</summary>
    public bool HasChanges => Remove.Count > 0 || Add.Count > 0;
}

/// <summary>
/// Mostići: rez zatvorene konture se prekida na zadanim mjestima, pa komad unutar nje (npr. unutrašnjost slova O, A, D, B) ostaje vezan
/// za lim. Isto služi za CAD i CAM (rezultat su obične otvorene polilinije s lukovima). Automatski: mostići jednako raspoređeni po
/// opsegu svake rupe dijela. Ručno: <see cref="CutAt"/> na mjestu klika.
/// </summary>
public static class CadBridges
{
    private readonly record struct Seg(CadPoint P0, CadPoint P1, double Bulge, double Length);

    private sealed record PathData(List<Seg> Segs, bool Closed, double Length, string Layer);

    /// <summary>Mostići na svim rupama dijelova među zadanim objektima. Objekti moraju imati jedinstvene Id-eve.</summary>
    public static CadBridgeResult Apply(IReadOnlyList<CadEntity> entities, CadBridgeSettings settings)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(settings);
        var remove = new List<int>();
        var add = new List<CadPolyline>();
        var bridged = 0;
        var skipped = 0;
        if (!(settings.Width > 0) || settings.Count < 1)
        {
            return new CadBridgeResult(remove, add, 0, 0);
        }

        var split = CadPartSplitter.Split(entities);
        foreach (var part in split.Parts)
        {
            foreach (var hole in part.Holes)
            {
                var path = PathOf(hole);
                if (path is null || path.Length < settings.MinPerimeter || settings.Width * settings.Count >= path.Length)
                {
                    skipped++;
                    continue;
                }

                var pieces = new List<CadPolyline>();
                for (var k = 0; k < settings.Count; k++)
                {
                    var from = ((k + 0.5) * path.Length / settings.Count) + (settings.Width / 2);
                    var to = ((k + 1.5) * path.Length / settings.Count) - (settings.Width / 2);
                    if (SubWrapped(path, from, to) is { } piece)
                    {
                        pieces.Add(piece);
                    }
                }

                if (pieces.Count == 0)
                {
                    skipped++;
                    continue;
                }

                remove.Add(hole.Id);
                add.AddRange(pieces);
                bridged++;
            }
        }

        return new CadBridgeResult(remove, add, bridged, skipped);
    }

    /// <summary>Ručni mostić: prekida konturu širine <paramref name="width"/> oko točke konture najbliže <paramref name="near"/>. <c>null</c> kad nije moguće.</summary>
    public static IReadOnlyList<CadPolyline>? CutAt(CadEntity entity, CadPoint near, double width)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (!(width > 0) || PathOf(entity) is not { } path || width >= path.Length)
        {
            return null;
        }

        var d = DistanceAlong(path, near);
        if (path.Closed)
        {
            return SubWrapped(path, d + (width / 2), d - (width / 2) + path.Length) is { } one ? [one] : null;
        }

        var pieces = new List<CadPolyline>();
        if (d - (width / 2) > 1e-9 && Sub(path, 0, d - (width / 2)) is { } a)
        {
            pieces.Add(a);
        }

        if (d + (width / 2) < path.Length - 1e-9 && Sub(path, d + (width / 2), path.Length) is { } b)
        {
            pieces.Add(b);
        }

        return pieces.Count == 0 ? null : pieces;
    }

    private static PathData? PathOf(CadEntity entity)
    {
        List<CadVertex> vertices;
        bool closed;
        switch (entity)
        {
            case CadCircle c when c.Radius > 0:
                vertices = [new CadVertex(c.Center.X + c.Radius, c.Center.Y, 1), new CadVertex(c.Center.X - c.Radius, c.Center.Y, 1)];
                closed = true;
                break;
            case CadArc a when a.Radius > 0:
            {
                var start = a.StartAngle * Math.PI / 180;
                var sweep = a.EndAngle * Math.PI / 180 - start;
                while (sweep <= 0)
                {
                    sweep += 2 * Math.PI;
                }

                var p0 = new CadPoint(a.Center.X + (a.Radius * Math.Cos(start)), a.Center.Y + (a.Radius * Math.Sin(start)));
                var p1 = new CadPoint(a.Center.X + (a.Radius * Math.Cos(start + sweep)), a.Center.Y + (a.Radius * Math.Sin(start + sweep)));
                vertices = [new CadVertex(p0.X, p0.Y, Math.Tan(sweep / 4)), new CadVertex(p1.X, p1.Y, 0)];
                closed = false;
                break;
            }

            case CadLine l:
                vertices = [new CadVertex(l.Start.X, l.Start.Y, 0), new CadVertex(l.End.X, l.End.Y, 0)];
                closed = false;
                break;
            case CadPolyline p when p.Vertices.Count >= 2:
                vertices = [.. p.Vertices];
                closed = p.Closed;
                break;
            default:
                return null;
        }

        var segs = new List<Seg>();
        var count = closed ? vertices.Count : vertices.Count - 1;
        var total = 0.0;
        for (var i = 0; i < count; i++)
        {
            var v0 = vertices[i];
            var v1 = vertices[(i + 1) % vertices.Count];
            var p0 = new CadPoint(v0.X, v0.Y);
            var p1 = new CadPoint(v1.X, v1.Y);
            var chord = Math.Sqrt(((p1.X - p0.X) * (p1.X - p0.X)) + ((p1.Y - p0.Y) * (p1.Y - p0.Y)));
            double length;
            if (Math.Abs(v0.Bulge) < 1e-12)
            {
                length = chord;
            }
            else
            {
                var theta = 4 * Math.Atan(v0.Bulge);
                length = chord / (2 * Math.Abs(Math.Sin(theta / 2))) * Math.Abs(theta);
            }

            if (length <= 1e-12)
            {
                continue;
            }

            segs.Add(new Seg(p0, p1, v0.Bulge, length));
            total += length;
        }

        return segs.Count == 0 ? null : new PathData(segs, closed, total, entity.Layer);
    }

    /// <summary>Dio konture između udaljenosti <paramref name="d0"/> i <paramref name="d1"/> (d1 može prijeći duljinu: tada se zamata na početak zatvorene konture).</summary>
    private static CadPolyline? SubWrapped(PathData path, double d0, double d1)
    {
        if (d0 >= path.Length)
        {
            d0 -= path.Length;
            d1 -= path.Length;
        }

        if (d1 <= path.Length + 1e-12)
        {
            return Sub(path, d0, d1);
        }

        var first = SubVertices(path, d0, path.Length);
        var second = SubVertices(path, 0, d1 - path.Length);
        if (first.Count == 0 || second.Count == 0)
        {
            return null;
        }

        // zadnji vrh prvog dijela je isto mjesto kao prvi vrh drugog: zamijeni ga
        first.RemoveAt(first.Count - 1);
        first.AddRange(second);
        return new CadPolyline(0, path.Layer, first, false);
    }

    private static CadPolyline? Sub(PathData path, double d0, double d1)
    {
        var v = SubVertices(path, d0, d1);
        return v.Count >= 2 ? new CadPolyline(0, path.Layer, v, false) : null;
    }

    private static List<CadVertex> SubVertices(PathData path, double d0, double d1)
    {
        var result = new List<CadVertex>();
        if (d1 - d0 <= 1e-9)
        {
            return result;
        }

        var pos = 0.0;
        var last = new CadPoint(0, 0);
        foreach (var seg in path.Segs)
        {
            var s0 = pos;
            var s1 = pos + seg.Length;
            pos = s1;
            if (s1 <= d0 + 1e-12 || s0 >= d1 - 1e-12)
            {
                continue;
            }

            var a = Math.Max(d0, s0);
            var b = Math.Min(d1, s1);
            var f0 = (a - s0) / seg.Length;
            var f1 = (b - s0) / seg.Length;
            var pa = PointAt(seg, f0);
            var pb = PointAt(seg, f1);
            var bulge = Math.Abs(seg.Bulge) < 1e-12 ? 0 : Math.Tan(Math.Atan(seg.Bulge) * (f1 - f0));
            result.Add(new CadVertex(pa.X, pa.Y, bulge));
            last = pb;
        }

        if (result.Count > 0)
        {
            result.Add(new CadVertex(last.X, last.Y, 0));
        }

        return result;
    }

    private static CadPoint PointAt(Seg seg, double f)
    {
        if (Math.Abs(seg.Bulge) < 1e-12)
        {
            return new CadPoint(seg.P0.X + ((seg.P1.X - seg.P0.X) * f), seg.P0.Y + ((seg.P1.Y - seg.P0.Y) * f));
        }

        var (center, radius, start, theta) = Arc(seg);
        var ang = start + (theta * f);
        return new CadPoint(center.X + (radius * Math.Cos(ang)), center.Y + (radius * Math.Sin(ang)));
    }

    private static (CadPoint Center, double Radius, double Start, double Theta) Arc(Seg seg)
    {
        var dx = seg.P1.X - seg.P0.X;
        var dy = seg.P1.Y - seg.P0.Y;
        var chord = Math.Sqrt((dx * dx) + (dy * dy));
        var theta = 4 * Math.Atan(seg.Bulge);
        var radius = Math.Abs(chord / (2 * Math.Sin(theta / 2)));
        var h = chord / 2 / Math.Tan(theta / 2);
        var cx = ((seg.P0.X + seg.P1.X) / 2) - (dy / chord * h);
        var cy = ((seg.P0.Y + seg.P1.Y) / 2) + (dx / chord * h);
        return (new CadPoint(cx, cy), radius, Math.Atan2(seg.P0.Y - cy, seg.P0.X - cx), theta);
    }

    /// <summary>Udaljenost duž konture do točke konture najbliže zadanoj točki.</summary>
    private static double DistanceAlong(PathData path, CadPoint p)
    {
        var best = double.MaxValue;
        var bestAlong = 0.0;
        var pos = 0.0;
        foreach (var seg in path.Segs)
        {
            double f;
            if (Math.Abs(seg.Bulge) < 1e-12)
            {
                var dx = seg.P1.X - seg.P0.X;
                var dy = seg.P1.Y - seg.P0.Y;
                f = Math.Clamp((((p.X - seg.P0.X) * dx) + ((p.Y - seg.P0.Y) * dy)) / ((dx * dx) + (dy * dy)), 0, 1);
            }
            else
            {
                var (center, _, start, theta) = Arc(seg);
                var angle = Math.Atan2(p.Y - center.Y, p.X - center.X);
                var delta = theta > 0 ? angle - start : start - angle;
                while (delta < 0)
                {
                    delta += 2 * Math.PI;
                }

                while (delta >= 2 * Math.PI)
                {
                    delta -= 2 * Math.PI;
                }

                var span = Math.Abs(theta);
                f = delta <= span ? delta / span : (delta - span < (2 * Math.PI) - delta ? 1 : 0);
            }

            var q = PointAt(seg, f);
            var d = Math.Sqrt(((q.X - p.X) * (q.X - p.X)) + ((q.Y - p.Y) * (q.Y - p.Y)));
            if (d < best)
            {
                best = d;
                bestAlong = pos + (f * seg.Length);
            }

            pos += seg.Length;
        }

        return bestAlong;
    }
}
