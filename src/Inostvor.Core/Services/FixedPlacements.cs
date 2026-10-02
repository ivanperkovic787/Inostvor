using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Services;

/// <summary>
/// N5.11 M1/M2: zajednička pravila za FIKSNE komade u ulazu raspoređivača (<see cref="SheetArrangeInput.Fixed"/>) —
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

            // N5.11 M2: fiksni je u STVARNOJ orijentaciji (bilo koji višekratnik 90°, zrcaljen ili ne) — ne mora biti
            // među dopuštenim kutovima kandidata. Kut mora biti kanonski (ključ varijante ga tako traži).
            var kvocijent = fiksni.RotationDegrees / 90.0;
            if (fiksni.RotationDegrees < 0.0 || fiksni.RotationDegrees >= 360.0 || Math.Abs(kvocijent - Math.Round(kvocijent)) > 1e-9)
            {
                throw new InvalidOperationException(FormattableString.Invariant(
                    $"Fiksni komad {fiksni.Id} je pod kutom {fiksni.RotationDegrees}; podržan je višekratnik 90° u [0, 360)."));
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
