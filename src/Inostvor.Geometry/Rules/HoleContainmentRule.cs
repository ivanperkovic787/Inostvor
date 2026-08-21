using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Validation;
using Inostvor.Kernel;
using Inostvor.Kernel.Intersections;
using Inostvor.Kernel.Primitives;
using Inostvor.Kernel.Spatial;
using Inostvor.Sdk.Validation;

namespace Inostvor.Geometry.Rules;

/// <summary>
/// ADR-018: geometrijski backstop za sve oblike (i DXF). Svaka rupa (Hole) mora biti U CIJELOSTI
/// unutar vanjske konture i NE smije sjeći NITI DODIRIVATI njezin rub — inače rez nije izvediv
/// (rupa se spaja s vanjskim prostorom ili nema stijenke). Radi na GENERIRANOJ geometriji, pa
/// hvata slučajeve koje per-shape Validate() propusti (npr. rupa u zaobljenom kutu).
/// </summary>
internal sealed class HoleContainmentRule : IValidationRule
{
    private const double PolygonTessellationTolerance = 0.01;

    public string Code => "HOLE_OUTSIDE_OUTER";

    public IEnumerable<ValidationIssue> Evaluate(ValidationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var closed = context.Contours.Where(c => c.IsClosed && c.Kind != ContourKind.Open).ToList();

        // 1) Nijedan PAR zatvorenih kontura ne smije se sjeći ni dodirivati. Presjeci se traže preko
        // JEDNOG prostornog indeksa (AabbTree) umjesto O(N²·m²) para-po-para — bez indeksa velika
        // vanjska kontura (tesselirani DXF obris od tisuća segmenata) čini validaciju minutama.
        foreach (var (a, b, point) in FindCrossingPairs(closed))
        {
            yield return new ValidationIssue(
                ValidationSeverity.Error,
                Code,
                FormattableString.Invariant(
                    $"Konture #{closed[a].Id} i #{closed[b].Id} se sijeku ili dodiruju na ({point.X:0.###}, {point.Y:0.###}) — rupa/oblik prelazi rub."),
                closed[a].Id,
                point);
        }

        // 2) Svaka rupa mora biti UNUTAR vanjskog materijala (ne cijela izvan).
        var outers = closed.Where(c => c.Kind == ContourKind.Outer).ToList();
        foreach (var hole in closed.Where(c => c.Kind == ContourKind.Hole))
        {
            if (!IsInsideAnyOuter(hole, outers))
            {
                yield return new ValidationIssue(
                    ValidationSeverity.Error,
                    Code,
                    FormattableString.Invariant(
                        $"Rupa (kontura #{hole.Id}) nije unutar vanjske konture (izvan materijala)."),
                    hole.Id,
                    hole.Polyline[0].StartPoint);
            }
        }
    }

    /// <summary>Segment jedne konture u prostornom indeksu (indeks konture + segment).</summary>
    private readonly record struct SegRef(int ContourIndex, ISegment Segment);

    /// <summary>
    /// Prvi presjek/dodir po PARU zatvorenih kontura, preko prostornog indeksa segmenata (AabbTree).
    /// Determinizam: fiksni redoslijed (a &lt; b; iteracija po indeksu konture pa segmenta), rezultat
    /// sortiran po (a, b). Behavior-preserving prema staroj O(N²·m²) petlji — isti skup parova.
    /// </summary>
    private static List<(int A, int B, Point2 Point)> FindCrossingPairs(List<Contour> closed)
    {
        var index = new AabbTree<SegRef>();
        var items = new List<(Aabb Box, SegRef Item)>();
        for (var ci = 0; ci < closed.Count; ci++)
        {
            var poly = closed[ci].Polyline;
            for (var si = 0; si < poly.Count; si++)
            {
                items.Add((poly[si].Bounds, new SegRef(ci, poly[si])));
            }
        }

        index.Build(items);

        // Prvi presjek po (a, b) paru; par se pokriva samo s NIŽE strane (a < b), pa nema duplikata.
        var hits = new Dictionary<(int A, int B), Point2>();
        var candidates = new List<SegRef>();
        Span<Point2> buffer = stackalloc Point2[2];
        for (var ci = 0; ci < closed.Count; ci++)
        {
            var poly = closed[ci].Polyline;
            for (var si = 0; si < poly.Count; si++)
            {
                var seg = poly[si];
                candidates.Clear();
                index.Query(seg.Bounds, candidates);
                foreach (var cand in candidates)
                {
                    if (cand.ContourIndex <= ci)
                    {
                        continue; // ista/niža kontura — par se pokriva s niže strane
                    }

                    var key = (ci, cand.ContourIndex);
                    if (hits.ContainsKey(key)
                        || !seg.Bounds.Intersects(cand.Segment.Bounds, Tolerance.Geometric))
                    {
                        continue;
                    }

                    if (SegmentIntersection.Intersect(seg, cand.Segment, buffer) > 0)
                    {
                        hits[key] = buffer[0];
                    }
                }
            }
        }

        var result = new List<(int A, int B, Point2 Point)>(hits.Count);
        foreach (var kv in hits.OrderBy(k => k.Key.A).ThenBy(k => k.Key.B))
        {
            result.Add((kv.Key.A, kv.Key.B, kv.Value));
        }

        return result;
    }

    private static bool IsInsideAnyOuter(Contour hole, List<Contour> outers)
    {
        var point = hole.Polyline[0].StartPoint; // rupa ne siječe rub (korak 1), pa je bilo koja točka reprezentativna
        foreach (var outer in outers)
        {
            // AABB predfiltar: točka izvan gabarita → sigurno izvan poligona, preskoči tesselaciju/PIP.
            if (!outer.Polyline.Bounds.Contains(point))
            {
                continue;
            }

            if (MathUtil.PointInPolygon(Tessellate(outer.Polyline), point))
            {
                return true;
            }
        }

        return false;
    }

    private static List<Point2> Tessellate(Polyline2 polyline)
    {
        var points = new List<Point2>();
        for (var i = 0; i < polyline.Count; i++)
        {
            if (polyline[i] is ArcSeg arc)
            {
                var arcPoints = Tessellation.TessellateArc(arc, PolygonTessellationTolerance);
                for (var k = 0; k < arcPoints.Count - 1; k++)
                {
                    points.Add(arcPoints[k]);
                }
            }
            else
            {
                points.Add(polyline[i].StartPoint);
            }
        }

        return points;
    }
}
