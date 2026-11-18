using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Services;

/// <summary>
/// Stabilne instance transformiranih (postavljenih) kontura po POZICIJI na limu. Isti <see cref="Placement.Id"/> uz iste
/// ulaze (dio, geometrija dijela, pomak, rotacija, zrcaljenje) vraća ISTE <see cref="Contour"/> instance pri svakoj
/// sljedećoj obnovi scene — pa predmemorije vezane uz instancu konture (indeks segmenata scene, stabla, lukovi za prikaz)
/// ostaju valjane za sve komade koji se nisu pomaknuli. Pomak jednog komada obnavlja samo njegove konture.
///
/// <para><b>Nije izvor istine.</b> Zapis je čisti memoizirani rezultat <see cref="PlacementTransform.Apply(Contour)"/>; svaka
/// promjena bilo kojeg ulaza daje NOVE konture (nikad zastarjele), a <see cref="Clear"/> / <see cref="Prune"/> ga bez
/// posljedica odbacuju. Vlasnik je domaćin scene (jedna instanca po hostu), ne globalna statika.</para>
///
/// <para>Ključ geometrije dijela je REFERENCA liste kontura (<c>PartItemViewModel.PreviewScene.Contours</c>): preprocesiranje
/// dijela stvara novu scenu, dakle novu listu, pa se zapisi tog dijela sami invalidiraju.</para>
/// </summary>
public sealed class PlacedContourCache
{
    private readonly Dictionary<Guid, Entry> _entries = [];
    private readonly HashSet<Guid> _used = [];

    /// <summary>Koliko je kontura ukupno (ponovno) izgrađeno kroz ovu predmemoriju — za mjerenje i testove.</summary>
    public long ConstructedContourCount { get; private set; }

    /// <summary>Broj pozicija s predmemoriranim zapisom.</summary>
    public int Count => _entries.Count;

    /// <summary>
    /// Postavljene konture pozicije. Isti ulazi → ista (referentno) lista i iste konture; promijenjen ulaz → nova izgradnja.
    /// Redoslijed i sadržaj identični su <c>contours.Select(new PlacementTransform(placement).Apply)</c>.
    /// </summary>
    public IReadOnlyList<Contour> Get(Placement placement, IReadOnlyList<Contour> contours)
    {
        ArgumentNullException.ThrowIfNull(placement);
        ArgumentNullException.ThrowIfNull(contours);

        _used.Add(placement.Id);
        if (_entries.TryGetValue(placement.Id, out var entry)
            && ReferenceEquals(entry.Source, contours)
            && entry.PartId == placement.PartId
            && entry.Position == placement.Position
            && entry.RotationDegrees.Equals(placement.RotationDegrees)
            && entry.Mirror == placement.Mirror)
        {
            return entry.Placed;
        }

        var transform = new PlacementTransform(placement);
        var oriented = OrientedFor(placement, contours);
        var placed = new Contour[contours.Count];
        for (var i = 0; i < placed.Length; i++)
        {
            placed[i] = transform.Apply(contours[i]);
            PlacedContourOrigins.Register(placed[i], new PlacedContourOrigin(oriented[i], placement.Position));
        }

        ConstructedContourCount += placed.Length;
        _entries[placement.Id] = new Entry(contours, placement.PartId, placement.Position, placement.RotationDegrees, placement.Mirror, placed);
        return placed;
    }

    /// <summary>
    /// Orijentirani indeksi kontura dijela za zadanu rotaciju i zrcaljenje (bez pomaka). Dijele se među svim pozicijama iste liste
    /// kontura i iste orijentacije — pa pomak komada ne gradi nove indekse. Ključ je REFERENCA liste kontura, kao i za zapise.
    /// </summary>
    private OrientedContourIndex[] OrientedFor(Placement placement, IReadOnlyList<Contour> contours)
    {
        var byOrientation = _oriented.GetValue(contours, static _ => []);
        var key = (placement.RotationDegrees, placement.Mirror);
        if (byOrientation.TryGetValue(key, out var set))
        {
            return set;
        }

        if (byOrientation.Count >= MaxOrientationsPerPart)
        {
            byOrientation.Clear(); // rotacije proizvoljnog kuta ne smiju zadržavati neograničeno mnogo indeksa
        }

        set = new OrientedContourIndex[contours.Count];
        for (var i = 0; i < set.Length; i++)
        {
            set[i] = new OrientedContourIndex(contours[i], placement);
        }

        byOrientation[key] = set;
        return set;
    }

    private const int MaxOrientationsPerPart = 8;

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyList<Contour>, Dictionary<(double Rotation, MirrorMode Mirror), OrientedContourIndex[]>> _oriented = new();

    /// <summary>
    /// Odbaci zapise pozicija koje nisu tražene od prošlog <see cref="Prune"/> (obrisana pozicija ili dio ne ostaju zadržani).
    /// Zove se jednom po obnovi scene, nakon što su sve trenutne pozicije dohvaćene.
    /// </summary>
    public void Prune()
    {
        if (_used.Count != _entries.Count)
        {
            foreach (var id in _entries.Keys.Where(k => !_used.Contains(k)).ToList())
            {
                _entries.Remove(id);
            }
        }

        _used.Clear();
    }

    /// <summary>Odbaci sve zapise.</summary>
    public void Clear()
    {
        _entries.Clear();
        _used.Clear();
    }

    private sealed record Entry(
        IReadOnlyList<Contour> Source,
        Guid PartId,
        Point2 Position,
        double RotationDegrees,
        MirrorMode Mirror,
        Contour[] Placed);
}
