using Inostvor.Core.Model.Project;
using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Services;

/// <summary>
/// ADR-032: tvornica LAYOUTA za Single Part — degenerirani nesting `{1 lim, 1 placement, 1 part}`. Ostatak
/// pipelinea (Compose → Post) ne zna je li layout nastao ovdje ili budućim NestingLayoutFactory-jem.
///
/// Odluka A: <see cref="SheetStock"/> nije obavezan. Bez njega se koristi VIRTUALNI radni okvir = rotirani
/// bbox + 2×margina (<see cref="NestedSheet.SheetStockId"/> = <see cref="Guid.Empty"/>) — to NIJE zaliha i ne
/// sprema se kao <see cref="SheetStock"/>.
/// </summary>
public static class SinglePartLayoutFactory
{
    public static NestingLayout Create(
        Guid partId, Aabb partBounds, double rotationDegrees, double marginMm, SheetStock? sheet)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(marginMm);

        // Rotacija bbox-a oko ishodišta (ista konvencija kao ToolpathTransformService: R(θ)·p).
        var rotated = RotateBounds(partBounds, rotationDegrees);
        var w = rotated.Width;
        var h = rotated.Height;

        Guid stockId;
        double sheetW, sheetH;
        if (sheet is not null)
        {
            stockId = sheet.Id;
            sheetW = sheet.Width;
            sheetH = sheet.Height;
        }
        else
        {
            stockId = Guid.Empty; // virtualni radni okvir (nije zaliha)
            sheetW = w + (2.0 * marginMm);
            sheetH = h + (2.0 * marginMm);
        }

        // Placement: dio u kut lima na (margina, margina). Translacija poništava rotirani min.
        var position = new Point2(marginMm - rotated.MinX, marginMm - rotated.MinY);
        var placedBox = new Aabb(marginMm, marginMm, marginMm + w, marginMm + h);
        var fits = placedBox.MaxX <= sheetW + Tolerance.Geometric && placedBox.MaxY <= sheetH + Tolerance.Geometric;

        var sheetId = Guid.NewGuid();
        var placement = new Placement
        {
            PartId = partId,
            SheetId = sheetId,
            Position = position,
            RotationDegrees = rotationDegrees,
            BoundingBox = placedBox,
            Status = fits ? PlacementStatus.Placed : PlacementStatus.Unplaced,
        };

        var utilization = sheetW > 0.0 && sheetH > 0.0 ? Math.Min((w * h) / (sheetW * sheetH), 1.0) : 0.0;
        var nested = new NestedSheet
        {
            Id = sheetId,
            SheetStockId = stockId,
            Width = sheetW,
            Height = sheetH,
            Placements = [placement],
            Utilization = utilization,
        };

        return new NestingLayout
        {
            Sheets = [nested],
            Unplaced = fits ? [] : [new UnplacedPart { PartId = partId, Quantity = 1 }],
        };
    }

    /// <summary>Je li Single Part stao na lim (G4): jedan placement statusa <see cref="PlacementStatus.Placed"/>.</summary>
    public static bool FitsOnSheet(NestingLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        return layout.Sheets.Count == 1
            && layout.Sheets[0].Placements.Count == 1
            && layout.Sheets[0].Placements[0].Status == PlacementStatus.Placed;
    }

    private static Aabb RotateBounds(Aabb b, double degrees)
    {
        var theta = degrees * Math.PI / 180.0;
        var cos = Math.Cos(theta);
        var sin = Math.Sin(theta);
        Point2 R(double x, double y) => new((x * cos) - (y * sin), (x * sin) + (y * cos));
        return Aabb.FromPoints([R(b.MinX, b.MinY), R(b.MaxX, b.MinY), R(b.MaxX, b.MaxY), R(b.MinX, b.MaxY)]);
    }
}
