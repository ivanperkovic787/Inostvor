namespace Inostvor.Cad;

/// <summary>BREAK polilinije: dijelovi se grade istim putem kao kod TRIM-a (širine W/H interpolirane na mjestu prekida, bulge i lukovi sačuvani).</summary>
public static partial class CadTrim
{
    internal static CadBreakResult BreakPolyline(CadPolyline p, CadPoint first, CadPoint second)
    {
        var v = p.Vertices;
        var n = v.Count;
        if (n < 2 || (p.Closed && n < 3))
        {
            return CadBreakResult.Fail("Polilinija nema dovoljno vrhova.");
        }

        var m = p.Closed ? n : n - 1;
        var segs = new List<BulgeSeg>(m);
        for (var i = 0; i < m; i++)
        {
            var a = new CadPoint(v[i].X, v[i].Y);
            var b = new CadPoint(v[(i + 1) % n].X, v[(i + 1) % n].Y);
            if (Math.Abs(a.X - b.X) < Eps && Math.Abs(a.Y - b.Y) < Eps)
            {
                return CadBreakResult.Fail("Polilinija ima segment nulte duljine.");
            }

            segs.Add(CadArcMath.TryBulgeArc(a, b, v[i].Bulge, out var cx, out var cy, out var r, out var st, out var sw)
                ? new BulgeSeg(a, b, v[i].Bulge, true, cx, cy, r, st, sw)
                : new BulgeSeg(a, b, 0, false, 0, 0, 0, 0, 0));
        }

        double Parameter(CadPoint q)
        {
            var best = double.PositiveInfinity;
            var t = 0.0;
            for (var i = 0; i < m; i++)
            {
                var d = segs[i].Distance(q);
                if (d < best)
                {
                    best = d;
                    t = i + segs[i].Param(q);
                }
            }

            return p.Closed && t >= m - Eps ? 0 : t;
        }

        CadPolyline Range(double t0, double t1) => BulgePiece(p, segs, m, t0, t1);

        var t1p = Parameter(first);
        var t2p = Parameter(second);
        var single = CadBreak.SamePoint(first, second) || Math.Abs(t1p - t2p) < Eps;
        var pieces = new List<CadEntity>();
        if (!p.Closed)
        {
            var lo = Math.Min(t1p, t2p);
            var hi = Math.Max(t1p, t2p);
            if (single)
            {
                if (lo <= Eps || lo >= m - Eps)
                {
                    return CadBreakResult.Fail("Točka prekida je na kraju polilinije: ništa se ne mijenja.");
                }

                pieces.Add(Range(0, lo));
                pieces.Add(Range(lo, m));
                return new CadBreakResult(true, null, pieces);
            }

            if (lo > Eps)
            {
                pieces.Add(Range(0, lo));
            }

            if (hi < m - Eps)
            {
                pieces.Add(Range(hi, m));
            }

            return new CadBreakResult(true, null, pieces);
        }

        // Zatvorena: briše se dio od prve do druge točke u smjeru polilinije; ostaje otvorena polilinija od druge točke natrag do prve.
        // U jednoj točki petlja se samo otvara.
        pieces.Add(single ? Range(t1p, t1p + m) : t1p > t2p ? Range(t2p, t1p) : Range(t2p, t1p + m));
        return new CadBreakResult(true, null, pieces);
    }
}
