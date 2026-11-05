namespace Inostvor.Cad;

/// <summary>Način promjene duljine: razlika, postotak izvorne duljine, ukupna duljina ili dinamički (novi kraj zadan točkom).</summary>
public enum CadLengthenMode
{
    Delta,
    Percent,
    Total,
    Dynamic,
}

/// <summary>Ishod LENGTHEN-a: izmijenjeni entitet (isti Id kao izvornik) ili razlog neuspjeha.</summary>
public sealed record CadLengthenResult(bool Success, string? Failure, CadEntity? Entity)
{
    public static CadLengthenResult Fail(string reason) => new(false, reason, null);
}

/// <summary>
/// LENGTHEN: mijenja duljinu s kraja bližeg kliku. Dužina se produži/skrati po pravcu, luk po svojoj kružnici (središte i polumjer ostaju),
/// otvorena polilinija mijenja SAMO krajnji segment (ravni po pravcu, lučni po kružnici), ostatak geometrije se ne dira. Širine W/H
/// krajnjeg segmenta nastavljaju suženje (linearno po duljini odnosno kutu, ne ispod 0). SPLINE se može samo SKRATITI (točka reza
/// računa se po duljini luka krivulje, uz toleranciju uzorkovanja); produženje nema jednoznačan nastavak krivulje pa se odbija
/// (koristite EXTEND do ruba). Zatvoreni objekti, kružnice i pune elipse nemaju kraj pa se odbijaju.
/// </summary>
public static class CadLengthen
{
    private const double Eps = 1e-9;
    private const double TwoPi = 2 * Math.PI;

    private const string Unsupported = "LENGTHEN podržava dužine, lukove, otvorene polilinije i splineove.";

    /// <summary>Duljina objekta (luk: duljina kružnog luka; polilinija: zbroj segmenata; spline: numerički). <c>false</c> za nepodržane objekte.</summary>
    public static bool TryLength(CadEntity entity, out double length)
    {
        ArgumentNullException.ThrowIfNull(entity);
        length = 0;
        switch (entity)
        {
            case CadLine l:
                length = Dist(l.Start, l.End);
                return true;
            case CadArc a:
                length = a.Radius * a.SweepRadians;
                return true;
            case CadPolyline { Closed: false } p when p.Vertices.Count >= 2:
                for (var i = 0; i < p.Vertices.Count - 1; i++)
                {
                    length += SegmentLength(p, i);
                }

                return true;
            case CadSpline s when CadNurbs.TryValidate(s, out _):
                var samples = CadSplineOps.SampleWithParams(s);
                for (var i = 1; i < samples.Count; i++)
                {
                    length += Dist(samples[i - 1].P, samples[i].P);
                }

                return true;
            default:
                return false;
        }
    }

    /// <summary>Delta (promjena duljine, negativna skraćuje), Percent (nova duljina = postotak izvorne), Total (nova ukupna duljina).</summary>
    public static CadLengthenResult Apply(CadEntity entity, CadPoint pick, CadLengthenMode mode, double value)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (!TryLength(entity, out var length))
        {
            return CadLengthenResult.Fail(entity is CadPolyline { Closed: true } ? "Zatvorena polilinija nema kraj: LENGTHEN je ne može produžiti." : Unsupported);
        }

        if (!double.IsFinite(value))
        {
            return CadLengthenResult.Fail("Vrijednost mora biti broj.");
        }

        double delta;
        switch (mode)
        {
            case CadLengthenMode.Delta:
                delta = value;
                break;
            case CadLengthenMode.Percent:
                if (value <= 0)
                {
                    return CadLengthenResult.Fail("Postotak mora biti veći od 0.");
                }

                delta = length * ((value / 100.0) - 1.0);
                break;
            case CadLengthenMode.Total:
                if (value <= 0)
                {
                    return CadLengthenResult.Fail("Ukupna duljina mora biti veća od 0.");
                }

                delta = value - length;
                break;
            default:
                return CadLengthenResult.Fail("Dinamički način zahtijeva točku novog kraja.");
        }

        if (Math.Abs(delta) < Eps)
        {
            return CadLengthenResult.Fail("Duljina se ne mijenja.");
        }

        return ChangeEnd(entity, AtEnd(entity, pick), delta);
    }

    /// <summary>Dinamički: kraj bliži kliku <paramref name="pick"/> pomiče se na položaj <paramref name="target"/> (projiciran na pravac odnosno kružnicu objekta).</summary>
    public static CadLengthenResult Dynamic(CadEntity entity, CadPoint pick, CadPoint target)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (!TryLength(entity, out _))
        {
            return CadLengthenResult.Fail(entity is CadPolyline { Closed: true } ? "Zatvorena polilinija nema kraj: LENGTHEN je ne može produžiti." : Unsupported);
        }

        var atEnd = AtEnd(entity, pick);
        if (entity is CadSpline spline)
        {
            return ShortenSplineTo(spline, atEnd, target);
        }

        if (!TryEndGeometry(entity, atEnd, out var seg))
        {
            return CadLengthenResult.Fail(Unsupported);
        }

        double newSegment;
        if (seg.IsArc)
        {
            // Novi kut luka od nepomičnog kraja do kuta točke, u smjeru luka.
            var targetAngle = Math.Atan2(target.Y - seg.Center.Y, target.X - seg.Center.X);
            var fixedAngle = Math.Atan2(seg.Fixed.Y - seg.Center.Y, seg.Fixed.X - seg.Center.X);
            var sweep = Normalize(seg.Direction * (targetAngle - fixedAngle)); // kut prijeđen od nepomičnog kraja u smjeru kretanja
            newSegment = seg.Radius * sweep;
        }
        else
        {
            newSegment = ((target.X - seg.Fixed.X) * seg.Ux) + ((target.Y - seg.Fixed.Y) * seg.Uy);
        }

        var delta = newSegment - seg.Length;
        if (newSegment <= Eps)
        {
            return CadLengthenResult.Fail("Novi kraj mora biti na strani produženja od nepomičnog kraja.");
        }

        if (Math.Abs(delta) < Eps)
        {
            return CadLengthenResult.Fail("Duljina se ne mijenja.");
        }

        return ChangeEnd(entity, atEnd, delta);
    }

    // ------------------------------------------------------------------------------------------------ pomoćno

    private static double Dist(CadPoint a, CadPoint b) => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));

    private static double Normalize(double radians)
    {
        var d = radians % TwoPi;
        return d < 0 ? d + TwoPi : d;
    }

    private static double Wrap360(double degrees)
    {
        var d = degrees % 360.0;
        return d < 0 ? d + 360.0 : d;
    }

    private static CadPoint OnCircle(CadPoint center, double radius, double angle) => new(center.X + (radius * Math.Cos(angle)), center.Y + (radius * Math.Sin(angle)));

    private static double SegmentLength(CadPolyline p, int i)
    {
        var a = p.Vertices[i];
        var b = p.Vertices[i + 1];
        var chord = Dist(new CadPoint(a.X, a.Y), new CadPoint(b.X, b.Y));
        return CadArcMath.TryBulgeArc(new CadPoint(a.X, a.Y), new CadPoint(b.X, b.Y), a.Bulge, out _, out _, out var r, out _, out var sweep)
            ? r * sweep
            : chord;
    }

    /// <summary>Kraj (true = završni) bliži točki <paramref name="pick"/>.</summary>
    private static bool AtEnd(CadEntity entity, CadPoint pick)
    {
        CadPoint start;
        CadPoint end;
        switch (entity)
        {
            case CadLine l:
                (start, end) = (l.Start, l.End);
                break;
            case CadArc a:
                start = OnCircle(a.Center, a.Radius, a.StartAngle * Math.PI / 180.0);
                end = OnCircle(a.Center, a.Radius, a.EndAngle * Math.PI / 180.0);
                break;
            case CadPolyline p:
                start = new CadPoint(p.Vertices[0].X, p.Vertices[0].Y);
                end = new CadPoint(p.Vertices[^1].X, p.Vertices[^1].Y);
                break;
            case CadSpline s:
                start = CadSplineOps.PointAt(s, CadSplineOps.DomainStart(s));
                end = CadSplineOps.PointAt(s, CadSplineOps.DomainEnd(s));
                break;
            default:
                return true;
        }

        return Dist(pick, end) < Dist(pick, start);
    }

    /// <summary>Krajnji segment koji se mijenja: nepomični kraj, smjer (ravni) ili središte/polumjer/smjer kretanja (lučni).</summary>
    private sealed record EndSegment(bool IsArc, double Length, CadPoint Fixed, CadPoint Moving, double Ux, double Uy, CadPoint Center, double Radius, double Direction, double Sweep);

    private static bool TryEndGeometry(CadEntity entity, bool atEnd, out EndSegment seg)
    {
        seg = null!;
        switch (entity)
        {
            case CadLine l:
            {
                var length = Dist(l.Start, l.End);
                if (length < Eps)
                {
                    return false;
                }

                var ux = (l.End.X - l.Start.X) / length;
                var uy = (l.End.Y - l.Start.Y) / length;
                seg = atEnd
                    ? new EndSegment(false, length, l.Start, l.End, ux, uy, default, 0, 1, 0)
                    : new EndSegment(false, length, l.End, l.Start, -ux, -uy, default, 0, 1, 0);
                return true;
            }

            case CadArc a:
            {
                var start = a.StartAngle * Math.PI / 180.0;
                var sweep = a.SweepRadians;
                var s = OnCircle(a.Center, a.Radius, start);
                var e = OnCircle(a.Center, a.Radius, start + sweep);
                seg = atEnd
                    ? new EndSegment(true, a.Radius * sweep, s, e, 0, 0, a.Center, a.Radius, 1, sweep)
                    : new EndSegment(true, a.Radius * sweep, e, s, 0, 0, a.Center, a.Radius, -1, sweep);
                return true;
            }

            case CadPolyline p:
            {
                var i = atEnd ? p.Vertices.Count - 2 : 0;
                var va = p.Vertices[i];
                var vb = p.Vertices[i + 1];
                var pa = new CadPoint(va.X, va.Y);
                var pb = new CadPoint(vb.X, vb.Y);
                if (Dist(pa, pb) < Eps)
                {
                    return false;
                }

                if (CadArcMath.TryBulgeArc(pa, pb, va.Bulge, out var cx, out var cy, out var r, out _, out var sweep))
                {
                    // Smjer kretanja od nepomičnog prema pomičnom kraju: uz bulge > 0 od a prema b je suprotno od kazaljke na satu.
                    var ccw = va.Bulge > 0;
                    var dir = atEnd ? (ccw ? 1.0 : -1.0) : (ccw ? -1.0 : 1.0);
                    seg = atEnd
                        ? new EndSegment(true, r * sweep, pa, pb, 0, 0, new CadPoint(cx, cy), r, dir, sweep)
                        : new EndSegment(true, r * sweep, pb, pa, 0, 0, new CadPoint(cx, cy), r, dir, sweep);
                    return true;
                }

                var length = Dist(pa, pb);
                var ux = (pb.X - pa.X) / length;
                var uy = (pb.Y - pa.Y) / length;
                seg = atEnd
                    ? new EndSegment(false, length, pa, pb, ux, uy, default, 0, 1, 0)
                    : new EndSegment(false, length, pb, pa, -ux, -uy, default, 0, 1, 0);
                return true;
            }

            default:
                return false;
        }
    }

    private static CadLengthenResult ChangeEnd(CadEntity entity, bool atEnd, double delta)
    {
        if (entity is CadSpline spline)
        {
            return ShortenSpline(spline, atEnd, delta);
        }

        if (!TryEndGeometry(entity, atEnd, out var seg))
        {
            return CadLengthenResult.Fail(Unsupported);
        }

        var newLength = seg.Length + delta;
        if (newLength <= Eps)
        {
            return CadLengthenResult.Fail(entity is CadPolyline
                ? "Promjena je veća od duljine krajnjeg segmenta. LENGTHEN mijenja samo krajnji segment polilinije (ostatak se ne dira); za veće skraćenje koristite TRIM ili BREAK."
                : "Skraćenje je veće od duljine objekta.");
        }

        var factor = newLength / seg.Length;
        CadPoint moved;
        double newSweep = 0;
        if (seg.IsArc)
        {
            newSweep = seg.Sweep * factor;
            if (newSweep >= TwoPi - 1e-9)
            {
                return CadLengthenResult.Fail("Luk bi postao puni krug ili više: produženje je preveliko.");
            }

            var fixedAngle = Math.Atan2(seg.Fixed.Y - seg.Center.Y, seg.Fixed.X - seg.Center.X);
            moved = OnCircle(seg.Center, seg.Radius, fixedAngle + (seg.Direction * newSweep));
        }
        else
        {
            moved = new CadPoint(seg.Fixed.X + (seg.Ux * newLength), seg.Fixed.Y + (seg.Uy * newLength));
        }

        switch (entity)
        {
            case CadLine l:
                return Ok(atEnd ? l with { End = moved } : l with { Start = moved });
            case CadArc a:
            {
                var sweepDegrees = newSweep * 180.0 / Math.PI;
                return Ok(atEnd
                    ? a with { EndAngle = Wrap360(a.StartAngle + sweepDegrees) }
                    : a with { StartAngle = Wrap360(a.EndAngle - sweepDegrees) });
            }

            default:
                return Ok(RebuildPolyline((CadPolyline)entity, atEnd, moved, seg.IsArc, newSweep, factor));
        }
    }

    private static CadLengthenResult Ok(CadEntity entity) => new(true, null, entity);

    private static CadPolyline RebuildPolyline(CadPolyline p, bool atEnd, CadPoint moved, bool isArc, double newSweep, double factor)
    {
        var v = p.Vertices.ToList();
        var s = atEnd ? v.Count - 2 : 0;
        var original = v[s];
        var bulge = isArc ? (original.Bulge > 0 ? 1.0 : -1.0) * Math.Tan(newSweep / 4) : 0;
        double W(double u) => Math.Max(0, original.StartWidth + ((original.EndWidth - original.StartWidth) * u));
        if (atEnd)
        {
            v[s] = original with { Bulge = bulge, EndWidth = W(factor) };
            v[s + 1] = v[s + 1] with { X = moved.X, Y = moved.Y };
        }
        else
        {
            v[0] = new CadVertex(moved.X, moved.Y, bulge, W(1 - factor), original.EndWidth);
        }

        return CadEntityStyle.CopyFrom(new CadPolyline(p.Id, p.Layer, v, false), p);
    }

    // ------------------------------------------------------------------------------------------------ spline

    private static CadLengthenResult ShortenSpline(CadSpline s, bool atEnd, double delta)
    {
        if (delta > 0)
        {
            return CadSplineOps.ExtendByLength(s, atEnd, delta) is { } longer
                ? Ok(CadEntityStyle.CopyFrom(longer with { Id = s.Id, Layer = s.Layer }, s))
                : CadLengthenResult.Fail("Ovaj spline (racionalni ili degeneriran) nije moguće produžiti po duljini. Koristite EXTEND do ruba.");
        }

        var samples = CadSplineOps.SampleWithParams(s);
        var total = 0.0;
        var cumulative = new double[samples.Count];
        for (var i = 1; i < samples.Count; i++)
        {
            total += Dist(samples[i - 1].P, samples[i].P);
            cumulative[i] = total;
        }

        var keep = total + delta;
        if (keep <= Eps)
        {
            return CadLengthenResult.Fail("Skraćenje je veće od duljine splinea.");
        }

        // Duljina koju treba zadržati mjeri se od nepomičnog kraja.
        var along = atEnd ? keep : total - keep;
        var u = samples[^1].U;
        for (var i = 1; i < samples.Count; i++)
        {
            if (cumulative[i] >= along)
            {
                var span = cumulative[i] - cumulative[i - 1];
                var t = span < Eps ? 0 : (along - cumulative[i - 1]) / span;
                u = samples[i - 1].U + (t * (samples[i].U - samples[i - 1].U));
                break;
            }
        }

        return ExtractSpline(s, atEnd ? CadSplineOps.DomainStart(s) : u, atEnd ? u : CadSplineOps.DomainEnd(s));
    }

    private static CadLengthenResult ShortenSplineTo(CadSpline s, bool atEnd, CadPoint target)
    {
        var u = CadSplineOps.ParamOf(s, target);
        var d0 = CadSplineOps.DomainStart(s);
        var d1 = CadSplineOps.DomainEnd(s);
        if (u <= d0 + 1e-9 || u >= d1 - 1e-9)
        {
            // Cilj izvan krivulje: produljenje po tangenti za projekciju cilja na nju.
            var tipU = atEnd ? d1 : d0;
            var tip = CadSplineOps.PointAt(s, tipU);
            var inner = CadSplineOps.PointAt(s, atEnd ? d1 - ((d1 - d0) * 1e-4) : d0 + ((d1 - d0) * 1e-4));
            var tx = tip.X - inner.X;
            var ty = tip.Y - inner.Y;
            var tl = Math.Sqrt((tx * tx) + (ty * ty));
            if (tl > Eps)
            {
                var along = (((target.X - tip.X) * tx) + ((target.Y - tip.Y) * ty)) / tl;
                if (along > Eps)
                {
                    return ShortenSpline(s, atEnd, along);
                }
            }

            return CadLengthenResult.Fail("Novi kraj mora biti unutar krivulje ili ispred njezina kraja.");
        }

        return ExtractSpline(s, atEnd ? d0 : u, atEnd ? u : d1);
    }

    private static CadLengthenResult ExtractSpline(CadSpline s, double a, double b)
    {
        var piece = CadSplineOps.Extract(s, a, b);
        if (piece is null)
        {
            return CadLengthenResult.Fail("Spline nije moguće skratiti na traženu duljinu.");
        }

        return Ok(CadEntityStyle.CopyFrom(piece with { Id = s.Id, Layer = s.Layer }, s));
    }
}
