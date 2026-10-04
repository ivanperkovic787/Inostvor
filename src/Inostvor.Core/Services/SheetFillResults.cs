using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Services;

/// <summary>
/// N6.1: zajednička izgradnja <see cref="SheetFillResult"/> za Row i NFP — smješteni u ULAZNOM poretku (isti izraz kao
/// rezultat <c>Arrange</c>: <c>izvorni with { Position, RotationDegrees, BoundingBox }</c>), preostali zbrojeni po dijelu
/// u poretku prve pojave.
/// </summary>
internal static class SheetFillResults
{
    public static SheetFillResult Iz(
        SheetArrangeInput input,
        IReadOnlyDictionary<Guid, (Point2 Polozaj, double Kut, Aabb Okvir)> smjesteni)
    {
        var placements = new List<Placement>(smjesteni.Count);
        var preostalo = new List<RemainingPart>();
        var indeks = new Dictionary<Guid, int>();

        foreach (var izvorni in input.Placements)
        {
            if (smjesteni.TryGetValue(izvorni.Id, out var s))
            {
                placements.Add(izvorni with { Position = s.Polozaj, RotationDegrees = s.Kut, BoundingBox = s.Okvir });
                continue;
            }

            if (indeks.TryGetValue(izvorni.PartId, out var i))
            {
                preostalo[i] = preostalo[i] with { Quantity = preostalo[i].Quantity + 1 };
            }
            else
            {
                indeks[izvorni.PartId] = preostalo.Count;
                preostalo.Add(new RemainingPart(izvorni.PartId, 1));
            }
        }

        return SheetFillResult.Create(placements, preostalo);
    }
}
