using Inostvor.Core.Model.Project;

namespace Inostvor.Core.Abstractions;

/// <summary>
/// ADR-037 §5: birač pozicije za ulaz u Single Part mode kad selekcija NIJE jednoznačna
/// (0 ili &gt;1 označeno). Prikazuje VEĆ OTVORENE pozicije (ne uvozi DXF, ne stvara nove) i vraća
/// odabranu ili <c>null</c> (Odustani). Kod &gt;1 pozivatelj šalje poruku „odaberi jednu"; picker
/// NE bira automatski prvu. Konkretna WinUI implementacija (ContentDialog + lista) živi u App sloju,
/// pa VM (ulazna logika) ostaje testabilan.
/// </summary>
public interface ISinglePartPicker
{
    /// <summary>
    /// Prikaži <paramref name="openPositions"/> uz <paramref name="prompt"/>; vrati odabranu poziciju
    /// ili <c>null</c> ako je korisnik odustao. Odabir mora biti EKSPLICITAN (bez auto-prve).
    /// </summary>
    Task<Part?> PickAsync(IReadOnlyList<Part> openPositions, string prompt);
}
