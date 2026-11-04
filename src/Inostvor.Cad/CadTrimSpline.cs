namespace Inostvor.Cad;

/// <summary>TRIM i EXTEND za SPLINE (kubični neracionalni, kakve crta naredba SPLINE): rezanje i produženje umetanjem čvorova.</summary>
public static partial class CadTrim
{
    private const string SplineUnsupported = "Podržani su splineovi nacrtani naredbom SPLINE (kubični, neracionalni).";

    private static CadTrimResult TrimSpline(CadSpline s, List<CadSnap.Prim> boundaries, CadPoint click, bool selfIsEdge)
    {
        if (!CadSplineFit.IsWritable(s))
        {
            return CadTrimResult.Fail("TRIM: " + SplineUnsupported);
        }

        var samples = CadSplineOps.SampleWithParams(s);
        var u0 = CadSplineOps.DomainStart(s);
        var u1 = CadSplineOps.DomainEnd(s);
        var range = u1 - u0;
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

        cuts = DropEndTouches(Distinct(cuts), 1);
        var tc = (CadSplineOps.ParamOf(samples, click) - u0) / range;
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

    private static CadTrimResult ExtendSpline(CadSpline s, CadPoint click, List<CadSnap.Prim> boundaries)
    {
        if (!CadSplineFit.IsWritable(s))
        {
            return CadTrimResult.Fail("EXTEND: " + SplineUnsupported);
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
