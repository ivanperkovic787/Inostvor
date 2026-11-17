namespace Inostvor.Cam.Nesting;

/// <summary>Zašto je praćenje vanjskog obrisa uspjelo ili odustalo (odustajanje = povrat na <c>Clipper.Union</c>). Redoslijed je dio ugovora s <c>NfpArrangeStats</c> (nazivi po indeksu).</summary>
internal enum OuterTraceStatus
{
    Ok = 0,
    Empty = 1,
    CollinearOverlap = 2,
    TJunction = 3,   // ne vraća se od koraka 1 (T-spojevi se obrađuju); ostaje radi stabilnosti indeksa
    TriplePoint = 4,
    DirectionTie = 5,
    DeadEnd = 6,
    StepLimit = 7,
    OtherComponent = 8,
    Degenerate = 9,
    Range = 10,
    Pinch = 11,
    ZeroWinding = 12,   // čvor obrisa dodiruje područje namotaja 0 (ili nekonzistentan čvor): Clipper bi mogao razdvojiti komponente
    TripleHereCrossing = 13,   // dijagnostika: u točki u kojoj već jesmo siječe se još jedan segment (prolaz) — TriplePoint (4) je sada samo dva sjecišta ispred u istoj točki
    TripleHereEnd = 14,   // dijagnostika: u točki u kojoj već jesmo završava još jedan segment (vrh u unutrašnjosti)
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
/// najbliži događaj (prostorna mreža, egzaktna cjelobrojna aritmetika u <see cref="Int128"/> za usporedbe razlomaka). Događaji:
/// (a) pravo sjecište dva segmenta — skreće se u DESNO na presječni segment (sjecišta se zaokružuju na µm kao u Clippera);
/// (b) T-spoj: vrh drugog segmenta leži u unutrašnjosti trenutnog; (c) kraj segmenta (vrh).
/// U (b) i (c) čvor (cjelobrojna točka) ima ZRAKE: svaki segment s krajem u čvoru daje jednu zraku, svaki segment koji čvorom PROLAZI kroz
/// unutrašnjost daje dvije; bira se prva zraka gledano CCW od smjera natrag (nekoliko segmenata u istoj točki je time pokriveno).</para>
///
/// <para>Kolinearna preklapanja se rješavaju ponovnim pokušajem nakon <c>MergeCollinear</c> (elementarni komadi s predznačenim brojačem; neto 0 se izbacuje).</para>
        ///
        /// <para><b>Odustaje</b> (vraća status ≠ <see cref="OuterTraceStatus.Ok"/>, pozivatelj koristi Clipper) pri: preostaloj nejednoznačnosti, tri segmenta u
/// istoj nerazriješenoj točki (pravo sjecište + još jedan događaj), zrakama istog smjera u čvoru, slijepom čvoru, prekoračenju koraka, više
/// komponenti (neki lanac ima točku izvan dobivenog obrisa — tada bi Clipper možda izabrao drugu komponentu), obrisu koji dvaput prolazi istom
/// točkom (dodir u točki — Clipper bi ga razdvojio na prstenove), degeneriranom rezultatu ili koordinatama izvan raspona.</para>
/// </summary>
internal static class NfpOuterBoundary
{
    internal static OuterTraceStatus TryTrace(List<(long X, long Y)[]> cycles, out List<(long X, long Y)> ring)
    {
        ArgumentNullException.ThrowIfNull(cycles);

        // Brzi put: bez pretprocesiranja. Kolinearno preklapanje (ili zrake istog smjera) se rješava jednim ponovnim pokušajem sa spajanjem
        // kolinearnih segmenata — taj korak je egzaktan (vidi MergeCollinear), pa ne mijenja rezultat, samo ga čini jednoznačnim.
        var status = new Tracer().Run(cycles, out ring, merge: false);
        if (status is OuterTraceStatus.CollinearOverlap or OuterTraceStatus.DirectionTie)
        {
            status = new Tracer().Run(cycles, out ring, merge: true);
        }

        return status;
    }

    private sealed class Tracer
    {
        private const long MaxCoordinate = 40_000_000L;   // 40 m u µm
        private const double Eps = 1e-7;                   // u jedinicama ćelije

        private struct RayPick
        {
            internal int Seg;
            internal int Dir;
            internal long Vx;
            internal long Vy;
            internal int Rank;
            internal bool Have;
        }

        private long[] _x0 = [], _y0 = [], _x1 = [], _y1 = [];
        private int _n;
        private long _minX, _minY;
        private double _cs;
        private int _g;
        private int[] _cellStart = [], _items = [], _stamp = [];
        private int _stampId;
        private readonly List<int> _cand = [];
        private int[] _net = [];   // neto brojač namotaja segmenta u smjeru (x0,y0)→(x1,y1)
        private readonly List<(int Seg, int Dir, long Wx, long Wy)> _rays = [];
        private readonly List<(int Seg, long Un, long Den)> _node = [];

        private static long Gcd(long a, long b)
        {
            while (b != 0)
            {
                (a, b) = (b, a % b);
            }

            return a;
        }

        /// <summary>
        /// Spaja kolinearne segmente koji leže na istom pravcu u ELEMENTARNE komade s predznačenim brojačem (+1 u smjeru pravca, −1 obrnuto).
        /// Komad s neto brojačem 0 (npr. dva brida istog položaja suprotnih smjerova) odvaja područja ISTOG namotaja, pa njegovo uklanjanje ne mijenja
        /// funkciju namotaja ni uniju NonZero; komadi s neto ≠ 0 (preklapanja istog smjera: neto 2, 3…) ostaju kao jedan segment. Susjedni komadi
        /// s neto ≠ 0 se spajaju u jedan segment. Sve je egzaktna cjelobrojna aritmetika (primitivni smjer pravca + pomak pravca kao ključ).
        /// </summary>
        private void MergeCollinear()
        {
            var groups = new Dictionary<(long Dx, long Dy, long C), List<int>>();
            for (var s = 0; s < _n; s++)
            {
                var dx = _x1[s] - _x0[s];
                var dy = _y1[s] - _y0[s];
                var g = Gcd(Math.Abs(dx), Math.Abs(dy));
                dx /= g;
                dy /= g;
                if (dx < 0 || (dx == 0 && dy < 0))
                {
                    dx = -dx;
                    dy = -dy;
                }

                var key = (dx, dy, (dx * _y0[s]) - (dy * _x0[s]));
                if (!groups.TryGetValue(key, out var list))
                {
                    list = [];
                    groups[key] = list;
                }

                list.Add(s);
            }

            var cap = 2 * _n;
            var nx0 = new long[cap];
            var ny0 = new long[cap];
            var nx1 = new long[cap];
            var ny1 = new long[cap];
            var nnet = new int[cap];
            var m = 0;
            var ev = new List<(long S, long X, long Y, int D)>();
            foreach (var (key, list) in groups)
            {
                if (list.Count == 1)
                {
                    var s = list[0];
                    nx0[m] = _x0[s];
                    ny0[m] = _y0[s];
                    nx1[m] = _x1[s];
                    ny1[m] = _y1[s];
                    nnet[m] = _net[s];
                    m++;
                    continue;
                }

                ev.Clear();
                foreach (var s in list)
                {
                    var sp = (key.Dx * _x0[s]) + (key.Dy * _y0[s]);
                    var sq = (key.Dx * _x1[s]) + (key.Dy * _y1[s]);
                    if (sp < sq)
                    {
                        ev.Add((sp, _x0[s], _y0[s], 1));
                        ev.Add((sq, _x1[s], _y1[s], -1));
                    }
                    else
                    {
                        ev.Add((sq, _x1[s], _y1[s], -1));
                        ev.Add((sp, _x0[s], _y0[s], 1));
                    }
                }

                ev.Sort((a, b) => a.S.CompareTo(b.S));
                long cur = 0, curOpen = 0, ox = 0, oy = 0;
                var open = false;
                var i = 0;
                while (i < ev.Count)
                {
                    var pos = ev[i].S;
                    var px = ev[i].X;
                    var py = ev[i].Y;
                    while (i < ev.Count && ev[i].S == pos)
                    {
                        cur += ev[i].D;
                        i++;
                    }

                    // Komad se zatvara kad se neto brojač promijeni (točan brojač po komadu trebaju provjeri namotaja u čvorovima).
                    if (open && cur != curOpen)
                    {
                        nx0[m] = ox;
                        ny0[m] = oy;
                        nx1[m] = px;
                        ny1[m] = py;
                        nnet[m] = (int)curOpen;
                        m++;
                        open = false;
                    }

                    if (!open && cur != 0)
                    {
                        open = true;
                        ox = px;
                        oy = py;
                        curOpen = cur;
                    }
                }
            }

            _x0 = nx0;
            _y0 = ny0;
            _x1 = nx1;
            _y1 = ny1;
            _net = nnet;
            _n = m;
        }

        internal OuterTraceStatus Run(List<(long X, long Y)[]> cycles, out List<(long X, long Y)> ring, bool merge)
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
            _net = new int[total];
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
                    _net[_n] = 1;
                    _n++;
                }
            }

            if (merge)
            {
                MergeCollinear();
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
            var st = ChooseRay(vminX, vminY, -1, 0, -1, 0, out var seg, out var dir);
            if (st != OuterTraceStatus.Ok)
            {
                return st;
            }

            var startSeg = seg;
            var startDir = dir;
            var pts = new List<(long X, long Y)>(512) { (vminX, vminY) };
            StartParam(seg, dir, vminX, vminY, out var tn, out var td);
            var prev = -1;
            var ignoreEqual = true;
            var closed = false;
            var maxSteps = (6 * _n) + 64;

            for (var step = 0; step < maxSteps; step++)
            {
                st = FindEvent(seg, dir, tn, td, prev, ignoreEqual, out var evSeg, out var evU, out var evDen, out var evT, out var evKind, out var evTied);
                if (st != OuterTraceStatus.Ok)
                {
                    return st;
                }

                if (evKind == 0)
                {
                    // Kraj segmenta: vrh.
                    var vx = dir > 0 ? _x1[seg] : _x0[seg];
                    var vy = dir > 0 ? _y1[seg] : _y0[seg];
                    var rx = dir > 0 ? _x0[seg] - _x1[seg] : _x1[seg] - _x0[seg];
                    var ry = dir > 0 ? _y0[seg] - _y1[seg] : _y1[seg] - _y0[seg];
                    st = ChooseRay(vx, vy, rx, ry, seg, -dir, out var ns, out var nd);
                    if (st != OuterTraceStatus.Ok)
                    {
                        return st;
                    }

                    CollectRays(vx, vy);
                    var sst = SectorsNonZero(ns, nd, seg, -dir);
                    if (sst != OuterTraceStatus.Ok)
                    {
                        return sst;
                    }

                    if (vx == vminX && vy == vminY && ns == startSeg && nd == startDir)
                    {
                        closed = true;
                        break;
                    }

                    pts.Add((vx, vy));
                    seg = ns;
                    dir = nd;
                    StartParam(seg, dir, vx, vy, out tn, out td);
                    prev = -1;
                    ignoreEqual = true;
                }
                else if (evKind == 2)
                {
                    // T-spoj: vrh drugog segmenta leži u unutrašnjosti trenutnog. Čvor = taj vrh.
                    var qx = evU == 0 ? _x0[evSeg] : _x1[evSeg];
                    var qy = evU == 0 ? _y0[evSeg] : _y1[evSeg];
                    var rx = -dir * (_x1[seg] - _x0[seg]);
                    var ry = -dir * (_y1[seg] - _y0[seg]);
                    st = ChooseRay(qx, qy, rx, ry, seg, -dir, out var ns, out var nd);
                    if (st != OuterTraceStatus.Ok)
                    {
                        return st;
                    }

                    CollectRays(qx, qy);
                    var sst = SectorsNonZero(ns, nd, seg, -dir);
                    if (sst != OuterTraceStatus.Ok)
                    {
                        return sst;
                    }

                    pts.Add((qx, qy));
                    seg = ns;
                    dir = nd;
                    StartParam(seg, dir, qx, qy, out tn, out td);
                    prev = -1;
                    ignoreEqual = true;
                }
                else if (evTied)
                {
                    // Višestruki čvor: u istoj točki (cjelobrojnoj ili racionalnoj) kroz unutrašnjost prolazi ≥ 3 segmenta. Zrake su oba smjera svakog
                    // segmenta (cjelobrojni smjerovi), pa točka ne mora biti cjelobrojna; izbor zrake i provjera namotaja isti su kao u cjelobrojnom čvoru.
                    GatherNode(seg, evT, evDen);
                    var rx = -dir * (_x1[seg] - _x0[seg]);
                    var ry = -dir * (_y1[seg] - _y0[seg]);
                    st = ChooseRayAmong(rx, ry, seg, -dir, out var ns, out var nd);
                    if (st != OuterTraceStatus.Ok)
                    {
                        return st;
                    }

                    var mst = SectorsNonZero(ns, nd, seg, -dir);
                    if (mst != OuterTraceStatus.Ok)
                    {
                        return mst;
                    }

                    long sdx = _x1[seg] - _x0[seg], sdy = _y1[seg] - _y0[seg];
                    pts.Add((
                        _x0[seg] + RoundDiv((Int128)evT * sdx, evDen),
                        _y0[seg] + RoundDiv((Int128)evT * sdy, evDen)));

                    long nextTn = evT, nextTd = evDen;   // točka na segmentu s (nastavak ravno)
                    if (ns != seg)
                    {
                        var found = false;
                        foreach (var (nSeg, un, den) in _node)
                        {
                            if (nSeg == ns)
                            {
                                nextTn = un;
                                nextTd = den;
                                found = true;
                                break;
                            }
                        }

                        if (!found)
                        {
                            return OuterTraceStatus.DeadEnd;
                        }
                    }

                    prev = seg;
                    seg = ns;
                    dir = nd;
                    tn = nextTn;
                    td = nextTd;
                    ignoreEqual = true;
                }
                else
                {
                    // Pravo sjecište: skretanje u desno na presječni segment.
                    long dx = _x1[seg] - _x0[seg], dy = _y1[seg] - _y0[seg];
                    long ex = _x1[evSeg] - _x0[evSeg], ey = _y1[evSeg] - _y0[evSeg];
                    var turn = (dir * dx * ey) - (dir * dy * ex);   // Cross(D, e)
                    var ndir = turn < 0 ? 1 : -1;
                    CrossingRays(seg, evSeg);
                    var cst = SectorsNonZero(evSeg, ndir, seg, -dir);
                    if (cst != OuterTraceStatus.Ok)
                    {
                        return cst;
                    }

                    pts.Add((
                        _x0[seg] + RoundDiv((Int128)evT * dx, evDen),
                        _y0[seg] + RoundDiv((Int128)evT * dy, evDen)));
                    prev = seg;
                    seg = evSeg;
                    dir = ndir;
                    tn = evU;
                    td = evDen;
                    ignoreEqual = false;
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

        /// <summary>Zrake u cjelobrojnom čvoru (isti odabir kao u <see cref="ChooseRay"/>): kraj segmenta = jedna zraka, prolaz kroz unutrašnjost = dvije.</summary>
        private void CollectRays(long vx, long vy)
        {
            _rays.Clear();
            var cell = CellOf(vx, vy);
            for (var k = _cellStart[cell]; k < _cellStart[cell + 1]; k++)
            {
                var c = _items[k];
                var ex = _x1[c] - _x0[c];
                var ey = _y1[c] - _y0[c];
                if (_x0[c] == vx && _y0[c] == vy)
                {
                    _rays.Add((c, 1, ex, ey));
                }
                else if (_x1[c] == vx && _y1[c] == vy)
                {
                    _rays.Add((c, -1, -ex, -ey));
                }
                else if (IsInterior(c, vx, vy))
                {
                    _rays.Add((c, 1, ex, ey));
                    _rays.Add((c, -1, -ex, -ey));
                }
            }
        }

        /// <summary>Zrake u presjecištu dvaju segmenata (egzaktna točka presjeka; zaokruženi vrh obrisa nije na segmentima).</summary>
        private void CrossingRays(int a, int b)
        {
            _rays.Clear();
            long ax = _x1[a] - _x0[a], ay = _y1[a] - _y0[a], bx = _x1[b] - _x0[b], by = _y1[b] - _y0[b];
            _rays.Add((a, 1, ax, ay));
            _rays.Add((a, -1, -ax, -ay));
            _rays.Add((b, 1, bx, by));
            _rays.Add((b, -1, -bx, -by));
        }

        private static int AngleCompare(long ox, long oy, (int Seg, int Dir, long Wx, long Wy) a, (int Seg, int Dir, long Wx, long Wy) b)
        {
            static int Half(long ox, long oy, long wx, long wy)
            {
                var cr = (ox * wy) - (oy * wx);
                var dt = (ox * wx) + (oy * wy);
                return cr > 0 || (cr == 0 && dt > 0) ? 0 : 1;
            }

            var ha = Half(ox, oy, a.Wx, a.Wy);
            var hb = Half(ox, oy, b.Wx, b.Wy);
            if (ha != hb)
            {
                return ha.CompareTo(hb);
            }

            var cross = (a.Wx * b.Wy) - (a.Wy * b.Wx);
            return cross > 0 ? -1 : (cross < 0 ? 1 : 0);
        }

        /// <summary>
        /// Provjera namotaja oko čvora obrisa (zrake u <c>_rays</c>). Polazeći od izlazne zrake (vanjsko = namotaj 0 s njezine desne strane) i krećući
        /// CCW kroz zrake, namotaj svakog UNUTARNJEG kuta (između susjednih zraka do dolazne zrake) mora biti ≠ 0, a nakon dolazne zrake opet 0.
        /// Kut s namotajem 0 unutar obrisa znači da se u čvoru dodiruju dijelovi koje Clipper (NonZero) razdvaja u zasebne prstenove, pa se ne
        /// smijemo oslanjati na „vanjska granica neograničene stranice". Neka nekonzistentnost (npr. zraka dolaska nije posljednja) također odustaje.
        /// </summary>
        private OuterTraceStatus SectorsNonZero(int oSeg, int oDir, int rSeg, int rDir)
        {
            var oi = -1;
            for (var i = 0; i < _rays.Count; i++)
            {
                if (_rays[i].Seg == oSeg && _rays[i].Dir == oDir)
                {
                    oi = i;
                    break;
                }
            }

            if (oi < 0)
            {
                return OuterTraceStatus.ZeroWinding;
            }

            var o = _rays[oi];
            _rays.RemoveAt(oi);
            if (_rays.Count == 0)
            {
                return OuterTraceStatus.ZeroWinding;
            }

            _rays.Sort((a, b) => AngleCompare(o.Wx, o.Wy, a, b));

            // Zrake istog smjera = kolinearno preklapanje (redoslijed im nije određen): rješava se spajanjem kolinearnih segmenata.
            for (var i = 0; i < _rays.Count; i++)
            {
                var sameAsOut = (o.Wx * _rays[i].Wy) - (o.Wy * _rays[i].Wx) == 0 && ((o.Wx * _rays[i].Wx) + (o.Wy * _rays[i].Wy)) > 0;
                if (sameAsOut || (i > 0 && AngleCompare(o.Wx, o.Wy, _rays[i - 1], _rays[i]) == 0))
                {
                    return OuterTraceStatus.DirectionTie;
                }
            }

            long w = (long)_net[oSeg] * oDir;
            for (var i = 0; i < _rays.Count; i++)
            {
                if (w == 0)
                {
                    return OuterTraceStatus.ZeroWinding;   // unutarnji kut s namotajem 0
                }

                var ray = _rays[i];
                w += (long)_net[ray.Seg] * ray.Dir;
                if (i == _rays.Count - 1)
                {
                    return ray.Seg == rSeg && ray.Dir == rDir && w == 0 ? OuterTraceStatus.Ok : OuterTraceStatus.ZeroWinding;
                }
            }

            return OuterTraceStatus.ZeroWinding;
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

        /// <summary>Položaj točke (qx, qy) na segmentu <paramref name="c"/> kao razlomak t u [0, 1] (točka MORA ležati na segmentu).</summary>
        private void StartParam(int c, int dir, long qx, long qy, out long tn, out long td)
        {
            _ = dir;
            if (_x0[c] == qx && _y0[c] == qy)
            {
                tn = 0;
                td = 1;
                return;
            }

            if (_x1[c] == qx && _y1[c] == qy)
            {
                tn = 1;
                td = 1;
                return;
            }

            var ex = _x1[c] - _x0[c];
            var ey = _y1[c] - _y0[c];
            long num, den;
            if (ex != 0)
            {
                num = qx - _x0[c];
                den = ex;
            }
            else
            {
                num = qy - _y0[c];
                den = ey;
            }

            if (den < 0)
            {
                num = -num;
                den = -den;
            }

            tn = num;
            td = den;
        }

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

        /// <summary>Je li (vx, vy) STROGO u unutrašnjosti segmenta c (kolinearno, unutar okvira, nije kraj).</summary>
        private bool IsInterior(int c, long vx, long vy)
        {
            var ex = _x1[c] - _x0[c];
            var ey = _y1[c] - _y0[c];
            if (((ex * (vy - _y0[c])) - (ey * (vx - _x0[c]))) != 0)
            {
                return false;
            }

            if (vx < Math.Min(_x0[c], _x1[c]) || vx > Math.Max(_x0[c], _x1[c]) || vy < Math.Min(_y0[c], _y1[c]) || vy > Math.Max(_y0[c], _y1[c]))
            {
                return false;
            }

            return !((vx == _x0[c] && vy == _y0[c]) || (vx == _x1[c] && vy == _y1[c]));
        }

        private static OuterTraceStatus Offer(ref RayPick pick, int c, int dirc, long wx, long wy, long rx, long ry, int exSeg, int exDir)
        {
            if (c == exSeg && dirc == exDir)
            {
                return OuterTraceStatus.Ok;   // zraka kojom se stiglo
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
                    return OuterTraceStatus.DirectionTie;   // zraka u smjeru natrag: preklapanje
                }

                rank = 1;
            }
            else
            {
                rank = 2;
            }

            if (!pick.Have || rank < pick.Rank)
            {
                pick = new RayPick { Seg = c, Dir = dirc, Vx = wx, Vy = wy, Rank = rank, Have = true };
                return OuterTraceStatus.Ok;
            }

            if (rank == pick.Rank)
            {
                var cc = (pick.Vx * wy) - (pick.Vy * wx);
                if (rank == 1 || cc == 0)
                {
                    return OuterTraceStatus.DirectionTie;   // dvije zrake istog smjera: preklapanje
                }

                if (cc < 0)
                {
                    pick = new RayPick { Seg = c, Dir = dirc, Vx = wx, Vy = wy, Rank = rank, Have = true };
                }
            }

            return OuterTraceStatus.Ok;
        }

        /// <summary>
        /// Prva zraka u čvoru (vx, vy) gledano CCW od smjera natrag (rx, ry). Zrake čvora: segment s krajem u čvoru daje jednu, segment koji čvorom
        /// prolazi kroz unutrašnjost daje dvije. Isključena je zraka (exSeg, exDir) kojom se stiglo.
        /// </summary>
        private OuterTraceStatus ChooseRay(long vx, long vy, long rx, long ry, int exSeg, int exDir, out int bestSeg, out int bestDir)
        {
            bestSeg = -1;
            bestDir = 0;
            var pick = new RayPick();
            var cell = CellOf(vx, vy);
            for (var k = _cellStart[cell]; k < _cellStart[cell + 1]; k++)
            {
                var c = _items[k];
                var ex = _x1[c] - _x0[c];
                var ey = _y1[c] - _y0[c];
                OuterTraceStatus st;
                if (_x0[c] == vx && _y0[c] == vy)
                {
                    st = Offer(ref pick, c, 1, ex, ey, rx, ry, exSeg, exDir);
                }
                else if (_x1[c] == vx && _y1[c] == vy)
                {
                    st = Offer(ref pick, c, -1, -ex, -ey, rx, ry, exSeg, exDir);
                }
                else if (IsInterior(c, vx, vy))
                {
                    st = Offer(ref pick, c, 1, ex, ey, rx, ry, exSeg, exDir);
                    if (st == OuterTraceStatus.Ok)
                    {
                        st = Offer(ref pick, c, -1, -ex, -ey, rx, ry, exSeg, exDir);
                    }
                }
                else
                {
                    continue;
                }

                if (st != OuterTraceStatus.Ok)
                {
                    return st;
                }
            }

            if (!pick.Have)
            {
                return OuterTraceStatus.DeadEnd;
            }

            bestSeg = pick.Seg;
            bestDir = pick.Dir;
            return OuterTraceStatus.Ok;
        }

        /// <summary>
        /// Najbliži događaj ispred položaja (tn/td) na segmentu <paramref name="s"/> u smjeru <paramref name="dir"/>. <paramref name="kind"/>:
        /// 0 = nema (slijedi kraj segmenta), 1 = pravo sjecište, 2 = T-spoj (vrh evSeg u unutrašnjosti s). t i u dijele nazivnik evDen.
        /// </summary>
        private OuterTraceStatus FindEvent(
            int s, int dir, long tn, long td, int prev, bool ignoreEqual,
            out int evSeg, out long evU, out long evDen, out long evT, out int kind, out bool tied)
        {
            evSeg = -1;
            evU = 0;
            evDen = 1;
            evT = 0;
            kind = 0;
            tied = false;   // najbliži događaj je pravo sjecište u kojem istu točku prolazi još barem jedan segment (višestruki čvor)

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
                if (tEnd)
                {
                    continue;   // naš kraj: zajednički vrh ili vrh u unutrašnjosti c — rješava se u čvoru pri dolasku/odlasku
                }

                var evk = uEnd ? 2 : 1;
                var cmp = CmpFrac(tnum, den, tn, td);
                if (cmp == 0)
                {
                    if (ignoreEqual || (evk == 1 && c == prev))
                    {
                        continue;   // događaj u točki u kojoj već jesmo
                    }

                    return evk == 2 ? OuterTraceStatus.TripleHereEnd : OuterTraceStatus.TripleHereCrossing;
                }

                var ahead = dir > 0 ? cmp > 0 : cmp < 0;
                if (!ahead)
                {
                    continue;
                }

                if (kind == 0)
                {
                    evSeg = c;
                    evT = tnum;
                    evU = unum;
                    evDen = den;
                    kind = evk;
                }
                else
                {
                    var cb = CmpFrac(tnum, den, evT, evDen);
                    if (cb == 0)
                    {
                        if (kind == 2 && evk is 1 or 2)
                        {
                            continue;   // čvor u cjelobrojnom vrhu: segment koji ga presijeca ili u njemu završava rješava ChooseRay (IsInterior)
                        }

                        if (kind == 1 && evk == 2)
                        {
                            // Postojeći događaj je prolaz kroz točku koja je vrh c: čvor je taj cjelobrojni vrh, segment s prolazom ulazi u ChooseRay kao IsInterior.
                            evSeg = c;
                            evT = tnum;
                            evU = unum;
                            evDen = den;
                            kind = 2;
                            tied = false;
                            continue;
                        }

                        // kind == 1 && evk == 1: višestruki čvor u unutrašnjosti (cjelobrojna ili racionalna točka) — rješava ga glavna petlja.
                        tied = true;
                        continue;
                    }

                    if (dir > 0 ? cb < 0 : cb > 0)
                    {
                        evSeg = c;
                        evT = tnum;
                        evU = unum;
                        evDen = den;
                        kind = evk;
                        tied = false;
                    }
                }
            }

            return OuterTraceStatus.Ok;
        }

        /// <summary>
        /// Višestruki čvor: svi segmenti (osim <paramref name="s"/>) koji u UNUTRAŠNJOSTI sijeku <paramref name="s"/> u istoj točki t = evT/evDen
        /// (kandidati iz <c>FindEvent</c> za isti <paramref name="s"/>). Za svaki se pamti položaj točke na njemu (u/den, den &gt; 0) u <c>_node</c>.
        /// Zrake (<c>_rays</c>): oba smjera svakog segmenta u čvoru — smjerovi su cjelobrojni pa točka ne mora biti cjelobrojna.
        /// </summary>
        private void GatherNode(int s, long evT, long evDen)
        {
            _node.Clear();
            _rays.Clear();
            long dx = _x1[s] - _x0[s], dy = _y1[s] - _y0[s];
            _rays.Add((s, 1, dx, dy));
            _rays.Add((s, -1, -dx, -dy));
            foreach (var c in _cand)
            {
                long ex = _x1[c] - _x0[c], ey = _y1[c] - _y0[c];
                var den = (dx * ey) - (dy * ex);
                if (den == 0)
                {
                    continue;
                }

                long wx = _x0[c] - _x0[s], wy = _y0[c] - _y0[s];
                var tnum = (wx * ey) - (wy * ex);
                var unum = (wx * dy) - (wy * dx);
                if (den < 0)
                {
                    den = -den;
                    tnum = -tnum;
                    unum = -unum;
                }

                if (tnum <= 0 || tnum >= den || unum <= 0 || unum >= den)
                {
                    continue;   // samo prolazi kroz unutrašnjost oba segmenta
                }

                if (CmpFrac(tnum, den, evT, evDen) != 0)
                {
                    continue;
                }

                _node.Add((c, unum, den));
                _rays.Add((c, 1, ex, ey));
                _rays.Add((c, -1, -ex, -ey));
            }
        }

        /// <summary>Prva zraka u <c>_rays</c> gledano CCW od smjera natrag (rx, ry); isključena je zraka (exSeg, exDir) kojom se stiglo.</summary>
        private OuterTraceStatus ChooseRayAmong(long rx, long ry, int exSeg, int exDir, out int bestSeg, out int bestDir)
        {
            var pick = new RayPick();
            foreach (var (seg, d, wx, wy) in _rays)
            {
                var st = Offer(ref pick, seg, d, wx, wy, rx, ry, exSeg, exDir);
                if (st != OuterTraceStatus.Ok)
                {
                    bestSeg = -1;
                    bestDir = 0;
                    return st;
                }
            }

            bestSeg = pick.Seg;
            bestDir = pick.Dir;
            return pick.Have ? OuterTraceStatus.Ok : OuterTraceStatus.DeadEnd;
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
