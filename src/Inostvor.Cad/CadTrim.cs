namespace Inostvor.Cad;

/// <summary>
/// Ishod TRIM-a: <see cref="Pieces"/> su novi entiteti (Id 0, sloj mete) koji zamjenjuju metu; prazno uz uspjeh znači da je meta
/// u cijelosti uklonjena. <see cref="Failure"/> je razlog neuspjeha (meta se ne mijenja).
/// </summary>
public sealed record CadTrimResult(bool Success, string? Failure, IReadOnlyList<CadEntity> Pieces)
{
    public static CadTrimResult Fail(string reason) => new(false, reason, []);

    /// <summary>Dijelovi nasljeđuju boju, tip i debljinu linije mete (sloj već nasljeđuju).</summary>
    public CadTrimResult WithStyleFrom(CadEntity source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return Success ? this with { Pieces = [.. Pieces.Select(p => CadEntityStyle.CopyFrom(p, source))] } : this;
    }
}

/// <summary>Meta skraćivanja i točka klika po kojoj se računa koji dio nestaje.</summary>
public sealed record CadTrimTarget(CadEntity Entity, CadPoint Click);

/// <summary>
/// TRIM: rubovi su zadani odabirom (zadano SVI ostali nacrtani entiteti), a klik na meti uklanja dio između dva najbliža
/// sjecišta oko klika (ili do jedinog sjecišta ako s druge strane nema granice). Podržane mete: dužina, luk, kružnica i
/// polilinija BEZ lukova (otvorena i zatvorena) te elipsa i eliptični luk. SPLINE i polilinija s lukovima nisu podržani kao mete (razlog se vraća);
/// kao rubovi sudjeluju svi entiteti (elipsa i spline kao aproksimacija). Nema produživanja do rubova koji se ne sijeku.
/// </summary>
public static partial class CadTrim
{
    /// <summary>
    /// TRIM → Fence: svi odabirljivi entiteti koje presijeca otvorena ograda (lomljena linija zadana točkama); klik je prvo sjecište
    /// entiteta s ogradom.
    /// </summary>
    public static IReadOnlyList<CadTrimTarget> FenceTargets(CadDocument document, IReadOnlyList<CadPoint> fence)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(fence);
        var targets = new List<CadTrimTarget>();
        if (fence.Count < 2)
        {
            return targets;
        }

        var segments = new List<CadSnap.Prim>();
        for (var i = 1; i < fence.Count; i++)
        {
            segments.Add(CadSnap.Prim.Seg(fence[i - 1], fence[i]));
        }

        var points = new List<CadPoint>();
        foreach (var entity in document.Entities)
        {
            if (document.FindLayer(entity.Layer) is not { IsSelectable: true })
            {
                continue;
            }

            var found = new List<CadPoint>();
            foreach (var prim in CadSnap.PrimsOf(entity))
            {
                foreach (var segment in segments)
                {
                    points.Clear();
                    CadSnap.Intersect(prim, segment, points);
                    foreach (var point in points)
                    {
                        if (!found.Any(f => Math.Abs(f.X - point.X) < 1e-7 && Math.Abs(f.Y - point.Y) < 1e-7))
                        {
                            found.Add(point);
                        }
                    }
                }
            }

            // Svako sjecište entiteta s ogradom je zasebna meta (polilinija koju ograda siječe na više mjesta skraćuje se na svakom).
            targets.AddRange(found.Select(click => new CadTrimTarget(entity, click)));
        }

        return targets;
    }

    /// <summary>
    /// Više klikova na istoj meti (ograda koja je siječe na više mjesta): klikovi se primjenjuju redom, svaki na onom dijelu mete koji
    /// ga sadrži. Dijelovi koji se ne mogu skratiti preskaču se; uspjeh je ako je skraćen barem jedan.
    /// </summary>
    public static CadTrimResult TrimMultiple(
        CadDocument document, CadEntity target, IReadOnlyList<CadPoint> clicks, IReadOnlyCollection<int>? edgeIds = null, bool extendEdges = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(clicks);
        var current = new List<CadEntity> { target };
        var any = false;
        string? failure = null;
        foreach (var click in clicks)
        {
            var piece = current.OrderBy(e => e.DistanceTo(click)).FirstOrDefault();
            if (piece is null
                || (clicks.Count > 1 && piece.DistanceTo(click) > 1e-6 * Math.Max(1, Math.Max(Math.Abs(click.X), Math.Abs(click.Y)))))
            {
                continue; // klik pada dijelu koji je već uklonjen
            }

            var result = Trim(document, piece with { Id = target.Id }, click, edgeIds, extendEdges);
            if (!result.Success)
            {
                failure ??= result.Failure;
                continue;
            }

            any = true;
            current.Remove(piece);
            current.AddRange(result.Pieces.Select(p => p with { Id = target.Id }));
        }

        return any
            ? new CadTrimResult(true, null, [.. current.Select(p => p with { Id = 0 })])
            : CadTrimResult.Fail(failure ?? "Ništa nije skraćeno.");
    }

    private const double Eps = 1e-9;
    private const double TwoPi = 2 * Math.PI;

    /// <summary>
    /// <paramref name="edgeIds"/>: rubovi rezanja (<c>null</c> = svi ostali nacrtani entiteti). <paramref name="extendEdges"/>: opcija Edge =
    /// Extend — dužine se tretiraju kao beskonačni pravci, a lukovi kao pune kružnice.
    /// </summary>
    public static CadTrimResult Trim(CadDocument document, CadEntity target, CadPoint click, IReadOnlyCollection<int>? edgeIds = null, bool extendEdges = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(target);

        var boundaries = BoundariesFor(document, target.Id, edgeIds, extendEdges);

        return target switch
        {
            CadLine l => TrimLine(l, boundaries, click),
            CadConstructionLine g => TrimGuide(g, boundaries, click),
            CadArc a => TrimArc(a, boundaries, click),
            CadCircle c => TrimCircle(c, boundaries, click),
            CadPolyline p when CadPolylineWidth.HasWidth(p) || p.Vertices.Any(v => Math.Abs(v.Bulge) > 1e-12) =>
                TrimPolylineBulge(p, boundaries, click, edgeIds is null || edgeIds.Contains(p.Id)),
            CadPolyline p => TrimPolyline(p, boundaries, click, edgeIds is null || edgeIds.Contains(p.Id)),
            CadEllipse el => TrimEllipse(el, boundaries, click),
            CadSpline sp => TrimSpline(sp, boundaries, click, edgeIds is null || edgeIds.Contains(sp.Id)),
            _ => CadTrimResult.Fail("TRIM ne podržava entitet " + target.TypeName + "."),
        };
    }

    private static List<CadSnap.Prim> BoundariesFor(CadDocument document, int targetId, IReadOnlyCollection<int>? edgeIds, bool extendEdges)
    {
        var boundaries = new List<CadSnap.Prim>();
        foreach (var e in document.Entities)
        {
            if (e.Id == targetId || document.FindLayer(e.Layer) is not { IsDrawn: true } || (edgeIds is not null && !edgeIds.Contains(e.Id)))
            {
                continue;
            }

            if (extendEdges && ExtendedPrim(e) is { } extended)
            {
                boundaries.Add(extended);
            }
            else
            {
                boundaries.AddRange(CadSnap.PrimsOf(e));
            }
        }

        return boundaries;
    }

    /// <summary>
    /// TRIM → Crossing: točke klika za metu, po jedna u svakom dijelu mete (između dva sjecišta s rubovima) koji prozor dodiruje. Tako se
    /// uklanja sve što je unutar prozora, a ne samo dio uz kut. <c>null</c> = vrsta mete to ne podržava (poziva se jedan klik);
    /// prazno = prozor ne dodiruje nijedan dio.
    /// </summary>
    public static IReadOnlyList<CadPoint>? CrossingClicks(
        CadDocument document, CadEntity entity, double minX, double minY, double maxX, double maxY, IReadOnlyCollection<int>? edgeIds = null, bool extendEdges = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(entity);
        if (entity is CadPolyline bp && bp.Vertices.Any(v => Math.Abs(v.Bulge) >= 1e-12))
        {
            return BulgeCrossingClicks(document, bp, minX, minY, maxX, maxY, edgeIds, extendEdges);
        }

        if (entity is CadArc or CadCircle or CadEllipse)
        {
            return CurveCrossingClicks(document, entity, minX, minY, maxX, maxY, edgeIds, extendEdges);
        }

        List<CadPoint> pts;
        switch (entity)
        {
            case CadLine line:
                pts = [line.Start, line.End];
                break;
            case CadPolyline poly when poly.Vertices.All(v => Math.Abs(v.Bulge) < 1e-12):
                pts = [.. poly.Vertices.Select(v => new CadPoint(v.X, v.Y))];
                if (poly.Closed)
                {
                    pts.Add(pts[0]);
                }

                break;
            default:
                return null;
        }

        var boundaries = BoundariesFor(document, entity.Id, edgeIds, extendEdges);
        var selfIsEdge = entity is CadPolyline && (edgeIds is null || edgeIds.Contains(entity.Id));
        var segmentCount = pts.Count - 1;
        var clicks = new List<CadPoint>();
        var hits = new List<CadPoint>();
        for (var i = 0; i < segmentCount; i++)
        {
            var a = pts[i];
            var b = pts[i + 1];
            if (!ClipToWindow(a, b, minX, minY, maxX, maxY, out var t0, out var t1))
            {
                continue;
            }

            var dx = b.X - a.X;
            var dy = b.Y - a.Y;
            var len2 = (dx * dx) + (dy * dy);
            if (len2 < Eps)
            {
                continue;
            }

            var seg = CadSnap.Prim.Seg(a, b);
            var all = new List<CadSnap.Prim>(boundaries);
            if (selfIsEdge)
            {
                for (var j = 0; j < segmentCount; j++)
                {
                    var gap = Math.Abs(i - j);
                    if (gap > 1 && !(entity is CadPolyline { Closed: true } && gap >= segmentCount - 1))
                    {
                        all.Add(CadSnap.Prim.Seg(pts[j], pts[j + 1]));
                    }
                }
            }

            var marks = new List<double> { t0, t1 };
            foreach (var boundary in all)
            {
                hits.Clear();
                CadSnap.Intersect(seg, boundary, hits);
                foreach (var h in hits)
                {
                    var t = (((h.X - a.X) * dx) + ((h.Y - a.Y) * dy)) / len2;
                    if (t > t0 + 1e-9 && t < t1 - 1e-9)
                    {
                        marks.Add(t);
                    }
                }
            }

            marks.Sort();
            for (var k = 1; k < marks.Count; k++)
            {
                if (marks[k] - marks[k - 1] > 1e-9)
                {
                    var mid = (marks[k] + marks[k - 1]) / 2;
                    clicks.Add(new CadPoint(a.X + (mid * dx), a.Y + (mid * dy)));
                }
            }
        }

        return clicks;
    }

    /// <summary>Točke klika po dijelovima luka, kružnice i elipse (između sjecišta); dio se računa ako mu je sredina u prozoru.</summary>
    private static List<CadPoint> CurveCrossingClicks(
        CadDocument document, CadEntity entity, double minX, double minY, double maxX, double maxY, IReadOnlyCollection<int>? edgeIds, bool extendEdges)
    {
        var boundaries = BoundariesFor(document, entity.Id, edgeIds, extendEdges);
        List<double> cuts;
        bool cyclic;
        double span;
        Func<double, CadPoint> at; // točka za parametar u [0, span] (otvoreno: udio 0..1, cikličko: kut)
        switch (entity)
        {
            case CadArc a when a.Radius > Eps && a.SweepRadians > Eps:
            {
                var start = Normalize(a.StartAngle * Math.PI / 180.0);
                var sweep = a.SweepRadians;
                double Param(CadPoint p)
                {
                    var d = Normalize(CadArcMath.Angle(a.Center.X, a.Center.Y, p.X, p.Y) - start);
                    return d > sweep + 1e-6 ? (d - sweep < TwoPi - d ? 1 : 0) : Math.Min(d / sweep, 1);
                }

                cuts = DropEndTouches(Cuts(CadSnap.Prim.Arc(a.Center, a.Radius, start, sweep), boundaries, Param), 1);
                cyclic = false;
                span = 1;
                at = u => new CadPoint(a.Center.X + (a.Radius * Math.Cos(start + (sweep * u))), a.Center.Y + (a.Radius * Math.Sin(start + (sweep * u))));
                break;
            }

            case CadCircle c when c.Radius > Eps:
                cuts = Cuts(CadSnap.Prim.Arc(c.Center, c.Radius, 0, TwoPi), boundaries, p => CadArcMath.Angle(c.Center.X, c.Center.Y, p.X, p.Y));
                cyclic = true;
                span = TwoPi;
                at = t => new CadPoint(c.Center.X + (c.Radius * Math.Cos(t)), c.Center.Y + (c.Radius * Math.Sin(t)));
                break;

            case CadEllipse el when el.MajorRadius > Eps && el.MinorRadius > Eps:
            {
                var ma = el.MajorRadius;
                var mb = el.MinorRadius;
                var e1x = el.MajorAxisEnd.X / ma;
                var e1y = el.MajorAxisEnd.Y / ma;
                var sweep = el.SweepRadians;
                var start = Normalize(el.StartParameter);
                var full = el.IsFull;
                double Param(CadPoint p)
                {
                    var dx = p.X - el.Center.X;
                    var dy = p.Y - el.Center.Y;
                    var t = Normalize(Math.Atan2(((-dx * e1y) + (dy * e1x)) / mb, ((dx * e1x) + (dy * e1y)) / ma));
                    if (full)
                    {
                        return t;
                    }

                    var d = Normalize(t - start);
                    return d > sweep + 1e-6 ? (d - sweep < TwoPi - d ? 1 : 0) : Math.Min(d / sweep, 1);
                }

                var all = new List<double>();
                var points = new List<CadPoint>();
                var previous = el.PointAt(el.StartParameter);
                for (var i = 1; i <= EllipseSamples; i++)
                {
                    var next = el.PointAt(el.StartParameter + (sweep * i / EllipseSamples));
                    var segment = CadSnap.Prim.Seg(previous, next);
                    foreach (var boundary in boundaries)
                    {
                        points.Clear();
                        CadSnap.Intersect(segment, boundary, points);
                        all.AddRange(points.Select(Param));
                    }

                    previous = next;
                }

                cuts = Distinct(all);
                cyclic = full;
                if (full)
                {
                    span = TwoPi;
                    at = t => el.PointAt(t);
                }
                else
                {
                    cuts = DropEndTouches(cuts, 1);
                    span = 1;
                    at = u => el.PointAt(el.StartParameter + (sweep * u));
                }

                break;
            }

            default:
                return [];
        }

        var marks = new List<(double From, double To)>();
        if (cyclic)
        {
            if (cuts.Count < 2)
            {
                return [];
            }

            for (var i = 0; i < cuts.Count; i++)
            {
                marks.Add(i + 1 < cuts.Count ? (cuts[i], cuts[i + 1]) : (cuts[i], cuts[0] + span));
            }
        }
        else
        {
            var edges = new List<double> { 0 };
            edges.AddRange(cuts);
            edges.Add(span);
            for (var i = 1; i < edges.Count; i++)
            {
                if (edges[i] - edges[i - 1] > 1e-9)
                {
                    marks.Add((edges[i - 1], edges[i]));
                }
            }
        }

        var clicks = new List<CadPoint>();
        foreach (var (from, to) in marks)
        {
            var q = at((from + to) / 2);
            if (q.X >= minX && q.X <= maxX && q.Y >= minY && q.Y <= maxY)
            {
                clicks.Add(q);
            }
        }

        return clicks;
    }

    /// <summary>Točke klika po dijelovima polilinije s lukovima (između sjecišta); dio se računa ako mu je sredina u prozoru.</summary>
    private static List<CadPoint>? BulgeCrossingClicks(
        CadDocument document, CadPolyline p, double minX, double minY, double maxX, double maxY, IReadOnlyCollection<int>? edgeIds, bool extendEdges)
    {
        var v = p.Vertices;
        var n = v.Count;
        if (n < 2 || (p.Closed && n < 3))
        {
            return null;
        }

        var m = p.Closed ? n : n - 1;
        var segs = new List<BulgeSeg>(m);
        for (var i = 0; i < m; i++)
        {
            var a = new CadPoint(v[i].X, v[i].Y);
            var b = new CadPoint(v[(i + 1) % n].X, v[(i + 1) % n].Y);
            if (Math.Abs(a.X - b.X) < Eps && Math.Abs(a.Y - b.Y) < Eps)
            {
                return null;
            }

            segs.Add(CadArcMath.TryBulgeArc(a, b, v[i].Bulge, out var cx, out var cy, out var r, out var st, out var sw)
                ? new BulgeSeg(a, b, v[i].Bulge, true, cx, cy, r, st, sw)
                : new BulgeSeg(a, b, 0, false, 0, 0, 0, 0, 0));
        }

        var boundaries = BoundariesFor(document, p.Id, edgeIds, extendEdges);
        var selfIsEdge = edgeIds is null || edgeIds.Contains(p.Id);
        var clicks = new List<CadPoint>();
        for (var i = 0; i < m; i++)
        {
            var all = new List<CadSnap.Prim>(boundaries);
            if (selfIsEdge)
            {
                for (var j = 0; j < m; j++)
                {
                    var gap = Math.Abs(i - j);
                    if (gap > 1 && !(p.Closed && gap >= m - 1))
                    {
                        all.Add(segs[j].Prim);
                    }
                }
            }

            var marks = new List<double> { 0, 1 };
            foreach (var t in Cuts(segs[i].Prim, all, segs[i].Param))
            {
                if (t > 1e-9 && t < 1 - 1e-9)
                {
                    marks.Add(t);
                }
            }

            marks.Sort();
            for (var k = 1; k < marks.Count; k++)
            {
                if (marks[k] - marks[k - 1] > 1e-9)
                {
                    var q = segs[i].At((marks[k] + marks[k - 1]) / 2);
                    if (q.X >= minX && q.X <= maxX && q.Y >= minY && q.Y <= maxY)
                    {
                        clicks.Add(q);
                    }
                }
            }
        }

        return clicks;
    }

    /// <summary>
    /// TRIM → Vanjsko/Unutarnje: točke klika po jedna u svakom dijelu (između dva sjecišta s odabranim zatvorenim rubovima) mete koji leži
    /// izvan (<paramref name="outside"/>) odnosno unutar ruba. <c>null</c> = vrsta mete nije podržana (dužina i polilinija bez lukova).
    /// </summary>
    public static IReadOnlyList<CadPoint>? SideClicks(CadDocument document, CadEntity entity, IReadOnlyCollection<int> edgeIds, bool outside)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(edgeIds);
        var b = entity.Bounds;
        var spans = CrossingClicks(document, entity, b.MinX - 1, b.MinY - 1, b.MaxX + 1, b.MaxY + 1, edgeIds);
        if (spans is null)
        {
            return null;
        }

        var edgePrims = new List<CadSnap.Prim>();
        foreach (var id in edgeIds)
        {
            if (document.FindEntity(id) is { } edge)
            {
                edgePrims.AddRange(CadSnap.PrimsOf(edge));
            }
        }

        return [.. spans.Where(c => IsInside(c, edgePrims) != outside)];
    }

    /// <summary>Parno-nepar pravilo: zraka u nepravilnom smjeru (da ne prolazi kroz vrhove) i broj sjecišta s rubom.</summary>
    private static bool IsInside(CadPoint p, List<CadSnap.Prim> edge)
    {
        var ray = CadSnap.Prim.Seg(p, new CadPoint(p.X + (Math.Cos(0.3217) * ExtendReach), p.Y + (Math.Sin(0.3217) * ExtendReach)));
        var count = 0;
        var points = new List<CadPoint>();
        foreach (var prim in edge)
        {
            points.Clear();
            CadSnap.Intersect(ray, prim, points);
            count += points.Count;
        }

        return (count % 2) == 1;
    }

    private static bool ClipToWindow(CadPoint a, CadPoint b, double minX, double minY, double maxX, double maxY, out double t0, out double t1)
    {
        t0 = 0;
        t1 = 1;
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        double[] p = [-dx, dx, -dy, dy];
        double[] q = [a.X - minX, maxX - a.X, a.Y - minY, maxY - a.Y];
        for (var i = 0; i < 4; i++)
        {
            if (Math.Abs(p[i]) < 1e-15)
            {
                if (q[i] < 0)
                {
                    return false;
                }

                continue;
            }

            var r = q[i] / p[i];
            if (p[i] < 0)
            {
                t0 = Math.Max(t0, r);
            }
            else
            {
                t1 = Math.Min(t1, r);
            }
        }

        return t1 - t0 > 1e-12;
    }

    /// <summary>
    /// Shift+klik u TRIM-u: produži dužinu ili otvorenu poliliniju (bez lukova) s kraja bližeg kliku do najbližeg ruba u smjeru
    /// produženja. Rubovi su kao kod skraćivanja (odabrani ili svi ostali nacrtani entiteti).
    /// </summary>
    public static CadTrimResult Extend(CadDocument document, CadEntity target, CadPoint click, IReadOnlyCollection<int>? edgeIds = null, bool extendEdges = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(target);
        var boundaries = BoundariesFor(document, target.Id, edgeIds, extendEdges);
        switch (target)
        {
            case CadLine l:
            {
                var atEnd = Hypot(click, l.End) < Hypot(click, l.Start);
                var anchor = atEnd ? l.Start : l.End;
                var tip = atEnd ? l.End : l.Start;
                if (!ExtendTip(anchor, tip, boundaries, out var moved))
                {
                    return CadTrimResult.Fail("Nema ruba u smjeru produženja.");
                }

                return new CadTrimResult(true, null, [atEnd ? new CadLine(0, l.Layer, l.Start, moved) : new CadLine(0, l.Layer, moved, l.End)]);
            }

            case CadPolyline p when !p.Closed && p.Vertices.Count >= 2 && p.Vertices.All(v => Math.Abs(v.Bulge) < 1e-12):
            {
                var v = p.Vertices;
                var n = v.Count;
                var first = new CadPoint(v[0].X, v[0].Y);
                var last = new CadPoint(v[n - 1].X, v[n - 1].Y);
                var atEnd = Hypot(click, last) < Hypot(click, first);
                var anchor = atEnd ? new CadPoint(v[n - 2].X, v[n - 2].Y) : new CadPoint(v[1].X, v[1].Y);
                var tip = atEnd ? last : first;
                if (!ExtendTip(anchor, tip, boundaries, out var moved))
                {
                    return CadTrimResult.Fail("Nema ruba u smjeru produženja.");
                }

                var vertices = v.ToArray();
                var index = atEnd ? n - 1 : 0;
                vertices[index] = vertices[index] with { X = moved.X, Y = moved.Y };
                ApplyExtendWidths(vertices, atEnd ? n - 2 : 0, Hypot(anchor, moved) / Hypot(anchor, tip), atEnd);
                return new CadTrimResult(true, null, [new CadPolyline(0, p.Layer, vertices, false)]);
            }

            case CadPolyline p when !p.Closed && p.Vertices.Count >= 2:
                return ExtendPolylineArcs(p, click, boundaries);
            case CadArc arc:
                return ExtendArc(arc, click, boundaries);
            case CadSpline spline:
                return ExtendSpline(spline, click, boundaries);
            case CadEllipse ellipse:
                return ExtendEllipse(ellipse, click, boundaries);
            case CadConstructionLine:
                return CadTrimResult.Fail("XLINE i RAY su već neograničeni: produživanje nije potrebno (kao u AutoCAD-u).");
            default:
                return CadTrimResult.Fail("Produženje je podržano za dužine, lukove, eliptične lukove, splineove i otvorene polilinije.");
        }
    }

    /// <summary>Luk se produžuje s kraja bližeg kliku, po svojoj kružnici, do najbližeg ruba (ne dalje od početka luka).</summary>
    private static CadTrimResult ExtendArc(CadArc arc, CadPoint click, List<CadSnap.Prim> boundaries)
    {
        var startRad = arc.StartAngle * Math.PI / 180.0;
        var endRad = arc.EndAngle * Math.PI / 180.0;
        var s = new CadPoint(arc.Center.X + (arc.Radius * Math.Cos(startRad)), arc.Center.Y + (arc.Radius * Math.Sin(startRad)));
        var e = new CadPoint(arc.Center.X + (arc.Radius * Math.Cos(endRad)), arc.Center.Y + (arc.Radius * Math.Sin(endRad)));
        var atEnd = Hypot(click, e) < Hypot(click, s);
        var gap = 360.0 - (arc.SweepRadians * 180.0 / Math.PI);
        if (gap < 1e-6)
        {
            return CadTrimResult.Fail("Luk je već pun krug.");
        }

        var circle = CadSnap.Prim.Arc(arc.Center, arc.Radius, 0, TwoPi);
        var best = double.PositiveInfinity;
        var points = new List<CadPoint>();
        foreach (var boundary in boundaries)
        {
            points.Clear();
            CadSnap.Intersect(circle, boundary, points);
            foreach (var q in points)
            {
                var phi = Math.Atan2(q.Y - arc.Center.Y, q.X - arc.Center.X) * 180.0 / Math.PI;
                var delta = atEnd ? phi - arc.EndAngle : arc.StartAngle - phi;
                delta %= 360.0;
                if (delta < 0)
                {
                    delta += 360.0;
                }

                if (delta > 1e-7 && delta < gap - 1e-7 && delta < best)
                {
                    best = delta;
                }
            }
        }

        if (double.IsPositiveInfinity(best))
        {
            return CadTrimResult.Fail("Nema ruba u smjeru produženja.");
        }

        var extended = atEnd
            ? new CadArc(0, arc.Layer, arc.Center, arc.Radius, arc.StartAngle, Wrap360(arc.EndAngle + best))
            : new CadArc(0, arc.Layer, arc.Center, arc.Radius, Wrap360(arc.StartAngle - best), arc.EndAngle);
        return new CadTrimResult(true, null, [extended]);
    }

    private static double Wrap360(double degrees)
    {
        var d = degrees % 360.0;
        return d < 0 ? d + 360.0 : d;
    }

    private static double Hypot(CadPoint a, CadPoint b) => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));

    private static bool ExtendTip(CadPoint anchor, CadPoint tip, List<CadSnap.Prim> boundaries, out CadPoint moved)
    {
        moved = tip;
        var length = Hypot(anchor, tip);
        if (length < Eps)
        {
            return false;
        }

        var ux = (tip.X - anchor.X) / length;
        var uy = (tip.Y - anchor.Y) / length;
        var ray = CadSnap.Prim.Seg(tip, new CadPoint(tip.X + (ux * ExtendReach), tip.Y + (uy * ExtendReach)));
        var best = double.PositiveInfinity;
        var points = new List<CadPoint>();
        foreach (var boundary in boundaries)
        {
            points.Clear();
            CadSnap.Intersect(ray, boundary, points);
            foreach (var q in points)
            {
                var t = ((q.X - tip.X) * ux) + ((q.Y - tip.Y) * uy);
                if (t > 1e-7 && t < best)
                {
                    best = t;
                }
            }
        }

        if (double.IsPositiveInfinity(best))
        {
            return false;
        }

        moved = new CadPoint(tip.X + (ux * best), tip.Y + (uy * best));
        return true;
    }

    private const double ExtendReach = 1e7;

    /// <summary>Beskonačni pravac (dužina) ili puna kružnica (luk) za opciju Edge = Extend; <c>null</c> za ostale tipove.</summary>
    private static CadSnap.Prim? ExtendedPrim(CadEntity e)
    {
        switch (e)
        {
            case CadLine l:
            {
                var dx = l.End.X - l.Start.X;
                var dy = l.End.Y - l.Start.Y;
                var len = Math.Sqrt((dx * dx) + (dy * dy));
                if (len < Eps)
                {
                    return null;
                }

                var ux = dx / len * ExtendReach;
                var uy = dy / len * ExtendReach;
                return CadSnap.Prim.Seg(new CadPoint(l.Start.X - ux, l.Start.Y - uy), new CadPoint(l.End.X + ux, l.End.Y + uy));
            }

            case CadArc a:
                return CadSnap.Prim.Arc(a.Center, a.Radius, 0, TwoPi);
            default:
                return null;
        }
    }

    // ---------------------------------------------------------------- dužina

    private static CadTrimResult TrimLine(CadLine l, List<CadSnap.Prim> boundaries, CadPoint click)
    {
        var dx = l.End.X - l.Start.X;
        var dy = l.End.Y - l.Start.Y;
        var len2 = (dx * dx) + (dy * dy);
        if (len2 < Eps)
        {
            return CadTrimResult.Fail("Dužina nulte duljine.");
        }

        double Param(CadPoint p) => Math.Clamp((((p.X - l.Start.X) * dx) + ((p.Y - l.Start.Y) * dy)) / len2, 0, 1);

        var cuts = DropEndTouches(Cuts(CadSnap.Prim.Seg(l.Start, l.End), boundaries, Param), 1);
        var tc = Param(click);
        var (lo, hi) = Neighbors(cuts, tc);
        if (lo is null && hi is null)
        {
            return CadTrimResult.Fail("Nema granice: dužina se ne siječe s drugim entitetima.");
        }

        var pieces = new List<CadEntity>();
        CadPoint At(double t) => new(l.Start.X + (t * dx), l.Start.Y + (t * dy));
        if (lo is { } a && a * Math.Sqrt(len2) > Eps)
        {
            pieces.Add(new CadLine(0, l.Layer, l.Start, At(a)));
        }

        if (hi is { } b && (1 - b) * Math.Sqrt(len2) > Eps)
        {
            pieces.Add(new CadLine(0, l.Layer, At(b), l.End));
        }

        return new CadTrimResult(true, null, pieces);
    }

    /// <summary>
    /// XLINE/RAY: dio između susjednih sjecišta uklanja se kao kod dužine. Ostaci su polupravci (RAY) na vanjskim stranama, a kod RAY-a
    /// i konačna dužina između ishodišta i prvog sjecišta.
    /// </summary>
    private static CadTrimResult TrimGuide(CadConstructionLine g, List<CadSnap.Prim> boundaries, CadPoint click)
    {
        var u = g.Unit;
        double Param(CadPoint p) => ((p.X - g.Origin.X) * u.X) + ((p.Y - g.Origin.Y) * u.Y);
        CadPoint At(double t) => new(g.Origin.X + (t * u.X), g.Origin.Y + (t * u.Y));

        var (a, b) = g.Extent(CadConstructionLine.SnapReach);
        var cuts = Cuts(CadSnap.Prim.Seg(a, b), boundaries, Param);
        if (g.IsRay)
        {
            cuts = [.. cuts.Where(t => t > Eps)];
        }

        var (lo, hi) = Neighbors(cuts, Param(click));
        if (lo is null && hi is null)
        {
            return CadTrimResult.Fail("Nema granice: pomoćna linija se ne siječe s drugim entitetima.");
        }

        var pieces = new List<CadEntity>();
        if (lo is { } l)
        {
            pieces.Add(g.IsRay
                ? new CadLine(0, g.Layer, g.Origin, At(l))
                : new CadConstructionLine(0, g.Layer, At(l), new CadPoint(-u.X, -u.Y), true));
        }

        if (hi is { } h)
        {
            pieces.Add(new CadConstructionLine(0, g.Layer, At(h), u, true));
        }

        return new CadTrimResult(true, null, pieces);
    }

    // ---------------------------------------------------------------- luk

    private static CadTrimResult TrimArc(CadArc a, List<CadSnap.Prim> boundaries, CadPoint click)
    {
        var start = Normalize(a.StartAngle * Math.PI / 180.0);
        var sweep = a.SweepRadians;
        if (!(a.Radius > Eps) || sweep < Eps)
        {
            return CadTrimResult.Fail("Luk nulte duljine.");
        }

        double Param(CadPoint p)
        {
            var d = Normalize(CadArcMath.Angle(a.Center.X, a.Center.Y, p.X, p.Y) - start);
            if (d > sweep + 1e-6)
            {
                // Točka izvan raspona (šum pri kraju): bliži kraj odlučuje.
                return d - sweep < TwoPi - d ? 1 : 0;
            }

            return Math.Min(d / sweep, 1);
        }

        var cuts = DropEndTouches(Cuts(CadSnap.Prim.Arc(a.Center, a.Radius, start, sweep), boundaries, Param), 1);
        var tc = Param(click);
        var (lo, hi) = Neighbors(cuts, tc);
        if (lo is null && hi is null)
        {
            return CadTrimResult.Fail("Nema granice: luk se ne siječe s drugim entitetima.");
        }

        var sweepDegrees = sweep * 180.0 / Math.PI;
        var pieces = new List<CadEntity>();
        if (lo is { } u0 && u0 * sweep > 1e-7)
        {
            pieces.Add(new CadArc(0, a.Layer, a.Center, a.Radius, NormalizeDegrees(a.StartAngle), NormalizeDegrees(a.StartAngle + (u0 * sweepDegrees))));
        }

        if (hi is { } u1 && (1 - u1) * sweep > 1e-7)
        {
            pieces.Add(new CadArc(0, a.Layer, a.Center, a.Radius, NormalizeDegrees(a.StartAngle + (u1 * sweepDegrees)), NormalizeDegrees(a.StartAngle + sweepDegrees)));
        }

        return new CadTrimResult(true, null, pieces);
    }

    // ---------------------------------------------------------------- kružnica

    private static CadTrimResult TrimCircle(CadCircle c, List<CadSnap.Prim> boundaries, CadPoint click)
    {
        if (!(c.Radius > Eps))
        {
            return CadTrimResult.Fail("Kružnica nultog polumjera.");
        }

        double Param(CadPoint p) => CadArcMath.Angle(c.Center.X, c.Center.Y, p.X, p.Y);

        var cuts = Cuts(CadSnap.Prim.Arc(c.Center, c.Radius, 0, TwoPi), boundaries, Param);
        if (cuts.Count < 2)
        {
            return CadTrimResult.Fail("Kružnica treba barem dvije granice (dva sjecišta) da bi se skratila.");
        }

        var tc = Param(click);
        double? lo = null;
        double? hi = null;
        foreach (var cut in cuts)
        {
            if (cut < tc - Eps)
            {
                lo = cut;
            }
            else if (cut > tc + Eps && hi is null)
            {
                hi = cut;
            }
        }

        lo ??= cuts[^1]; // klik prije prvog sjecišta: prethodno je zadnje (preko 0°)
        hi ??= cuts[0];
        if (Math.Abs(lo.Value - hi.Value) < Eps)
        {
            return CadTrimResult.Fail("Kružnica treba barem dvije različite granice.");
        }

        // Ostaje luk od hi do lo (suprotno od kazaljke).
        var piece = new CadArc(0, c.Layer, c.Center, c.Radius, NormalizeDegrees(hi.Value * 180.0 / Math.PI), NormalizeDegrees(lo.Value * 180.0 / Math.PI));
        return new CadTrimResult(true, null, [piece]);
    }

    // ---------------------------------------------------------------- elipsa / eliptični luk

    private const int EllipseSamples = 360;

    private static CadTrimResult TrimEllipse(CadEllipse el, List<CadSnap.Prim> boundaries, CadPoint click)
    {
        var a = el.MajorRadius;
        var b = el.MinorRadius;
        if (!(a > Eps) || !(b > Eps))
        {
            return CadTrimResult.Fail("Elipsa nulte veličine.");
        }

        var e1x = el.MajorAxisEnd.X / a;
        var e1y = el.MajorAxisEnd.Y / a;
        var sweep = el.SweepRadians;
        var start = Normalize(el.StartParameter);
        var full = el.IsFull;

        double Raw(CadPoint p)
        {
            var dx = p.X - el.Center.X;
            var dy = p.Y - el.Center.Y;
            var u = (dx * e1x) + (dy * e1y);
            var v = (-dx * e1y) + (dy * e1x);
            return Normalize(Math.Atan2(v / b, u / a));
        }

        double Param(CadPoint p)
        {
            var t = Raw(p);
            if (full)
            {
                return t;
            }

            var d = Normalize(t - start);
            if (d > sweep + 1e-6)
            {
                return d - sweep < TwoPi - d ? 1 : 0; // izvan raspona: bliži kraj odlučuje
            }

            return Math.Min(d / sweep, 1);
        }

        var all = new List<double>();
        var points = new List<CadPoint>();
        var previous = el.PointAt(el.StartParameter);
        for (var i = 1; i <= EllipseSamples; i++)
        {
            var next = el.PointAt(el.StartParameter + (sweep * i / EllipseSamples));
            var segment = CadSnap.Prim.Seg(previous, next);
            foreach (var boundary in boundaries)
            {
                points.Clear();
                CadSnap.Intersect(segment, boundary, points);
                foreach (var point in points)
                {
                    all.Add(Param(point));
                }
            }

            previous = next;
        }

        var cuts = Distinct(all);
        if (!full)
        {
            cuts = DropEndTouches(cuts, 1);
        }

        var tc = Param(click);
        if (!full)
        {
            var (lo, hi) = Neighbors(cuts, tc);
            if (lo is null && hi is null)
            {
                return CadTrimResult.Fail("Nema granice: eliptični luk se ne siječe s drugim entitetima.");
            }

            var pieces = new List<CadEntity>();
            if (lo is { } u0 && u0 * sweep > 1e-7)
            {
                pieces.Add(el with { Id = 0, StartParameter = el.StartParameter, EndParameter = el.StartParameter + (u0 * sweep) });
            }

            if (hi is { } u1 && (1 - u1) * sweep > 1e-7)
            {
                pieces.Add(el with { Id = 0, StartParameter = el.StartParameter + (u1 * sweep), EndParameter = el.StartParameter + sweep });
            }

            return new CadTrimResult(true, null, pieces);
        }

        if (cuts.Count < 2)
        {
            return CadTrimResult.Fail("Elipsa treba barem dvije granice (dva sjecišta) da bi se skratila.");
        }

        double? below = null;
        double? above = null;
        foreach (var cut in cuts)
        {
            if (cut < tc - Eps)
            {
                below = cut;
            }
            else if (cut > tc + Eps && above is null)
            {
                above = cut;
            }
        }

        below ??= cuts[^1];
        above ??= cuts[0];
        if (Math.Abs(below.Value - above.Value) < Eps)
        {
            return CadTrimResult.Fail("Elipsa treba barem dvije različite granice.");
        }

        // Ostaje luk od "above" do "below" (suprotno od kazaljke).
        var endParameter = below.Value > above.Value ? below.Value : below.Value + TwoPi;
        return new CadTrimResult(true, null, [el with { Id = 0, StartParameter = above.Value, EndParameter = endParameter }]);
    }

    // ---------------------------------------------------------------- polilinija (ravni segmenti)

    private static CadTrimResult TrimPolyline(CadPolyline p, List<CadSnap.Prim> boundaries, CadPoint click, bool selfIsEdge)
    {
        var n = p.Vertices.Count;
        if (n < 2 || (p.Closed && n < 3))
        {
            return CadTrimResult.Fail("Polilinija nema dovoljno vrhova.");
        }

        var pts = new List<CadPoint>(n + 1);
        foreach (var v in p.Vertices)
        {
            pts.Add(new CadPoint(v.X, v.Y));
        }

        var m = p.Closed ? n : n - 1; // broj segmenata
        if (p.Closed)
        {
            pts.Add(pts[0]); // proširena lista: točka n je ponovno vrh 0
        }

        var cuts = new List<double>();
        var tc = double.NaN;
        var bestDistance = double.PositiveInfinity;
        for (var i = 0; i < m; i++)
        {
            var a = pts[i];
            var b = pts[i + 1];
            var dx = b.X - a.X;
            var dy = b.Y - a.Y;
            var len2 = (dx * dx) + (dy * dy);
            if (len2 < Eps)
            {
                return CadTrimResult.Fail("Polilinija ima segment nulte duljine.");
            }

            double Local(CadPoint q) => Math.Clamp((((q.X - a.X) * dx) + ((q.Y - a.Y) * dy)) / len2, 0, 1);

            var d = CadArcMath.DistanceToSegment(a, b, click);
            if (d < bestDistance)
            {
                bestDistance = d;
                tc = i + Local(click);
            }

            // Samosjecište: ostali (nesusjedni) segmenti iste polilinije granice su rezanja samo ako je ona sama među rubovima (zadano: svi objekti).
            var withSelf = new List<CadSnap.Prim>(boundaries);
            for (var j = 0; j < m; j++)
            {
                var gap = Math.Abs(i - j);
                if (!selfIsEdge || gap <= 1 || (p.Closed && gap >= m - 1))
                {
                    continue;
                }

                withSelf.Add(CadSnap.Prim.Seg(pts[j], pts[j + 1]));
            }

            foreach (var t in Cuts(CadSnap.Prim.Seg(a, b), withSelf, Local))
            {
                var global = i + t;
                cuts.Add(p.Closed && global >= m - Eps ? 0 : global); // kraj zadnjeg segmenta zatvorene polilinije = vrh 0
            }
        }

        cuts = Distinct(cuts);

        if (!p.Closed)
        {
            cuts = DropEndTouches(cuts, m);
            var (lo, hi) = Neighbors(cuts, tc);
            if (lo is null && hi is null)
            {
                return CadTrimResult.Fail("Nema granice: polilinija se ne siječe s drugim entitetima.");
            }

            var pieces = new List<CadEntity>();
            if (lo is { } l && l > Eps)
            {
                AddPiece(pieces, p.Layer, SubPath(pts, 0, l));
            }

            if (hi is { } h && m - h > Eps)
            {
                AddPiece(pieces, p.Layer, SubPath(pts, h, m));
            }

            return new CadTrimResult(true, null, pieces);
        }

        if (cuts.Count < 2)
        {
            return CadTrimResult.Fail("Zatvorena polilinija treba barem dva sjecišta da bi se skratila.");
        }

        double loC = double.NaN;
        double hiC = double.NaN;
        for (var i = 0; i < cuts.Count; i++)
        {
            if (cuts[i] < tc - Eps)
            {
                loC = cuts[i];
            }
            else if (cuts[i] > tc + Eps && double.IsNaN(hiC))
            {
                hiC = cuts[i];
            }
        }

        if (double.IsNaN(loC))
        {
            loC = cuts[^1];
        }

        if (double.IsNaN(hiC))
        {
            hiC = cuts[0];
        }

        // Zatvoreni obris se "odmota" dvaput (točke 0..2m), pa put koji prelazi vrh 0 ostaje jedan neprekinut niz.
        var doubled = new List<CadPoint>(pts);
        for (var k = 1; k <= m; k++)
        {
            doubled.Add(pts[k]);
        }

        var path = SubPath(doubled, hiC, hiC < loC ? loC : loC + m);
        var closedPieces = new List<CadEntity>();
        AddPiece(closedPieces, p.Layer, path);
        return new CadTrimResult(true, null, closedPieces);
    }

    private static void AddPiece(List<CadEntity> pieces, string layer, List<CadPoint> path)
    {
        if (path.Count < 2)
        {
            return;
        }

        pieces.Add(new CadPolyline(0, layer, path.Select(q => new CadVertex(q.X, q.Y, 0)).ToArray(), false));
    }

    /// <summary>Točke puta od parametra <paramref name="t0"/> do <paramref name="t1"/> (cijeli broj k = vrh k), bez udvostručenih točaka.</summary>
    private static List<CadPoint> SubPath(List<CadPoint> pts, double t0, double t1)
    {
        var result = new List<CadPoint> { PointAt(pts, t0) };
        var first = (int)Math.Floor(t0 + 1e-12) + 1;
        var last = (int)Math.Ceiling(t1 - 1e-12) - 1;
        for (var k = first; k <= last && k < pts.Count; k++)
        {
            Append(result, pts[k]);
        }

        Append(result, PointAt(pts, t1));
        return result;
    }

    private static void Append(List<CadPoint> list, CadPoint p)
    {
        if (list.Count == 0 || Math.Abs(list[^1].X - p.X) > Eps || Math.Abs(list[^1].Y - p.Y) > Eps)
        {
            list.Add(p);
        }
    }

    private static CadPoint PointAt(List<CadPoint> pts, double t)
    {
        var i = Math.Clamp((int)Math.Floor(t), 0, pts.Count - 2);
        var u = t - i;
        return new CadPoint(pts[i].X + (u * (pts[i + 1].X - pts[i].X)), pts[i].Y + (u * (pts[i + 1].Y - pts[i].Y)));
    }

    // ---------------------------------------------------------------- polilinija s lukovima (bulge)

    private sealed record BulgeSeg(CadPoint A, CadPoint B, double Bulge, bool IsArc, double Cx, double Cy, double R, double Start, double Sweep)
    {
        public CadSnap.Prim Prim => IsArc ? CadSnap.Prim.Arc(new CadPoint(Cx, Cy), R, Start, Sweep) : CadSnap.Prim.Seg(A, B);

        /// <summary>Parametar točke na segmentu: 0 = A, 1 = B.</summary>
        public double Param(CadPoint q)
        {
            if (!IsArc)
            {
                var dx = B.X - A.X;
                var dy = B.Y - A.Y;
                return Math.Clamp((((q.X - A.X) * dx) + ((q.Y - A.Y) * dy)) / ((dx * dx) + (dy * dy)), 0, 1);
            }

            var d = Normalize(CadArcMath.Angle(Cx, Cy, q.X, q.Y) - Start);
            double frac;
            if (d > Sweep + 1e-6)
            {
                frac = d - Sweep < TwoPi - d ? 1 : 0;
            }
            else
            {
                frac = Math.Min(d / Sweep, 1);
            }

            return Bulge > 0 ? frac : 1 - frac;
        }

        public CadPoint At(double u)
        {
            if (!IsArc)
            {
                return new CadPoint(A.X + (u * (B.X - A.X)), A.Y + (u * (B.Y - A.Y)));
            }

            var angle = Bulge > 0 ? Start + (Sweep * u) : Start + (Sweep * (1 - u));
            return new CadPoint(Cx + (R * Math.Cos(angle)), Cy + (R * Math.Sin(angle)));
        }

        public double Distance(CadPoint q)
            => IsArc ? CadArcMath.DistanceToArc(Cx, Cy, R, Start, Sweep, q) : CadArcMath.DistanceToSegment(A, B, q);

        /// <summary>Bulge dijela segmenta duljine <paramref name="fraction"/> (udio kuta luka).</summary>
        public double SubBulge(double fraction) => IsArc ? Math.Tan(Math.Atan(Bulge) * fraction) : 0;
    }

    private static CadTrimResult TrimPolylineBulge(CadPolyline p, List<CadSnap.Prim> boundaries, CadPoint click, bool selfIsEdge)
    {
        var v = p.Vertices;
        var n = v.Count;
        if (n < 2 || (p.Closed && n < 3))
        {
            return CadTrimResult.Fail("Polilinija nema dovoljno vrhova.");
        }

        var m = p.Closed ? n : n - 1;
        var segs = new List<BulgeSeg>(m);
        for (var i = 0; i < m; i++)
        {
            var a = new CadPoint(v[i].X, v[i].Y);
            var b = new CadPoint(v[(i + 1) % n].X, v[(i + 1) % n].Y);
            if (Math.Abs(a.X - b.X) < Eps && Math.Abs(a.Y - b.Y) < Eps)
            {
                return CadTrimResult.Fail("Polilinija ima segment nulte duljine.");
            }

            segs.Add(CadArcMath.TryBulgeArc(a, b, v[i].Bulge, out var cx, out var cy, out var r, out var st, out var sw)
                ? new BulgeSeg(a, b, v[i].Bulge, true, cx, cy, r, st, sw)
                : new BulgeSeg(a, b, 0, false, 0, 0, 0, 0, 0));
        }

        var cuts = new List<double>();
        var tc = double.NaN;
        var bestDistance = double.PositiveInfinity;
        for (var i = 0; i < m; i++)
        {
            var seg = segs[i];
            var d = seg.Distance(click);
            if (d < bestDistance)
            {
                bestDistance = d;
                tc = i + seg.Param(click);
            }

            var all = new List<CadSnap.Prim>(boundaries);
            if (selfIsEdge)
            {
                for (var j = 0; j < m; j++)
                {
                    var gap = Math.Abs(i - j);
                    if (gap > 1 && !(p.Closed && gap >= m - 1))
                    {
                        all.Add(segs[j].Prim);
                    }
                }
            }

            foreach (var t in Cuts(seg.Prim, all, seg.Param))
            {
                var global = i + t;
                cuts.Add(p.Closed && global >= m - Eps ? 0 : global);
            }
        }

        cuts = Distinct(cuts);
        if (!p.Closed)
        {
            cuts = DropEndTouches(cuts, m);
            var (lo, hi) = Neighbors(cuts, tc);
            if (lo is null && hi is null)
            {
                return CadTrimResult.Fail("Nema granice: polilinija se ne siječe s drugim entitetima.");
            }

            var pieces = new List<CadEntity>();
            if (lo is { } l && l > Eps)
            {
                pieces.Add(BulgePiece(p, segs, m, 0, l));
            }

            if (hi is { } h && m - h > Eps)
            {
                pieces.Add(BulgePiece(p, segs, m, h, m));
            }

            return new CadTrimResult(true, null, pieces);
        }

        if (cuts.Count < 2)
        {
            return CadTrimResult.Fail("Zatvorena polilinija treba barem dva sjecišta da bi se skratila.");
        }

        double loC = double.NaN;
        double hiC = double.NaN;
        foreach (var c in cuts)
        {
            if (c < tc - Eps)
            {
                loC = c;
            }
            else if (c > tc + Eps && double.IsNaN(hiC))
            {
                hiC = c;
            }
        }

        if (double.IsNaN(loC))
        {
            loC = cuts[^1];
        }

        if (double.IsNaN(hiC))
        {
            hiC = cuts[0];
        }

        return new CadTrimResult(true, null, [BulgePiece(p, segs, m, hiC, hiC < loC ? loC : loC + m)]);
    }

    /// <summary>Dio polilinije od parametra t0 do t1 (indeks segmenta po modulu m, pa put može prijeći vrh 0 zatvorene polilinije); širine se interpoliraju na mjestu reza.</summary>
    private static CadPolyline BulgePiece(CadPolyline source, List<BulgeSeg> segs, int m, double t0, double t1)
    {
        var piece = BulgePieceGeometry(source.Layer, segs, m, t0, t1);
        return CadPolylineEdit.WithRangeWidths(piece, source, t0, t1) ?? piece;
    }

    private static CadPolyline BulgePieceGeometry(string layer, List<BulgeSeg> segs, int m, double t0, double t1)
    {
        var i0 = (int)Math.Floor(t0 + 1e-12);
        var u0 = t0 - i0;
        var i1 = Math.Max(i0, (int)Math.Ceiling(t1 - 1e-12) - 1);
        var u1 = t1 - i1;
        var first = segs[i0 % m];
        var vertices = new List<CadVertex>();
        var start = first.At(u0);
        if (i0 == i1)
        {
            vertices.Add(new CadVertex(start.X, start.Y, first.SubBulge(u1 - u0)));
            var end = first.At(u1);
            vertices.Add(new CadVertex(end.X, end.Y, 0));
            return new CadPolyline(0, layer, vertices, false);
        }

        vertices.Add(new CadVertex(start.X, start.Y, first.SubBulge(1 - u0)));
        for (var k = i0 + 1; k <= i1; k++)
        {
            var seg = segs[k % m];
            vertices.Add(new CadVertex(seg.A.X, seg.A.Y, k < i1 ? seg.Bulge : seg.SubBulge(u1)));
        }

        var last = segs[i1 % m];
        var tip = last.At(u1);
        vertices.Add(new CadVertex(tip.X, tip.Y, 0));
        return new CadPolyline(0, layer, vertices, false);
    }

    // ---------------------------------------------------------------- zajedničko

    /// <summary>Parametri sjecišta mete sa svim rubovima, poredani uzlazno bez udvostručenja.</summary>
    private static List<double> Cuts(CadSnap.Prim target, List<CadSnap.Prim> boundaries, Func<CadPoint, double> param)
    {
        var all = new List<double>();
        var points = new List<CadPoint>();
        foreach (var boundary in boundaries)
        {
            points.Clear();
            CadSnap.Intersect(target, boundary, points);
            foreach (var point in points)
            {
                all.Add(param(point));
            }
        }

        return Distinct(all);
    }

    /// <summary>
    /// Otvorena krivulja koja rub samo DODIRUJE svojim krajem (npr. dužina koja završava na liniji pravokutnika) nije presječena:
    /// takvo sjecište nije granica rezanja (AutoCAD: „objekt se ne siječe s rubom”), pa se ne smije skratiti cijela krivulja.
    /// </summary>
    private static List<double> DropEndTouches(List<double> cuts, double max)
        => [.. cuts.Where(t => t > 1e-7 * max && t < max - (1e-7 * max))];

    private static List<double> Distinct(List<double> values)
    {
        values.Sort();
        var result = new List<double>(values.Count);
        foreach (var v in values)
        {
            if (result.Count == 0 || v - result[^1] > Eps)
            {
                result.Add(v);
            }
        }

        return result;
    }

    /// <summary>Najbliže sjecište ispod i iznad <paramref name="at"/> (bez onih koja se poklapaju s klikom).</summary>
    private static (double? Lo, double? Hi) Neighbors(List<double> cuts, double at)
    {
        double? lo = null;
        double? hi = null;
        foreach (var cut in cuts)
        {
            if (cut < at - Eps)
            {
                lo = cut;
            }
            else if (cut > at + Eps && hi is null)
            {
                hi = cut;
            }
        }

        return (lo, hi);
    }

    private static double Normalize(double angle)
    {
        var a = angle % TwoPi;
        return a < 0 ? a + TwoPi : a;
    }

    private static double NormalizeDegrees(double degrees)
    {
        var d = degrees % 360.0;
        return d < 0 ? d + 360.0 : d;
    }
}
