using Inostvor.Cad;
using Inostvor.Core.Model.Import;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>Pretvara geometriju oblika iz kataloga (ImportedEntity) u CAD objekte: linije, krugovi i lukovi (čista geometrija).</summary>
internal static class CadTemplateConvert
{
    public static List<CadEntity> ToCad(IReadOnlyList<ImportedEntity> entities, string layer)
    {
        ArgumentNullException.ThrowIfNull(entities);
        var result = new List<CadEntity>();
        foreach (var entity in entities)
        {
            foreach (var segment in entity.Segments)
            {
                switch (segment)
                {
                    case LineSeg line:
                        result.Add(new CadLine(0, layer, new CadPoint(line.StartPoint.X, line.StartPoint.Y), new CadPoint(line.EndPoint.X, line.EndPoint.Y)));
                        break;
                    case ArcSeg full when full.IsFullCircle:
                        result.Add(new CadCircle(0, layer, new CadPoint(full.Center.X, full.Center.Y), full.Radius));
                        break;
                    case ArcSeg arc:
                    {
                        var a0 = arc.StartAngle;
                        var a1 = arc.StartAngle + arc.SweepAngle;
                        var (from, to) = arc.SweepAngle > 0.0 ? (a0, a1) : (a1, a0);
                        result.Add(new CadArc(0, layer, new CadPoint(arc.Center.X, arc.Center.Y), arc.Radius, Wrap(from * 180.0 / Math.PI), Wrap(to * 180.0 / Math.PI)));
                        break;
                    }
                }
            }
        }

        return result;
    }

    private static double Wrap(double degrees)
    {
        var d = degrees % 360.0;
        return d < 0.0 ? d + 360.0 : d;
    }
}

/// <summary>
/// TEMPLATE: oblik iz kataloga (već izračunat s odabranim parametrima) postavlja se u crtež jednim klikom; točka klika je donji
/// lijevi kut omotnice oblika. Rezultat su obični CAD objekti (linije, lukovi, krugovi) na tekućem sloju, jedan korak Undo.
/// </summary>
internal sealed class CadTemplateTool(IReadOnlyList<CadEntity> shape, string title) : CadTool
{
    public override string Name => "TEMPLATE";

    public override string Prompt => "TEMPLATE " + title + " Odredite točku umetanja (donji lijevi kut):";

    public override CadToolWants Wants => CadToolWants.Point;

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        var placed = Place(point);
        if (placed.Count == 0)
        {
            return new CadToolOutcome(null, "  TEMPLATE: oblik nema geometrije.", End: true);
        }

        return new CadToolOutcome(new CadToolEdit([], placed, [], "TEMPLATE " + title), "  Umetnut oblik: " + title, End: true);
    }

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
        => shape.Count > MaxPreviewEntities ? [] : Place(cursor);

    private List<CadEntity> Place(Point2 at)
    {
        var placed = new List<CadEntity>(shape.Count);
        foreach (var entity in shape)
        {
            if (CadTransforms.Move(entity, at.X, at.Y) is { } moved)
            {
                placed.Add(moved);
            }
        }

        return placed;
    }
}

public sealed partial class CadViewerViewModel
{
    /// <summary>Pokreće TEMPLATE: oblik iz kataloga postavlja se klikom u crtež kao čista geometrija na tekućem sloju.</summary>
    public bool StartTemplate(IReadOnlyList<ImportedEntity> entities, string title)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(title);
        var layer = _activeLayerName ?? CadDocument.DefaultLayerName;
        return StartDialogTool("TEMPLATE", new CadTemplateTool(CadTemplateConvert.ToCad(entities, layer), title));
    }
}
