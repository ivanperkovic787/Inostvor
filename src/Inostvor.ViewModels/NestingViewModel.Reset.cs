using System.Globalization;
using Inostvor.Core.Model.Project;

namespace Inostvor.ViewModels;

/// <summary>
/// Poništi nesting GRUPE otvorenog lima (stroj + materijal + debljina): svi nestani limovi te grupe nestaju iz rasporeda,
/// zalihe ostaju, a svi komadi postaju neraspoređeni — proces (Popuni / Rasporedi) kreće ispočetka. Jedan korak povijesti.
/// </summary>
public sealed partial class NestingViewModel
{
    /// <summary>Nestani limovi grupe otvorenog lima (svi formati zalihe grupe).</summary>
    private List<NestedSheet> OpenGroupLayoutSheets()
    {
        if (OpenSheetGroupKey is not { } key || _job.NestingLayout is not { } layout)
        {
            return [];
        }

        var zalihe = MatchingSheets(key).Select(s => s.Id).ToHashSet();
        return [.. layout.Sheets.Where(s => s.MachineId == key.MachineId && zalihe.Contains(s.SheetStockId))];
    }

    /// <summary>Poništavanje je moguće kad je otvoren lim, ništa se ne raspoređuje i grupa ima nestanih limova.</summary>
    public bool CanResetGroupNesting() => !IsArranging && OpenGroupLayoutSheets().Count > 0;

    /// <summary>Za vezanje gumba u traci (obnavlja se uz traku limova i uz stanje raspoređivanja).</summary>
    public bool CanResetOpenGroup => CanResetGroupNesting();

    /// <summary>Upozorenje PRIJE poništavanja — stvarni opseg. <c>null</c> kad poništavanje nije moguće.</summary>
    public string? ResetGroupNestingWarning()
    {
        if (!CanResetGroupNesting())
        {
            return null;
        }

        var limovi = OpenGroupLayoutSheets();
        var komada = limovi.Sum(s => s.Placements.Count);
        var zakljucanih = limovi.Sum(s => s.Placements.Count(p => p.LockedByUser));

        var tekst = string.Create(CultureInfo.InvariantCulture,
            $"Poništiti nesting svih limova ove grupe?\nUklonit će se {limovi.Count} "
            + $"{CroatianPlural.Of(limovi.Count, "nestani lim", "nestana lima", "nestanih limova")} s {komada} "
            + $"{CroatianPlural.Of(komada, "komadom", "komada", "komada")}. Zalihe ostaju, svi komadi postaju neraspoređeni.");

        if (zakljucanih > 0)
        {
            tekst += string.Create(CultureInfo.InvariantCulture,
                $"\nUključuje {zakljucanih} {CroatianPlural.Of(zakljucanih, "zaključani komad", "zaključana komada", "zaključanih komada")}.");
        }

        return tekst + "\nMože se vratiti s Undo.";
    }

    /// <summary>Uklanja sve nestane limove grupe otvorenog lima. Jedan korak povijesti.</summary>
    public bool ResetGroupNesting()
    {
        if (!CanResetGroupNesting() || _job.NestingLayout is not { } layout)
        {
            return false;
        }

        var ids = OpenGroupLayoutSheets().Select(s => s.Id).ToHashSet();
        _job.NestingLayout = layout with { Sheets = [.. layout.Sheets.Where(s => !ids.Contains(s.Id))] };

        _job.NotifyEditedWithoutReprocess("Poništi nesting grupe");
        Refresh();
        return true;
    }
}
