using Inostvor.Core.Abstractions;

namespace Inostvor.Core.Services;

/// <summary>
/// N5.4 (S2): JEDINO zajedničko mjesto ulaznih provjera NFP raspoređivača. Svaka
/// <see cref="INfpSheetArrangeStrategy"/> ga zove na ulazu u
/// <c>INfpSheetArrangeStrategy.Arrange(input, izvor, napredak, token)</c>.
///
/// <para><b>Zašto na ulazu:</b> promašaj u <see cref="PreparedNfpSet.Get"/> usred pretrage bio bi ista
/// greška, samo kasnije i nejasnija. Ovdje se vidi odmah i s razlogom.</para>
///
/// <para><b>Što NE provjerava:</b> toleranciju. Pretraga o njoj ne ovisi; očekivanu vrijednost zna samo
/// orkestracija, koja je provjerava sama (<see cref="PreparedNfpSet.EnsureCompatible"/>).</para>
///
/// <para>Svaki nesklad je GREŠKA UGOVORA (<see cref="InvalidOperationException"/>) — pogrešno sastavljen
/// ulaz, ne domenski neuspjeh — pa nije ishod.</para>
/// </summary>
public static class NfpArrangeContract
{
    /// <summary>Isto nad pripremljenim skupom — interno (testni/eager izvor).</summary>
    internal static void EnsureValid(SheetArrangeInput input, PreparedNfpSet prepared)
    {
        ArgumentNullException.ThrowIfNull(prepared);
        EnsureValid(input, (INfpProvider)prepared);
    }

    /// <summary>N5.10: iste provjere nad bilo kojim izvorom NFP-ova (pripremljenim ili na zahtjev).</summary>
    public static void EnsureValid(SheetArrangeInput input, INfpProvider prepared)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(prepared);

        // 1. Razmak: obrisi u skupu su napuhani za pola OVOG razmaka.
        if (!input.SpacingBetweenPartsMm.Equals(prepared.SpacingMm))
        {
            throw new InvalidOperationException(FormattableString.Invariant(
                $"Pripremljeni NFP skup je za razmak {prepared.SpacingMm}, a ulaz traži razmak {input.SpacingBetweenPartsMm}."));
        }

        // 2. Kutovi: pretraga smije tražiti samo kanonske kutove iz skupa.
        foreach (var rotation in input.AllowedRotationsDegrees)
        {
            if (!prepared.Rotations.Contains(rotation))
            {
                throw new InvalidOperationException(FormattableString.Invariant(
                    $"Dopušteni kut {rotation} nije u pripremljenom NFP skupu."));
            }
        }

        // 0. N5.11: fiksni komadi (ugovor zajednički s Row-om) i njihove varijante pod VLASTITIM kutom.
        FixedPlacements.EnsureValid(input);

        // 3. Varijante: svaki placement mora imati svoj dio pod SVAKIM dopuštenim kutom — sa SVOJIM zrcaljenjem (N5.11 M3:
        //    zrcaljeni kandidat zadržava zrcaljenje, pa traži zrcaljenu varijantu, ne nezrcaljenu).
        var variants = prepared.Variants.ToHashSet();
        foreach (var fiksni in input.Fixed)
        {
            if (!variants.Contains(new NfpVariantKey(fiksni.PartId, fiksni.RotationDegrees) { Mirror = fiksni.Mirror }))
            {
                throw new InvalidOperationException(FormattableString.Invariant(
                    $"Fiksni komad {fiksni.Id} (dio {fiksni.PartId}) nema varijantu pod {fiksni.RotationDegrees} stupnjeva, zrcaljenje {fiksni.Mirror}."));
            }
        }
        foreach (var placement in input.Placements)
        {
            foreach (var rotation in input.AllowedRotationsDegrees)
            {
                if (!variants.Contains(new NfpVariantKey(placement.PartId, rotation) { Mirror = placement.Mirror }))
                {
                    throw new InvalidOperationException(FormattableString.Invariant(
                        $"Pozicija {placement.Id} (dio {placement.PartId}) nema pripremljenu varijantu pod {rotation} stupnjeva, zrcaljenje {placement.Mirror}."));
                }
            }
        }
    }
}
