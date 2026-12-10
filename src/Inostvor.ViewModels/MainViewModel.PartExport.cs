using Inostvor.Cad;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels;

/// <summary>JOB → izvoz odabranih pozicija u DXF/DWG (po jedna datoteka po poziciji).</summary>
public sealed partial class MainViewModel
{
    /// <summary>Sloj na koji se upisuje geometrija izvezene pozicije.</summary>
    internal const string PartExportLayer = "0";

    /// <summary>Ima li što izvesti: odabrana pozicija (ili aktivna kad nema selekcije).</summary>
    public bool CanExportSelectedParts => SelectedPartsForExport().Count > 0;

    /// <summary>
    /// Odabrane pozicije kao CAD dokumenti spremni za <see cref="ICadDocumentSaver"/> (vjerna geometrija iz obrade pozicije: linije i lukovi,
    /// sve konture). Selekcija iz stabla/galerije; bez selekcije aktivna pozicija. Bez selekcije i bez aktivne pozicije: prazno.
    /// </summary>
    public IReadOnlyList<(string Name, CadDocument Document)> BuildSelectedPartDrawings()
    {
        var result = new List<(string Name, CadDocument Document)>();
        foreach (var selected in SelectedPartsForExport())
        {
            var part = _job.Parts.FirstOrDefault(p => p.Part.Id == selected.Id)?.Part ?? selected;
            var processed = _partProcessor.Process(part, _job.DxfSources);
            result.Add((part.Name, ContoursToDocument(processed.Contours)));
        }

        return result;
    }

    private List<Part> SelectedPartsForExport()
    {
        var parts = _selection.SelectedItems.OfType<Part>().ToList();
        if (parts.Count == 0 && _selection.Current is Part current)
        {
            parts.Add(current);
        }

        return parts;
    }

    /// <summary>
    /// Konture pozicije u novi CAD dokument, u obliku koji čitaju i drugi programi za nesting (npr. Deepnest):
    /// <list type="bullet">
    /// <item>puna kružnica (jedan luk od 360°) → CIRCLE — prije je bila ARC s istim početnim i završnim kutom, koji drugi
    /// programi čitaju kao luk duljine 0 (nalaz: Deepnest se na takvoj datoteci zablokira);</item>
    /// <item>zatvorena kontura → JEDNA zatvorena LWPOLYLINE s izbočenjima (bulge) za lukove — nema spajanja linija po toleranciji;</item>
    /// <item>otvorena kontura → linije i lukovi (luk: CCW od početnog do završnog kuta; CW se zamijeni, ista krivulja).</item>
    /// </list>
    /// </summary>
    internal static CadDocument ContoursToDocument(IReadOnlyList<Contour> contours)
    {
        ArgumentNullException.ThrowIfNull(contours);

        var document = new CadDocument();
        AddContours(document, contours, PartExportLayer);
        return document;
    }

    /// <summary>Isti zapis kontura kao <see cref="ContoursToDocument"/>, ali u postojeći dokument i na zadani sloj (DXF lima i ostatka).</summary>
    internal static void AddContours(CadDocument document, IReadOnlyList<Contour> contours, string layer)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(contours);
        ArgumentNullException.ThrowIfNull(layer);

        foreach (var contour in contours)
        {
            var polyline = contour.Polyline;
            if (polyline.Count == 0)
            {
                continue;
            }

            if (polyline.Count == 1 && polyline[0] is ArcSeg { IsFullCircle: true } circle)
            {
                document.Add(new CadCircle(0, layer, new CadPoint(circle.Center.X, circle.Center.Y), circle.Radius));
                continue;
            }

            if (polyline.IsClosed && polyline.Count >= 2)
            {
                var vertices = new List<CadVertex>(polyline.Count);
                for (var i = 0; i < polyline.Count; i++)
                {
                    var segment = polyline[i];
                    var bulge = segment is ArcSeg arc ? Math.Tan(arc.SweepAngle / 4.0) : 0.0;
                    vertices.Add(new CadVertex(segment.StartPoint.X, segment.StartPoint.Y, bulge));
                }

                document.Add(new CadPolyline(0, layer, vertices, Closed: true));
                continue;
            }

            for (var i = 0; i < polyline.Count; i++)
            {
                AddSegment(document, polyline[i], layer);
            }
        }
    }

    /// <summary>Jedan segment (linija ili luk) kao CAD entitet: luk je uvijek CCW od početnog do završnog kuta (CW se zamijeni, ista krivulja).</summary>
    internal static void AddSegment(CadDocument document, ISegment segment, string layer)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(segment);
        ArgumentNullException.ThrowIfNull(layer);

        switch (segment)
        {
            case ArcSeg arc:
                var start = MathUtil.RadToDeg(arc.StartAngle);
                var end = MathUtil.RadToDeg(arc.EndAngle);
                var center = new CadPoint(arc.Center.X, arc.Center.Y);
                document.Add(arc.IsCcw
                    ? new CadArc(0, layer, center, arc.Radius, start, end)
                    : new CadArc(0, layer, center, arc.Radius, end, start));
                break;
            default:
                document.Add(new CadLine(
                    0,
                    layer,
                    new CadPoint(segment.StartPoint.X, segment.StartPoint.Y),
                    new CadPoint(segment.EndPoint.X, segment.EndPoint.Y)));
                break;
        }
    }
}
