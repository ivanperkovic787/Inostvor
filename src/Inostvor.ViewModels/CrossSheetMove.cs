using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels;

/// <summary>
/// Prelazak preko limova nakon Popuni (prioritet = ušteda materijala, rok i prioritet pozicija se ne gledaju): komadi s
/// KASNIJIH limova sele se u rupe i praznine RANIJIH, od zadnjeg lima prema prvom. Valjanost svakog smještaja odlučuje
/// <see cref="PartInHoleFiller.Fill"/> (pravi oblik + razmak prema svim komadima). Zaključani i zrcaljeni komadi se ne diraju.
/// Lim koji ostane prazan pozivatelj briše.
/// </summary>
internal static class CrossSheetMove
{
    /// <returns>Broj preseljenih komada; <paramref name="changed"/> dobiva Id limova s kojih su komadi otišli.</returns>
    public static int Run(
        List<NestedSheet> sheets,
        IReadOnlyDictionary<Guid, IReadOnlyList<Contour>> contours,
        IReadOnlyList<double> rotations,
        double minHoleMm,
        Func<NestedSheet, Aabb?> usable,
        Func<Guid, double> area,
        ISet<Guid> changed,
        CancellationToken cancellationToken,
        Func<NestedSheet, IReadOnlyList<RemainingPart>, IReadOnlyList<Placement>>? placeAround = null)
    {
        ArgumentNullException.ThrowIfNull(sheets);
        ArgumentNullException.ThrowIfNull(contours);
        ArgumentNullException.ThrowIfNull(usable);
        ArgumentNullException.ThrowIfNull(area);
        ArgumentNullException.ThrowIfNull(changed);

        var moved = 0;
        for (var j = sheets.Count - 1; j >= 1; j--)
        {
            for (var i = 0; i < j && sheets[j].Placements.Count > 0; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (usable(sheets[i]) is not { } plate)
                {
                    continue;
                }

                // Slobodna površina ranijeg lima (gruba procjena) — komad veći od nje nema što tražiti.
                var free = (plate.Width * plate.Height) - sheets[i].Placements.Sum(p => area(p.PartId));
                var candidates = sheets[j].Placements
                    .Where(p => Movable(p) && contours.ContainsKey(p.PartId) && area(p.PartId) <= free)
                    .GroupBy(p => p.PartId)
                    .Select(g => new PartInHoleCandidate(g.Key, contours[g.Key], g.Count()))
                    .ToList();
                if (candidates.Count == 0)
                {
                    continue;
                }

                // Rupe (i, bez NFP-a, praznine) — PartInHoleFiller; slobodni prostor oko komada — NFP s komadima lima kao fiksnima.
                var result = PartInHoleFiller.Fill(sheets[i], contours, candidates, rotations, minHoleMm, plate, includeGaps: placeAround is null);
                var remove = new Dictionary<Guid, int>(result.PlacedByPart);
                var placedHere = result.PlacedTotal;
                if (result.PlacedTotal > 0)
                {
                    sheets[i] = sheets[i] with { Placements = result.Placements };
                }

                if (placeAround is not null)
                {
                    var left = candidates
                        .Select(c => new RemainingPart(c.PartId, c.Remaining - result.PlacedByPart.GetValueOrDefault(c.PartId)))
                        .Where(r => r.Quantity > 0)
                        .ToList();
                    if (left.Count > 0)
                    {
                        var added = placeAround(sheets[i], left);
                        if (added.Count > 0)
                        {
                            sheets[i] = sheets[i] with { Placements = [.. sheets[i].Placements, .. added] };
                            foreach (var a in added)
                            {
                                remove[a.PartId] = remove.GetValueOrDefault(a.PartId) + 1;
                            }

                            placedHere += added.Count;
                        }
                    }
                }

                if (placedHere == 0)
                {
                    continue;
                }

                // S kasnijeg lima odlazi točno onoliko komada svake pozicije koliko ih je smješteno (zadnji u redoslijedu prvi).
                var keep = new List<Placement>(sheets[j].Placements.Count);
                for (var k = sheets[j].Placements.Count - 1; k >= 0; k--)
                {
                    var p = sheets[j].Placements[k];
                    if (Movable(p) && remove.TryGetValue(p.PartId, out var n) && n > 0)
                    {
                        remove[p.PartId] = n - 1;
                        continue;
                    }

                    keep.Add(p);
                }

                keep.Reverse();
                sheets[j] = sheets[j] with { Placements = keep };
                changed.Add(sheets[j].Id);
                moved += placedHere;
            }
        }

        return moved;
    }

    private static bool Movable(Placement p) => !p.LockedByUser && p.Mirror == MirrorMode.None;
}
