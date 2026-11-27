using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels;

/// <summary>
/// Blok istih pravokutnih komada prije NFP-a: komadi čiji je vanjski obris (gotovo) pravokutnik i kojih ima barem
/// <see cref="MinPieces"/> slažu se u uredne redove i stupce uz donji rub lima, s razmakom lima. NFP zatim slaže ostale
/// komade oko blokova (blokovi su mu fiksni komadi). Razlog: NFP slaže komad po komad na trenutno najbolje mjesto, pa iste
/// pravokutnike rasipa među ostale i ostavlja neiskorišten prostor (nalaz s probe).
/// </summary>
internal static class RectangularBlocks
{
    /// <summary>Najmanji broj istih komada za blok — ispod toga NFP ionako dobro složi.</summary>
    public const int MinPieces = 4;

    /// <summary>Koliko vanjski obris mora ispuniti svoj okvir da se smatra pravokutnikom (male skošene ili zaobljene kutove dopušta).</summary>
    private const double MinFill = 0.95;

    public static List<Placement> Build(
        Guid sheetId,
        Aabb usable,
        double spacing,
        IReadOnlyList<RemainingPart> requested,
        IReadOnlyDictionary<Guid, IReadOnlyList<Contour>> contours,
        IReadOnlyDictionary<(Guid PartId, double Kut), Aabb> bounds,
        IReadOnlyList<double> rotations)
    {
        var result = new List<Placement>();
        var cursorY = usable.MinY;

        // Veći komadi prvi (niži redovi), pa su blokovi stabilni i determinirani.
        var candidates = requested
            .Where(r => r.Quantity >= MinPieces && contours.TryGetValue(r.PartId, out var c) && IsRectangular(c))
            .OrderByDescending(r => bounds.TryGetValue((r.PartId, rotations[0]), out var b) ? b.Width * b.Height : 0.0)
            .ThenBy(r => r.PartId)
            .ToList();

        foreach (var r in candidates)
        {
            (double Kut, int Cols, int Rows, int Count, Aabb Box)? best = null;
            var freeHeight = usable.MaxY - cursorY;
            foreach (var kut in rotations.Where(k => k is 0.0 or 90.0 or 180.0 or 270.0))
            {
                if (!bounds.TryGetValue((r.PartId, kut), out var box) || box.Width <= 0 || box.Height <= 0)
                {
                    continue;
                }

                var cols = (int)Math.Floor((usable.Width + spacing) / (box.Width + spacing) + 1e-9);
                var maxRows = (int)Math.Floor((freeHeight + spacing) / (box.Height + spacing) + 1e-9);
                if (cols < 1 || maxRows < 1)
                {
                    continue;
                }

                var count = Math.Min(r.Quantity, cols * maxRows);
                var rows = (int)Math.Ceiling(count / (double)cols);
                var height = rows * (box.Height + spacing);
                if (best is null || count > best.Value.Count
                    || (count == best.Value.Count && height < best.Value.Rows * (best.Value.Box.Height + spacing) - 1e-9))
                {
                    best = (kut, cols, rows, count, box);
                }
            }

            if (best is not { Count: >= MinPieces } b2)
            {
                continue;
            }

            for (var i = 0; i < b2.Count; i++)
            {
                var col = i % b2.Cols;
                var row = i / b2.Cols;
                var x = usable.MinX + col * (b2.Box.Width + spacing);
                var y = cursorY + row * (b2.Box.Height + spacing);
                var position = new Point2(x - b2.Box.MinX, y - b2.Box.MinY);
                result.Add(new Placement
                {
                    PartId = r.PartId,
                    SheetId = sheetId,
                    RotationDegrees = b2.Kut,
                    Position = position,
                    BoundingBox = new Aabb(x, y, x + b2.Box.Width, y + b2.Box.Height),
                });
            }

            cursorY += b2.Rows * (b2.Box.Height + spacing);
        }

        return result;
    }

    /// <summary>Vanjski obris ispunjava barem <see cref="MinFill"/> svog okvira.</summary>
    internal static bool IsRectangular(IReadOnlyList<Contour> contours)
    {
        var outer = contours
            .Where(c => c.Kind == ContourKind.Outer)
            .OrderByDescending(c => c.Polyline.Bounds.Width * c.Polyline.Bounds.Height)
            .FirstOrDefault();
        if (outer is null || contours.Count(c => c.Kind == ContourKind.Outer) != 1)
        {
            return false;
        }

        var box = outer.Polyline.Bounds;
        var boxArea = box.Width * box.Height;
        if (boxArea <= 0)
        {
            return false;
        }

        var points = new List<Point2>();
        foreach (var segment in outer.Polyline)
        {
            var steps = segment is LineSeg ? 1 : 16;
            for (var i = 0; i < steps; i++)
            {
                points.Add(segment.PointAt(i / (double)steps));
            }
        }

        var area = 0.0;
        for (var i = 0; i < points.Count; i++)
        {
            var a = points[i];
            var b = points[(i + 1) % points.Count];
            area += (a.X * b.Y) - (b.X * a.Y);
        }

        return Math.Abs(area) / 2.0 / boxArea >= MinFill;
    }
}
