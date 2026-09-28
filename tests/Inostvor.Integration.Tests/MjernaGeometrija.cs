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
