namespace Inostvor.Cad;

/// <summary>
/// TRIM i EXTEND za SPLINE bilo kojeg valjanog neperiodičnog oblika (vidi <see cref="CadNurbs.TryValidate"/>): rezanje i produženje
/// umetanjem čvorova. Zatvoreni spline (oznaka zatvorenosti i poklapanje krajeva) reže se kao kružnica: preostali dio je JEDAN spline
/// koji prelazi preko šava. Nepodržani oblici se odbijaju jasnom porukom, a izvornik ostaje netaknut.
/// </summary>
public static partial class CadTrim
{
    private static CadTrimResult TrimSpline(CadSpline s, List<CadSnap.Prim> boundaries, CadPoint click, bool selfIsEdge)
    {
        if (!CadNurbs.TryValidate(s, out var reason))
        {
            return CadTrimResult.Fail("TRIM: " + reason + " Objekt je ostao nepromijenjen.");
        }

        var samples = CadSplineOps.SampleWithParams(s);
        var u0 = CadSplineOps.DomainStart(s);
        var u1 = CadSplineOps.DomainEnd(s);
        var range = u1 - u0;
        var ring = CadNurbs.IsGeometricallyClosed(s);
        var cuts = new List<double>();
        var points = new List<CadPoint>();
        for (var i = 1; i < samples.Count; i++)
        {
            var a = samples[i - 1];
            var b = samples[i];
            var dx = b.P.X - a.P.X;
            var dy = b.P.Y - a.P.Y;
            var len2 = (dx * dx) + (dy * dy);
            if (len2 < Eps)
            {
                continue;
            }

            var segment = CadSnap.Prim.Seg(a.P, b.P);
            void Collect(CadSnap.Prim other)
            {
                points.Clear();
                CadSnap.Intersect(segment, other, points);
                foreach (var q in points)
                {
                    var t = Math.Clamp((((q.X - a.P.X) * dx) + ((q.Y - a.P.Y) * dy)) / len2, 0, 1);
                    cuts.Add(((a.U + (t * (b.U - a.U))) - u0) / range);
                }
            }

            foreach (var boundary in boundaries)
            {
                Collect(boundary);
            }

            if (selfIsEdge)
            {
                for (var j = i + 2; j < samples.Count; j++)
                {
                    Collect(CadSnap.Prim.Seg(samples[j - 1].P, samples[j].P));
                }
            }
        }

        var tc = (CadSplineOps.ParamOf(samples, click) - u0) / range;
        if (ring)
        {
            return TrimRing(s, cuts, tc, u0, range);
        }

        cuts = DropEndTouches(Distinct(cuts), 1);
        var (lo, hi) = Neighbors(cuts, tc);
        if (lo is null && hi is null)
        {
            return CadTrimResult.Fail("Nema granice: spline se ne siječe s drugim entitetima.");
        }

        var pieces = new List<CadEntity>();
        if (lo is { } l && CadSplineOps.Extract(s, u0, u0 + (l * range)) is { } first)
        {
            pieces.Add(first);
        }

        if (hi is { } h && CadSplineOps.Extract(s, u0 + (h * range), u1) is { } second)
        {
            pieces.Add(second);
        }

        return new CadTrimResult(true, null, pieces);
    }

    /// <summary>Zatvoreni spline: uklanja se luk između dva susjedna sjecišta, preostali dio je jedan spline (možda preko šava).</summary>
    private static CadTrimResult TrimRing(CadSpline s, List<double> rawCuts, double tc, double u0, double range)
    {
        var cuts = new List<double>(rawCuts.Count);
        foreach (var c in rawCuts)
        {
            cuts.Add(c >= 1 - 1e-7 ? 0 : c); // sjecište u šavu je isto što i na početku
        }

        cuts = Distinct(cuts);
        if (cuts.Count < 2)
        {
            return CadTrimResult.Fail("Zatvoreni spline treba barem dvije granice (dva sjecišta) da bi se skratio.");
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

        var lo = below ?? cuts[^1];
        var hi = above ?? cuts[0];
        if (Math.Abs(lo - hi) < Eps)
        {
            return CadTrimResult.Fail("Nema dvije različite granice na kliknutom dijelu zatvorenog splinea.");
        }

        var uLo = u0 + (lo * range);
        var uHi = u0 + (hi * range);
        var piece = lo < hi
            ? CadSplineOps.ExtractWrapped(s, uHi, uLo)
            : CadSplineOps.Extract(s, uHi, uLo);
        return piece is null
            ? CadTrimResult.Fail("Preostali dio splinea je prekratak.")
            : new CadTrimResult(true, null, [piece]);
    }

    private static CadTrimResult ExtendSpline(CadSpline s, CadPoint click, List<CadSnap.Prim> boundaries)
    {
        if (!CadNurbs.TryValidate(s, out var reason))
        {
            return CadTrimResult.Fail("EXTEND: " + reason + " Objekt je ostao nepromijenjen.");
        }

        if (CadNurbs.IsGeometricallyClosed(s))
        {
            return CadTrimResult.Fail("EXTEND: zatvoreni spline nema krajeva koji bi se mogli produžiti.");
        }

        var start = CadSplineOps.PointAt(s, CadSplineOps.DomainStart(s));
        var end = CadSplineOps.PointAt(s, CadSplineOps.DomainEnd(s));
        var atEnd = Hypot(click, end) < Hypot(click, start);
        var work = atEnd ? s : CadSplineOps.Reverse(s);
        var extended = CadSplineOps.ExtendEnd(work, boundaries);
        if (extended is null)
        {
            return CadTrimResult.Fail("Nema ruba u smjeru produženja.");
        }

        return new CadTrimResult(true, null, [atEnd ? extended : CadSplineOps.Reverse(extended)]);
    }
}
