using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Kernel.Primitives;
using Inostvor.Kernel.Spatial;

namespace Inostvor.Core.Services;

/// <summary>
/// Indeks segmenata zatvorenih obrisa dijela u LOKALNIM koordinatama komada (rotacija + zrcaljenje, BEZ pomaka), kao
/// <see cref="AabbTree{T}"/> nad rednim brojem segmenta (redoslijed = obilazak zatvorenih kontura u
/// <see cref="PlacedMetal"/>). Dijele ga sve pozicije istog dijela s istom rotacijom i zrcaljenjem, pa se pomak komada ne
/// plaća novom izgradnjom stabla. Samo PREFILTAR kandidata — vidi <c>PlacedMetal.Kandidati</c>.
///
/// <para>Stablo se gradi tek pri prvom upitu (većina pozicija nikad ne dođe do presjeka granica).</para>
/// </summary>
internal sealed class PlacedMetalLocalIndex
{
    private readonly Placement _lokalniPlacement;
    private readonly IReadOnlyList<Contour> _konture;
    private AabbTree<int>? _tree;
    private int? _count;

    internal PlacedMetalLocalIndex(Placement placement, IReadOnlyList<Contour> contours)
    {
        _lokalniPlacement = placement with { Position = default };
        _konture = contours;
    }

    /// <summary>Koliko je puta stablo izgrađeno (0 ili 1) — za mjerenje i testove.</summary>
    internal int BuildCount { get; private set; }

    /// <summary>Broj segmenata zatvorenih obrisa (lokalni oblik). Računa se bez gradnje stabla.</summary>
    internal int SegmentCount => _count ??= CountSegments();

    internal AabbTree<int> Tree
    {
        get
        {
            if (_tree is null)
            {
                var items = new List<(Aabb Box, int Item)>(SegmentCount);
                var i = 0;
                foreach (var segment in LocalSegments())
                {
                    items.Add((segment.Bounds, i++));
                }

                var tree = new AabbTree<int>();
                tree.Build(items);
                _tree = tree;
                BuildCount++;
            }

            return _tree;
        }
    }

    private int CountSegments()
    {
        var n = 0;
        foreach (var contour in _konture)
        {
            if (contour.Kind is ContourKind.Outer or ContourKind.Hole)
            {
                n += contour.Polyline.Count;
            }
        }

        return n;
    }

    private IEnumerable<ISegment> LocalSegments()
    {
        var transform = new PlacementTransform(_lokalniPlacement);
        foreach (var contour in _konture)
        {
            if (contour.Kind is ContourKind.Outer or ContourKind.Hole)
            {
                foreach (var segment in contour.Polyline)
                {
                    yield return transform.Apply(segment);
                }
            }
        }
    }
}
