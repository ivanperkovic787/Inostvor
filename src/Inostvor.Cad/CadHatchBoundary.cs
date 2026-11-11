namespace Inostvor.Cad;

/// <summary>
/// Pronalazi zatvoreno područje oko točke iz CIJELOG crteža (kao „Pick Points” u AutoCAD-u): linije, lukovi, kružnice, polilinije, splineovi i
/// elipse razbiju se u dužine, dužine se sijeku na svim presjecištima, od njih nastaje planarni graf, a rubom lica koje sadrži točku
/// smatra se najmanja zatvorena petlja oko nje. Otvoreni (viseći) krajevi se zanemaruju. Luk i kružnica aproksimiraju se tetivama (korak 2°).
/// </summary>
public static class CadHatchBoundary
{
    private const double Eps = 1e-5;

    private const double Snap = 1e-4;

    private const int MaxSegments = 60000;

    private const int MaxHits = 64;

    private const double RayAngle = 0.71538302; // neobičan kut: zraka ne pogađa vrhove

    private readonly record struct Seg(double Ax, double Ay, double Bx, double By);

    /// <summary>Vanjski rub područja oko točke (petlja suprotno od kazaljke) ili <c>null</c> kad točka nije unutar zatvorenog područja.</summary>
    public static IReadOnlyList<CadPoint>? Find(IEnumerable<CadEntity> entities, CadPoint point)
    {
        ArgumentNullException.ThrowIfNull(entities);
        var segs = new List<Seg>();
        foreach (var entity in entities)
        {
            Tessellate(entity, segs);
            if (segs.Count > MaxSegments)
            {
                return null;
            }
        }

        if (segs.Count < 3)
        {
            return null;
        }

        var split = SplitAtIntersections(segs);
        return FaceAround(split, point);
    }

    /// <summary>
    /// Zatvorene konture koje čini LANAC više odvojenih objekata (npr. dva luka kao leća, tri linije kao trokut): krajevi objekata
    /// spajaju se unutar tolerancije, a lanac je kontura samo ako se u svakom čvoru spajaju točno dva kraja (bez račvanja).
    /// Objekti koji su sami po sebi zatvoreni (krug, zatvorena polilinija) ovdje se ne vraćaju: njih daje <see cref="CadHatchFill.RingOf"/>.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<CadPoint>> ClosedChains(IEnumerable<CadEntity> entities)
    {
        ArgumentNullException.ThrowIfNull(entities);
        var paths = new List<List<CadPoint>>();
        var temp = new List<Seg>();
        foreach (var entity in entities)
        {
            if (entity is not (CadLine or CadArc or CadPolyline or CadSpline or CadEllipse))
            {
                continue;
            }

            temp.Clear();
            Tessellate(entity, temp);
            if (temp.Count == 0)
            {
                continue;
            }

            var path = new List<CadPoint>(temp.Count + 1) { new(temp[0].Ax, temp[0].Ay) };
            foreach (var s in temp)
            {
                path.Add(new CadPoint(s.Bx, s.By));
            }

            if (Math.Abs(path[0].X - path[^1].X) <= Snap && Math.Abs(path[0].Y - path[^1].Y) <= Snap)
            {
                continue; // već zatvorena kontura
            }

            paths.Add(path);
            if (paths.Count > MaxSegments)
            {
                return [];
            }
        }

        var coords = new List<CadPoint>();
        var map = new Dictionary<(long, long), int>();

        int Node(CadPoint p)
        {
            var kx = (long)Math.Round(p.X / Snap);
            var ky = (long)Math.Round(p.Y / Snap);
            for (var dx = -1; dx <= 1; dx++)
            {
                for (var dy = -1; dy <= 1; dy++)
                {
                    if (map.TryGetValue((kx + dx, ky + dy), out var id)
                        && Math.Abs(coords[id].X - p.X) <= Snap && Math.Abs(coords[id].Y - p.Y) <= Snap)
                    {
                        return id;
                    }
                }
            }

            coords.Add(p);
            map[(kx, ky)] = coords.Count - 1;
            return coords.Count - 1;
        }

        var starts = new int[paths.Count];
        var ends = new int[paths.Count];
        var incident = new List<List<int>>();
        for (var i = 0; i < paths.Count; i++)
        {
            starts[i] = Node(paths[i][0]);
            ends[i] = Node(paths[i][^1]);
            while (incident.Count < coords.Count)
            {
                incident.Add([]);
            }

            incident[starts[i]].Add(i);
            incident[ends[i]].Add(i);
        }

        var result = new List<IReadOnlyList<CadPoint>>();
        var seen = new bool[paths.Count];
        for (var first = 0; first < paths.Count; first++)
        {
            if (seen[first])
            {
                continue;
            }

            // Komponenta povezanih objekata; kontura samo ako je svaki čvor stupnja 2.
            var component = new List<int>();
            var stack = new Stack<int>();
            stack.Push(first);
            seen[first] = true;
            var simple = true;
            while (stack.Count > 0)
            {
                var edge = stack.Pop();
                component.Add(edge);
                foreach (var node in new[] { starts[edge], ends[edge] })
                {
                    if (incident[node].Count != 2)
                    {
                        simple = false;
                    }

                    foreach (var other in incident[node])
                    {
                        if (!seen[other])
                        {
                            seen[other] = true;
                            stack.Push(other);
                        }
                    }
                }
            }

            if (!simple || component.Count < 2)
            {
                continue;
            }

            var ring = new List<CadPoint>();
            var used = new HashSet<int>();
            var current = first;
            var atNode = starts[first];
            while (used.Add(current))
            {
                var forward = starts[current] == atNode;
                var path = paths[current];
                for (var k = ring.Count == 0 ? 0 : 1; k < path.Count; k++)
                {
                    ring.Add(forward ? path[k] : path[path.Count - 1 - k]);
                }

                atNode = forward ? ends[current] : starts[current];
                var next = incident[atNode].FirstOrDefault(e => e != current, -1);
                if (next < 0)
                {
                    break;
                }

                current = next;
            }

            if (used.Count == component.Count && ring.Count >= 4)
            {
                ring.RemoveAt(ring.Count - 1); // zadnja točka = prva
                result.Add(ring);
            }
        }

        return result;
    }

    // ---- razbijanje entiteta u dužine

    private static void Add(List<Seg> list, CadPoint a, CadPoint b)
    {
        if (Math.Abs(a.X - b.X) > Eps || Math.Abs(a.Y - b.Y) > Eps)
        {
            list.Add(new Seg(a.X, a.Y, b.X, b.Y));
        }
    }

    private static void AddPath(List<Seg> list, IReadOnlyList<CadPoint> points, bool close)
    {
        for (var i = 1; i < points.Count; i++)
        {
            Add(list, points[i - 1], points[i]);
        }

        if (close && points.Count > 2)
        {
            Add(list, points[^1], points[0]);
        }
    }

    private static void Tessellate(CadEntity entity, List<Seg> list)
    {
        switch (entity)
        {
            case CadLine l:
                Add(list, l.Start, l.End);
                break;
            case CadCircle c when c.Radius > 0:
            {
                const int n = 180;
                var pts = new List<CadPoint>(n);
                for (var i = 0; i < n; i++)
                {
                    var a = 2.0 * Math.PI * i / n;
                    pts.Add(new CadPoint(c.Center.X + (c.Radius * Math.Cos(a)), c.Center.Y + (c.Radius * Math.Sin(a))));
                }

                AddPath(list, pts, close: true);
                break;
            }

            case CadArc arc when arc.Radius > 0:
            {
                var sweep = arc.SweepRadians;
                var n = Math.Max(2, (int)Math.Ceiling(sweep / (Math.PI / 90.0)));
                var start = arc.StartAngle * Math.PI / 180.0;
                var pts = new List<CadPoint>(n + 1);
                for (var i = 0; i <= n; i++)
                {
                    var a = start + (sweep * i / n);
                    pts.Add(new CadPoint(arc.Center.X + (arc.Radius * Math.Cos(a)), arc.Center.Y + (arc.Radius * Math.Sin(a))));
                }

                AddPath(list, pts, close: false);
                break;
            }

            case CadPolyline p:
                AddPolyline(list, p);
                break;
            case CadVectorTextObject text:
                foreach (var contour in text.Contours.Where(c => c.Count >= text.MinContourPoints))
                {
                    AddPath(list, contour, close: text.ContoursClosed);
                }

                break;
            case CadSpline s:
                AddPath(list, s.Approximation, close: s.Closed);
                break;
            case CadEllipse el:
            {
                const int n = 96;
                var pts = new List<CadPoint>(n + 1);
                for (var i = 0; i <= n; i++)
                {
                    pts.Add(el.PointAt(el.StartParameter + (el.SweepRadians * i / n)));
                }

                AddPath(list, pts, close: false);
                break;
            }
        }
    }

    private static void AddPolyline(List<Seg> list, CadPolyline poly)
    {
        var v = poly.Vertices;
        var count = v.Count;
        var segments = count < 2 ? 0 : (poly.Closed ? count : count - 1);
        for (var i = 0; i < segments; i++)
        {
            var a = v[i];
            var b = v[(i + 1) % count];
            var p = new CadPoint(a.X, a.Y);
            var q = new CadPoint(b.X, b.Y);
            if (Math.Abs(a.Bulge) < 1e-12)
            {
                Add(list, p, q);
                continue;
            }

            var dx = q.X - p.X;
            var dy = q.Y - p.Y;
            var chord = Math.Sqrt((dx * dx) + (dy * dy));
            if (chord < 1e-12)
            {
                continue;
            }

            var theta = 4.0 * Math.Atan(a.Bulge);
            var radius = Math.Abs(chord / (2.0 * Math.Sin(theta / 2.0)));
            var h = chord / 2.0 / Math.Tan(theta / 2.0);
            var cx = ((p.X + q.X) / 2.0) - (dy / chord * h);
            var cy = ((p.Y + q.Y) / 2.0) + (dx / chord * h);
            var start = Math.Atan2(p.Y - cy, p.X - cx);
            var steps = Math.Max(2, (int)Math.Ceiling(Math.Abs(theta) / (Math.PI / 90.0)));
            var prev = p;
            for (var k = 1; k <= steps; k++)
            {
                var ang = start + (theta * k / steps);
                var next = k == steps ? q : new CadPoint(cx + (radius * Math.Cos(ang)), cy + (radius * Math.Sin(ang)));
                Add(list, prev, next);
                prev = next;
            }
        }
    }

    // ---- sjecišta

    private static List<Seg> SplitAtIntersections(List<Seg> segs)
    {
        var n = segs.Count;
        var splits = new List<double>?[n];

        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var s in segs)
        {
            minX = Math.Min(minX, Math.Min(s.Ax, s.Bx));
            maxX = Math.Max(maxX, Math.Max(s.Ax, s.Bx));
            minY = Math.Min(minY, Math.Min(s.Ay, s.By));
            maxY = Math.Max(maxY, Math.Max(s.Ay, s.By));
        }

        var cells = Math.Clamp((int)Math.Sqrt(n), 1, 512);
        var cell = (Math.Max(maxX - minX, maxY - minY) / cells) + 1e-9;
        var grid = new Dictionary<(int, int), List<int>>();

        (int X0, int X1, int Y0, int Y1) Range(Seg s) => (
            (int)Math.Floor((Math.Min(s.Ax, s.Bx) - Eps - minX) / cell),
            (int)Math.Floor((Math.Max(s.Ax, s.Bx) + Eps - minX) / cell),
            (int)Math.Floor((Math.Min(s.Ay, s.By) - Eps - minY) / cell),
            (int)Math.Floor((Math.Max(s.Ay, s.By) + Eps - minY) / cell));

        for (var i = 0; i < n; i++)
        {
            var r = Range(segs[i]);
            for (var gx = r.X0; gx <= r.X1; gx++)
            {
                for (var gy = r.Y0; gy <= r.Y1; gy++)
                {
                    if (!grid.TryGetValue((gx, gy), out var list))
                    {
                        list = [];
                        grid[(gx, gy)] = list;
                    }

                    list.Add(i);
                }
            }
        }

        void AddSplit(int index, double t)
        {
            (splits[index] ??= []).Add(Math.Clamp(t, 0.0, 1.0));
        }

        void AddIfOn(int index, double px, double py)
        {
            var s = segs[index];
            var rx = s.Bx - s.Ax;
            var ry = s.By - s.Ay;
            var len2 = (rx * rx) + (ry * ry);
            var t = (((px - s.Ax) * rx) + ((py - s.Ay) * ry)) / len2;
            if (t < 0 || t > 1)
            {
                return;
            }

            var dx = s.Ax + (t * rx) - px;
            var dy = s.Ay + (t * ry) - py;
            if ((dx * dx) + (dy * dy) <= Eps * Eps)
            {
                AddSplit(index, t);
            }
        }

        var stamp = new int[n];
        Array.Fill(stamp, -1);
        for (var i = 0; i < n; i++)
        {
            var si = segs[i];
            var r = Range(si);
            for (var gx = r.X0; gx <= r.X1; gx++)
            {
                for (var gy = r.Y0; gy <= r.Y1; gy++)
                {
                    foreach (var j in grid[(gx, gy)])
                    {
                        if (j <= i || stamp[j] == i)
                        {
                            continue;
                        }

                        stamp[j] = i;
                        var sj = segs[j];
                        var rx = si.Bx - si.Ax;
                        var ry = si.By - si.Ay;
                        var sx = sj.Bx - sj.Ax;
                        var sy = sj.By - sj.Ay;
                        var leni = Math.Sqrt((rx * rx) + (ry * ry));
                        var lenj = Math.Sqrt((sx * sx) + (sy * sy));
                        var den = (rx * sy) - (ry * sx);
                        if (Math.Abs(den) > 1e-12 * leni * lenj)
                        {
                            var qx = sj.Ax - si.Ax;
                            var qy = sj.Ay - si.Ay;
                            var t = ((qx * sy) - (qy * sx)) / den;
                            var u = ((qx * ry) - (qy * rx)) / den;
                            var et = Eps / leni;
                            var eu = Eps / lenj;
                            if (t >= -et && t <= 1 + et && u >= -eu && u <= 1 + eu)
                            {
                                AddSplit(i, t);
                                AddSplit(j, u);
                            }
                        }
                        else
                        {
                            AddIfOn(i, sj.Ax, sj.Ay);
                            AddIfOn(i, sj.Bx, sj.By);
                            AddIfOn(j, si.Ax, si.Ay);
                            AddIfOn(j, si.Bx, si.By);
                        }
                    }
                }
            }
        }

        var result = new List<Seg>(n + (n / 2));
        for (var i = 0; i < n; i++)
        {
            var s = segs[i];
            if (splits[i] is not { Count: > 0 } ts)
            {
                result.Add(s);
                continue;
            }

            ts.Add(0.0);
            ts.Add(1.0);
            ts.Sort();
            var rx = s.Bx - s.Ax;
            var ry = s.By - s.Ay;
            var prevX = s.Ax;
            var prevY = s.Ay;
            for (var k = 1; k < ts.Count; k++)
            {
                var nx = k == ts.Count - 1 ? s.Bx : s.Ax + (ts[k] * rx);
                var ny = k == ts.Count - 1 ? s.By : s.Ay + (ts[k] * ry);
                if (Math.Abs(nx - prevX) > Eps / 10 || Math.Abs(ny - prevY) > Eps / 10)
                {
                    result.Add(new Seg(prevX, prevY, nx, ny));
                    prevX = nx;
                    prevY = ny;
                }
            }
        }

        return result;
    }

    // ---- graf i lice oko točke

    private static List<CadPoint>? FaceAround(List<Seg> segs, CadPoint point)
    {
        var coords = new List<CadPoint>();
        var map = new Dictionary<(long, long), int>();

        int Vertex(double x, double y)
        {
            var kx = (long)Math.Round(x / Snap);
            var ky = (long)Math.Round(y / Snap);
            for (var dx = -1; dx <= 1; dx++)
            {
                for (var dy = -1; dy <= 1; dy++)
                {
                    if (map.TryGetValue((kx + dx, ky + dy), out var id)
                        && Math.Abs(coords[id].X - x) <= Snap && Math.Abs(coords[id].Y - y) <= Snap)
                    {
                        return id;
                    }
                }
            }

            var created = coords.Count;
            coords.Add(new CadPoint(x, y));
            map[(kx, ky)] = created;
            return created;
        }

        var adj = new List<HashSet<int>>();
        foreach (var s in segs)
        {
            var a = Vertex(s.Ax, s.Ay);
            var b = Vertex(s.Bx, s.By);
            if (a == b)
            {
                continue;
            }

            while (adj.Count < coords.Count)
            {
                adj.Add([]);
            }

            adj[a].Add(b);
            adj[b].Add(a);
        }

        while (adj.Count < coords.Count)
        {
            adj.Add([]);
        }

        // Viseći krajevi (stupanj 1) ne mogu biti dio zatvorene petlje: uklanjaju se redom.
        var queue = new Queue<int>();
        for (var v = 0; v < adj.Count; v++)
        {
            if (adj[v].Count <= 1)
            {
                queue.Enqueue(v);
            }
        }

        while (queue.Count > 0)
        {
            var v = queue.Dequeue();
            foreach (var w in adj[v].ToArray())
            {
                adj[w].Remove(v);
                if (adj[w].Count == 1)
                {
                    queue.Enqueue(w);
                }
            }

            adj[v].Clear();
        }

        // Zraka iz točke: pogođeni bridovi po udaljenosti.
        var dirX = Math.Cos(RayAngle);
        var dirY = Math.Sin(RayAngle);
        var hits = new List<(double S, int U, int V)>();
        var edgeCount = 0;
        for (var u = 0; u < adj.Count; u++)
        {
            foreach (var v in adj[u])
            {
                if (u >= v)
                {
                    continue;
                }

                edgeCount++;
                var ex = coords[v].X - coords[u].X;
                var ey = coords[v].Y - coords[u].Y;
                var den = (dirX * ey) - (dirY * ex);
                if (Math.Abs(den) < 1e-14)
                {
                    continue;
                }

                var qx = coords[u].X - point.X;
                var qy = coords[u].Y - point.Y;
                var s = ((qx * ey) - (qy * ex)) / den;
                var t = ((qx * dirY) - (qy * dirX)) / den;
                if (s > 1e-9 && t >= 0 && t < 1)
                {
                    hits.Add((s, u, v));
                }
            }
        }

        if (hits.Count == 0)
        {
            return null;
        }

        hits.Sort((x, y) => x.S.CompareTo(y.S));
        var tried = 0;
        foreach (var (_, u, v) in hits)
        {
            if (++tried > MaxHits)
            {
                break;
            }

            var cross = ((coords[v].X - coords[u].X) * (point.Y - coords[u].Y)) - ((coords[v].Y - coords[u].Y) * (point.X - coords[u].X));
            if (Math.Abs(cross) < 1e-12)
            {
                continue;
            }

            var ring = cross > 0 ? Walk(adj, coords, u, v, edgeCount) : Walk(adj, coords, v, u, edgeCount);
            if (ring is { Count: >= 3 } && SignedArea(ring) > 0 && CadHatchFill.Contains(ring, point))
            {
                return ring;
            }
        }

        return null;
    }

    private static List<CadPoint>? Walk(List<HashSet<int>> adj, List<CadPoint> coords, int startU, int startV, int edgeCount)
    {
        var ring = new List<CadPoint>();
        int u = startU, v = startV;
        var limit = (edgeCount * 2) + 8;
        for (var step = 0; step < limit; step++)
        {
            ring.Add(coords[u]);
            var back = Math.Atan2(coords[u].Y - coords[v].Y, coords[u].X - coords[v].X);
            var best = -1;
            var bestDelta = double.MaxValue;
            foreach (var w in adj[v])
            {
                if (w == u)
                {
                    continue;
                }

                var ang = Math.Atan2(coords[w].Y - coords[v].Y, coords[w].X - coords[v].X);
                var delta = (back - ang) % (2.0 * Math.PI);
                if (delta <= 1e-12)
                {
                    delta += 2.0 * Math.PI;
                }

                if (delta < bestDelta)
                {
                    bestDelta = delta;
                    best = w;
                }
            }

            if (best < 0)
            {
                return null;
            }

            u = v;
            v = best;
            if (u == startU && v == startV)
            {
                return ring;
            }
        }

        return null;
    }

    private static double SignedArea(List<CadPoint> ring)
    {
        var sum = 0.0;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
        {
            sum += (ring[j].X * ring[i].Y) - (ring[i].X * ring[j].Y);
        }

        return sum / 2.0;
    }
}
