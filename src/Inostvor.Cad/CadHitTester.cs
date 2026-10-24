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

            var box = e.Bounds;
            if (crossing ? window.Intersects(box) : window.Contains(box))
            {
                result.Add(e);
            }
        }

        return result;
    }
}
