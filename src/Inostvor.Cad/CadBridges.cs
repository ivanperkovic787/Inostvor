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
/// Mostići (stencil): otok unutar slova (npr. sredina slova O, A, D, B) ostaje vezan za lim pravim mostom od materijala. Most čine dvije
/// paralelne dužine od vanjske konture do konture otoka; dijelovi obiju kontura između tih dužina otpadaju, pa nastaju zatvorene konture
/// (jedna za svaki razmak između mostova) spremne za rez. Isto služi za CAD i CAM. Automatski: <see cref="Apply"/> (mostići jednako
/// raspoređeni po opsegu svakog otoka). Ručno: <see cref="BridgeAt"/> na mjestu klika.
/// </summary>
public static class CadBridges
{
    private readonly record struct Seg(CadPoint P0, CadPoint P1, double Bulge, double Length);

    private sealed record PathData(List<Seg> Segs, bool Closed, double Length, string Layer);

    /// <summary>Mostići na svim rupama (otocima) dijelova među zadanim objektima. Objekti moraju imati jedinstvene Id-eve.</summary>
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
            var regions = new List<CadEntity> { part.Outer };
            var any = false;
            foreach (var hole in part.Holes)
            {
                var inner = PathOf(hole);
                if (inner is null || inner.Length < settings.MinPerimeter || settings.Width * settings.Count >= inner.Length)
                {
                    skipped++;
                    continue;
                }

                var probe = PointAtLength(inner, 0);
                var regionIndex = regions.FindIndex(r => CadHatchFill.RingOf(r) is { } ring && CadHatchFill.Contains(ring, probe));
                if (regionIndex < 0 || PathOf(regions[regionIndex]) is not { } outer)
                {
                    skipped++;
                    continue;
                }

                var positions = Enumerable.Range(0, settings.Count).Select(k => (k + 0.5) * inner.Length / settings.Count).ToList();
                if (BridgeIsland(outer, inner, positions, settings.Width) is not { Count: > 0 } created)
                {
                    skipped++;
                    continue;
                }

                regions.RemoveAt(regionIndex);
                regions.AddRange(created);
                remove.Add(hole.Id);
                bridged++;
                any = true;
            }

            if (any)
            {
                remove.Add(part.Outer.Id);
                add.AddRange(regions.OfType<CadPolyline>());
            }
        }

        return new CadBridgeResult(remove, add, bridged, skipped);
    }

    /// <summary>
    /// Ručni mostić: na otok najbliži točki <paramref name="near"/> (klik na otok ili na vanjsku konturu njegovog dijela). Dio se traži među
    /// <paramref name="all"/> objektima crteža. <c>null</c> kad klik ne pripada dijelu s rupom ili most nije moguć.
    /// </summary>
    public static CadBridgeResult? BridgeAt(IReadOnlyList<CadEntity> all, CadEntity clicked, CadPoint near, double width)
    {
        ArgumentNullException.ThrowIfNull(all);
        ArgumentNullException.ThrowIfNull(clicked);
        if (!(width > 0))
        {
            return null;
        }

        var split = CadPartSplitter.Split(all);
        CadEntity? hole = null;
        CadPart? owner = null;
        var best = double.MaxValue;
        foreach (var part in split.Parts)
        {
            if (part.Outer.Id != clicked.Id && !part.Holes.Any(h => h.Id == clicked.Id))
            {
                continue;
            }

            foreach (var h in part.Holes)
            {
                if (part.Outer.Id != clicked.Id && h.Id != clicked.Id)
                {
                    continue;
                }

                if (PathOf(h) is not { } hp)
                {
                    continue;
                }

                var q = PointAtLength(hp, DistanceAlong(hp, near));
                var d = ((q.X - near.X) * (q.X - near.X)) + ((q.Y - near.Y) * (q.Y - near.Y));
                if (d < best)
                {
                    best = d;
                    hole = h;
                    owner = part;
                }
            }
        }

        if (hole is null || owner is null || PathOf(hole) is not { } inner || PathOf(owner.Outer) is not { } outer || width >= inner.Length)
        {
            return null;
        }

        if (BridgeIsland(outer, inner, [DistanceAlong(inner, near)], width) is not { Count: > 0 } created)
        {
            return null;
        }

        return new CadBridgeResult([owner.Outer.Id, hole.Id], created.OfType<CadPolyline>().ToList(), 1, 0);
    }

    /// <summary>Mostovi na zadanim položajima (udaljenosti duž otoka): zatvorene konture koje ostaju nakon uklanjanja materijala mosta; <c>null</c> kad nije moguće.</summary>
    private static List<CadEntity>? BridgeIsland(PathData outer, PathData inner, List<double> positions, double width)
    {
        if (!outer.Closed || !inner.Closed || positions.Count == 0)
        {
            return null;
        }

        var half = width / 2;
        var layer = outer.Layer;
        var lines = new List<CadLine>();
        var cutsInner = new List<(double From, double To)>();
        var cutsOuter = new List<(double From, double To)>();
        foreach (var s in positions)
        {
            var m = PointAtLength(inner, s);
            var nearest = PointAtLength(outer, DistanceAlong(outer, m));
            var dx = nearest.X - m.X;
            var dy = nearest.Y - m.Y;
            var len = Math.Sqrt((dx * dx) + (dy * dy));
            if (len < 1e-9)
            {
                return null;
            }

            dx /= len;
            dy /= len;
            var nx = -dy;
            var ny = dx;
            var sIn = new double[2];
            var sOut = new double[2];
            for (var side = 0; side < 2; side++)
            {
                var sign = side == 0 ? -1.0 : 1.0;
                var o = new CadPoint(m.X + (sign * nx * half), m.Y + (sign * ny * half));
                var hitsIn = RayHits(inner, o, dx, dy);
                if (hitsIn.Count == 0)
                {
                    return null;
                }

                var hi = hitsIn.OrderBy(h => Math.Abs(h.T)).First();
                var hitsOut = RayHits(outer, o, dx, dy).Where(h => h.T > hi.T + 1e-9).OrderBy(h => h.T).ToList();
                if (hitsOut.Count == 0)
                {
                    return null;
                }

                var ho = hitsOut[0];
                lines.Add(new CadLine(0, layer, new CadPoint(o.X + (hi.T * dx), o.Y + (hi.T * dy)), new CadPoint(o.X + (ho.T * dx), o.Y + (ho.T * dy))));
                sIn[side] = hi.S;
                sOut[side] = ho.S;
            }

            cutsInner.Add(Interval(sIn[0], sIn[1], inner.Length));
            cutsOuter.Add(Interval(sOut[0], sOut[1], outer.Length));
        }

        var items = new List<CadEntity>();
        items.AddRange(PiecesOutside(outer, cutsOuter));
        items.AddRange(PiecesOutside(inner, cutsInner));
        items.AddRange(lines);
        if (items.Count == 0)
        {
            return null;
        }

        // privremeni jedinstveni Id-evi za spajanje; rezultat su zatvorene konture
        var numbered = new List<CadEntity>();
        for (var i = 0; i < items.Count; i++)
        {
            numbered.Add(items[i] switch
            {
                CadLine l => l with { Id = 1_000_001 + i },
                CadPolyline p => p with { Id = 1_000_001 + i },
                var other => other,
            });
        }

        var joined = CadJoin.Join(numbered);
        if (joined.Groups.Count == 0 || joined.Groups.Sum(g => g.SourceIds.Count) != numbered.Count || joined.Groups.Any(g => !g.Result.Closed))
        {
            return null;
        }

        return [.. joined.Groups.Select(g => (CadEntity)new CadPolyline(0, layer, g.Result.Vertices, true))];
    }

    private static (double From, double To) Interval(double a, double b, double length)
    {
        var lo = Math.Min(a, b);
        var hi = Math.Max(a, b);
        return hi - lo > length / 2 ? (hi, lo + length) : (lo, hi);
    }

    /// <summary>Dijelovi zatvorene konture izvan zadanih izrezanih razmaka (otvorene polilinije).</summary>
    private static IEnumerable<CadPolyline> PiecesOutside(PathData path, List<(double From, double To)> cuts)
    {
        var sorted = cuts.OrderBy(c => c.From).ToList();
        for (var i = 0; i < sorted.Count; i++)
        {
            var start = sorted[i].To;
            var end = i + 1 < sorted.Count ? sorted[i + 1].From : sorted[0].From + path.Length;
            if (start >= path.Length)
            {
                start -= path.Length;
                end -= path.Length;
            }

            if (end - start <= 1e-9)
            {
                continue;
            }

            if (SubWrapped(path, start, end) is { } piece)
            {
                yield return piece;
            }
        }
    }

    private static CadPoint PointAtLength(PathData path, double s)
    {
        var pos = 0.0;
        for (var i = 0; i < path.Segs.Count; i++)
        {
            var seg = path.Segs[i];
            if (s <= pos + seg.Length || i == path.Segs.Count - 1)
            {
                return PointAt(seg, Math.Clamp((s - pos) / seg.Length, 0, 1));
            }

            pos += seg.Length;
        }

        return path.Segs[0].P0;
    }

    /// <summary>Sjecišta pravca (ishodište, jedinični smjer) s konturom: parametar duž pravca i udaljenost duž konture.</summary>
    private static List<(double T, double S)> RayHits(PathData path, CadPoint o, double dx, double dy)
    {
        var hits = new List<(double T, double S)>();
        var pos = 0.0;
        foreach (var seg in path.Segs)
        {
            if (Math.Abs(seg.Bulge) < 1e-12)
            {
                var sx = seg.P1.X - seg.P0.X;
                var sy = seg.P1.Y - seg.P0.Y;
                var den = (dx * sy) - (dy * sx);
                if (Math.Abs(den) > 1e-12)
                {
                    var wx = seg.P0.X - o.X;
                    var wy = seg.P0.Y - o.Y;
                    var t = ((wx * sy) - (wy * sx)) / den;
                    var u = ((wx * dy) - (wy * dx)) / den;
                    if (u >= -1e-9 && u <= 1 + 1e-9)
                    {
                        hits.Add((t, pos + (Math.Clamp(u, 0, 1) * seg.Length)));
                    }
                }
            }
            else
            {
                var (center, radius, start, theta) = Arc(seg);
                var fx = o.X - center.X;
                var fy = o.Y - center.Y;
                var b = 2 * ((fx * dx) + (fy * dy));
                var c = (fx * fx) + (fy * fy) - (radius * radius);
                var disc = (b * b) - (4 * c);
                if (disc >= 0)
                {
                    var root = Math.Sqrt(disc);
                    foreach (var t in new[] { (-b - root) / 2, (-b + root) / 2 })
                    {
                        var qx = o.X + (t * dx);
                        var qy = o.Y + (t * dy);
                        var angle = Math.Atan2(qy - center.Y, qx - center.X);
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
                        if (delta <= span + 1e-9)
                        {
                            hits.Add((t, pos + (Math.Min(delta / span, 1) * seg.Length)));
                        }
                    }
                }
            }

            pos += seg.Length;
        }

        return hits;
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
