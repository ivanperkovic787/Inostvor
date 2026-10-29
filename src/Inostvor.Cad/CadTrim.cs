namespace Inostvor.Cad;

/// <summary>
/// Ishod TRIM-a: <see cref="Pieces"/> su novi entiteti (Id 0, sloj mete) koji zamjenjuju metu; prazno uz uspjeh znači da je meta
/// u cijelosti uklonjena. <see cref="Failure"/> je razlog neuspjeha (meta se ne mijenja).
/// </summary>
public sealed record CadTrimResult(bool Success, string? Failure, IReadOnlyList<CadEntity> Pieces)
{
    public static CadTrimResult Fail(string reason) => new(false, reason, []);
}

/// <summary>Meta skraćivanja i točka klika po kojoj se računa koji dio nestaje.</summary>
public sealed record CadTrimTarget(CadEntity Entity, CadPoint Click);

/// <summary>
/// TRIM: rubovi su zadani odabirom (zadano SVI ostali nacrtani entiteti), a klik na meti uklanja dio između dva najbliža
/// sjecišta oko klika (ili do jedinog sjecišta ako s druge strane nema granice). Podržane mete: dužina, luk, kružnica i
/// polilinija BEZ lukova (otvorena i zatvorena) te elipsa i eliptični luk. SPLINE i polilinija s lukovima nisu podržani kao mete (razlog se vraća);
/// kao rubovi sudjeluju svi entiteti (elipsa i spline kao aproksimacija). Nema produživanja do rubova koji se ne sijeku.
/// </summary>
public static class CadTrim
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
            CadArc a => TrimArc(a, boundaries, click),
            CadCircle c => TrimCircle(c, boundaries, click),
            CadPolyline p when p.Vertices.Any(v => Math.Abs(v.Bulge) > 1e-12) =>
                CadTrimResult.Fail("TRIM ne podržava polilinije s lukovima (bulge)."),
            CadPolyline p => TrimPolyline(p, boundaries, click, edgeIds is null || edgeIds.Contains(p.Id)),
            CadEllipse el => TrimEllipse(el, boundaries, click),
            CadSpline => CadTrimResult.Fail("TRIM ne podržava SPLINE kao metu."),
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
