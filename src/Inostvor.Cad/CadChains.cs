namespace Inostvor.Cad;

/// <summary>
/// Lanac spojenih entiteta (kontura iz vise entiteta): entiteti cije se krajnje tocke podudaraju unutar tolerancije.
/// Samo CITANJE modela — ne mijenja dokument. Uzimaju se samo odabirljivi entiteti (sloj nacrtan i nezakljucan).
/// Zatvoreni entiteti bez krajeva (kruznica, puna elipsa, zatvorena polilinija) cine lanac sami za sebe.
/// Grananje se prati (graf spojenosti), pa lanac moze obuhvatiti i vise od jedne petlje ako se dodiruju.
/// </summary>
public static class CadChains
{
    /// <summary>Zadana tolerancija spajanja (mm) — ista kao join tolerancija konture u ostatku sustava.</summary>
    public const double DefaultTolerance = 0.05;

    /// <summary>
    /// Id-evi svih entiteta povezanih s <paramref name="startId"/> (ukljucujuci njega). Prazno ako entitet ne postoji ili
    /// nije odabirljiv. Redoslijed: po Id-u rastuce.
    /// </summary>
    public static IReadOnlyList<int> ConnectedIds(CadDocument document, int startId, double tolerance = DefaultTolerance)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (!(tolerance >= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(tolerance), tolerance, "Tolerancija mora biti >= 0.");
        }

        var items = new List<(int Id, List<CadPoint> Ends)>();
        var startIndex = -1;
        foreach (var e in document.Entities)
        {
            if (document.FindLayer(e.Layer) is not { IsSelectable: true })
            {
                continue;
            }

            if (e.Id == startId)
            {
                startIndex = items.Count;
            }

            items.Add((e.Id, Endpoints(e)));
        }

        if (startIndex < 0)
        {
            return [];
        }

        var visited = new bool[items.Count];
        var queue = new Queue<int>();
        visited[startIndex] = true;
        queue.Enqueue(startIndex);
        var tolSquared = tolerance * tolerance;

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            var currentEnds = items[current].Ends;
            if (currentEnds.Count == 0)
            {
                continue; // zatvoren entitet: nema se cime spojiti
            }

            for (var i = 0; i < items.Count; i++)
            {
                if (visited[i] || !Touches(currentEnds, items[i].Ends, tolSquared))
                {
                    continue;
                }

                visited[i] = true;
                queue.Enqueue(i);
            }
        }

        var result = new List<int>();
        for (var i = 0; i < items.Count; i++)
        {
            if (visited[i])
            {
                result.Add(items[i].Id);
            }
        }

        result.Sort();
        return result;
    }

    private static bool Touches(List<CadPoint> a, List<CadPoint> b, double tolSquared)
    {
        foreach (var p in a)
        {
            foreach (var q in b)
            {
                var dx = p.X - q.X;
                var dy = p.Y - q.Y;
                if ((dx * dx) + (dy * dy) <= tolSquared)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static List<CadPoint> Endpoints(CadEntity entity)
    {
        switch (entity)
        {
            case CadLine line:
                return [line.Start, line.End];

            case CadArc arc:
                {
                    var a0 = arc.StartAngle * Math.PI / 180.0;
                    var a1 = arc.EndAngle * Math.PI / 180.0;
                    return
                    [
                        new CadPoint(arc.Center.X + (arc.Radius * Math.Cos(a0)), arc.Center.Y + (arc.Radius * Math.Sin(a0))),
                        new CadPoint(arc.Center.X + (arc.Radius * Math.Cos(a1)), arc.Center.Y + (arc.Radius * Math.Sin(a1))),
                    ];
                }

            case CadPolyline poly:
                {
                    if (poly.Closed || poly.Vertices.Count == 0)
                    {
                        return [];
                    }

                    var first = poly.Vertices[0];
                    var last = poly.Vertices[^1];
                    return [new CadPoint(first.X, first.Y), new CadPoint(last.X, last.Y)];
                }

            case CadEllipse ellipse:
                return ellipse.IsFull
                    ? []
                    : [ellipse.PointAt(ellipse.StartParameter), ellipse.PointAt(ellipse.EndParameter)];

            case CadSpline spline:
                {
                    // Neperiodicni spline: krajevi su prva i zadnja tocka aproksimacije; zatvoren (pocetak ~ kraj) je samostalan.
                    var first = spline.Approximation[0];
                    var last = spline.Approximation[^1];
                    var dx = first.X - last.X;
                    var dy = first.Y - last.Y;
                    return (dx * dx) + (dy * dy) <= DefaultTolerance * DefaultTolerance ? [] : [first, last];
                }

            default:
                return []; // kruznica i sve nepoznato: samostalni
        }
    }
}
