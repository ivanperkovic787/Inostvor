namespace Inostvor.Cad;

/// <summary>
/// FILLET i CHAMFER između segmenta polilinije i drugog objekta (dužina, luk, kružnica…). Segment mora biti KRAJNJI segment otvorene
/// polilinije i kut se obrađuje na njegovom slobodnom kraju: taj kraj se pomiče u dodirnu točku, a luk zaobljenja odnosno dužina
/// ukošenja pridružuje se polilineji kao novi segment (jedna polilinija, bez zasebnog luka). Drugi objekt se skraćuje/produžuje kao
/// i inače. Širine segmenta se skraćuju linearno (kod produženja nastavljaju suženje, ne ispod 0), a spojni segment zadržava
/// završnu širinu segmenta. Unutarnji segmenti i zatvorene polilinije se odbijaju s jasnom porukom (nema tihog oštećenja).
/// </summary>
public static partial class CadCorners
{
    private const double JoinTolerance = 1e-7;

    /// <summary>Zaobljenje segmenta polilinije i drugog objekta (redoslijed <paramref name="first"/>/<paramref name="second"/> određuje koji je koji; jedan od njih je polilinija).</summary>
    public static CadCornerResult FilletPolylineSegment(CadEntity first, CadPoint pickFirst, CadEntity second, CadPoint pickSecond, double radius, bool trim)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        return SegmentCorner(first, pickFirst, second, pickSecond, trim, (a, b) => FilletLines(a, pickFirst, b, pickSecond, radius, true));
    }

    /// <summary>Ukošenje segmenta polilinije i dužine; vidi <see cref="FilletPolylineSegment"/>.</summary>
    public static CadCornerResult ChamferPolylineSegment(
        CadEntity first, CadPoint pickFirst, CadEntity second, CadPoint pickSecond, CadChamferMethod method, double distance1, double distanceOrAngle, bool trim)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        return SegmentCorner(first, pickFirst, second, pickSecond, trim, (a, b) => ChamferLines(a, pickFirst, b, pickSecond, method, distance1, distanceOrAngle, true));
    }

    private static CadCornerResult SegmentCorner(
        CadEntity first, CadPoint pickFirst, CadEntity second, CadPoint pickSecond, bool trim, Func<CadEntity, CadEntity, CadCornerResult> compute)
    {
        var firstIsPolyline = first is CadPolyline;
        if (firstIsPolyline && second is CadPolyline)
        {
            return CadCornerResult.Fail("Dvije polilinije nije moguće spojiti ovako: koristite opciju Polyline ili EXPLODE.");
        }

        var polyline = (CadPolyline)(firstIsPolyline ? first : second);
        var pick = firstIsPolyline ? pickFirst : pickSecond;
        if (!TrySegment(polyline, pick, out var index, out var segment, out var reason))
        {
            return CadCornerResult.Fail(reason!);
        }

        var result = firstIsPolyline ? compute(segment!, second) : compute(first, segment!);
        if (!result.Success)
        {
            return result;
        }

        if (!trim)
        {
            return new CadCornerResult(true, null, [], result.Add); // bez skraćivanja: samo spojni luk/dužina, polilinija ostaje
        }

        var changed = result.Replace.FirstOrDefault(e => e.Id == 0);
        if (changed is null)
        {
            return CadCornerResult.Fail("Segment polilinije nije promijenjen.");
        }

        var rebuilt = Splice(polyline, index, changed, result.Add.Count > 0 ? result.Add[0] : null, out reason);
        if (rebuilt is null)
        {
            return CadCornerResult.Fail(reason!);
        }

        var replace = new List<CadEntity> { rebuilt };
        replace.AddRange(result.Replace.Where(e => e.Id != 0));
        return new CadCornerResult(true, null, replace, []);
    }

    /// <summary>Najbliži segment polilinije kliku kao privremena dužina/luk (Id 0). Samo krajnji segment otvorene polilinije.</summary>
    private static bool TrySegment(CadPolyline polyline, CadPoint click, out int index, out CadEntity? segment, out string? reason)
    {
        index = -1;
        segment = null;
        var v = polyline.Vertices;
        if (polyline.Closed || v.Count < 2)
        {
            reason = "Segment zatvorene polilinije nije moguće obraditi pojedinačno: koristite opciju Polyline.";
            return false;
        }

        var count = v.Count - 1;
        var best = double.PositiveInfinity;
        for (var i = 0; i < count; i++)
        {
            var a = new CadPoint(v[i].X, v[i].Y);
            var b = new CadPoint(v[i + 1].X, v[i + 1].Y);
            var d = CadArcMath.TryBulgeArc(a, b, v[i].Bulge, out var cx, out var cy, out var r, out var st, out var sw)
                ? CadArcMath.DistanceToArc(cx, cy, r, st, sw, click)
                : CadArcMath.DistanceToSegment(a, b, click);
            if (d < best)
            {
                best = d;
                index = i;
            }
        }

        if (index != 0 && index != count - 1)
        {
            reason = "Odabrani segment nije krajnji segment polilinije. Obrađuju se samo krajevi otvorene polilinije; za unutarnje vrhove koristite opciju Polyline.";
            return false;
        }

        var p = new CadPoint(v[index].X, v[index].Y);
        var q = new CadPoint(v[index + 1].X, v[index + 1].Y);
        if (CadArcMath.TryBulgeArc(p, q, v[index].Bulge, out var ccx, out var ccy, out var rr, out var start, out var sweep))
        {
            segment = new CadArc(0, polyline.Layer, new CadPoint(ccx, ccy), rr, WrapDegrees(start * 180.0 / Math.PI), WrapDegrees((start + sweep) * 180.0 / Math.PI));
        }
        else
        {
            segment = new CadLine(0, polyline.Layer, p, q);
        }

        reason = null;
        return true;
    }

    private static double WrapDegrees(double degrees)
    {
        var d = degrees % 360.0;
        return d < 0 ? d + 360.0 : d;
    }

    private static CadPoint ArcPoint(CadArc arc, double degrees)
    {
        var rad = degrees * Math.PI / 180.0;
        return new CadPoint(arc.Center.X + (arc.Radius * Math.Cos(rad)), arc.Center.Y + (arc.Radius * Math.Sin(rad)));
    }

    /// <summary>Krajnje točke (u smjeru crtanja entiteta) i bulge za prolaz od točke <paramref name="from"/> do suprotnog kraja spojnog segmenta.</summary>
    private static (CadPoint To, double Bulge) ConnectorFrom(CadEntity connector, CadPoint from)
    {
        if (connector is CadArc arc)
        {
            var p0 = ArcPoint(arc, arc.StartAngle);
            var p1 = ArcPoint(arc, arc.EndAngle);
            var tan = Math.Tan(arc.SweepRadians / 4);
            return Distance(p0, from) <= Distance(p1, from) ? (p1, tan) : (p0, -tan);
        }

        var line = (CadLine)connector;
        return Distance(line.Start, from) <= Distance(line.End, from) ? (line.End, 0) : (line.Start, 0);
    }

    private static CadPolyline? Splice(CadPolyline polyline, int s, CadEntity changed, CadEntity? connector, out string? reason)
    {
        var v = polyline.Vertices.ToList();
        var count = v.Count - 1;
        var original = v[s];
        var a = new CadPoint(original.X, original.Y);
        var b = new CadPoint(v[s + 1].X, v[s + 1].Y);

        CadPoint na;
        CadPoint nb;
        double kept; // udio nove duljine (kod luka kuta) u odnosu na staru
        double newBulge = 0;
        if (changed is CadArc arc)
        {
            var p0 = ArcPoint(arc, arc.StartAngle);
            var p1 = ArcPoint(arc, arc.EndAngle);
            (na, nb) = original.Bulge > 0 ? (p0, p1) : (p1, p0);
            var oldSweep = 4 * Math.Atan(Math.Abs(original.Bulge));
            kept = oldSweep > 1e-12 ? arc.SweepRadians / oldSweep : 1;
            newBulge = (original.Bulge > 0 ? 1 : -1) * Math.Tan(arc.SweepRadians / 4);
        }
        else
        {
            var line = (CadLine)changed;
            na = line.Start;
            nb = line.End;
            var oldLength = Distance(a, b);
            kept = oldLength > Eps ? Distance(na, nb) / oldLength : 1;
        }

        var movedStart = Distance(na, a) > JoinTolerance;
        var movedEnd = Distance(nb, b) > JoinTolerance;
        if (movedStart == movedEnd)
        {
            reason = movedStart
                ? "Kut bi pomaknuo oba kraja segmenta polilinije: operacija nije jednoznačna."
                : "Segment polilinije nije promijenjen.";
            return null;
        }

        if ((movedStart && s != 0) || (movedEnd && s != count - 1))
        {
            reason = "Kut pada na unutarnji vrh polilinije. Obrađuje se samo slobodni kraj otvorene polilinije; za unutarnje vrhove koristite opciju Polyline.";
            return null;
        }

        double W(double u) => Math.Max(0, original.StartWidth + ((original.EndWidth - original.StartWidth) * u));
        if (movedEnd)
        {
            var endWidth = W(kept);
            v[s] = original with { Bulge = newBulge, EndWidth = endWidth };
            if (connector is null)
            {
                v[s + 1] = new CadVertex(nb.X, nb.Y, 0);
            }
            else
            {
                var (to, bulge) = ConnectorFrom(connector, nb);
                v[s + 1] = new CadVertex(nb.X, nb.Y, bulge, endWidth, endWidth);
                v.Add(new CadVertex(to.X, to.Y, 0));
            }
        }
        else
        {
            var startWidth = W(1 - kept);
            v[0] = new CadVertex(na.X, na.Y, newBulge, startWidth, original.EndWidth);
            if (connector is not null)
            {
                var (from, bulge) = ConnectorFrom(connector, na);
                v.Insert(0, new CadVertex(from.X, from.Y, -bulge, startWidth, startWidth));
            }
        }

        reason = null;
        return CadEntityStyle.CopyFrom(new CadPolyline(polyline.Id, polyline.Layer, v, false), polyline);
    }
}
