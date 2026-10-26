using Inostvor.Core.Model.Project;

namespace Inostvor.ViewModels;

/// <summary>Ishod uklanjanja nekompatibilnih komada s limova.</summary>
internal sealed record SheetReconcileResult
{
    /// <summary>Raspored nakon uklanjanja; isti objekt kao ulaz kad ništa nije uklonjeno.</summary>
    public required NestingLayout? Layout { get; init; }

    /// <summary>Broj uklonjenih komada (placementa).</summary>
    public int RemovedPieces { get; init; }
}

/// <summary>
/// Slaže li se dio s limom na kojem stoji. NE uvodi nova pravila: koristi ISTO mjerilo pripadnosti kao
/// <c>ManufacturingGrouping</c> — ključ <c>Stroj · Materijal · Debljina</c> (stroj po Id-u, materijal
/// trimano ordinalno, debljina točno). Lim ključ dobiva iz <c>NestedSheet.MachineId</c> i svoje zalihe.
///
/// Tehnologija NIJE dio ovog pravila (ADR-034): promjena parametara tehnologije ili profila stroja koja
/// zadrži isti Id stroja, materijal i debljinu ne uklanja ništa.
/// </summary>
internal static class SheetCompatibility
{
    /// <summary>
    /// Može li se presuditi? Lim bez stroja (stari raspored / shelf) ili bez zalihe nema ključ pa se ne
    /// uspoređuje — ponašanje ostaje kakvo je bilo.
    /// </summary>
    public static bool IsPartCompatible(NestedSheet sheet, SheetStock? stock, Part part)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(part);

        if (stock is null || sheet.MachineId == Guid.Empty)
        {
            return true;
        }

        return part.Machine is not null
            && part.Machine.Id == sheet.MachineId
            && string.Equals(part.Material.Trim(), stock.Material.Trim(), StringComparison.Ordinal)
            && part.ThicknessMm == stock.ThicknessMm;
    }

    /// <summary>
    /// Skida s limova komade čiji dio više ne pripada limu. Pozicije koje više ne postoje u poslu se NE diraju
    /// (to je zasebno, već postojeće stanje). Ostali komadi ostaju na svojim mjestima — nema ponovnog slaganja.
    /// </summary>
    public static SheetReconcileResult RemoveIncompatible(
        NestingLayout? layout,
        IReadOnlyCollection<Part> parts,
        IReadOnlyCollection<SheetStock> stocks)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(stocks);

        if (layout is null || layout.Sheets.Count == 0)
        {
            return new SheetReconcileResult { Layout = layout };
        }

        var byId = parts.ToDictionary(p => p.Id);
        var stockById = stocks.ToDictionary(s => s.Id);
        var removed = 0;
        var sheets = new List<NestedSheet>(layout.Sheets.Count);

        foreach (var sheet in layout.Sheets)
        {
            stockById.TryGetValue(sheet.SheetStockId, out var stock);
            var kept = sheet.Placements
                .Where(p => !byId.TryGetValue(p.PartId, out var part) || IsPartCompatible(sheet, stock, part))
                .ToList();

            if (kept.Count == sheet.Placements.Count)
            {
                sheets.Add(sheet);
                continue;
            }

            removed += sheet.Placements.Count - kept.Count;
            sheets.Add(sheet with { Placements = kept });
        }

        return removed == 0
            ? new SheetReconcileResult { Layout = layout }
            : new SheetReconcileResult { Layout = layout with { Sheets = sheets }, RemovedPieces = removed };
    }
}
