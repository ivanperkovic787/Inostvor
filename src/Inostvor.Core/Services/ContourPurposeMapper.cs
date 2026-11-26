using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Services;

/// <summary>
/// Namjena konture za CAM: „Zadrži lim" (<see cref="Model.Project.Part.KeepSheetContourIds"/>). Označena vanjska kontura je
/// RUB LIMA (npr. ploča gotove perforacije) — sama se NE reže. Sve njezine unutarnje konture (rupe, perforacije, otoci,
/// otvorene crte) ostaju kandidati za rezanje i režu se po svojoj klasifikaciji: rupa dobiva kerf s materijalne strane i
/// ulaz u otpad (unutar rupe), kao i inače. Ništa se ne proglašava otpadom automatski.
/// Označena kontura BEZ unutarnjih kontura (samostalna perforacija) je OTVOR u limu: reže se kao rupa (obilazak se okreće,
/// kerf s materijalne strane, lead u slug).
///
/// Geometrija i klasifikacija dijela se NE mijenjaju (<c>PartResult.Contours</c> ostaje izvorna); mapira se samo ulaz CAM-a.
///
/// „Rez po liniji" (<see cref="Model.Project.Part.CutOnLineContourIds"/>) samo označava konturu zastavicom
/// <see cref="Contour.CutOnLine"/> (kerf 0, nominalna geometrija).
/// </summary>
internal static class ContourPurposeMapper
{
    private const double ContainmentTolerance = 0.01;

    /// <param name="cuttable">Konture koje bi se inače rezale (već bez „NE REZATI" i grešaka).</param>
    /// <param name="keepSheetIds">Id-ovi vanjskih kontura označenih „Zadrži lim".</param>
    /// <param name="onLineIds">Id-ovi kontura označenih „Rez po liniji".</param>
    /// <param name="leadSide">Strana lead-in/out za sve zatvorene konture (neovisna o namjeni i o strani kerfa).</param>
    /// <param name="ignoredIds">Označeni Id-ovi koji nisu primjenjivi (ne postoje u rezu ili nisu zatvorena vanjska kontura).</param>
    /// <param name="innerKept">Po konturi „Zadrži lim": koliko unutarnjih kontura ostaje u rezu.</param>
    /// <param name="ignoredOnLineIds">Id-ovi „Rez po liniji" koji nisu u rezu.</param>
    public static List<Contour> Apply(
        IReadOnlyList<Contour> cuttable,
        IReadOnlyList<ContourId> keepSheetIds,
        IReadOnlyList<ContourId> onLineIds,
        LeadSide leadSide,
        out List<int> ignoredIds,
        out Dictionary<int, int> innerKept,
        out List<int> ignoredOnLineIds)
    {
        ArgumentNullException.ThrowIfNull(cuttable);
        ArgumentNullException.ThrowIfNull(keepSheetIds);
        ArgumentNullException.ThrowIfNull(onLineIds);

        ignoredIds = [];
        ignoredOnLineIds = [];
        innerKept = [];
        if (keepSheetIds.Count == 0 && onLineIds.Count == 0 && leadSide == LeadSide.Auto)
        {
            return [.. cuttable];
        }

        var byId = cuttable.ToDictionary(c => c.Id);
        var skipped = new HashSet<int>();
        var flipped = new HashSet<int>();

        foreach (var id in keepSheetIds.Select(i => i.Value).Distinct().OrderBy(v => v))
        {
            if (!byId.TryGetValue(id, out var owner) || owner.Kind != ContourKind.Outer)
            {
                ignoredIds.Add(id);
                continue;
            }

            var polygon = Tessellate(owner);
            var ownerArea = Math.Abs(MathUtil.SignedArea(polygon));
            var inner = 0;

            foreach (var other in cuttable)
            {
                if (other.Id == owner.Id || !owner.Bounds.Contains(other.Bounds))
                {
                    continue;
                }

                if (other.Kind != ContourKind.Open
                    && Math.Abs(MathUtil.SignedArea(Tessellate(other))) >= ownerArea)
                {
                    continue; // roditelj/jednako velika kontura nije unutar
                }

                if (MathUtil.PointInPolygon(polygon, other.Polyline[0].PointAt(0.5)))
                {
                    inner++;
                }
            }

            // Ploča s unutarnjim konturama: rub lima se preskače, unutarnje se režu. Kontura BEZ unutarnjih (npr. samostalna
            // perforacija) je otvor u limu: reže se kao rupa — kerf s materijalne strane, ulaz u slug.
            if (inner > 0)
            {
                skipped.Add(owner.Id);
            }
            else
            {
                flipped.Add(owner.Id);
            }

            innerKept[owner.Id] = inner;
        }

        // „Rez po liniji": kontura mora postojati u rezu; „Zadrži lim" ima prednost ako je (nedosljedno) u obje liste.
        // Otvorena kontura se ionako reže po središnjici — oznaka je bezopasna (bez promjene, bez upozorenja).
        var onLine = new HashSet<int>();
        foreach (var id in onLineIds.Select(i => i.Value).Distinct().OrderBy(v => v))
        {
            if (!byId.ContainsKey(id))
            {
                ignoredOnLineIds.Add(id);
            }
            else if (!skipped.Contains(id) && !flipped.Contains(id))
            {
                onLine.Add(id);
            }
        }

        var result = new List<Contour>(cuttable.Count);
        foreach (var contour in cuttable)
        {
            if (skipped.Contains(contour.Id))
            {
                continue; // rub lima: ne reže se
            }

            if (flipped.Contains(contour.Id))
            {
                // Hole konvencija: CW. Okretanje je obvezno — kerf-offset pretpostavlja Hole = CW.
                var opening = contour.Reversed().WithKind(ContourKind.Hole);
                result.Add(leadSide != LeadSide.Auto ? opening.WithLeadSide(leadSide) : opening);
                continue;
            }

            var mapped = onLine.Contains(contour.Id) && contour.Kind != ContourKind.Open ? contour.WithCutOnLine(true) : contour;
            if (leadSide != LeadSide.Auto && mapped.Kind != ContourKind.Open)
            {
                mapped = mapped.WithLeadSide(leadSide); // samo strana leada; kerf i klasifikacija ostaju
            }

            result.Add(mapped);
        }

        return result;
    }

    private static List<Point2> Tessellate(Contour contour)
    {
        var points = new List<Point2>();
        var polyline = contour.Polyline;
        for (var i = 0; i < polyline.Count; i++)
        {
            if (polyline[i] is ArcSeg arc)
            {
                var arcPoints = Tessellation.TessellateArc(arc, ContainmentTolerance);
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
