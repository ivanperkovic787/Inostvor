using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Services;

/// <summary>
/// Predmemorija metala postavljenih komada po POZICIJI (<see cref="Placement.Id"/>), uz dijeljeni LOKALNI indeks segmenata
/// po (geometrija dijela, rotacija, zrcaljenje). Obnova rasporeda tako ne gradi iznova <see cref="PlacedMetal"/> ni stablo
/// za komade koji se nisu promijenili; pomaknuti komad dobiva novi <see cref="PlacedMetal"/> (nove svjetske konture, točan
/// gabarit), ali ISTO lokalno stablo.
///
/// <para><b>Nije izvor istine</b> — memoizirani rezultat <see cref="PlacedMetal.From(Placement, IReadOnlyList{Contour})"/>.
/// Promjena dijela, geometrije (nova lista kontura), pomaka, rotacije, zrcaljenja ili zatečenog okvira daje novi zapis.
/// Vlasnik je ViewModel (jedna instanca po nestingu); <see cref="Prune"/> odbacuje zapise koje zadnja obnova nije tražila.</para>
/// </summary>
public sealed class PlacedMetalCache
{
    private readonly Dictionary<Guid, MetalEntry> _metal = [];
    private readonly HashSet<Guid> _usedMetal = [];
    private readonly Dictionary<IndexKey, PlacedMetalLocalIndex> _index = [];

    /// <summary>Koliko je puta izgrađen <see cref="PlacedMetal"/> (promašaji predmemorije) — za mjerenje i testove.</summary>
    public long MetalBuiltCount { get; private set; }

    /// <summary>Broj zapisa metala.</summary>
    public int MetalCount => _metal.Count;

    /// <summary>Broj dijeljenih lokalnih indeksa.</summary>
    public int IndexCount => _index.Count;

    /// <summary>Ukupno izgrađenih lokalnih stabala (sadašnjih i već odbačenih).</summary>
    public long TreesBuiltCount { get; private set; }

    /// <summary>Metal pozicije: isti ulazi → ista instanca; promijenjen ulaz → nova izgradnja.</summary>
    public PlacedMetal Get(Placement placement, IReadOnlyList<Contour> contours)
    {
        ArgumentNullException.ThrowIfNull(placement);
        ArgumentNullException.ThrowIfNull(contours);

        _usedMetal.Add(placement.Id);
        if (_metal.TryGetValue(placement.Id, out var entry)
            && ReferenceEquals(entry.Source, contours)
            && entry.PartId == placement.PartId
            && entry.Position == placement.Position
            && entry.RotationDegrees.Equals(placement.RotationDegrees)
            && entry.Mirror == placement.Mirror
            && entry.FallbackBox == placement.BoundingBox)
        {
            return entry.Metal;
        }

        var key = new IndexKey(contours, placement.RotationDegrees, placement.Mirror);
        if (!_index.TryGetValue(key, out var local))
        {
            local = new PlacedMetalLocalIndex(placement, contours);
            _index[key] = local;
        }

        var metal = PlacedMetal.From(placement, contours, local);
        MetalBuiltCount++;
        _metal[placement.Id] = new MetalEntry(
            contours, placement.PartId, placement.Position, placement.RotationDegrees, placement.Mirror, placement.BoundingBox, metal);
        return metal;
    }

    /// <summary>Odbaci zapise koje od prošlog <see cref="Prune"/> nitko nije tražio (obrisana pozicija, zamijenjena geometrija).</summary>
    public void Prune()
    {
        foreach (var id in _metal.Keys.Where(k => !_usedMetal.Contains(k)).ToList())
        {
            _metal.Remove(id);
        }

        // Lokalni indeks ostaje samo dok ga koristi barem jedan preostali zapis metala.
        var live = new HashSet<IndexKey>();
        foreach (var entry in _metal.Values)
        {
            live.Add(new IndexKey(entry.Source, entry.RotationDegrees, entry.Mirror));
        }

        foreach (var key in _index.Keys.Where(k => !live.Contains(k)).ToList())
        {
            TreesBuiltCount += _index[key].BuildCount;
            _index.Remove(key);
        }

        _usedMetal.Clear();
    }

    /// <summary>Odbaci sve zapise.</summary>
    public void Clear()
    {
        foreach (var local in _index.Values)
        {
            TreesBuiltCount += local.BuildCount;
        }

        _metal.Clear();
        _index.Clear();
        _usedMetal.Clear();
    }

    /// <summary>Ukupan broj izgrađenih stabala uključujući ona u živim indeksima.</summary>
    public long TotalTreesBuilt => TreesBuiltCount + _index.Values.Sum(i => (long)i.BuildCount);

    private readonly record struct IndexKey(IReadOnlyList<Contour> Source, double RotationDegrees, MirrorMode Mirror)
    {
        public bool Equals(IndexKey other)
            => ReferenceEquals(Source, other.Source) && RotationDegrees.Equals(other.RotationDegrees) && Mirror == other.Mirror;

        public override int GetHashCode()
            => HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Source), RotationDegrees, Mirror);
    }

    private sealed record MetalEntry(
        IReadOnlyList<Contour> Source,
        Guid PartId,
        Point2 Position,
        double RotationDegrees,
        MirrorMode Mirror,
        Aabb FallbackBox,
        PlacedMetal Metal);
}
