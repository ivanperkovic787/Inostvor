namespace Inostvor.Core.Model.Project;

/// <summary>
/// Koliko je fizičkih limova JEDNE zalihe raspoređeno i koliko ih uopće ima (A1).
///
/// IZVEDENO, nikad spremljeno: računa se iz <see cref="NestingLayout"/> i <see cref="SheetStock"/> pri svakoj
/// obnovi. Isti razlog zbog kojeg <see cref="NestedSheet"/> više ne nosi kopiju dimenzija — treći broj koji
/// bilježi ono što se već zna iz druga dva prije ili kasnije zastari.
/// </summary>
/// <param name="StockId">Zaliha na koju se brojka odnosi.</param>
/// <param name="Materialized">Koliko limova te zalihe stoji u rasporedu.</param>
/// <param name="Available">Koliko ih zaliha ima. Vidi <see cref="IsUnlimited"/>.</param>
public sealed record StockUsage(Guid StockId, int Materialized, int Available)
{
    /// <summary>
    /// <c>Quantity = 0</c> znači NEOGRANIČENO, a ne „nema zalihe" — dogovoreno značenje u cijelom modelu
    /// (<see cref="SheetStock.Quantity"/>). Takva zaliha se ne može prekoračiti.
    /// </summary>
    public bool IsUnlimited => Available <= 0;

    /// <summary>Raspored traži više limova nego što ih zaliha ima.</summary>
    public bool IsOverConsumed => !IsUnlimited && Materialized > Available;
}

/// <summary>
/// A1: JEDINI autoritet za potrošnju zalihe. Sučelje i izvještaj čitaju isti rezultat — da zaglavlje grupe i
/// Manufacturing Report ne bi mogli reći različitu stvar o istoj zalihi.
///
/// Prekoračenje je NALAZ, ne greška: ništa se ne briše, ne blokira i ne preuređuje. Otvaranje lima iznad
/// zalihe ostaje dopušteno — samo se vidi. Tihi fallback („nema zalihe, napravi još jedan") ovdje ne postoji.
/// </summary>
public static class StockConsumption
{
    /// <summary>
    /// Potrošnja po zalihi. Vraća redak za SVAKU zalihu u <paramref name="stock"/>, i kad ništa nije
    /// raspoređeno (tada <c>Materialized = 0</c>) — pozivatelj time ne mora razlikovati „nema retka" od
    /// „nula limova".
    ///
    /// Limovi bez postojeće zalihe se NE broje: to je zasebno nevaljano stanje („Lim bez zalihe", N2c) i ne
    /// smije se pomiješati s prekoračenjem. Virtualni radni okvir (<c>SheetStockId == Guid.Empty</c>) nije
    /// zaliha i nikad ne troši.
    /// </summary>
    public static IReadOnlyList<StockUsage> Evaluate(NestingLayout? layout, IReadOnlyList<SheetStock> stock)
    {
        ArgumentNullException.ThrowIfNull(stock);

        var counts = new Dictionary<Guid, int>();
        foreach (var sheet in layout?.Sheets ?? [])
        {
            if (sheet.SheetStockId == Guid.Empty)
            {
                continue; // virtualni radni okvir (Single Part) — nije zaliha
            }

            counts[sheet.SheetStockId] = counts.TryGetValue(sheet.SheetStockId, out var n) ? n + 1 : 1;
        }

        var usage = new List<StockUsage>(stock.Count);
        foreach (var item in stock)
        {
            usage.Add(new StockUsage(
                item.Id,
                counts.TryGetValue(item.Id, out var materialized) ? materialized : 0,
                item.Quantity));
        }

        return usage;
    }

    /// <summary>Potrošnja JEDNE zalihe, ili <c>null</c> ako te zalihe nema.</summary>
    public static StockUsage? For(Guid stockId, NestingLayout? layout, IReadOnlyList<SheetStock> stock)
    {
        ArgumentNullException.ThrowIfNull(stock);
        return Evaluate(layout, stock).FirstOrDefault(u => u.StockId == stockId);
    }
}
