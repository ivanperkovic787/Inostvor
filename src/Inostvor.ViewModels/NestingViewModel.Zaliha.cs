using System.Globalization;
using Inostvor.Core.Model.Project;

namespace Inostvor.ViewModels;

/// <summary>
/// N6.1 (zahtjev nakon smokea): dvije RAZLIČITE operacije, obje jedan korak povijesti (snimka dokumenta kroz
/// <c>NotifyEditedWithoutReprocess</c> — snimka obuhvaća i zalihu i raspored, nema posebnog undo mehanizma).
/// <list type="bullet">
/// <item><b>Obriši zalihu</b> — globalno: nestaje zaliha i svi njeni nestani limovi u svim grupama.</item>
/// <item><b>Ukloni lim iz rasporeda</b> — samo konkretan lim; zaliha i ostali limovi ostaju.</item>
/// </list>
/// U oba slučaja komadi s uklonjenih limova postaju neraspoređeni i čekaju raspored na novi lim.
/// </summary>
public sealed partial class NestingViewModel
{
    // ---- Obriši zalihu ------------------------------------------------------------------------------

    /// <summary>Brisanje je moguće kad zaliha postoji i ništa se ne raspoređuje.</summary>
    public bool CanRemoveSheetStock(Guid stockId)
        => !IsArranging && _job.Sheets.Any(s => s.Id == stockId);

    /// <summary>Upozorenje PRIJE brisanja — stvarni opseg posljedica. <c>null</c> kad brisanje nije moguće.</summary>
    public string? SheetStockRemovalWarning(Guid stockId)
    {
        if (!CanRemoveSheetStock(stockId))
        {
            return null;
        }

        var zaliha = _job.Sheets.First(s => s.Id == stockId);
        var limovi = (_job.NestingLayout?.Sheets ?? []).Where(s => s.SheetStockId == stockId).ToList();
        var komada = limovi.Sum(s => s.Placements.Count);
        var grupa = limovi.Select(s => s.MachineId).Distinct().Count();

        var kolicina = zaliha.Quantity <= 0
            ? "neograničeno"
            : string.Create(CultureInfo.InvariantCulture, $"{zaliha.Quantity} kom");

        var pitanje = string.Create(CultureInfo.InvariantCulture,
            $"Obrisati zalihu {zaliha.Width:0.#} × {zaliha.Height:0.#} mm ({kolicina})?");

        if (limovi.Count == 0)
        {
            return pitanje + "\nNa ovoj zalihi nema nestanih limova.";
        }

        return pitanje + string.Create(CultureInfo.InvariantCulture,
            $"\nUklonit će se {limovi.Count} {CroatianPlural.Of(limovi.Count, "nestani lim", "nestana lima", "nestanih limova")}"
            + $" s {komada} {CroatianPlural.Of(komada, "komadom", "komada", "komada")}"
            + $", u {grupa} {CroatianPlural.Of(grupa, "grupi", "grupe", "grupa")}.")
            + (komada > 0 ? "\nKomadi se vraćaju među neraspoređene." : "");
    }

    /// <summary>Briše zalihu i sve njene nestane limove. Jedan korak povijesti; otvoreni lim te zalihe se zatvara.</summary>
    public bool RemoveSheetStock(Guid stockId)
    {
        if (!CanRemoveSheetStock(stockId))
        {
            return false;
        }

        if (_job.NestingLayout is { } raspored && raspored.Sheets.Any(s => s.SheetStockId == stockId))
        {
            _job.NestingLayout = raspored with
            {
                Sheets = [.. raspored.Sheets.Where(s => s.SheetStockId != stockId)],
            };
        }

        var indeks = _job.Sheets.ToList().FindIndex(s => s.Id == stockId);
        _job.Sheets.RemoveAt(indeks);

        _job.NotifyEditedWithoutReprocess("Obriši zalihu");
        Refresh();
        return true;
    }

    // ---- Ukloni lim iz rasporeda --------------------------------------------------------------------

    /// <summary>Uklanjanje je moguće kad lim postoji u rasporedu i ništa se ne raspoređuje.</summary>
    public bool CanRemoveNestedSheet(Guid sheetId)
        => !IsArranging && (_job.NestingLayout?.Sheets.Any(s => s.Id == sheetId) ?? false);

    /// <summary>
    /// Redni broj lima kroz njegovu grupu (1, 2, 3, …): zalihe redom grupe, unutar zalihe redom rasporeda — isti
    /// redoslijed kojim kartica grupe crta čipove. Prazni limovi se ne broje. 0 kad lim ne postoji ili je prazan.
    /// </summary>
    public int SheetNumberInGroup(Guid sheetId)
    {
        var limovi = _job.NestingLayout?.Sheets ?? [];
        var lim = limovi.FirstOrDefault(s => s.Id == sheetId);
        if (lim is null)
        {
            return 0;
        }

        var grupa = Groups.FirstOrDefault(g => g.Key.MachineId == lim.MachineId && g.Sheets.Any(z => z.Id == lim.SheetStockId));
        if (grupa is null)
        {
            return 0;
        }

        var redni = 0;
        foreach (var zaliha in grupa.Sheets)
        {
            foreach (var s in limovi.Where(s => s.MachineId == lim.MachineId && s.SheetStockId == zaliha.Id))
            {
                if (s.Placements.Count == 0)
                {
                    continue;   // prazan lim nema redni broj (isto kao čip)
                }

                redni++;
                if (s.Id == sheetId)
                {
                    return redni;
                }
            }
        }

        return 0;
    }

    /// <summary>Upozorenje PRIJE uklanjanja lima. <c>null</c> kad uklanjanje nije moguće.</summary>
    public string? NestedSheetRemovalWarning(Guid sheetId)
    {
        if (!CanRemoveNestedSheet(sheetId))
        {
            return null;
        }

        var lim = _job.NestingLayout!.Sheets.First(s => s.Id == sheetId);
        var zaliha = _job.Sheets.FirstOrDefault(z => z.Id == lim.SheetStockId);
        var broj = SheetNumberInGroup(sheetId);
        var komada = lim.Placements.Count;

        var naziv = broj > 0 ? string.Create(CultureInfo.InvariantCulture, $"lim {broj}") : "lim";
        var dimenzije = zaliha is null
            ? ""
            : string.Create(CultureInfo.InvariantCulture, $" ({zaliha.Width:0.#} × {zaliha.Height:0.#} mm)");

        var pitanje = $"Ukloniti {naziv}{dimenzije} iz rasporeda?";

        return komada == 0
            ? pitanje + "\nNa limu nema raspoređenih komada."
            : pitanje + string.Create(CultureInfo.InvariantCulture,
                $"\n{komada} {CroatianPlural.Of(komada, "raspoređeni komad", "raspoređena komada", "raspoređenih komada")} vratit će se među neraspoređene.");
    }

    /// <summary>Uklanja samo taj lim iz rasporeda. Zaliha i ostali limovi ostaju. Jedan korak povijesti.</summary>
    public bool RemoveNestedSheet(Guid sheetId)
    {
        if (!CanRemoveNestedSheet(sheetId))
        {
            return false;
        }

        var raspored = _job.NestingLayout!;
        _job.NestingLayout = raspored with
        {
            Sheets = [.. raspored.Sheets.Where(s => s.Id != sheetId)],
        };

        _job.NotifyEditedWithoutReprocess("Ukloni lim iz rasporeda");
        Refresh();
        return true;
    }
}
