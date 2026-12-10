using Inostvor.Core.Model.Project;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels;

/// <summary>
/// Ostatak lima: što je na limu NEMETAL i zato nepomična prepreka za nesting — rupe od prije izrezanih komada i prazno
/// područje izvan stepeničastog obrisa (razlika pravokutnika lima i obrisa). Poligoni su u koordinatama lima, CCW.
/// </summary>
internal static class RemnantObstacles
{
    private const double Eps = 1e-6;

    public static List<IReadOnlyList<Point2>> For(SheetStock stock)
    {
        var rezultat = new List<IReadOnlyList<Point2>>();
        if (!stock.IsRemnant)
        {
            return rezultat;
        }

        foreach (var flat in stock.Cutouts)
        {
            if (ToCcw(flat) is { } poligon)
            {
                rezultat.Add(poligon);
            }
        }

        foreach (var pravokutnik in OutsideOutline(stock.Outline, stock.Width, stock.Height))
        {
            rezultat.Add(pravokutnik);
        }

        return rezultat;
    }

    /// <summary>Površina poligona zadanog kao ravni popis x,y (apsolutna vrijednost, shoelace). [mm²]</summary>
    public static double Area(IReadOnlyList<double> flat)
    {
        var n = flat.Count / 2;
        var area = 0.0;
        for (var i = 0; i < n; i++)
        {
            var j = (i + 1) % n;
            area += (flat[2 * i] * flat[(2 * j) + 1]) - (flat[2 * j] * flat[(2 * i) + 1]);
        }

        return Math.Abs(area) / 2.0;
    }

    private static List<Point2>? ToCcw(IReadOnlyList<double> flat)
    {
        if (flat.Count < 6)
        {
            return null;
        }

        var tocke = new List<Point2>(flat.Count / 2);
        for (var i = 0; i + 1 < flat.Count; i += 2)
        {
            tocke.Add(new Point2(flat[i], flat[i + 1]));
        }

        var area = 0.0;
        for (var i = 0; i < tocke.Count; i++)
        {
            var a = tocke[i];
            var b = tocke[(i + 1) % tocke.Count];
            area += (a.X * b.Y) - (b.X * a.Y);
        }

        if (area < 0.0)
        {
            tocke.Reverse();
        }

        return tocke;
    }

    /// <summary>
    /// Pravokutnici koji prekrivaju dio lima IZVAN ortogonalnog obrisa (stepenice). Neortogonalan obris se ne razlaže
    /// (vraća prazno) — izvezeni obrisi su uvijek ortogonalni.
    /// </summary>
    private static List<List<Point2>> OutsideOutline(IReadOnlyList<double> flat, double width, double height)
    {
        var rezultat = new List<List<Point2>>();
        if (flat.Count < 8)
        {
            return rezultat;
        }

        var n = flat.Count / 2;
        var px = new double[n];
        var py = new double[n];
        for (var i = 0; i < n; i++)
        {
            px[i] = flat[2 * i];
            py[i] = flat[(2 * i) + 1];
        }

        for (var i = 0; i < n; i++)
        {
            var j = (i + 1) % n;
            if (Math.Abs(px[i] - px[j]) > Eps && Math.Abs(py[i] - py[j]) > Eps)
            {
                return rezultat;   // kosi brid: ne razlaže se
            }
        }

        var xs = px.Concat([0.0, width]).Where(x => x >= -Eps && x <= width + Eps).OrderBy(x => x).ToList();
        var jedinstveni = new List<double>();
        foreach (var x in xs)
        {
            if (jedinstveni.Count == 0 || x - jedinstveni[^1] > Eps)
            {
                jedinstveni.Add(x);
            }
        }

        var trake = new List<(double X0, double X1, double Y0, double Y1)>();
        for (var s = 0; s + 1 < jedinstveni.Count; s++)
        {
            var x0 = jedinstveni[s];
            var x1 = jedinstveni[s + 1];
            var xm = (x0 + x1) / 2.0;

            // Vodoravni bridovi koji presijecaju xm; parovi (1., 2.), (3., 4.) … su UNUTAR obrisa.
            var ys = new List<double>();
            for (var i = 0; i < n; i++)
            {
                var j = (i + 1) % n;
                if (Math.Abs(py[i] - py[j]) <= Eps && Math.Min(px[i], px[j]) < xm && Math.Max(px[i], px[j]) > xm)
                {
                    ys.Add(py[i]);
                }
            }

            ys.Sort();
            var cursor = 0.0;
            for (var k = 0; k + 1 < ys.Count; k += 2)
            {
                if (ys[k] - cursor > Eps)
                {
                    trake.Add((x0, x1, cursor, ys[k]));
                }

                cursor = Math.Max(cursor, ys[k + 1]);
            }

            if (height - cursor > Eps)
            {
                trake.Add((x0, x1, cursor, height));
            }
        }

        // Susjedne trake istog Y-raspona spajaju se u jedan pravokutnik.
        var spojeni = new List<(double X0, double X1, double Y0, double Y1)>();
        foreach (var t in trake)
        {
            var i = spojeni.FindIndex(m => Math.Abs(m.X1 - t.X0) <= Eps && Math.Abs(m.Y0 - t.Y0) <= Eps && Math.Abs(m.Y1 - t.Y1) <= Eps);
            if (i >= 0)
            {
                spojeni[i] = (spojeni[i].X0, t.X1, t.Y0, t.Y1);
            }
            else
            {
                spojeni.Add(t);
            }
        }

        foreach (var (x0, x1, y0, y1) in spojeni)
        {
            rezultat.Add([new Point2(x0, y0), new Point2(x1, y0), new Point2(x1, y1), new Point2(x0, y1)]);
        }

        return rezultat;
    }
}
