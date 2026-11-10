namespace Inostvor.Cad;

/// <summary>Odabir iz crteža: točka (najbliži entitet unutar tolerancije) i prozor (window/crossing).</summary>
public static class CadHitTester
{
    /// <summary>
    /// Najbliži odabirljiv entitet unutar <paramref name="tolerance"/> (jedinice crteža); <c>null</c> ako nema.
    /// Skriveni, zamrznuti i zaključani slojevi se ne mogu odabrati. Pri jednakoj udaljenosti pobjeđuje kasnije dodan (gornji).
    /// </summary>
    public static CadEntity? Pick(CadDocument document, CadPoint point, double tolerance)
    {
        ArgumentNullException.ThrowIfNull(document);
        CadEntity? best = null;
        var bestDistance = double.PositiveInfinity;
        foreach (var e in document.Entities)
        {
            if (document.FindLayer(e.Layer) is not { IsSelectable: true })
            {
                continue;
            }

            var d = e.DistanceTo(point);
            if (d <= tolerance && d <= bestDistance)
            {
                best = e;
                bestDistance = d;
            }
        }

        return best;
    }

    /// <summary>
    /// Svi odabirljivi entiteti (Ctrl+A): vidljivi i otključani. Skriveni, zamrznuti i zaključani slojevi izostavljeni
    /// — isto pravilo kao <see cref="Pick"/> i <see cref="PickWindow"/>.
    /// </summary>
    public static IReadOnlyList<CadEntity> PickAll(CadDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return [.. document.Entities.Where(e => document.FindLayer(e.Layer) is { IsSelectable: true })];
    }

    /// <summary>
    /// Prozor: <paramref name="crossing"/> = false → samo entiteti cijeli unutar okvira; true → i oni koje okvir siječe
    /// (provjera po okviru entiteta — grubo za zakrivljene entitete, namjerno).
    /// </summary>
    public static IReadOnlyList<CadEntity> PickWindow(CadDocument document, CadBounds window, bool crossing)
    {
        ArgumentNullException.ThrowIfNull(document);
        var result = new List<CadEntity>();
        foreach (var e in document.Entities)
        {
            if (document.FindLayer(e.Layer) is not { IsSelectable: true })
            {
                continue;
            }

            if (e is CadConstructionLine guide)
            {
                // XLINE/RAY su neograničeni: okvir entiteta je samo ishodište, pa se Crossing provjerava nad pravcem (Window ih ne bira).
                var (ga, gb) = guide.Extent(GuideReach);
                if (crossing && SegmentTouches(ga, gb, window))
                {
                    result.Add(e);
                }

                continue;
            }

            var box = e.Bounds;
            if (crossing ? window.Intersects(box) : window.Contains(box))
            {
                result.Add(e);
            }
        }

        return result;
    }

    private const double GuideReach = 1e7;

    /// <summary>Dužina siječe ili dodiruje pravokutnik (Liang–Barsky).</summary>
    private static bool SegmentTouches(CadPoint a, CadPoint b, CadBounds w)
    {
        double t0 = 0, t1 = 1;
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        Span<double> p = [-dx, dx, -dy, dy];
        Span<double> q = [a.X - w.MinX, w.MaxX - a.X, a.Y - w.MinY, w.MaxY - a.Y];
        for (var i = 0; i < 4; i++)
        {
            if (p[i] == 0)
            {
                if (q[i] < 0)
                {
                    return false;
                }

                continue;
            }

            var t = q[i] / p[i];
            if (p[i] < 0)
            {
                if (t > t1)
                {
                    return false;
                }

                t0 = Math.Max(t0, t);
            }
            else
            {
                if (t < t0)
                {
                    return false;
                }

                t1 = Math.Min(t1, t);
            }
        }

        return true;
    }
}
