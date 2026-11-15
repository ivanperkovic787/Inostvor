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

    /// <summary>Konture (linije/lukovi) u novi CAD dokument. Luk: CCW od početnog do završnog kuta (CW se zamijeni, ista krivulja).</summary>
    internal static CadDocument ContoursToDocument(IReadOnlyList<Contour> contours)
    {
        ArgumentNullException.ThrowIfNull(contours);

        var document = new CadDocument();
        foreach (var contour in contours)
        {
            var polyline = contour.Polyline;
            for (var i = 0; i < polyline.Count; i++)
            {
                switch (polyline[i])
                {
                    case ArcSeg arc:
                        var start = MathUtil.RadToDeg(arc.StartAngle);
                        var end = MathUtil.RadToDeg(arc.EndAngle);
                        var center = new CadPoint(arc.Center.X, arc.Center.Y);
                        document.Add(arc.IsCcw
                            ? new CadArc(0, PartExportLayer, center, arc.Radius, start, end)
                            : new CadArc(0, PartExportLayer, center, arc.Radius, end, start));
                        break;
                    default:
                        var segment = polyline[i];
                        document.Add(new CadLine(
                            0,
                            PartExportLayer,
                            new CadPoint(segment.StartPoint.X, segment.StartPoint.Y),
                            new CadPoint(segment.EndPoint.X, segment.EndPoint.Y)));
                        break;
                }
            }
        }

        return document;
    }
}
