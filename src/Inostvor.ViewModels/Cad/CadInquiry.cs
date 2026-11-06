using System.Globalization;
using Inostvor.Cad;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// Gornja traka CAD-a, alati DIST i AREA: čiste funkcije nad modelom. Sve je u JEDINICAMA CRTEŽA (bez pretvorbe, bez skaliranja);
/// zaokružuje se samo pri prikazu (tri decimale, kao E2), izračun radi s punom točnošću. Ne mijenja dokument.
/// </summary>
internal static class CadInquiry
{
    /// <summary>Udaljenost dviju točaka i priraštaji.</summary>
    internal static double Distance(double x1, double y1, double x2, double y2)
    {
        var dx = x2 - x1;
        var dy = y2 - y1;
        return Math.Sqrt((dx * dx) + (dy * dy));
    }

    /// <summary>
    /// Točka upisana u naredbeni redak: <c>X,Y</c> (apsolutno), <c>@dX,dY</c> (relativno prema prethodnoj točki) ili
    /// <c>duljina&lt;kut</c> / <c>@duljina&lt;kut</c> (polarno, kut u stupnjevima, suprotno od kazaljke). Decimalna točka; zarez ili
    /// točka-zarez dijeli X i Y. Relativni oblici traže prethodnu točku.
    /// </summary>
    internal static bool TryParsePoint(string text, Inostvor.Kernel.Primitives.Point2? previous, out Inostvor.Kernel.Primitives.Point2 point)
    {
        point = default;
        var s = (text ?? string.Empty).Trim();
        var relative = s.StartsWith('@');
        if (s == "@" && previous is { } last)
        {
            point = last; // sam "@" = prethodna točka (kao u AutoCAD-u; BREAK: prekid u jednoj točki)
            return true;
        }

        if (relative)
        {
            if (previous is null)
            {
                return false;
            }

            s = s[1..];
        }

        var baseX = relative ? previous!.Value.X : 0;
        var baseY = relative ? previous!.Value.Y : 0;

        var polar = s.Split('<');
        if (polar.Length == 2)
        {
            if (!TryNum(polar[0], out var length) || !TryNum(polar[1], out var angle))
            {
                return false;
            }

            var rad = angle * Math.PI / 180.0;
            point = new Inostvor.Kernel.Primitives.Point2(baseX + (length * Math.Cos(rad)), baseY + (length * Math.Sin(rad)));
            return true;
        }

        var parts = s.Split([',', ';']);
        if (parts.Length != 2 || !TryNum(parts[0], out var x) || !TryNum(parts[1], out var y))
        {
            return false;
        }

        point = new Inostvor.Kernel.Primitives.Point2(baseX + x, baseY + y);
        return true;
    }

    /// <summary>Običan broj (decimalna točka) — za polumjer, kut i odmak upisane u naredbeni redak.</summary>
    internal static bool TryParseNumber(string text, out double value) => TryNum(text ?? string.Empty, out value);

    private static bool TryNum(string s, out double value)
        => double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    internal static string DistanceText(double x1, double y1, double x2, double y2, string unit, CadUnitSettings? units = null)
    {
        if (units is null)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"DIST: {CadEntityDescription.Num(Distance(x1, y1, x2, y2))} {unit} (ΔX {CadEntityDescription.Num(x2 - x1)}, ΔY {CadEntityDescription.Num(y2 - y1)})");
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"DIST: {units.FormatLength(Distance(x1, y1, x2, y2))} {unit} (ΔX {units.FormatLength(x2 - x1)}, ΔY {units.FormatLength(y2 - y1)})");
    }

    /// <summary>
    /// Površina zatvorenog obrisa: kružnica, puna elipsa i zatvorena polilinija s najmanje 3 vrha (uključujući zaobljenja/bulge).
    /// Otvoreni obrisi (dužina, luk, otvorena polilinija) i ostali tipovi nemaju izračun površine → <c>false</c> uz razlog.
    /// Samopresijecanje polilinije se ne provjerava (rezultat je tada neto površina po pravilu nultog smota).
    /// </summary>
    internal static bool TryArea(CadEntity entity, out double area, out string reason)
    {
        ArgumentNullException.ThrowIfNull(entity);
        area = 0;
        reason = string.Empty;
        switch (entity)
        {
            case CadCircle c:
                area = Math.PI * c.Radius * c.Radius;
                return double.IsFinite(area);
            case CadEllipse e when e.IsFull:
                area = Math.PI * e.MajorRadius * e.MinorRadius;
                return double.IsFinite(area);
            case CadEllipse:
                reason = "eliptični luk je otvoren obris";
                return false;
            case CadPolyline p when p.Closed && p.Vertices.Count >= 3:
                area = PolylineArea(p);
                if (double.IsFinite(area))
                {
                    return true;
                }

                reason = "polilinija ima nevaljane vrhove";
                return false;
            case CadPolyline p:
                reason = p.Closed ? "polilinija ima manje od 3 vrha" : "polilinija je otvorena";
                return false;
            case CadLine:
            case CadArc:
                reason = "otvoreni obris nema površinu";
                return false;
            default:
                reason = "tip entiteta nije podržan za površinu";
                return false;
        }
    }

    /// <summary>Shoelace (neto) + segmenti kružnih zaobljenja: pozitivan bulge = luk suprotno od kazaljke, izbočen udesno od smjera.</summary>
    private static double PolylineArea(CadPolyline p)
    {
        var v = p.Vertices;
        var twice = 0.0;
        var segments = 0.0;
        for (var i = 0; i < v.Count; i++)
        {
            var a = v[i];
            var b = v[(i + 1) % v.Count];
            twice += (a.X * b.Y) - (b.X * a.Y);
            if (a.Bulge != 0.0)
            {
                var theta = 4.0 * Math.Atan(a.Bulge);                 // predznačeni središnji kut
                var chord = Distance(a.X, a.Y, b.X, b.Y);
                var half = Math.Abs(theta) / 2.0;
                if (chord > 0.0 && Math.Sin(half) > 0.0)
                {
                    var r = chord / (2.0 * Math.Sin(half));
                    segments += Math.Sign(theta) * 0.5 * r * r * (Math.Abs(theta) - Math.Sin(Math.Abs(theta)));
                }
            }
        }

        // Zaobljenja su relativna prema smjeru obilaska, pa je za CCW i CW obris površina |shoelace + segmenti|.
        return Math.Abs((twice / 2.0) + segments);
    }

    private readonly record struct Piece(CadPoint Start, CadPoint End, Mom M, double DirStart, double DirEndBack, int Id)
    {
        public double Term => M.A;
    }

    /// <summary>Smjer prvog (<paramref name="start"/>) odnosno obrnut smjer zadnjeg segmenta polilinije, s korekcijom za zaobljenje (bulge).</summary>
    private static double PolyDir(IReadOnlyList<CadVertex> v, bool start)
    {
        var a = start ? v[0] : v[^2];
        var b = start ? v[1] : v[^1];
        var chord = Math.Atan2(b.Y - a.Y, b.X - a.X);
        var half = 2.0 * Math.Atan(a.Bulge); // pola središnjeg kuta (4·atan(b) / 2)
        return start ? chord - half : chord + Math.PI + half;
    }

    private static bool TryPiece(CadEntity e, out Piece piece, out string reason)
    {
        piece = default;
        reason = string.Empty;
        switch (e)
        {
            case CadLine l:
                piece = new Piece(
                    l.Start, l.End, CadMoments.Line(l.Start, l.End),
                    Math.Atan2(l.End.Y - l.Start.Y, l.End.X - l.Start.X), Math.Atan2(l.Start.Y - l.End.Y, l.Start.X - l.End.X), l.Id);
                return true;
            case CadArc a:
                {
                    var a0 = a.StartAngle * Math.PI / 180.0;
                    var a1 = a.EndAngle * Math.PI / 180.0;
                    var sweep = (a1 - a0) % (2.0 * Math.PI);
                    if (sweep <= 0)
                    {
                        sweep += 2.0 * Math.PI;
                    }

                    var r = a.Radius;
                    var arcMom = CadMoments.Arc(a.Center.X, a.Center.Y, r, a0, a0 + sweep);
                    piece = new Piece(
                        new CadPoint(a.Center.X + (r * Math.Cos(a0)), a.Center.Y + (r * Math.Sin(a0))),
                        new CadPoint(a.Center.X + (r * Math.Cos(a1)), a.Center.Y + (r * Math.Sin(a1))),
                        arcMom, a0 + (Math.PI / 2.0), a1 - (Math.PI / 2.0), a.Id);
                    return true;
                }

            case CadPolyline p when !p.Closed && p.Vertices.Count >= 2:
                piece = new Piece(
                    new CadPoint(p.Vertices[0].X, p.Vertices[0].Y),
                    new CadPoint(p.Vertices[^1].X, p.Vertices[^1].Y),
                    CadMoments.Polyline(p.Vertices, false),
                    PolyDir(p.Vertices, true), PolyDir(p.Vertices, false), p.Id);
                return true;
            case CadSpline s when s.Approximation.Count >= 2:
                {
                    var ap = s.Approximation;
                    piece = new Piece(
                        ap[0], ap[^1], CadMoments.Points(ap),
                        Math.Atan2(ap[1].Y - ap[0].Y, ap[1].X - ap[0].X),
                        Math.Atan2(ap[^2].Y - ap[^1].Y, ap[^2].X - ap[^1].X), s.Id);
                    return true;
                }

            case CadEllipse el when !el.IsFull:
                {
                    const int samples = 64; // samo za smjerove na krajevima; integrali su točni (Gauss po parametru)
                    var pts = new CadVertex[samples + 1];
                    for (var i = 0; i <= samples; i++)
                    {
                        var q = el.PointAt(el.StartParameter + (el.SweepRadians * i / samples));
                        pts[i] = new CadVertex(q.X, q.Y, 0.0);
                    }

                    piece = new Piece(
                        new CadPoint(pts[0].X, pts[0].Y), new CadPoint(pts[samples].X, pts[samples].Y),
                        CadMoments.Ellipse(el, el.StartParameter, el.StartParameter + el.SweepRadians),
                        PolyDir(pts, true), PolyDir(pts, false), el.Id);
                    return true;
                }

            default:
                reason = $"{e.TypeName} #{e.Id} ne može biti dio spojene konture";
                return false;
        }
    }

    /// <summary>
    /// Površina JEDNE zatvorene konture složene od više entiteta (dužine, lukovi, otvorene polilinije, spline) koji se spajaju krajevima
    /// unutar <see cref="CadChains.DefaultTolerance"/>. Odbija se grananje, otvoren lanac i entiteti koji nisu dijelovi konture.
    /// </summary>
    internal static bool TryChainArea(IReadOnlyList<CadEntity> entities, out double area, out string reason)
        => TryChainArea(entities, out area, out _, out reason);

    internal static bool TryChainArea(IReadOnlyList<CadEntity> entities, out double area, out Mom mom, out string reason)
    {
        ArgumentNullException.ThrowIfNull(entities);
        area = 0;
        mom = default;
        var pieces = new List<Piece>();
        foreach (var e in entities)
        {
            if (!TryPiece(e, out var piece, out reason))
            {
                return false;
            }

            pieces.Add(piece);
        }

        if (pieces.Count < 2)
        {
            reason = "odaberite barem dva spojena entiteta";
            return false;
        }

        const double tol = CadChains.DefaultTolerance;
        var used = new bool[pieces.Count];
        used[0] = true;
        var origin = pieces[0].Start;
        var current = pieces[0].End;
        var sum = pieces[0].Term;
        var msum = pieces[0].M;
        for (var step = 1; step < pieces.Count; step++)
        {
            var found = -1;
            var reversed = false;
            for (var i = 0; i < pieces.Count; i++)
            {
                if (used[i])
                {
                    continue;
                }

                var atStart = Distance(current.X, current.Y, pieces[i].Start.X, pieces[i].Start.Y) <= tol;
                var atEnd = Distance(current.X, current.Y, pieces[i].End.X, pieces[i].End.Y) <= tol;
                if (!atStart && !atEnd)
                {
                    continue;
                }

                if (found >= 0)
                {
                    reason = "kontura se grana";
                    return false;
                }

                found = i;
                reversed = !atStart;
            }

            if (found < 0)
            {
                reason = "lanac nije zatvoren";
                return false;
            }

            used[found] = true;
            var next = pieces[found];
            sum += reversed ? -next.Term : next.Term;
            msum += reversed ? next.M.Reverse() : next.M;
            current = reversed ? next.Start : next.End;
        }

        if (Distance(current.X, current.Y, origin.X, origin.Y) > tol)
        {
            reason = "lanac nije zatvoren";
            return false;
        }

        area = Math.Abs(sum);
        mom = msum;
        reason = string.Empty;
        return double.IsFinite(area);
    }

    /// <summary>
    /// Najmanja zatvorena petlja (lice planarnog grafa) koja prolazi kroz entitet <paramref name="clickedId"/>, kad se konture dodiruju
    /// pa lanac grana. Entiteti se spajaju krajevima unutar <see cref="CadChains.DefaultTolerance"/>; na svakom čvoru petlja skreće
    /// na prvi brid u smjeru kazaljke od brida kojim je došla. Od dva lica uz entitet uzima se manje omeđeno.
    /// </summary>
    internal static bool TryLoopArea(IReadOnlyList<CadEntity> entities, int clickedId, double tol, double maxGap, out double area, out int count, out string note, out string reason)
        => TryLoopArea(entities, clickedId, tol, maxGap, out area, out count, out note, out _, out reason);

    internal static bool TryLoopArea(IReadOnlyList<CadEntity> entities, int clickedId, double tol, double maxGap, out double area, out int count, out string note, out Mom mom, out string reason)
    {
        mom = default;
        ArgumentNullException.ThrowIfNull(entities);
        area = 0;
        count = 0;
        note = string.Empty;
        var pieces = new List<Piece>();
        foreach (var e in entities)
        {
            if (TryPiece(e, out var piece, out _) && !IsTiny(e, tol))
            {
                pieces.Add(piece); // mikrosegmenti (cijeli unutar tolerancije) nemaju smjer i kvare redoslijed grana — izostavljaju se
            }
        }

        var clicked = pieces.FindIndex(pc => pc.Id == clickedId);
        if (clicked < 0)
        {
            reason = "kliknuti entitet nije dio spojene konture";
            return false;
        }

        var nodes = new List<CadPoint>();
        int NodeOf(CadPoint pt)
        {
            for (var i = 0; i < nodes.Count; i++)
            {
                if (Distance(nodes[i].X, nodes[i].Y, pt.X, pt.Y) <= tol)
                {
                    return i;
                }
            }

            nodes.Add(pt);
            return nodes.Count - 1;
        }

        var n = pieces.Count;
        var from = new int[2 * n];
        var to = new int[2 * n];
        var dir = new double[2 * n];
        var term = new double[2 * n];
        var startPt = new CadPoint[2 * n];
        var endPt = new CadPoint[2 * n];
        for (var i = 0; i < n; i++)
        {
            var pc = pieces[i];
            var a = NodeOf(pc.Start);
            var b = NodeOf(pc.End);
            from[2 * i] = a; to[2 * i] = b; dir[2 * i] = pc.DirStart; term[2 * i] = pc.Term;
            startPt[2 * i] = pc.Start; endPt[2 * i] = pc.End; startPt[(2 * i) + 1] = pc.End; endPt[(2 * i) + 1] = pc.Start;
            from[(2 * i) + 1] = b; to[(2 * i) + 1] = a; dir[(2 * i) + 1] = pc.DirEndBack; term[(2 * i) + 1] = -pc.Term;
        }

        // Razmaci u obrisu: krajevi koji imaju samo jedan spoj (otvoreni krajevi) spajaju se u parove najbližih, do maxGap.
        // Ne grupira se globalno većom tolerancijom (to bi spojilo gusto susjedne čvorove); premosnica ulazi u površinu.
        var degree = new int[nodes.Count];
        for (var h = 0; h < 2 * n; h++)
        {
            degree[from[h]]++;
        }

        var open = new List<int>();
        for (var v = 0; v < degree.Length; v++)
        {
            if (degree[v] == 1)
            {
                open.Add(v);
            }
        }

        var candidates = new List<(double Dist, int A, int B)>();
        for (var i = 0; i < open.Count; i++)
        {
            for (var j = i + 1; j < open.Count; j++)
            {
                var d = Distance(nodes[open[i]].X, nodes[open[i]].Y, nodes[open[j]].X, nodes[open[j]].Y);
                if (d <= maxGap)
                {
                    candidates.Add((d, open[i], open[j]));
                }
            }
        }

        candidates.Sort((x, y) => x.Dist.CompareTo(y.Dist));
        var remap = new int[nodes.Count];
        for (var v = 0; v < remap.Length; v++)
        {
            remap[v] = v;
        }

        var paired = new HashSet<int>();
        var bridged = 0;
        var widest = 0.0;
        foreach (var (dist, a, b) in candidates)
        {
            if (paired.Contains(a) || paired.Contains(b))
            {
                continue;
            }

            paired.Add(a);
            paired.Add(b);
            remap[b] = a;
            bridged++;
            widest = Math.Max(widest, dist);
        }

        if (bridged > 0)
        {
            for (var h = 0; h < 2 * n; h++)
            {
                from[h] = remap[from[h]];
                to[h] = remap[to[h]];
            }

            note = string.Create(CultureInfo.InvariantCulture, $", premošćeno razmaka: {bridged}, najveći {CadEntityDescription.Num(widest)}");
        }

        var outgoing = new List<int>[nodes.Count];
        for (var v = 0; v < outgoing.Length; v++)
        {
            outgoing[v] = [];
        }

        for (var h = 0; h < 2 * n; h++)
        {
            outgoing[from[h]].Add(h);
        }

        int Next(int h)
        {
            var twin = h ^ 1;
            var best = twin;
            var bestDelta = double.MaxValue;
            foreach (var o in outgoing[to[h]])
            {
                if (o == twin)
                {
                    continue;
                }

                var delta = (dir[twin] - dir[o]) % (2.0 * Math.PI);
                if (delta <= 0)
                {
                    delta += 2.0 * Math.PI;
                }

                if (delta < bestDelta)
                {
                    bestDelta = delta;
                    best = o;
                }
            }

            return best;
        }

        var bestArea = double.MaxValue;
        var bestIds = new HashSet<int>();
        var bestMom = default(Mom);
        var anyClosed = false;
        for (var side = 0; side < 2; side++)
        {
            var start = (2 * clicked) + side;
            var h = start;
            var sum = 0.0;
            var msum = default(Mom);
            var ids = new HashSet<int>();
            var closed = false;
            for (var step = 0; step <= 2 * n; step++)
            {
                sum += term[h];
                msum += (h & 1) == 0 ? pieces[h / 2].M : pieces[h / 2].M.Reverse();
                ids.Add(pieces[h / 2].Id);
                var nh = Next(h);
                // Premosnica kroz razmak između krajeva (do tolerancije): ravna dužina od kraja ovog do početka sljedećeg brida.
                sum += ((endPt[h].X * startPt[nh].Y) - (startPt[nh].X * endPt[h].Y)) / 2.0;
                msum += CadMoments.Line(endPt[h], startPt[nh]);
                h = nh;
                if (h == start)
                {
                    closed = true;
                    break;
                }
            }

            anyClosed |= closed;
            if (closed && sum > 1e-9 && sum < bestArea)
            {
                bestArea = sum;
                bestIds = ids;
                bestMom = msum;
            }
        }

        if (bestArea == double.MaxValue || !double.IsFinite(bestArea))
        {
            reason = OpenEndReason(nodes, outgoing);
            if (!anyClosed && reason.StartsWith("kroz", StringComparison.Ordinal))
            {
                reason = "petlja se ne zatvara (preklopljeni ili dvostruki segmenti na obrisu)";
            }

            return false;
        }

        area = bestArea;
        mom = bestMom;
        count = bestIds.Count;
        reason = string.Empty;
        return true;
    }

    private static bool IsTiny(CadEntity e, double tol)
    {
        switch (e)
        {
            case CadLine l:
                return Distance(l.Start.X, l.Start.Y, l.End.X, l.End.Y) <= tol;
            case CadArc a:
                return a.Radius <= tol;
            case CadPolyline p:
                return p.Vertices.All(v => Distance(v.X, v.Y, p.Vertices[0].X, p.Vertices[0].Y) <= tol);
            case CadSpline s:
                return s.Approximation.All(q => Distance(q.X, q.Y, s.Approximation[0].X, s.Approximation[0].Y) <= tol);
            default:
                return false;
        }
    }

    /// <summary>Razlog neuspjeha petlje: ako postoji čvor s jednim spojenim krajem, navodi se gdje je i koliko je najbliži drugi kraj udaljen (razmak veći od tolerancije).</summary>
    private static string OpenEndReason(List<CadPoint> nodes, List<int>[] outgoing)
    {
        for (var v = 0; v < nodes.Count; v++)
        {
            if (outgoing[v].Count != 1)
            {
                continue;
            }

            var nearest = double.MaxValue;
            for (var w = 0; w < nodes.Count; w++)
            {
                if (w != v)
                {
                    nearest = Math.Min(nearest, Distance(nodes[v].X, nodes[v].Y, nodes[w].X, nodes[w].Y));
                }
            }

            var gap = nearest == double.MaxValue ? string.Empty : $"; najbliži drugi kraj je udaljen {CadEntityDescription.Num(nearest)}";
            return $"lanac ima otvoren kraj na ({CadEntityDescription.Num(nodes[v].X)}, {CadEntityDescription.Num(nodes[v].Y)}){gap}";
        }

        return "kroz kliknuti entitet ne prolazi zatvorena petlja";
    }

    /// <summary>Najveći razmak između DVA otvorena kraja koji se premošćuje ravnom dužinom pri traženju petlje (jedinice crteža).</summary>
    internal const double LoopGapTolerance = 1.0;

    internal static string LoopAreaText(IReadOnlyList<CadEntity> entities, int clickedId, string unit)
        => TryLoopArea(entities, clickedId, CadChains.DefaultTolerance, LoopGapTolerance, out var area, out var count, out var note, out var reason)
            ? string.Create(CultureInfo.InvariantCulture, $"AREA: {CadEntityDescription.Num(area)} {unit}² (najmanja petlja kroz #{clickedId}, {count} entiteta{note})")
            : string.Create(CultureInfo.InvariantCulture, $"AREA: nije moguće — {reason}.");

    internal static string ChainAreaText(IReadOnlyList<CadEntity> entities, string unit)
        => TryChainArea(entities, out var area, out var reason)
            ? string.Create(CultureInfo.InvariantCulture, $"AREA: {CadEntityDescription.Num(area)} {unit}² (kontura od {entities.Count} entiteta)")
            : string.Create(CultureInfo.InvariantCulture, $"AREA: nije moguće — {reason}.");

    internal static string AreaText(CadEntity entity, string unit)
    {
        ArgumentNullException.ThrowIfNull(entity);
        return TryArea(entity, out var area, out var reason)
            ? string.Create(CultureInfo.InvariantCulture, $"AREA: {CadEntityDescription.Num(area)} {unit}² ({entity.TypeName} #{entity.Id})")
            : string.Create(CultureInfo.InvariantCulture, $"AREA: nije moguće — {reason} ({entity.TypeName} #{entity.Id}).");
    }
}
