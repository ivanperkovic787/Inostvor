namespace Inostvor.Core.Model.Project;

/// <summary>
/// Dimenzije lima u rasporedu — JEDNO mjesto koje zna odakle dolaze (N2c, odluka A1).
///
/// Dva slučaja, izričito razdvojena, bez skrivenog fallbacka:
///
/// • <b>Lim iz zalihe</b> (<c>SheetStockId</c> postavljen) — dimenzije su UVIJEK iz <see cref="SheetStock"/>.
///   Vrijednosti upisane u <see cref="NestedSheet"/> se NE gledaju: one su kopija izvedenog podatka i mogu
///   zastarjeti, što je klasa kvara koju smo već platili na <c>Placement.BoundingBox</c>. Ako zalihe nema,
///   rezultat je <c>null</c> — stanje je nevaljano i to se mora vidjeti, a ne prekriti starim brojkama.
///
/// • <b>Virtualni radni okvir</b> (<c>SheetStockId == Guid.Empty</c>) — Single Part ga gradi oko dijela kad
///   lim nije odabran; zalihe nema pa su upisane dimenzije jedini i ispravan izvor.
/// </summary>
public static class NestedSheetSize
{
    /// <summary>Razriješene dimenzije, ili <c>null</c> ako lim pokazuje na zalihu koje više nema.</summary>
    public static (double Width, double Height)? Resolve(NestedSheet sheet, IReadOnlyList<SheetStock> stock)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(stock);

        if (sheet.SheetStockId == Guid.Empty)
        {
            return (sheet.Width, sheet.Height);
        }

        var source = stock.FirstOrDefault(s => s.Id == sheet.SheetStockId);
        return source is null ? null : (source.Width, source.Height);
    }
}
