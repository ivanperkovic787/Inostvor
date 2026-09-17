using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Services;

/// <summary>
/// Rektangularni "shelf" bin-packing (ADR-011, V1): dijelovi se slažu u redove (police) lijevo→
/// desno, novi red kad ponestane širine, novi lim kad ponestane visine. Rotacija 0°/90° (iz
/// profila) samo kao fit-fallback za preširoke dijelove. ČISTA GEOMETRIJA — otisci ulaze,
/// raspored izlazi; deterministički raspored (redoslijed sortiran po visini/širini/PartId).
/// V1 ograničenja (bez common-line/bridge/remnant, bez optimizacijske rotacije) su posljedica
/// OVE strategije, ne modela — druge strategije proširuju bez promjene jezgre.
/// </summary>
public sealed class ShelfNestingStrategy : INestingStrategy
{
    public string Id => "inostvor.nesting.shelf";

    public NestingLayout Nest(NestingInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var profile = input.Profile;
        var margin = Math.Max(0.0, profile.MarginFromEdge);
        var spacing = Math.Max(0.0, profile.SpacingBetweenParts);
        var allow90 = profile.AllowedRotations.Contains(90);

        var remaining = new Queue<Item>(Expand(input.Parts));
        var sheets = new List<NestedSheet>();

        foreach (var stock in input.Sheets)
        {
            // A1 (bilješka za N5): ovaj uvjet je DRUGA izvedba istog pravila koje sada živi u
            // `StockConsumption`. Namjerno se ne spaja sada — ova grana nije wire-ana, pa bi izmjena mijenjala
            // kod koji se ne izvršava i koji nijedan test ne bi uhvatio. Spajanje ide s N5, kad se strategija
            // stvarno uključi.
            var made = 0;
            while (remaining.Count > 0 && (stock.Quantity <= 0 || made < stock.Quantity))
            {
                var sheetId = Guid.NewGuid();
                var placements = PackSheet(remaining, stock, sheetId, margin, spacing, allow90, out var placedArea);
                if (placements.Count == 0)
                {
                    break; // nijedan preostali dio ne stane na ovaj lim → sljedeći stock
                }

                var area = stock.Width * stock.Height;

                // N2c, odluka A1: lim iz zalihe ne nosi kopiju dimenzija — one se uvijek razrješavaju kroz
                // `NestedSheetSize.Resolve` iz `SheetStock`. Površina iznad je lokalni izračun iskorištenja.
                sheets.Add(new NestedSheet
                {
                    Id = sheetId,
                    SheetStockId = stock.Id,
                    Placements = placements,
                    Utilization = area > 0 ? placedArea / area : 0.0,
                });
                made++;
            }
        }

        var unplaced = remaining
            .GroupBy(it => it.PartId)
            .Select(g => new UnplacedPart { PartId = g.Key, Quantity = g.Count() })
            .ToList();

        return new NestingLayout { Sheets = sheets, Unplaced = unplaced, NestingProfileId = profile.Id };
    }

    private static IEnumerable<Item> Expand(IReadOnlyList<NestingPart> parts)
        => parts
            .SelectMany(p => Enumerable.Repeat(new Item(p.PartId, p.Footprint.Width, p.Footprint.Height), Math.Max(0, p.Quantity)))
            .OrderByDescending(it => it.Height)
            .ThenByDescending(it => it.Width)
            .ThenBy(it => it.PartId);

    private static List<Placement> PackSheet(
        Queue<Item> remaining, SheetStock stock, Guid sheetId, double margin, double spacing, bool allow90, out double placedArea)
    {
        var placements = new List<Placement>();
        placedArea = 0.0;

        var usableW = stock.Width - (2.0 * margin);
        var usableH = stock.Height - (2.0 * margin);
        if (usableW <= 0.0 || usableH <= 0.0)
        {
            return placements;
        }

        double cursorX = 0.0, cursorY = 0.0, shelfH = 0.0;
        var deferred = new List<Item>();
        var toTry = remaining.Count;

        for (var i = 0; i < toTry; i++)
        {
            var item = remaining.Dequeue();
            var (w, h, rot) = Orient(item, usableW, allow90);

            if (w > usableW || h > usableH)
            {
                deferred.Add(item); // ne stane ni na prazan lim
                continue;
            }

            if (cursorX + w <= usableW && cursorY + h <= usableH)
            {
                Place(placements, sheetId, item, margin + cursorX, margin + cursorY, w, h, rot, ref placedArea);
                cursorX += w + spacing;
                shelfH = Math.Max(shelfH, h);
                continue;
            }

            var newY = shelfH > 0.0 ? cursorY + shelfH + spacing : cursorY;
            if (newY + h <= usableH)
            {
                cursorY = newY;
                cursorX = 0.0;
                shelfH = 0.0;
                Place(placements, sheetId, item, margin + cursorX, margin + cursorY, w, h, rot, ref placedArea);
                cursorX += w + spacing;
                shelfH = h;
                continue;
            }

            deferred.Add(item); // lim pun — na sljedeći
        }

        foreach (var item in deferred)
        {
            remaining.Enqueue(item);
        }

        return placements;
    }

    private static (double W, double H, double Rot) Orient(Item item, double usableW, bool allow90)
    {
        if (item.Width <= usableW)
        {
            return (item.Width, item.Height, 0.0);
        }

        if (allow90 && item.Height <= usableW)
        {
            return (item.Height, item.Width, 90.0);
        }

        return (item.Width, item.Height, 0.0); // ne stane po širini — pozivatelj detektira
    }

    private static void Place(
        List<Placement> placements, Guid sheetId, Item item, double x, double y, double w, double h, double rot, ref double placedArea)
    {
        placements.Add(new Placement
        {
            PartId = item.PartId,
            SheetId = sheetId,
            Position = new Point2(x, y),
            RotationDegrees = rot,
            Mirror = MirrorMode.None,
            BoundingBox = new Aabb(x, y, x + w, y + h),
            Status = PlacementStatus.Placed,
        });
        placedArea += w * h;
    }

    private readonly record struct Item(Guid PartId, double Width, double Height);
}
