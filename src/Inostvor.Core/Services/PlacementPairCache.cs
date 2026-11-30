namespace Inostvor.Core.Services;

/// <summary>
/// Kolizije i povrede razmaka parova postavljenih komada, uz PRENOŠENJE rezultata nepromijenjenih parova iz prošle
/// obnove. Tijekom povlačenja jednog komada mijenja se samo njegov <see cref="PlacedMetal"/> (ostali ostaju ISTA instanca —
/// vidi <see cref="PlacedMetalCache"/>), pa se računaju samo parovi koji uključuju promijenjeni komad: O(k·n) umjesto O(n²).
///
/// <para><b>Točnost:</b> rezultat para je čista funkcija (a, b, razmak) nad nepromjenjivim <see cref="PlacedMetal"/>; isti par
/// instanci istim redoslijedom (i &lt; j) i isti razmak daju isti ishod, pa se prenosi bez ponovnog računanja. Svaki par koji se
/// računa ide ISTIM pozivima kao puna dvostruka petlja (<see cref="PlacedMetal.Overlaps"/>, <see cref="PlacedMetal.MinimumDistance"/>)
/// istim redoslijedom argumenata. Ako se relativni redoslijed nepromijenjenih komada promijeni ili se ista instanca pojavi dvaput,
/// računa se sve iznova (puna petlja). Predmemorija nije izvor istine.</para>
/// </summary>
public sealed class PlacementPairCache
{
    private PlacedMetal[] _prev = [];
    private Dictionary<PlacedMetal, int> _prevIndex = new(ReferenceEqualityComparer.Instance);
    private HashSet<(int, int)> _prevOverlaps = [];
    private HashSet<(int, int)> _prevSpacing = [];
    private double _prevLimit = double.NaN;
    private double _prevThreshold = double.NaN;
    private double _prevNested = double.NaN;

    /// <summary>Koliko je parova za koliziju izračunato u zadnjem <see cref="Analyze"/> (za mjerenje i testove).</summary>
    public int LastOverlapPairsComputed { get; private set; }

    /// <summary>Koliko je parova za razmak procijenjeno u zadnjem <see cref="Analyze"/>.</summary>
    public int LastSpacingPairsComputed { get; private set; }

    /// <summary>Odbaci prenesene rezultate.</summary>
    public void Clear()
    {
        _prev = [];
        _prevIndex = new(ReferenceEqualityComparer.Instance);
        _prevOverlaps = [];
        _prevSpacing = [];
        _prevLimit = double.NaN;
        _prevThreshold = double.NaN;
        _prevNested = double.NaN;
    }

    /// <summary>
    /// Označi komade u koliziji i komade s povredom razmaka. <paramref name="spacingLimit"/> &lt;= 0 isključuje provjeru razmaka;
    /// inače je par povreda ako nema koliziju, okviri su bliži od limita i <c>MinimumDistance(b, limit) &lt; spacingThreshold</c>.
    /// Za par u kojem gabarit jednog komada leži unutar gabarita drugog (komad u rupi) vrijedi
    /// <paramref name="nestedSpacingThreshold"/> (ako je zadan), najviše <paramref name="spacingThreshold"/>.
    /// </summary>
    public (bool[] Collides, bool[] Spacing) Analyze(
        IReadOnlyList<PlacedMetal> metals, double spacingLimit, double spacingThreshold, double? nestedSpacingThreshold = null)
    {
        ArgumentNullException.ThrowIfNull(metals);
        var n = metals.Count;
        var collides = new bool[n];
        var spacing = new bool[n];

        // Prethodni indeks za svaki komad (-1 = nov/promijenjen). Prijenos samo ako je poredak nepromijenjenih sačuvan.
        var prevIdx = new int[n];
        var usable = true;
        var seen = new HashSet<PlacedMetal>(ReferenceEqualityComparer.Instance);
        var last = -1;
        for (var i = 0; i < n; i++)
        {
            if (!seen.Add(metals[i]))
            {
                usable = false;
            }

            if (_prevIndex.TryGetValue(metals[i], out var p))
            {
                prevIdx[i] = p;
                if (p <= last)
                {
                    usable = false;
                }

                last = p;
            }
            else
            {
                prevIdx[i] = -1;
            }
        }

        if (!usable)
        {
            Array.Fill(prevIdx, -1);
        }

        var changed = new List<int>();
        for (var i = 0; i < n; i++)
        {
            if (prevIdx[i] < 0)
            {
                changed.Add(i);
            }
        }

        var newOf = new int[_prev.Length];
        Array.Fill(newOf, -1);
        for (var i = 0; i < n; i++)
        {
            if (prevIdx[i] >= 0)
            {
                newOf[prevIdx[i]] = i;
            }
        }

        var overlaps = new HashSet<(int, int)>();
        foreach (var (a, b) in _prevOverlaps)
        {
            if (usable && newOf[a] >= 0 && newOf[b] >= 0)
            {
                overlaps.Add((newOf[a], newOf[b]));
            }
        }

        var isChanged = new bool[n];
        foreach (var c in changed)
        {
            isChanged[c] = true;
        }

        var overlapComputed = 0;
        foreach (var c in changed)
        {
            for (var o = 0; o < n; o++)
            {
                if (o == c || (isChanged[o] && o < c))
                {
                    continue;
                }

                var (i, j) = c < o ? (c, o) : (o, c);
                overlapComputed++;
                if (metals[i].Overlaps(metals[j]))
                {
                    overlaps.Add((i, j));
                }
            }
        }

        foreach (var (i, j) in overlaps)
        {
            collides[i] = true;
            collides[j] = true;
        }

        var spacingSet = new HashSet<(int, int)>();
        var spacingComputed = 0;
        var spacingOn = spacingLimit > 0.0;
        if (spacingOn)
        {
            var carry = usable && _prevLimit.Equals(spacingLimit) && _prevThreshold.Equals(spacingThreshold)
                && _prevNested.Equals(nestedSpacingThreshold ?? double.NaN);
            if (carry)
            {
                foreach (var (a, b) in _prevSpacing)
                {
                    if (newOf[a] >= 0 && newOf[b] >= 0)
                    {
                        spacingSet.Add((newOf[a], newOf[b]));
                    }
                }
            }

            void Pair(int i, int j)
            {
                spacingComputed++;
                var a = metals[i];
                var b = metals[j];
                if (overlaps.Contains((i, j)) || !a.Bounds.Intersects(b.Bounds, spacingLimit))
                {
                    return;
                }

                var prag = nestedSpacingThreshold is { } ugnijezden
                    && (a.Bounds.Contains(b.Bounds) || b.Bounds.Contains(a.Bounds))
                    ? Math.Min(ugnijezden, spacingThreshold)
                    : spacingThreshold;
                if (a.MinimumDistance(b, spacingLimit) < prag)
                {
                    spacingSet.Add((i, j));
                }
            }

            if (carry)
            {
                foreach (var c in changed)
                {
                    for (var o = 0; o < n; o++)
                    {
                        if (o == c || (isChanged[o] && o < c))
                        {
                            continue;
                        }

                        Pair(Math.Min(c, o), Math.Max(c, o));
                    }
                }
            }
            else
            {
                for (var i = 0; i < n; i++)
                {
                    for (var j = i + 1; j < n; j++)
                    {
                        Pair(i, j);
                    }
                }
            }

            foreach (var (i, j) in spacingSet)
            {
                spacing[i] = true;
                spacing[j] = true;
            }
        }

        // Kad je prijenos bio nemoguć, a komadi su svi „novi", overlapComputed je već pun n(n-1)/2.
        LastOverlapPairsComputed = overlapComputed;
        LastSpacingPairsComputed = spacingComputed;

        _prev = [.. metals];
        _prevIndex = new Dictionary<PlacedMetal, int>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < n; i++)
        {
            _prevIndex[metals[i]] = i;
        }

        _prevOverlaps = overlaps;
        _prevSpacing = spacingSet;
        _prevLimit = spacingOn ? spacingLimit : double.NaN;
        _prevThreshold = spacingOn ? spacingThreshold : double.NaN;
        _prevNested = nestedSpacingThreshold ?? double.NaN;
        return (collides, spacing);
    }
}
