namespace Inostvor.Cad;

/// <summary>
/// Ishod TRIM-a: <see cref="Pieces"/> su novi entiteti (Id 0, sloj mete) koji zamjenjuju metu; prazno uz uspjeh znači da je meta
/// u cijelosti uklonjena. <see cref="Failure"/> je razlog neuspjeha (meta se ne mijenja).
/// </summary>
public sealed record CadTrimResult(bool Success, string? Failure, IReadOnlyList<CadEntity> Pieces)
{
    public static CadTrimResult Fail(string reason) => new(false, reason, []);
}

/// <summary>
/// TRIM u „brzom" načinu AutoCAD-a: rubovi su SVI ostali nacrtani entiteti, a klik na meti uklanja dio između dva najbliža
/// sjecišta oko klika (ili do jedinog sjecišta ako s druge strane nema granice). Podržane mete: dužina, luk, kružnica i
/// polilinija BEZ lukova (otvorena i zatvorena). Elipsa, SPLINE i polilinija s lukovima nisu podržani kao mete (razlog se vraća);
/// kao rubovi sudjeluju svi entiteti (elipsa i spline kao aproksimacija). Nema produživanja do rubova koji se ne sijeku.
/// </summary>
public static class CadTrim
{
    private const double Eps = 1e-9;
    private const double TwoPi = 2 * Math.PI;

    public static CadTrimResult Trim(CadDocument document, CadEntity target, CadPoint click)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(target);

        var boundaries = new List<CadSnap.Prim>();
        foreach (var e in document.Entities)
        {
            if (e.Id == target.Id || document.FindLayer(e.Layer) is not { IsDrawn: true })
            {
                continue;
            }

            boundaries.AddRange(CadSnap.PrimsOf(e));
        }

        return target switch
        {
            CadLine l => TrimLine(l, boundaries, click),
            CadArc a => TrimArc(a, boundaries, click),
            CadCircle c => TrimCircle(c, boundaries, click),
            CadPolyline p when p.Vertices.Any(v => Math.Abs(v.Bulge) > 1e-12) =>
                CadTrimResult.Fail("TRIM ne podržava polilinije s lukovima (bulge)."),
            CadPolyline p => TrimPolyline(p, boundaries, click),
            CadEllipse => CadTrimResult.Fail("TRIM ne podržava elipsu kao metu."),
            CadSpline => CadTrimResult.Fail("TRIM ne podržava SPLINE kao metu."),
            _ => CadTrimResult.Fail("TRIM ne podržava entitet " + target.TypeName + "."),
        };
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

        var cuts = Cuts(CadSnap.Prim.Seg(l.Start, l.End), boundaries, Param);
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

        var cuts = Cuts(CadSnap.Prim.Arc(a.Center, a.Radius, start, sweep), boundaries, Param);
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

    // ---------------------------------------------------------------- polilinija (ravni segmenti)

    private static CadTrimResult TrimPolyline(CadPolyline p, List<CadSnap.Prim> boundaries, CadPoint click)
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

            foreach (var t in Cuts(CadSnap.Prim.Seg(a, b), boundaries, Local))
            {
                var global = i + t;
                cuts.Add(p.Closed && global >= m - Eps ? 0 : global); // kraj zadnjeg segmenta zatvorene polilinije = vrh 0
            }
        }

        cuts = Distinct(cuts);

        if (!p.Closed)
        {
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
