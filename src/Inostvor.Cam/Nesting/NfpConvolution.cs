namespace Inostvor.Cam.Nesting;

/// <summary>
/// PROTOTIP (izvan produkcijskog puta): Minkowskijev zbroj jednostavnih poligona metodom KONVOLUCIJE (Guibas–Ramshaw–Stolfi; Wein 2006).
/// Umjesto n·m četverokuta (Clipperov <c>MinkowskiDiff</c>) gradi se JEDAN zatvoreni lanac od O(n + m + refleksni parovi) segmenata, a
/// unutrašnjost zbroja je područje s nenultim brojem namotaja (to radi Clipper <c>Union</c> NonZero, vidi <c>ClipperAdapter.Nfp</c>).
///
/// <para>Sve u cjelobrojnim koordinatama (µm), pa je odluka „koji segmenti ulaze" EGZAKTNA. Izjednačenja smjerova (paralelni bridovi) rješavaju
/// se simboličkom perturbacijom: bridovi drugog poligona zakrenuti su za +δ (δ → 0). Time svaki par (vrh, brid) ulazi najviše jednom
/// i lanac se zatvara bez dvosmislenosti. Ako ulaz ne zadovoljava preduvjete, metode vraćaju <c>false</c> (pozivatelj koristi Clipperov put).</para>
///
/// <para>Čvorovi lanca su parovi indeksa (i, j) = vrh a_i + vrh b_j; segment vrh–brid ide (i, j) → (i, j+1), segment brid–vrh (i, j) → (i+1, j).
/// Lanac se prati po indeksima, ne po koordinatama.</para>
/// </summary>
internal static class NfpConvolution
{
    private static long Cross(long ax, long ay, long bx, long by) => (ax * by) - (ay * bx);

    private static long Dot(long ax, long ay, long bx, long by) => (ax * bx) + (ay * by);

    /// <summary>
    /// Priprema poligon: uklanja uzastopne duplikate i TOČNO kolinearne vrhove, zahtijeva CCW (okreće CW). <c>false</c> za &lt; 3 vrha,
    /// površinu 0 ili „špic" (zaokret od 180°).
    /// </summary>
    internal static bool TryNormalize(long[] x, long[] y, out long[] nx, out long[] ny)
    {
        nx = [];
        ny = [];
        ArgumentNullException.ThrowIfNull(x);
        ArgumentNullException.ThrowIfNull(y);

        var px = new List<long>(x.Length);
        var py = new List<long>(x.Length);
        for (var i = 0; i < x.Length; i++)
        {
            if (px.Count > 0 && px[^1] == x[i] && py[^1] == y[i])
            {
                continue;
            }

            px.Add(x[i]);
            py.Add(y[i]);
        }

        while (px.Count > 1 && px[0] == px[^1] && py[0] == py[^1])
        {
            px.RemoveAt(px.Count - 1);
            py.RemoveAt(py.Count - 1);
        }

        var changed = true;
        while (changed && px.Count >= 3)
        {
            changed = false;
            var n = px.Count;
            for (var i = 0; i < n; i++)
            {
                var p = (i + n - 1) % n;
                var q = (i + 1) % n;
                var ux = px[i] - px[p];
                var uy = py[i] - py[p];
                var vx = px[q] - px[i];
                var vy = py[q] - py[i];
                if (Cross(ux, uy, vx, vy) != 0)
                {
                    continue;
                }

                if (Dot(ux, uy, vx, vy) < 0)
                {
                    return false;   // špic: brid se vraća po sebi
                }

                px.RemoveAt(i);
                py.RemoveAt(i);
                changed = true;
                break;
            }
        }

        if (px.Count < 3)
        {
            return false;
        }

        long area2 = 0;
        for (var i = 0; i < px.Count; i++)
        {
            var j = (i + 1) % px.Count;
            area2 += (px[i] * py[j]) - (px[j] * py[i]);
        }

        if (area2 == 0)
        {
            return false;
        }

        if (area2 < 0)
        {
            px.Reverse();
            py.Reverse();
        }

        nx = [.. px];
        ny = [.. py];
        return true;
    }

    /// <summary>
    /// Tip 1 (vrh a_i, brid B smjera w): ulazi li w u kut zaokreta u vrhu (u = ulazni, v = izlazni smjer)? Lijevi zaokret: [u, v); desni zaokret
    /// (luk CCW od v do u): [v, u). Poluotvoreni intervali = simbolička perturbacija bridova B za +δ.
    /// </summary>
    private static bool InArcA(long ux, long uy, long vx, long vy, bool left, long wx, long wy)
    {
        if (left)
        {
            var cu = Cross(ux, uy, wx, wy);
            var cv = Cross(wx, wy, vx, vy);
            return (cu > 0 && cv > 0) || (cu == 0 && Dot(ux, uy, wx, wy) > 0);
        }

        // Desni zaokret: CCW luk od u do v je > 180° = komplement kratkog luka [v, u).
        var cv2 = Cross(vx, vy, wx, wy);
        var cu2 = Cross(wx, wy, ux, uy);
        return !((cv2 > 0 && cu2 > 0) || (cv2 == 0 && Dot(vx, vy, wx, wy) > 0));
    }

    /// <summary>
    /// Tip 2 (vrh b_j, brid A smjera d): lijevi zaokret (u', v'): (u', v']; desni zaokret (luk CCW od v' do u'): (v', u']. Isti princip perturbacije
    /// kao <see cref="InArcA"/> (A bridovi su u odnosu na B „−δ").
    /// </summary>
    private static bool InArcB(long ux, long uy, long vx, long vy, bool left, long dx, long dy)
    {
        if (left)
        {
            var c1 = Cross(ux, uy, dx, dy);
            var c2 = Cross(dx, dy, vx, vy);
            return (c1 > 0 && c2 > 0) || (c2 == 0 && Dot(dx, dy, vx, vy) > 0);
        }

        // Desni zaokret: CCW luk od u' do v' je > 180° = komplement kratkog luka (v', u'].
        var d1 = Cross(vx, vy, dx, dy);
        var d2 = Cross(dx, dy, ux, uy);
        return !((d1 > 0 && d2 > 0) || (d2 == 0 && Dot(dx, dy, ux, uy) > 0));
    }

    /// <summary>
    /// Zatvoreni lanci konvolucije A * B (oba normalizirana, CCW). <c>false</c> ako invarijanta lanca nije ispunjena (čvor s dva izlaza/ulaza,
    /// otvoren lanac) — pozivatelj tada koristi Clipperov put. <paramref name="segments"/> = ukupan broj segmenata konvolucije.
    /// </summary>
    internal static bool TryCycles(long[] ax, long[] ay, long[] bx, long[] by, out List<(long X, long Y)[]> cycles, out int segments)
    {
        cycles = [];
        segments = 0;
        ArgumentNullException.ThrowIfNull(ax);
        ArgumentNullException.ThrowIfNull(ay);
        ArgumentNullException.ThrowIfNull(bx);
        ArgumentNullException.ThrowIfNull(by);

        var n = ax.Length;
        var m = bx.Length;
        if (n < 3 || m < 3)
        {
            return false;
        }

        var aex = new long[n];
        var aey = new long[n];
        for (var i = 0; i < n; i++)
        {
            var k = (i + 1) % n;
            aex[i] = ax[k] - ax[i];
            aey[i] = ay[k] - ay[i];
        }

        var bex = new long[m];
        var bey = new long[m];
        for (var j = 0; j < m; j++)
        {
            var k = (j + 1) % m;
            bex[j] = bx[k] - bx[j];
            bey[j] = by[k] - by[j];
        }

        // Čvor može imati do DVA izlaza (tip 1 i tip 2) i do dva ulaza kad je poligon nekonveksan. Broj namotaja ovisi samo o skupu usmjerenih
        // segmenata, pa je svaka podjela na zatvorene petlje ispravna (Clipper NonZero zbraja namotaje svih putanja).
        var next = new int[n * m];       // izlaz tipa 1
        var next2 = new int[n * m];      // izlaz tipa 2
        Array.Fill(next, -1);
        Array.Fill(next2, -1);
        var inDeg = new int[n * m];
        var outDeg = new int[n * m];
        var count = 0;

        bool Link(int from, int to, bool second)
        {
            var arr = second ? next2 : next;
            if (arr[from] != -1)
            {
                return false;
            }

            arr[from] = to;
            inDeg[to]++;
            outDeg[from]++;
            count++;
            return true;
        }

        // Tip 1: vrh a_i + brid b_j.
        for (var i = 0; i < n; i++)
        {
            var ip = (i + n - 1) % n;
            long ux = aex[ip], uy = aey[ip], vx = aex[i], vy = aey[i];
            var left = Cross(ux, uy, vx, vy) > 0;
            for (var j = 0; j < m; j++)
            {
                if (InArcA(ux, uy, vx, vy, left, bex[j], bey[j]) && !Link((i * m) + j, (i * m) + ((j + 1) % m), false))
                {
                    return false;
                }
            }
        }

        // Tip 2: brid a_i + vrh b_j.
        for (var j = 0; j < m; j++)
        {
            var jp = (j + m - 1) % m;
            long ux = bex[jp], uy = bey[jp], vx = bex[j], vy = bey[j];
            var left = Cross(ux, uy, vx, vy) > 0;
            for (var i = 0; i < n; i++)
            {
                if (InArcB(ux, uy, vx, vy, left, aex[i], aey[i]) && !Link((i * m) + j, (((i + 1) % n) * m) + j, true))
                {
                    return false;
                }
            }
        }

        segments = count;

        for (var v = 0; v < n * m; v++)
        {
            if (inDeg[v] != outDeg[v])
            {
                return false;   // lanci se ne zatvaraju (Eulerov uvjet)
            }
        }

        var used1 = new bool[n * m];
        var used2 = new bool[n * m];
        var result = new List<(long X, long Y)[]>();
        for (var s = 0; s < n * m; s++)
        {
            while ((next[s] >= 0 && !used1[s]) || (next2[s] >= 0 && !used2[s]))
            {
                var points = new List<(long X, long Y)>();
                var cur = s;
                do
                {
                    points.Add((ax[cur / m] + bx[cur % m], ay[cur / m] + by[cur % m]));
                    if (next[cur] >= 0 && !used1[cur])
                    {
                        used1[cur] = true;
                        cur = next[cur];
                    }
                    else if (next2[cur] >= 0 && !used2[cur])
                    {
                        used2[cur] = true;
                        cur = next2[cur];
                    }
                    else
                    {
                        return false;   // zapeo izvan početka — ne bi se smjelo dogoditi kad je ulaz = izlaz
                    }
                }
                while (cur != s);

                result.Add([.. points]);
            }
        }

        cycles = result;
        return true;
    }
}
