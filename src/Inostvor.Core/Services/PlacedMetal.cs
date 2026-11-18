using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Kernel;
using Inostvor.Kernel.Intersections;
using Inostvor.Kernel.Primitives;
using Inostvor.Kernel.Spatial;

namespace Inostvor.Core.Services;

/// <summary>
/// H2: METAL postavljenog komada — zatvoreni obrisi (vanjske konture i rupe) transformirani na lim istom
/// transformacijom kojom se komad i crta (<see cref="PlacementTransform"/>), i njegov stvarni gabarit.
///
/// <para><b>Preklapanje metala</b> (<see cref="Overlaps"/>) znači da dva komada stvarno zauzimaju isti metal:</para>
/// <list type="number">
///   <item><b>gabarit kao prefiltar</b> — okviri koji se ne sijeku ne mogu dijeliti metal;</item>
///   <item><b>presjek granica</b> (bilo koji zatvoreni obris jednog s bilo kojim zatvorenim obrisom drugog,
///     <see cref="SegmentIntersection"/>) → kolizija. <b>Dodir se računa kao kolizija</b>: za plazmu dva komada
///     sa zajedničkom granicom nisu neovisna. Tolerancija je ugrađena tolerancija Kernela
///     (<see cref="Tolerance.Geometric"/>), bez dodatnog praga;</item>
///   <item>granice se ne sijeku → <b>sadržavanje</b>: točka vanjskog obrisa jednog komada leži na METALU
///     drugog (even-odd preko vanjskih kontura i rupa — isto pravilo kao ispuna i pogađanje mišem) → kolizija.
///     Komad u RUPI drugog nije na metalu, pa nije kolizija.</item>
/// </list>
///
/// <para>Odluke i mjerenje: H1 (<c>artifacts/nfp-spike/N5-9-H1-KOLIZIJA.md</c>) — 0 promašaja na 15 453 para
/// prema Clipper površini presjeka. Komad bez ijednog zatvorenog obrisa nema metala koji bi se mogao
/// provjeriti; za njega vrijedi gabarit (konzervativno).</para>
///
/// <para><b>Indeks segmenata (otvaranje lima s grunfom: 48,7 s u koliziji):</b> presjek granica ne prolazi više sve
/// parove segmenata. Petlja ide po segmentima komada s MANJE segmenata, a kandidate iz drugog komada daje
/// <see cref="AabbTree{T}"/> (gradi se tek kad zatreba, jednom po komadu). Indeks je samo PREFILTAR — upit je širi od
/// tolerancije, a za svakog kandidata vrijedi isti test kao prije (preklop okvira uz <see cref="Tolerance.Geometric"/>,
/// pa <see cref="SegmentIntersection"/> istim redoslijedom argumenata). Ishod je isti; staru dvostruku petlju čuva
/// <see cref="OverlapsReferentno"/> za test pariteta.</para>
/// </summary>
public sealed class PlacedMetal
{
    private readonly List<Contour> _closed;
    private readonly int _segmenata;
    private AabbTree<ISegment>? _indeks;

    // Korak 2: dijeljeni LOKALNI indeks (rotacija + zrcaljenje, bez pomaka) i pomak ove pozicije. Samo prefiltar kandidata.
    private readonly PlacedMetalLocalIndex? _lokalni;
    private readonly double _pomakX;
    private readonly double _pomakY;
    private ISegment[]? _ravni;

    private PlacedMetal(List<Contour> closed, Aabb bounds, PlacedMetalLocalIndex? lokalni = null, Point2 pomak = default)
    {
        _closed = closed;
        _segmenata = closed.Sum(c => c.Polyline.Count);
        Bounds = bounds;

        // Lokalni indeks vrijedi samo ako ima ISTI broj segmenata kao svjetski oblik (inače klasični indeks).
        if (lokalni is not null && lokalni.SegmentCount == _segmenata)
        {
            _lokalni = lokalni;
            _pomakX = pomak.X;
            _pomakY = pomak.Y;
        }
    }

    /// <summary>Koristi li ovaj komad dijeljeni lokalni indeks (za testove i mjerenje).</summary>
    internal bool KoristiLokalniIndeks => _lokalni is not null;

    /// <summary>Stvarni gabarit komada na limu (svi segmenti, kao <see cref="PlacementOrientation.Bounds"/>).</summary>
    public Aabb Bounds { get; }

    /// <summary>Svi segmenti zatvorenih obrisa (za testove pariteta).</summary>
    internal IEnumerable<ISegment> Segments => _closed.SelectMany(c => c.Polyline);

    /// <summary>
    /// Metal komada na limu. Kad dio nema nijedan segment, gabarit je zatečeni <c>Placement.BoundingBox</c>.
    /// </summary>
    public static PlacedMetal From(Placement placement, IReadOnlyList<Contour> contours)
        => From(placement, contours, null);

    /// <summary>
    /// Kao <see cref="From(Placement, IReadOnlyList{Contour})"/>, uz dijeljeni lokalni indeks segmenata (rotacija + zrcaljenje
    /// dijela, bez pomaka) koji služi samo kao PREFILTAR kandidata; konačni geometrijski testovi ostaju nad svjetskim segmentima.
    /// </summary>
    internal static PlacedMetal From(Placement placement, IReadOnlyList<Contour> contours, PlacedMetalLocalIndex? lokalni)
    {
        ArgumentNullException.ThrowIfNull(placement);
        ArgumentNullException.ThrowIfNull(contours);

        var transform = new PlacementTransform(placement);
        var closed = new List<Contour>();
        foreach (var contour in contours)
        {
            if (contour.Kind is ContourKind.Outer or ContourKind.Hole)
            {
                closed.Add(transform.Apply(contour));
            }
        }

        return new PlacedMetal(closed, PlacementOrientation.Bounds(placement, contours) ?? placement.BoundingBox, lokalni, placement.Position);
    }

    /// <summary>Dijele li ova dva komada metal (uključujući dodir). Simetrično.</summary>
    public bool Overlaps(PlacedMetal other)
    {
        ArgumentNullException.ThrowIfNull(other);

        // 1. Prefiltar — uz toleranciju Kernela, da ostane nadskup onoga što presjek segmenata smatra dodirom.
        if (!Bounds.Intersects(other.Bounds, Tolerance.Geometric))
        {
            return false;
        }

        // Bez zatvorenih obrisa nema metala za provjeru — vrijedi gabarit, koji se upravo potvrdio.
        if (_closed.Count == 0 || other._closed.Count == 0)
        {
            return true;
        }

        // 2. Presjek granica (dodir uključen) — kandidati iz indeksa, isti konačni test.
        if (BoundariesTouchIndexed(this, other))
        {
            return true;
        }

        // 3. Sadržavanje: granice se ne sijeku, pa je svaki komad ili cijeli na metalu drugog ili cijeli izvan njega.
        return StartOnMetal(_closed, other) || StartOnMetal(other._closed, this);
    }

    /// <summary>
    /// S1: najmanja TOČNA udaljenost granica ovog i drugog komada, zasićena na <paramref name="limit"/> — iznad
    /// granice vraća točno <paramref name="limit"/> (stvarna udaljenost tamo nije potrebna, a zasićenje drži upit
    /// jeftinim: okviri i segmenti dalji od trenutnog minimuma se preskaču).
    ///
    /// <para><b>Preduvjet:</b> komadi se NE dodiruju (<see cref="Overlaps"/> = false); za par u koliziji rezultat nije
    /// definiran. Komad bez zatvorenih obrisa mjeri se gabaritom (konzervativno).</para>
    /// </summary>
    public double MinimumDistance(PlacedMetal other, double limit)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (double.IsNaN(limit) || limit <= 0.0)
        {
            return 0.0;
        }

        var najbolja = Math.Min(limit, SegmentDistance.Razmak(Bounds, other.Bounds));
        if (najbolja >= limit || _closed.Count == 0 || other._closed.Count == 0)
        {
            return najbolja;
        }

        najbolja = limit;
        var petlja = _segmenata <= other._segmenata ? this : other;
        var drugi = ReferenceEquals(petlja, this) ? other : this;
        var kandidati = new List<ISegment>();
        var ids = new List<int>();
        foreach (var contour in petlja._closed)
        {
            foreach (var segment in contour.Polyline)
            {
                if (SegmentDistance.Razmak(segment.Bounds, drugi.Bounds) >= najbolja)
                {
                    continue;
                }

                kandidati.Clear();
                drugi.Kandidati(segment.Bounds.Inflate(najbolja), kandidati, ids);
                foreach (var kandidat in kandidati)
                {
                    if (SegmentDistance.Razmak(segment.Bounds, kandidat.Bounds) >= najbolja)
                    {
                        continue;
                    }

                    var d = SegmentDistance.Between(segment, kandidat);
                    if (d < najbolja)
                    {
                        najbolja = d;
                    }
                }
            }
        }

        return najbolja;
    }

    /// <summary>
    /// REFERENCA za test pariteta: isti <see cref="Overlaps"/> sa starim presjekom granica (svaki segment s svakim).
    /// Nije produkcijski put.
    /// </summary>
    internal bool OverlapsReferentno(PlacedMetal other)
    {
        ArgumentNullException.ThrowIfNull(other);

        if (!Bounds.Intersects(other.Bounds, Tolerance.Geometric))
        {
            return false;
        }

        if (_closed.Count == 0 || other._closed.Count == 0)
        {
            return true;
        }

        if (BoundariesTouch(_closed, other.Bounds, other._closed))
        {
            return true;
        }

        return StartOnMetal(_closed, other) || StartOnMetal(other._closed, this);
    }

    /// <summary>
    /// Kandidati (SVJETSKI segmenti ovog komada) čiji okvir može sjeći <paramref name="svjetskiUpit"/>. Samo prefiltar:
    /// pozivatelj nad svakim kandidatom ponavlja točan test na svjetskoj geometriji.
    ///
    /// <para>S lokalnim indeksom upit se pomiče u lokalne koordinate (−pomak) i širi za <see cref="Tolerance.Geometric"/>.
    /// Lokalni okvir segmenta + pomak jednak je svjetskom okviru bit-za-bit za dužine (iste operacije, <c>x + 0</c> pa
    /// <c>+ t</c>), a za lukove (rekonstruirani iz transformiranih točaka) razlikuje se tek zaokruživanjem (~1e-10 mm);
    /// dodatna margina od 1e-6 mm to nadvisuje, pa je rezultat NADSKUP onoga što bi dao svjetski indeks.</para>
    /// </summary>
    private void Kandidati(Aabb svjetskiUpit, List<ISegment> rezultat, List<int> ids)
    {
        if (_lokalni is null)
        {
            Indeks().Query(svjetskiUpit, rezultat);
            return;
        }

        const double margina = Tolerance.Geometric;
        var lokalniUpit = new Aabb(
            svjetskiUpit.MinX - _pomakX - margina,
            svjetskiUpit.MinY - _pomakY - margina,
            svjetskiUpit.MaxX - _pomakX + margina,
            svjetskiUpit.MaxY - _pomakY + margina);

        ids.Clear();
        _lokalni.Tree.Query(lokalniUpit, ids);
        var ravni = _ravni ??= _closed.SelectMany(c => c.Polyline).ToArray();
        foreach (var id in ids)
        {
            rezultat.Add(ravni[id]);
        }
    }

    /// <summary>Indeks segmenata zatvorenih obrisa — gradi se tek kad ga presjek granica zatraži.</summary>
    private AabbTree<ISegment> Indeks()
    {
        if (_indeks is null)
        {
            var stavke = new List<(Aabb Box, ISegment Item)>(_segmenata);
            foreach (var contour in _closed)
            {
                foreach (var segment in contour.Polyline)
                {
                    stavke.Add((segment.Bounds, segment));
                }
            }

            var indeks = new AabbTree<ISegment>();
            indeks.Build(stavke);
            _indeks = indeks;
        }

        return _indeks;
    }

    /// <summary>
    /// Postoji li par (segment od <paramref name="a"/>, segment od <paramref name="b"/>) koji prolazi ISTI test kao u
    /// <see cref="BoundariesTouch"/>. Petlja po komadu s manje segmenata, kandidati iz indeksa drugog; upit je proširen
    /// za DVOSTRUKU toleranciju (nadskup — zaokruživanje ne smije izgubiti kandidata), a test je točno stari.
    /// </summary>
    private static bool BoundariesTouchIndexed(PlacedMetal a, PlacedMetal b)
    {
        Span<Point2> points = stackalloc Point2[2];
        var kandidati = new List<ISegment>();
        var upitOdA = a._segmenata <= b._segmenata;
        var petlja = upitOdA ? a : b;
        var drugi = upitOdA ? b : a;
        var ids = new List<int>();

        foreach (var contour in petlja._closed)
        {
            foreach (var segment in contour.Polyline)
            {
                // Isti prefiltar kao stari (segment prema gabaritu drugog komada) — samo s druge strane para.
                if (!segment.Bounds.Intersects(drugi.Bounds, Tolerance.Geometric))
                {
                    continue;
                }

                kandidati.Clear();
                drugi.Kandidati(segment.Bounds.Inflate(2.0 * Tolerance.Geometric), kandidati, ids);
                foreach (var kandidat in kandidati)
                {
                    // Uloge kao u staroj petlji: prvi argument je segment od `a`, drugi od `b`.
                    var segmentA = upitOdA ? segment : kandidat;
                    var segmentB = upitOdA ? kandidat : segment;
                    if (segmentA.Bounds.Intersects(segmentB.Bounds, Tolerance.Geometric)
                        && SegmentIntersection.Intersect(segmentA, segmentB, points) > 0)
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static bool BoundariesTouch(List<Contour> a, Aabb boundsB, List<Contour> b)
    {
        Span<Point2> points = stackalloc Point2[2];
        foreach (var contourA in a)
        {
            foreach (var segmentA in contourA.Polyline)
            {
                if (!segmentA.Bounds.Intersects(boundsB, Tolerance.Geometric))
                {
                    continue;
                }

                foreach (var contourB in b)
                {
                    foreach (var segmentB in contourB.Polyline)
                    {
                        if (segmentA.Bounds.Intersects(segmentB.Bounds, Tolerance.Geometric)
                            && SegmentIntersection.Intersect(segmentA, segmentB, points) > 0)
                        {
                            return true;
                        }
                    }
                }
            }
        }

        return false;
    }

    /// <summary>Leži li početna točka prvog vanjskog obrisa (<paramref name="closed"/>) na metalu komada <paramref name="other"/>.</summary>
    private static bool StartOnMetal(List<Contour> closed, PlacedMetal other)
    {
        var outer = closed.Find(c => c.Kind == ContourKind.Outer);
        if (outer is null || outer.Polyline.Count == 0)
        {
            return false;
        }

        var point = outer.Polyline[0].StartPoint;
        if (!other.Bounds.Contains(point))
        {
            return false;
        }

        var inside = false;
        foreach (var contour in other._closed)
        {
            if (PointInPolygon.Contains(contour.Polyline, point))
            {
                inside = !inside;   // EVEN-ODD: rupa je slobodan prostor
            }
        }

        return inside;
    }
}
