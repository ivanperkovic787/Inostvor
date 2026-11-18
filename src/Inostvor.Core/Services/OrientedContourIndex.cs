using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Kernel.Primitives;
using Inostvor.Kernel.Spatial;

namespace Inostvor.Core.Services;

/// <summary>
/// Prostorni indeks segmenata JEDNE izvorne konture dijela u ORIJENTIRANOM okviru: rotacija + zrcaljenje BEZ pomaka
/// (isti <see cref="PlacementTransform"/> kao za svjetsku konturu, s <c>Position = (0, 0)</c>). Okviri segmenata i stablo
/// ovise samo o (izvorna kontura, rotacija, zrcaljenje) — NE o pomaku — pa ih dijele sve postavljene instance iste konture,
/// a pomak komada tijekom povlačenja ne traži novu izgradnju stabla.
///
/// <para>Indeks je samo PREFILTAR kandidata. Pozivatelj mora dokazati da orijentirani okviri + pomak obuhvaćaju svjetske
/// okvire segmenata (vidi <c>RenderScene.ContourIndex</c>) i završni test provesti na svjetskoj geometriji.</para>
///
/// <para>Okviri i stablo grade se tek na prvu potrebu; istodobna prva upotreba je bezopasna (gradi se isti sadržaj).</para>
/// </summary>
public sealed class OrientedContourIndex
{
    private readonly Contour _source;
    private readonly Placement _orientation;
    private Aabb[]? _boxes;
    private AabbTree<int>? _tree;
    private int _treeBuilds;

    internal OrientedContourIndex(Contour source, Placement orientation)
    {
        _source = source;
        _orientation = orientation with { Position = default };
    }

    /// <summary>Broj segmenata izvorne konture (= broj segmenata svake njezine postavljene instance).</summary>
    public int SegmentCount => _source.Polyline.Count;

    /// <summary>Koliko je puta stablo izgrađeno (0 ili 1; pri utrci i više) — za mjerenje i testove.</summary>
    public int TreeBuildCount => Volatile.Read(ref _treeBuilds);

    /// <summary>Okviri segmenata u orijentiranom okviru (bez pomaka), po rednom broju segmenta.</summary>
    public ReadOnlySpan<Aabb> Boxes => BoxArray();

    /// <summary>Redni brojevi segmenata čiji orijentirani okvir siječe <paramref name="area"/> (stablo se gradi pri prvom upitu).</summary>
    public void Query(Aabb area, ICollection<int> results) => Tree.Query(area, results);

    private AabbTree<int> Tree
    {
        get
        {
            var tree = Volatile.Read(ref _tree);
            if (tree is not null)
            {
                return tree;
            }

            var boxes = BoxArray();
            var entries = new List<(Aabb Box, int Item)>(boxes.Length);
            for (var i = 0; i < boxes.Length; i++)
            {
                entries.Add((boxes[i], i));
            }

            var built = new AabbTree<int>();
            built.Build(entries);
            Interlocked.Increment(ref _treeBuilds);
            return Interlocked.CompareExchange(ref _tree, built, null) ?? built;
        }
    }

    private Aabb[] BoxArray()
    {
        var boxes = Volatile.Read(ref _boxes);
        if (boxes is not null)
        {
            return boxes;
        }

        var transform = new PlacementTransform(_orientation);
        var polyline = _source.Polyline;
        var created = new Aabb[polyline.Count];
        for (var i = 0; i < created.Length; i++)
        {
            created[i] = transform.Apply(polyline[i]).Bounds;
        }

        return Interlocked.CompareExchange(ref _boxes, created, null) ?? created;
    }
}
