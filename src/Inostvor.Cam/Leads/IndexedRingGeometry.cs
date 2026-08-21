using Inostvor.Kernel.Primitives;
using Inostvor.Kernel.Spatial;

namespace Inostvor.Cam.Leads;

/// <summary>
/// Indeksirana geometrija prstena (ADR: isti obrazac kao segment-grid u HoleContainmentRule):
/// AabbTree nad SVIM bridovima svih prstenova gradi se JEDNOM po konturi, a svaki kandidat leada
/// koristi isti indeks. Indeks služi ISKLJUČIVO kao pred-filter — vraća NADSKUP relevantnih
/// bridova, a onda se pokreće ISTA aritmetika (<see cref="RingGeometryMath"/> / PNPOLY) kao u
/// <see cref="BruteRingGeometry"/>. Zato je rezultat bit-identičan (dokazano parity testom):
///
///  • Crosses: bridovi čiji AABB ne siječe bbox segmenta leada NE MOGU se propisno presjeći.
///  • Distance: šireća kvadratna kutija dok najbolji ≤ pola-stranice → nijedan bliži brid nije izvan.
///  • EvenOddInside: PNPOLY toggle SAMO doprinose bridovi koji straddle-aju y=p.Y i sijeku desno od
///    p.X; upit [p.X,maxX]×[p.Y,p.Y] vraća točno nadskup takvih, ostali ionako ne mijenjaju paritet.
///
/// Garda 5 (sigurnost): u degeneriranim/nepredviđenim slučajevima delegira na brute — NIKAD ne
/// proglašava lead prihvatljivim na temelju praznog indeksa.
/// </summary>
internal sealed class IndexedRingGeometry : IRingGeometry
{
    private const double SeedRadius = 2.0; // mm — početna kutija za pretragu najbliže; ne utječe na točnost
    private const int MaxDoublings = 40;   // sigurnosna granica širenja (2·2^40 pokriva svaku geometriju)

    private readonly BruteRingGeometry _brute;
    private readonly AabbTree<RingEdge> _tree = new();
    private readonly List<RingEdge> _results = [];
    private readonly double _maxX;
    private readonly bool _usable;

    public IndexedRingGeometry(IReadOnlyList<IReadOnlyList<Point2>> rings)
    {
        ArgumentNullException.ThrowIfNull(rings);
        _brute = new BruteRingGeometry(rings);

        var items = new List<(Aabb Box, RingEdge Item)>();
        var maxX = double.NegativeInfinity;
        foreach (var ring in rings)
        {
            var n = ring.Count;
            for (var k = 0; k < n; k++)
            {
                var p0 = ring[k];
                var p1 = ring[(k + 1) % n];
                var box = Aabb.FromCorners(p0, p1);
                items.Add((box, new RingEdge(p0, p1)));
                if (box.MaxX > maxX)
                {
                    maxX = box.MaxX;
                }
            }
        }

        _maxX = maxX;
        _usable = items.Count > 0;
        if (_usable)
        {
            _tree.Build(items);
        }
    }

    public bool HasGeometry => _brute.HasGeometry;

    public bool CrossesAnyRing(IReadOnlyList<Point2> leadSamples, Point2 attach)
    {
        if (!_usable)
        {
            return _brute.CrossesAnyRing(leadSamples, attach);
        }

        for (var i = 0; i + 1 < leadSamples.Count; i++)
        {
            var a = leadSamples[i];
            var b = leadSamples[i + 1];

            if (a.DistanceTo(attach) <= RingGeometryMath.BoundaryEpsilon
                || b.DistanceTo(attach) <= RingGeometryMath.BoundaryEpsilon)
            {
                continue;
            }

            _results.Clear();
            _tree.Query(Aabb.FromCorners(a, b), _results);
            foreach (var e in _results)
            {
                if (RingGeometryMath.SegmentsProperlyIntersect(a, b, e.P0, e.P1))
                {
                    return true;
                }
            }
        }

        return false;
    }

    public double DistanceToRings(Point2 p)
    {
        if (!_usable)
        {
            return _brute.DistanceToRings(p);
        }

        var radius = SeedRadius;
        for (var iter = 0; iter < MaxDoublings; iter++)
        {
            var box = new Aabb(p.X - radius, p.Y - radius, p.X + radius, p.Y + radius);
            _results.Clear();
            _tree.Query(box, _results);

            if (_results.Count > 0)
            {
                var best = double.MaxValue;
                foreach (var e in _results)
                {
                    var d = RingGeometryMath.DistanceToSegment(e.P0, e.P1, p);
                    if (d < best)
                    {
                        best = d;
                    }
                }

                // Bridovi izvan kutije udaljeni su > radius, pa ako je najbolji ≤ radius — to je pravi min.
                if (best <= radius)
                {
                    return best;
                }
            }

            radius *= 2.0;
        }

        return _brute.DistanceToRings(p); // garda 5: nije konvergiralo (nemoguće u praksi) → točan brute
    }

    public bool EvenOddInside(Point2 p)
    {
        if (!_usable)
        {
            return _brute.EvenOddInside(p);
        }

        // Nijedan brid desno od maxX ne postoji → zraka +X ne siječe ništa → izvan.
        if (p.X > _maxX)
        {
            return false;
        }

        _results.Clear();
        _tree.Query(new Aabb(p.X, p.Y, _maxX, p.Y), _results);

        var inside = false;
        foreach (var e in _results)
        {
            // PNPOLY (MathUtil.PointInPolygon): a = ring[i] (=P1), b = ring[i-1] (=P0). Ista aritmetika.
            var a = e.P1;
            var b = e.P0;
            if (a.Y > p.Y != b.Y > p.Y
                && p.X < ((b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y)) + a.X)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    private readonly record struct RingEdge(Point2 P0, Point2 P1);
}
