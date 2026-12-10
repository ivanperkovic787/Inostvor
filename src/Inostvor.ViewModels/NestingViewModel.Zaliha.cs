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

    /// <summary>Upozorenje PRIJE višestrukog brisanja zaliha. <c>null</c> kad nijedna zaliha ne postoji.</summary>
    public string? SheetStocksRemovalWarning(IReadOnlyCollection<Guid> stockIds)
    {
        var zalihe = _job.Sheets.Where(s => stockIds.Contains(s.Id)).ToList();
        if (IsArranging || zalihe.Count == 0)
        {
            return null;
        }

        var ids = zalihe.Select(s => s.Id).ToHashSet();
        var limovi = (_job.NestingLayout?.Sheets ?? []).Where(s => ids.Contains(s.SheetStockId)).ToList();
        var komada = limovi.Sum(s => s.Placements.Count);
        var popis = string.Join("\n", zalihe.Select(z => string.Create(CultureInfo.InvariantCulture,
            $"• {(z.IsRemnant ? "Ostatak " : "")}{z.Width:0.#} × {z.Height:0.#} mm ({(z.Quantity <= 0 ? "neograničeno" : z.Quantity + " kom")})")));

        var poruka = string.Create(CultureInfo.InvariantCulture, $"Obrisati odabrane zalihe ({zalihe.Count})?\n{popis}");
        if (limovi.Count > 0)
        {
            poruka += string.Create(CultureInfo.InvariantCulture,
                $"\nUklonit će se {limovi.Count} {CroatianPlural.Of(limovi.Count, "nestani lim", "nestana lima", "nestanih limova")} s {komada} komada.")
                + (komada > 0 ? "\nKomadi se vraćaju među neraspoređene." : "");
        }

        return poruka;
    }

    /// <summary>
    /// Prioritet punjenja: zalihe se pune redom kojim stoje u popisu (POPUNI). Pomiče zalihu za jedno mjesto prema početku
    /// (<paramref name="delta"/> &lt; 0, puni se ranije) ili kraju (&gt; 0) među zalihama ISTE grupe (materijal, debljina).
    /// </summary>
    public bool CanMoveSheetStock(Guid stockId, int delta)
    {
        if (IsArranging || delta == 0)
        {
            return false;
        }

        return SusjedniIndeks(stockId, delta) >= 0;
    }

    /// <summary>Vidi <see cref="CanMoveSheetStock"/>; jedan korak povijesti „Prioritet punjenja".</summary>
    public bool MoveSheetStock(Guid stockId, int delta)
    {
        if (!CanMoveSheetStock(stockId, delta))
        {
            return false;
        }

        var a = _job.Sheets.ToList().FindIndex(s => s.Id == stockId);
        var b = SusjedniIndeks(stockId, delta);
        _job.Sheets.Move(a, b);   // Move (ne zamjena): nikad dvije iste zalihe u popisu, pa pretplatnici ne dobiju duplikat ključa
        _job.NotifyEditedWithoutReprocess("Prioritet punjenja");
        Refresh();
        return true;
    }

    /// <summary>Indeks najbliže zalihe iste grupe u smjeru <paramref name="delta"/>; −1 kad je nema.</summary>
    private int SusjedniIndeks(Guid stockId, int delta)
    {
        var lista = _job.Sheets;
        var i = -1;
        for (var k = 0; k < lista.Count; k++)
        {
            if (lista[k].Id == stockId)
            {
                i = k;
                break;
            }
        }

        if (i < 0)
        {
            return -1;
        }

        var korak = delta < 0 ? -1 : 1;
        for (var k = i + korak; k >= 0 && k < lista.Count; k += korak)
        {
            if (lista[k].Material == lista[i].Material
                && Math.Abs(lista[k].ThicknessMm - lista[i].ThicknessMm) < 1e-9)
            {
                return k;
            }
        }

        return -1;
    }

    /// <summary>Briše više zaliha i njihove nestane limove kao JEDAN korak povijesti.</summary>
    public bool RemoveSheetStocks(IReadOnlyCollection<Guid> stockIds)
    {
        if (IsArranging)
        {
            return false;
        }

        var ids = _job.Sheets.Where(s => stockIds.Contains(s.Id)).Select(s => s.Id).ToHashSet();
        if (ids.Count == 0)
        {
            return false;
        }

        if (_job.NestingLayout is { } raspored && raspored.Sheets.Any(s => ids.Contains(s.SheetStockId)))
        {
            _job.NestingLayout = raspored with { Sheets = [.. raspored.Sheets.Where(s => !ids.Contains(s.SheetStockId))] };
        }

        for (var i = _job.Sheets.Count - 1; i >= 0; i--)
        {
            if (ids.Contains(_job.Sheets[i].Id))
            {
                _job.Sheets.RemoveAt(i);
            }
        }

        _job.NotifyEditedWithoutReprocess("Obriši zalihe");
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
