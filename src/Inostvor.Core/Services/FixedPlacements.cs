using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Services;

/// <summary>
/// N5.11 M1: zajednička pravila za FIKSNE komade u ulazu raspoređivača (<see cref="SheetArrangeInput.Fixed"/>) —
/// provjera ugovora i okvir na limu. Isto za Row i NFP.
/// </summary>
internal static class FixedPlacements
{
    /// <summary>Povreda ugovora fiksnih komada je greška pozivatelja (<see cref="InvalidOperationException"/>).</summary>
    public static void EnsureValid(SheetArrangeInput input)
    {
        if (input.Fixed.Count == 0)
        {
            return;
        }

        var kandidati = input.Placements.Select(p => p.Id).ToHashSet();
        var vidjeni = new HashSet<Guid>();
        foreach (var fiksni in input.Fixed)
        {
            if (kandidati.Contains(fiksni.Id) || !vidjeni.Add(fiksni.Id))
            {
                throw new InvalidOperationException(FormattableString.Invariant(
                    $"Fiksni komad {fiksni.Id} je ponovljen ili je ujedno kandidat."));
            }

            if (fiksni.Mirror != MirrorMode.None)
            {
                throw new InvalidOperationException(FormattableString.Invariant(
                    $"Fiksni komad {fiksni.Id} je zrcaljen; zrcaljeni fiksni komadi još nisu podržani (N5.11 M2)."));
            }

            if (!input.AllowedRotationsDegrees.Contains(fiksni.RotationDegrees))
            {
                throw new InvalidOperationException(FormattableString.Invariant(
                    $"Fiksni komad {fiksni.Id} je pod kutom {fiksni.RotationDegrees}, koji nije među dopuštenima (N5.11 M2)."));
            }

            _ = NestingPlacementOrder.Bounds(input, fiksni.Id, fiksni.RotationDegrees);   // baca ako nema gabarita
        }
    }

    /// <summary>Okvir fiksnog komada na limu: orijentirani lokalni gabarit + <c>Position</c>.</summary>
    public static Aabb Okvir(SheetArrangeInput input, Placement fiksni)
    {
        var lokalni = NestingPlacementOrder.Bounds(input, fiksni.Id, fiksni.RotationDegrees);
        return new Aabb(
            lokalni.MinX + fiksni.Position.X,
            lokalni.MinY + fiksni.Position.Y,
            lokalni.MaxX + fiksni.Position.X,
            lokalni.MaxY + fiksni.Position.Y);
    }
}
