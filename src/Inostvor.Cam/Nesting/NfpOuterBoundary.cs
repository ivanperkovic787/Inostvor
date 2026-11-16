namespace Inostvor.Cam.Nesting;

/// <summary>Zašto je praćenje vanjskog obrisa uspjelo ili odustalo (odustajanje = povrat na <c>Clipper.Union</c>). Redoslijed je dio ugovora s <c>NfpArrangeStats</c> (nazivi po indeksu).</summary>
internal enum OuterTraceStatus
{
    Ok = 0,
    Empty = 1,
    CollinearOverlap = 2,
    TJunction = 3,
    TriplePoint = 4,
    DirectionTie = 5,
    DeadEnd = 6,
    StepLimit = 7,
    OtherComponent = 8,
    Degenerate = 9,
    Range = 10,
    Pinch = 11,
}

/// <summary>
/// Vanjski obris unije zatvorenih lanaca konvolucije PRAĆENJEM granice neograničene stranice aranžmana segmenata — bez <c>Clipper.Union</c>.
///
/// <para><b>Zašto je dovoljno pratiti granicu neograničene stranice.</b> Svaki segment lanca odvaja područja čiji se broj namotaja razlikuje za 1,
/// pa je svaki segment na granici područja s nenultim namotajem. Dakle vanjska granica aranžmana = vanjska granica unije NonZero (isto što
/// <c>Clipper.Union</c> + izbor prstena najveće površine). Unutarnje konture (rupe) se ne prate — a nisu ni potrebne: <c>NfpRegion</c> nosi
/// SAMO vanjski obris, i Blokovi i konvolucijski put već odbacuju sve ostalo.</para>
///
/// <para><b>Algoritam.</b> Kreće u leksikografski najmanjem vrhu (x pa y), orijentacija CCW (vanjska strana s desne). Po segmentu traži
/// najbliže sjecište (prostorna mreža, egzaktna cjelobrojna aritmetika u <see cref="Int128"/> za usporedbe razlomaka); na sjecištu skreće u
/// DESNO na presječni segment, u vrhu bira prvi brid kad se gleda CCW od smjera natrag. Sjecišta se zaokružuju na µm (kao Clipper).</para>
///
/// <para><b>Odustaje</b> (vraća status ≠ <see cref="OuterTraceStatus.Ok"/>, pozivatelj koristi Clipper) pri: kolinearnom preklapanju, T-spoju
/// (vrh jednog segmenta u unutrašnjosti drugog), tri segmenta u istoj točki, bridovima istog smjera u vrhu, slijepom vrhu, prekoračenju koraka,
/// više komponenti (neki lanac ima točku izvan dobivenog obrisa — tada bi Clipper možda izabrao drugu komponentu), degeneriranom rezultatu ili
/// koordinatama izvan raspona.</para>
/// </summary>
internal static class NfpOuterBoundary
{
    internal static OuterTraceStatus TryTrace(List<(long X, long Y)[]> cycles, out List<(long X, long Y)> ring)
    {
        ArgumentNullException.ThrowIfNull(cycles);
        return new Tracer().Run(cycles, out ring);
    }

    private sealed class Tracer
    {
        private const long MaxCoordinate = 40_000_000L;   // 40 m u µm
        private const double Eps = 1e-7;                   // u jedinicama ćelije

        private long[] _x0 = [], _y0 = [], _x1 = [], _y1 = [];
        private int _n;
        private long _minX, _minY;
        private double _cs;
        private int _g;
        private int[] _cellStart = [], _items = [], _stamp = [];
        private int _stampId;
        private readonly List<int> _cand = [];

        internal OuterTraceStatus Run(List<(long X, long Y)[]> cycles, out List<(long X, long Y)> ring)
        {
            ring = [];

            var total = 0;
            foreach (var c in cycles)
            {
                total += c.Length;
            }

            if (total < 3)
            {
                return OuterTraceStatus.Empty;
            }

            _x0 = new long[total];
            _y0 = new long[total];
            _x1 = new long[total];
            _y1 = new long[total];
            foreach (var c in cycles)
            {
                if (c.Length < 3)
                {
                    return OuterTraceStatus.Degenerate;
                }

                for (var i = 0; i < c.Length; i++)
                {
                    var p = c[i];
                    var q = c[(i + 1) % c.Length];
                    if (p == q)
                    {
                        continue;
                    }

                    if (Math.Abs(p.X) > MaxCoordinate || Math.Abs(p.Y) > MaxCoordinate)
                    {
                        return OuterTraceStatus.Range;
                    }

                    _x0[_n] = p.X;
                    _y0[_n] = p.Y;
                    _x1[_n] = q.X;
                    _y1[_n] = q.Y;
                    _n++;
                }
            }

            if (_n < 3)
            {
                return OuterTraceStatus.Empty;
            }

            // Najmanji vrh (x pa y) i okvir.
            long vminX = long.MaxValue, vminY = long.MaxValue, maxX = long.MinValue, maxY = long.MinValue;
            _minX = long.MaxValue;
            _minY = long.MaxValue;
            for (var s = 0; s < _n; s++)
            {
                for (var e = 0; e < 2; e++)
                {
                    var x = e == 0 ? _x0[s] : _x1[s];
                    var y = e == 0 ? _y0[s] : _y1[s];
                    if (x < vminX || (x == vminX && y < vminY))
                    {
                        vminX = x;
                        vminY = y;
                    }

                    _minX = Math.Min(_minX, x);
                    _minY = Math.Min(_minY, y);
                    maxX = Math.Max(maxX, x);
                    maxY = Math.Max(maxY, y);
                }
            }

            var span = Math.Max(maxX - _minX, maxY - _minY) + 1;
            _g = Math.Clamp((int)Math.Sqrt(_n / 2.0) + 1, 4, 96);
            _cs = span / (double)_g;

            // Mreža (CSR): prolaz 1 broji, prolaz 2 puni.
            _cellStart = new int[(_g * _g) + 1];
            for (var s = 0; s < _n; s++)
            {
                RasterVisit(s, 0, null);
            }

            for (var i = 0; i < _g * _g; i++)
            {
                _cellStart[i + 1] += _cellStart[i];
            }

            _items = new int[_cellStart[_g * _g]];
            var cursor = new int[_g * _g];
            Array.Copy(_cellStart, cursor, _g * _g);
            for (var s = 0; s < _n; s++)
            {
                RasterVisit(s, 1, cursor);
            }

            _stamp = new int[_n];

            // Početni brid: u najmanjem vrhu vanjska strana je zapadno; "smjer natrag" r = (−1, 0).
            var st = ChooseEdge(vminX, vminY, -1, 0, -1, 0, out var seg, out var dir);
            if (st != OuterTraceStatus.Ok)
            {
                return st;
            }

            var startSeg = seg;
            var startDir = dir;
            var pts = new List<(long X, long Y)>(512) { (vminX, vminY) };
            var tn = dir > 0 ? 0L : 1L;
            var td = 1L;
            var prev = -1;
            var closed = false;
            var maxSteps = (6 * _n) + 64;

            for (var step = 0; step < maxSteps; step++)
            {
                st = FindEvent(seg, dir, tn, td, prev, out var evSeg, out var evU, out var evDen, out var evT);
                if (st != OuterTraceStatus.Ok)
                {
                    return st;
                }

                if (evSeg < 0)
                {
                    // Kraj segmenta: vrh.
                    var vx = dir > 0 ? _x1[seg] : _x0[seg];
                    var vy = dir > 0 ? _y1[seg] : _y0[seg];
                    var rx = dir > 0 ? _x0[seg] - _x1[seg] : _x1[seg] - _x0[seg];
                    var ry = dir > 0 ? _y0[seg] - _y1[seg] : _y1[seg] - _y0[seg];
                    st = ChooseEdge(vx, vy, rx, ry, seg, -dir, out var ns, out var nd);
                    if (st != OuterTraceStatus.Ok)
                    {
                        return st;
                    }

                    if (vx == vminX && vy == vminY && ns == startSeg && nd == startDir)
                    {
                        closed = true;
                        break;
                    }

                    pts.Add((vx, vy));
                    seg = ns;
                    dir = nd;
                    tn = dir > 0 ? 0L : 1L;
                    td = 1L;
                    prev = -1;
                }
                else
                {
                    // Pravo sjecište: skretanje u desno na presječni segment.
                    long dx = _x1[seg] - _x0[seg], dy = _y1[seg] - _y0[seg];
                    long ex = _x1[evSeg] - _x0[evSeg], ey = _y1[evSeg] - _y0[evSeg];
                    var turn = (dir * dx * ey) - (dir * dy * ex);   // Cross(D, e)
                    var ndir = turn < 0 ? 1 : -1;
                    pts.Add((
                        _x0[seg] + RoundDiv((Int128)evT * dx, evDen),
                        _y0[seg] + RoundDiv((Int128)evT * dy, evDen)));
                    prev = seg;
                    seg = evSeg;
                    dir = ndir;
                    tn = evU;
                    td = evDen;
                }
            }

            if (!closed)
            {
                return OuterTraceStatus.StepLimit;
            }

            st = Clean(pts);
            if (st != OuterTraceStatus.Ok)
            {
                return st;
            }

            // Jedna komponenta: svaki lanac mora imati točku unutar (ili na) dobivenog obrisa. Točka izvan znači drugu komponentu, a Clipperov
            // izbor (prsten najveće površine) tada ne smije ovisiti o tome gdje smo krenuli — odustajemo.
            foreach (var c in cycles)
            {
                if (!InsideOrOn(pts, c[0].X, c[0].Y))
                {
                    return OuterTraceStatus.OtherComponent;
                }
            }

            ring = pts;
            return OuterTraceStatus.Ok;
        }

        private static long RoundDiv(Int128 num, long den)
        {
            // Zaokruživanje na najbliži cijeli broj (polovine od nule); den > 0.
            Int128 d2 = (Int128)den * 2;
            if (num >= 0)
            {
                return (long)(((num * 2) + den) / d2);
            }

            return -(long)((((-num) * 2) + den) / d2);
        }

        private static int CmpFrac(long an, long ad, long bn, long bd)
        {
            var l = (Int128)an * bd;
            var r = (Int128)bn * ad;
            return l < r ? -1 : (l > r ? 1 : 0);
        }

        private int ClampCell(int v) => v < 0 ? 0 : (v >= _g ? _g - 1 : v);

        /// <summary>Prolazi ćelijama kroz koje segment prolazi (konzervativno, s Eps rubom). Način: 0 = broji, 1 = puni, 2 = skuplja kandidate (bez duplikata).</summary>
        private void RasterVisit(int s, int mode, int[]? cursor)
        {
            double ax = (_x0[s] - _minX) / _cs, ay = (_y0[s] - _minY) / _cs;
            double bx = (_x1[s] - _minX) / _cs, by = (_y1[s] - _minY) / _cs;
            if (ax > bx)
            {
                (ax, bx) = (bx, ax);
                (ay, by) = (by, ay);
            }

            var c0 = ClampCell((int)Math.Floor(ax - Eps));
            var c1 = ClampCell((int)Math.Floor(bx + Eps));
            var dxc = bx - ax;
            for (var c = c0; c <= c1; c++)
            {
                var xa = Math.Max(ax, c);
                var xb = Math.Min(bx, c + 1.0);
                double ya, yb;
                if (dxc < 1e-12)
                {
                    ya = ay;
                    yb = by;
                }
                else
                {
                    if (xa > xb)
                    {
                        xa = xb;
                    }

                    ya = ay + ((by - ay) * (xa - ax) / dxc);
                    yb = ay + ((by - ay) * (xb - ax) / dxc);
                }

                var r0 = ClampCell((int)Math.Floor(Math.Min(ya, yb) - Eps));
                var r1 = ClampCell((int)Math.Floor(Math.Max(ya, yb) + Eps));
                for (var r = r0; r <= r1; r++)
                {
                    var cell = (r * _g) + c;
                    if (mode == 0)
                    {
                        _cellStart[cell + 1]++;
                    }
                    else if (mode == 1)
                    {
                        _items[cursor![cell]++] = s;
                    }
                    else
                    {
                        for (var k = _cellStart[cell]; k < _cellStart[cell + 1]; k++)
                        {
                            var it = _items[k];
                            if (_stamp[it] != _stampId)
                            {
                                _stamp[it] = _stampId;
                                _cand.Add(it);
                            }
                        }
                    }
                }
            }
        }

        private int CellOf(long x, long y)
        {
            var cx = ClampCell((int)Math.Floor((x - _minX) / _cs));
            var cy = ClampCell((int)Math.Floor((y - _minY) / _cs));
            return (cy * _g) + cx;
        }

        /// <summary>
        /// Prvi brid u vrhu (vx, vy) gledano CCW od smjera natrag (rx, ry). Isključen je brid (exSeg, exDir) kojim se stiglo. Bridovi istog smjera
        /// (preklapanje) ili jednaki kutovi → odustajanje.
        /// </summary>
        private OuterTraceStatus ChooseEdge(long vx, long vy, long rx, long ry, int exSeg, int exDir, out int bestSeg, out int bestDir)
        {
            bestSeg = -1;
            bestDir = 0;
            long bvx = 0, bvy = 0;
            var bRank = 0;
            var cell = CellOf(vx, vy);
            for (var k = _cellStart[cell]; k < _cellStart[cell + 1]; k++)
            {
                var c = _items[k];
                for (var end = 0; end < 2; end++)
                {
                    int dirc;
                    long wx, wy;
                    if (end == 0 && _x0[c] == vx && _y0[c] == vy)
                    {
                        dirc = 1;
                        wx = _x1[c] - _x0[c];
                        wy = _y1[c] - _y0[c];
                    }
                    else if (end == 1 && _x1[c] == vx && _y1[c] == vy)
                    {
                        dirc = -1;
                        wx = _x0[c] - _x1[c];
                        wy = _y0[c] - _y1[c];
                    }
                    else
                    {
                        continue;
                    }

                    if (c == exSeg && dirc == exDir)
                    {
                        continue;
                    }

                    var cr = (rx * wy) - (ry * wx);
                    var dt = (rx * wx) + (ry * wy);
                    int rank;
                    if (cr > 0)
                    {
                        rank = 0;
                    }
                    else if (cr == 0)
                    {
                        if (dt > 0)
                        {
                            return OuterTraceStatus.DirectionTie;   // brid u smjeru natrag: preklapanje
                        }

                        rank = 1;
                    }
                    else
                    {
                        rank = 2;
                    }

                    if (bestSeg < 0 || rank < bRank)
                    {
                        bestSeg = c;
                        bestDir = dirc;
                        bvx = wx;
                        bvy = wy;
                        bRank = rank;
                    }
                    else if (rank == bRank)
                    {
                        var cc = (bvx * wy) - (bvy * wx);
                        if (rank == 1 || cc == 0)
                        {
                            return OuterTraceStatus.DirectionTie;
                        }

                        if (cc < 0)
                        {
                            bestSeg = c;
                            bestDir = dirc;
                            bvx = wx;
                            bvy = wy;
                        }
                    }
                }
            }

            return bestSeg < 0 ? OuterTraceStatus.DeadEnd : OuterTraceStatus.Ok;
        }

        /// <summary>
        /// Najbliže pravo sjecište ispred položaja (tn/td) na segmentu <paramref name="s"/> u smjeru <paramref name="dir"/>. <paramref name="evSeg"/> = −1 kad
        /// ga nema (slijedi vrh). t i u dijele nazivnik <paramref name="evDen"/>.
        /// </summary>
        private OuterTraceStatus FindEvent(int s, int dir, long tn, long td, int prev, out int evSeg, out long evU, out long evDen, out long evT)
        {
            evSeg = -1;
            evU = 0;
            evDen = 1;
            evT = 0;

            _cand.Clear();
            _stampId++;
            _stamp[s] = _stampId;
            RasterVisit(s, 2, null);

            long dx = _x1[s] - _x0[s], dy = _y1[s] - _y0[s];
            foreach (var c in _cand)
            {
                long ex = _x1[c] - _x0[c], ey = _y1[c] - _y0[c];
                long wx = _x0[c] - _x0[s], wy = _y0[c] - _y0[s];
                var den = (dx * ey) - (dy * ex);
                var cw = (wx * dy) - (wy * dx);
                if (den == 0)
                {
                    if (cw != 0)
                    {
                        continue;   // paralelni, različiti pravci
                    }

                    var dd = (dx * dx) + (dy * dy);
                    var pa = (wx * dx) + (wy * dy);
                    var pb = pa + ((ex * dx) + (ey * dy));
                    var lo = Math.Max(Math.Min(pa, pb), 0);
                    var hi = Math.Min(Math.Max(pa, pb), dd);
                    if (lo < hi)
                    {
                        return OuterTraceStatus.CollinearOverlap;
                    }

                    continue;
                }

                var tnum = (wx * ey) - (wy * ex);
                var unum = cw;
                if (den < 0)
                {
                    den = -den;
                    tnum = -tnum;
                    unum = -unum;
                }

                if (tnum < 0 || tnum > den || unum < 0 || unum > den)
                {
                    continue;
                }

                var tEnd = tnum == 0 || tnum == den;
                var uEnd = unum == 0 || unum == den;
                if (tEnd && uEnd)
                {
                    continue;   // zajednički vrh — rješava se u vrhu
                }

                if (tEnd || uEnd)
                {
                    return OuterTraceStatus.TJunction;
                }

                var cmp = CmpFrac(tnum, den, tn, td);
                if (cmp == 0)
                {
                    if (c != prev)
                    {
                        return OuterTraceStatus.TriplePoint;
                    }

                    continue;
                }

                var ahead = dir > 0 ? cmp > 0 : cmp < 0;
                if (!ahead)
                {
                    continue;
                }

                if (evSeg < 0)
                {
                    evSeg = c;
                    evT = tnum;
                    evU = unum;
                    evDen = den;
                }
                else
                {
                    var cb = CmpFrac(tnum, den, evT, evDen);
                    if (cb == 0)
                    {
                        return OuterTraceStatus.TriplePoint;
                    }

                    if (dir > 0 ? cb < 0 : cb > 0)
                    {
                        evSeg = c;
                        evT = tnum;
                        evU = unum;
                        evDen = den;
                    }
                }
            }

            return OuterTraceStatus.Ok;
        }

        private static OuterTraceStatus Clean(List<(long X, long Y)> pts)
        {
            // Duplikati (zaokruženo sjecište = susjedni vrh), pa točno kolinearne točke; šiljak (povratak po sebi) = degeneracija.
            var changed = true;
            while (changed)
            {
                changed = false;
                for (var i = 0; i < pts.Count && pts.Count >= 3; i++)
                {
                    var p = pts[(i + pts.Count - 1) % pts.Count];
                    var q = pts[i];
                    var r = pts[(i + 1) % pts.Count];
                    if (q == p)
                    {
                        pts.RemoveAt(i);
                        changed = true;
                        i--;
                        continue;
                    }

                    var ux = q.X - p.X;
                    var uy = q.Y - p.Y;
                    var vx = r.X - q.X;
                    var vy = r.Y - q.Y;
                    if (((ux * vy) - (uy * vx)) == 0)
                    {
                        if (((ux * vx) + (uy * vy)) < 0)
                        {
                            return OuterTraceStatus.Degenerate;
                        }

                        pts.RemoveAt(i);
                        changed = true;
                        i--;
                    }
                }
            }

            if (pts.Count < 3)
            {
                return OuterTraceStatus.Degenerate;
            }

            // Obris koji dvaput prolazi istom točkom (dodir/uvrat) nije jednostavan prsten: Clipper bi ga razdvojio u više prstenova i uzeo
            // najveći, pa se rezultati mogu razići — prepuštamo Clipperu.
            var seen = new HashSet<(long X, long Y)>(pts.Count);
            foreach (var p in pts)
            {
                if (!seen.Add(p))
                {
                    return OuterTraceStatus.Pinch;
                }
            }

            Int128 area2 = 0;
            for (var i = 0; i < pts.Count; i++)
            {
                var a = pts[i];
                var b = pts[(i + 1) % pts.Count];
                area2 += ((Int128)a.X * b.Y) - ((Int128)b.X * a.Y);
            }

            return area2 > 0 ? OuterTraceStatus.Ok : OuterTraceStatus.Degenerate;
        }

        private static bool InsideOrOn(List<(long X, long Y)> poly, long px, long py)
        {
            var inside = false;
            for (var i = 0; i < poly.Count; i++)
            {
                var a = poly[i];
                var b = poly[(i + 1) % poly.Count];
                var cr = ((b.X - a.X) * (py - a.Y)) - ((b.Y - a.Y) * (px - a.X));
                if (cr == 0
                    && px >= Math.Min(a.X, b.X) && px <= Math.Max(a.X, b.X)
                    && py >= Math.Min(a.Y, b.Y) && py <= Math.Max(a.Y, b.Y))
                {
                    return true;   // na granici
                }

                if ((a.Y > py) != (b.Y > py) && (b.Y > a.Y ? cr > 0 : cr < 0))
                {
                    inside = !inside;
                }
            }

            return inside;
        }
    }
}
