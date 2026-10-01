using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Kernel;
using Inostvor.Kernel.Intersections;
using Inostvor.Kernel.Primitives;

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
/// </summary>
public sealed class PlacedMetal
{
    private readonly List<Contour> _closed;

    private PlacedMetal(List<Contour> closed, Aabb bounds)
    {
        _closed = closed;
        Bounds = bounds;
    }

    /// <summary>Stvarni gabarit komada na limu (svi segmenti, kao <see cref="PlacementOrientation.Bounds"/>).</summary>
    public Aabb Bounds { get; }

    /// <summary>
    /// Metal komada na limu. Kad dio nema nijedan segment, gabarit je zatečeni <c>Placement.BoundingBox</c>.
    /// </summary>
    public static PlacedMetal From(Placement placement, IReadOnlyList<Contour> contours)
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

        return new PlacedMetal(closed, PlacementOrientation.Bounds(placement, contours) ?? placement.BoundingBox);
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

        // 2. Presjek granica (dodir uključen).
        if (BoundariesTouch(_closed, other.Bounds, other._closed))
        {
            return true;
        }

        // 3. Sadržavanje: granice se ne sijeku, pa je svaki komad ili cijeli na metalu drugog ili cijeli izvan njega.
        return StartOnMetal(_closed, other) || StartOnMetal(other._closed, this);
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
