using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Services;

/// <summary>
/// ZAJEDNIČKO pravilo raspoređivača jednog lima: interni redoslijed OBRADE komada (FFD) i dohvat
/// orijentiranog gabarita.
///
/// <para><b>FFD ključ:</b> najveća stranica ↓, najmanja stranica ↓ (obje preko SVIH dopuštenih kutova),
/// pa <c>Placement.PartId</c> (stabilan identitet dijela — nije smislen poredak nego samo ponovljiv), pa <c>Placement.Id</c>
/// (samo među kopijama ISTOG dijela). Ovo je redoslijed kojim se komadi SLAŽU, ne kriterij položaja i ne izlazni redoslijed.</para>
///
/// <para><b>Zašto PartId prije Id:</b> kod Popuni/Presloži se kandidati stvaraju svježi (<c>Guid.NewGuid()</c>), pa je
/// izjednačenje RAZLIČITIH dijelova istih gabarita (npr. slova istih dimenzija) ovisilo o slučajnom Id-u i raspored je
/// varirao od pokretanja do pokretanja. Među kopijama istog dijela Id i dalje odlučuje (ugovor N5.2: preslikavanje
/// Id → položaj ne ovisi o redoslijedu ulaza); kopije su geometrijski jednake, pa to mijenja najviše koja kopija stoji gdje,
/// ne sam raspored. Promjena tie-breaka može promijeniti redoslijed obrade, a time i konačni raspored, SAMO za različite dijelove
/// s potpuno jednakim (najveća, najmanja stranica); svi rasporedi i dalje prolaze ista geometrijska i proizvodna pravila.</para>
///
/// <para>Izdvojeno iz Row raspoređivača (N5.4 4.4d) da NFP raspoređivač nema vlastitu kopiju pravila.
/// Ponašanje Row-a je nepromijenjeno; štite ga njegovi postojeći testovi.</para>
/// </summary>
internal static class NestingPlacementOrder
{
    /// <summary>Placementi u FFD redoslijedu obrade.</summary>
    public static List<Placement> Ffd(SheetArrangeInput input)
        => [.. input.Placements
            .Select(p => (Placement: p, Max: MaxStranica(input, p.Id), Min: MinStranica(input, p.Id)))
            .OrderBy(k => input.PartPriority is { } prioritet && prioritet.TryGetValue(k.Placement.PartId, out var rang)
                ? rang
                : input.PartPriority is null ? 0 : int.MaxValue)
            .ThenByDescending(k => k.Max)
            .ThenByDescending(k => k.Min)
            .ThenBy(k => k.Placement.PartId)
            .ThenBy(k => k.Placement.Id)
            .Select(k => k.Placement)];

    /// <summary>
    /// Gabarit iz ulaza. Nedostajući unos je povreda ugovora <c>ArrangeInput</c> — dakle greška
    /// pozivatelja koji je zapis sastavio, ne domenski neuspjeh, pa je iznimka.
    /// </summary>
    public static Aabb Bounds(SheetArrangeInput input, Guid placementId, double rotacija)
    {
        var key = new SheetArrangeOrientationKey(placementId, rotacija);
        return input.OrientedBounds.TryGetValue(key, out var bounds)
            ? bounds
            : throw new InvalidOperationException(FormattableString.Invariant(
                $"ArrangeInput ne sadrži gabarit za placement {placementId} pri rotaciji {rotacija}."));
    }

    private static double MaxStranica(SheetArrangeInput input, Guid placementId)
    {
        var max = 0.0;
        foreach (var rotacija in input.AllowedRotationsDegrees)
        {
            var lokalni = Bounds(input, placementId, rotacija);
            max = Math.Max(max, Math.Max(lokalni.Width, lokalni.Height));
        }

        return max;
    }

    private static double MinStranica(SheetArrangeInput input, Guid placementId)
    {
        var min = double.PositiveInfinity;
        foreach (var rotacija in input.AllowedRotationsDegrees)
        {
            var lokalni = Bounds(input, placementId, rotacija);
            min = Math.Min(min, Math.Min(lokalni.Width, lokalni.Height));
        }

        return min;
    }
}
