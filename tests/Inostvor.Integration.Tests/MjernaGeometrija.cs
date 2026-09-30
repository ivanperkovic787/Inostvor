using Inostvor.Kernel.Primitives;

namespace Inostvor.Integration.Tests;

/// <summary>
/// Geometrijske mjere za nesting spikeove. **Samo mjerenje** — ništa odavde ne ide u produkciju.
///
/// <para><c>NestingToleranceTests</c> NAMJERNO zadržava vlastite kopije ovih metoda: njegov artefakt
/// je već zapisan, pa bi dijeljenje koda značilo da se izmjereni rezultat može tiho promijeniti
/// kasnijom izmjenom ovdje. Nove datoteke koriste ovu, starije ostaju na svojima.</para>
/// </summary>
internal static class MjernaGeometrija
{
    /// <summary>Udaljenost točke do DUŽINE, ne do pravca.</summary>
    public static double DoDuzine(Point2 p, Point2 a, Point2 b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var kvadrat = (dx * dx) + (dy * dy);
        if (kvadrat <= 0.0)
        {
            return p.DistanceTo(a);
        }

        var t = (((p.X - a.X) * dx) + ((p.Y - a.Y) * dy)) / kvadrat;
        t = Math.Clamp(t, 0.0, 1.0);
        return p.DistanceTo(new Point2(a.X + (t * dx), a.Y + (t * dy)));
    }

    public static double DoPrstena(List<Point2> prsten, Point2 p)
    {
        var najmanja = double.PositiveInfinity;
        for (var i = 0; i < prsten.Count; i++)
        {
            var d = DoDuzine(p, prsten[i], prsten[(i + 1) % prsten.Count]);
            if (d < najmanja)
            {
                najmanja = d;
            }
        }

        return najmanja;
    }

    /// <summary>Obostrana najveća udaljenost vrhova do suprotne granice.</summary>
    public static double Hausdorff(List<Point2> a, List<Point2> b)
    {
        var max = 0.0;
        foreach (var p in a)
        {
            max = Math.Max(max, DoPrstena(b, p));
        }

        foreach (var p in b)
        {
            max = Math.Max(max, DoPrstena(a, p));
        }

        return max;
    }

    /// <summary>Sijeku li se dvije dužine (pravo presijecanje, uključujući dodir).</summary>
    public static bool Sijeku(Point2 a1, Point2 a2, Point2 b1, Point2 b2)
    {
        static double Cross(Point2 o, Point2 p, Point2 q)
            => ((p.X - o.X) * (q.Y - o.Y)) - ((p.Y - o.Y) * (q.X - o.X));

        var d1 = Cross(b1, b2, a1);
        var d2 = Cross(b1, b2, a2);
        var d3 = Cross(a1, a2, b1);
        var d4 = Cross(a1, a2, b2);

        return ((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0))
            && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0));
    }

    /// <summary>
    /// Najmanja udaljenost između GRANICA dvaju zatvorenih prstenova.
    ///
    /// <para>Ako se bilo koje dvije dužine presijecaju, udaljenost je 0. Inače je minimum uzet po
    /// četiri „vrh do dužine" kombinacije po paru — što je za dužine koje se ne sijeku egzaktno.</para>
    ///
    /// <para>O(n·m), bez indeksa. Namjerno: ovo je mjerni kod i mora biti očito ispravan, a ne brz.</para>
    /// </summary>
    public static double NajmanjaUdaljenost(List<Point2> a, List<Point2> b)
    {
        var najmanja = double.PositiveInfinity;

        for (var i = 0; i < a.Count; i++)
        {
            var a1 = a[i];
            var a2 = a[(i + 1) % a.Count];

            for (var j = 0; j < b.Count; j++)
            {
                var b1 = b[j];
                var b2 = b[(j + 1) % b.Count];

                if (Sijeku(a1, a2, b1, b2))
                {
                    return 0.0;
                }

                var d = Math.Min(
                    Math.Min(DoDuzine(a1, b1, b2), DoDuzine(a2, b1, b2)),
                    Math.Min(DoDuzine(b1, a1, a2), DoDuzine(b2, a1, a2)));

                if (d < najmanja)
                {
                    najmanja = d;
                }
            }
        }

        return najmanja;
    }

    /// <summary>Prsten pomaknut za vektor — novi popis, izvorni se ne dira.</summary>
    public static List<Point2> Pomak(List<Point2> prsten, Point2 t)
    {
        var rezultat = new List<Point2>(prsten.Count);
        foreach (var p in prsten)
        {
            rezultat.Add(new Point2(p.X + t.X, p.Y + t.Y));
        }

        return rezultat;
    }

    /// <summary>Orijentira prsten na CCW (potreban za unutrašnju normalu brida).</summary>
    public static List<Point2> NaCcw(List<Point2> prsten)
    {
        var kopija = new List<Point2>(prsten);
        if (Povrsina(kopija) < 0.0)
        {
            kopija.Reverse();
        }

        return kopija;
    }

    /// <summary>Shoelace; pozitivno = CCW.</summary>
    public static double Povrsina(List<Point2> prsten)
    {
        var suma = 0.0;
        for (var i = 0; i < prsten.Count; i++)
        {
            var a = prsten[i];
            var b = prsten[(i + 1) % prsten.Count];
            suma += (a.X * b.Y) - (b.X * a.Y);
        }

        return suma / 2.0;
    }

    /// <summary>Težište POVRŠINE prstena (shoelace). Poravnanje po njemu ne ovisi o fazi vrhova mnogokuta.</summary>
    public static Point2 Teziste(List<Point2> prsten)
    {
        double a = 0.0, cx = 0.0, cy = 0.0;
        for (var i = 0; i < prsten.Count; i++)
        {
            var p = prsten[i];
            var q = prsten[(i + 1) % prsten.Count];
            var k = (p.X * q.Y) - (q.X * p.Y);
            a += k;
            cx += (p.X + q.X) * k;
            cy += (p.Y + q.Y) * k;
        }

        a *= 0.5;
        return new Point2(cx / (6.0 * a), cy / (6.0 * a));
    }

    /// <summary>
    /// Douglas-Peucker nad ZATVORENIM prstenom.
    ///
    /// <para>Prsten nema prirodne krajeve, pa se reže na prvu točku i njoj najudaljeniju. Bez toga bi
    /// rezultat ovisio o tome gdje prsten slučajno počinje.</para>
    /// </summary>
    public static List<Point2> DouglasPeucker(List<Point2> prsten, double eps)
    {
        if (prsten.Count < 4 || eps <= 0.0)
        {
            return [.. prsten];
        }

        var daleko = 0;
        var najveca = -1.0;
        for (var i = 1; i < prsten.Count; i++)
        {
            var d = prsten[0].DistanceTo(prsten[i]);
            if (d > najveca)
            {
                najveca = d;
                daleko = i;
            }
        }

        var prva = prsten.GetRange(0, daleko + 1);
        var druga = prsten.GetRange(daleko, prsten.Count - daleko);
        druga.Add(prsten[0]);

        var a = Otvoreni(prva, eps);
        var b = Otvoreni(druga, eps);

        var rezultat = new List<Point2>(a.Count + b.Count);
        rezultat.AddRange(a.GetRange(0, a.Count - 1));
        rezultat.AddRange(b.GetRange(0, b.Count - 1));
        return rezultat;
    }

    private static List<Point2> Otvoreni(List<Point2> putanja, double eps)
    {
        if (putanja.Count < 3)
        {
            return [.. putanja];
        }

        var drzi = new bool[putanja.Count];
        drzi[0] = true;
        drzi[^1] = true;

        var stog = new Stack<(int Od, int Kraj)>();
        stog.Push((0, putanja.Count - 1));

        while (stog.Count > 0)
        {
            var (od, kraj) = stog.Pop();
            if (kraj - od < 2)
            {
                continue;
            }

            var najdalje = -1;
            var najveca = eps;
            for (var i = od + 1; i < kraj; i++)
            {
                var d = DoDuzine(putanja[i], putanja[od], putanja[kraj]);
                if (d > najveca)
                {
                    najveca = d;
                    najdalje = i;
                }
            }

            if (najdalje < 0)
            {
                continue;
            }

            drzi[najdalje] = true;
            stog.Push((od, najdalje));
            stog.Push((najdalje, kraj));
        }

        var rezultat = new List<Point2>();
        for (var i = 0; i < putanja.Count; i++)
        {
            if (drzi[i])
            {
                rezultat.Add(putanja[i]);
            }
        }

        return rezultat;
    }
}
