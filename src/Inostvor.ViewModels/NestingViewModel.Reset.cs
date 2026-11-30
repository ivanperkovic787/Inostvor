using System.Globalization;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;

namespace Inostvor.ViewModels;

/// <summary>
/// Poništi nesting GRUPE otvorenog lima (stroj + materijal + debljina): svi nestani limovi te grupe nestaju iz rasporeda,
/// zalihe ostaju, a svi komadi postaju neraspoređeni — proces (Popuni / Rasporedi) kreće ispočetka. Jedan korak povijesti.
/// </summary>
public sealed partial class NestingViewModel
{
    /// <summary>Lim čiju marginu i razmak nasljeđuju novi limovi tijekom Presloži grupu (inače <c>null</c>).</summary>
    private NestedSheet? _nasljedniLim;

    /// <summary>Nestani limovi grupe otvorenog lima (svi formati zalihe grupe).</summary>
    private List<NestedSheet> OpenGroupLayoutSheets()
        => OpenSheetGroupKey is { } key ? GroupLayoutSheets(key) : [];

    /// <summary>Nestani limovi zadane grupe (svi formati zalihe grupe).</summary>
    private List<NestedSheet> GroupLayoutSheets(ManufacturingGroupKey key)
    {
        if (_job.NestingLayout is not { } layout)
        {
            return [];
        }

        var zalihe = MatchingSheets(key).Select(s => s.Id).ToHashSet();
        return [.. layout.Sheets.Where(s => s.MachineId == key.MachineId && zalihe.Contains(s.SheetStockId))];
    }

    /// <summary>Poništavanje je moguće kad je otvoren lim, ništa se ne raspoređuje i grupa ima nestanih limova.</summary>
    public bool CanResetGroupNesting() => !IsArranging && OpenGroupLayoutSheets().Count > 0;

    /// <summary>Poništavanje nestinga zadane grupe (popis limova): moguće kad se ništa ne raspoređuje i grupa ima nestanih limova.</summary>
    public bool CanResetGroupNesting(NestingGroupViewModel group)
    {
        ArgumentNullException.ThrowIfNull(group);
        return !IsArranging && GroupLayoutSheets(group.Key).Count > 0;
    }

    /// <summary>Za vezanje gumba u traci (obnavlja se uz traku limova i uz stanje raspoređivanja).</summary>
    public bool CanResetOpenGroup => CanResetGroupNesting();

    /// <summary>Upozorenje PRIJE poništavanja — stvarni opseg. <c>null</c> kad poništavanje nije moguće.</summary>
    public string? ResetGroupNestingWarning()
        => OpenSheetGroupKey is { } key && CanResetGroupNesting() ? ResetWarningFor(key) : null;

    /// <inheritdoc cref="ResetGroupNestingWarning()"/>
    public string? ResetGroupNestingWarning(NestingGroupViewModel group)
    {
        ArgumentNullException.ThrowIfNull(group);
        return CanResetGroupNesting(group) ? ResetWarningFor(group.Key) : null;
    }

    private string ResetWarningFor(ManufacturingGroupKey key)
    {
        var limovi = GroupLayoutSheets(key);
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

    /// <summary>
    /// Presloži lim nije uspio složiti sve na jedan lim: cijela grupa se slaže ispočetka (poništi + Popuni), pa višak
    /// prelazi na idući lim iste zalihe ili novi. Ne radi se kad grupa ima zaključanih komada; ako Popuni ne uspije,
    /// vraća se prethodni raspored.
    /// </summary>
    private async Task<SheetArrangeOperationOutcome> PreslozGrupuUmjestoLimaAsync(
        SheetArrangeOperationOutcome neuspjeh, CancellationToken cancellationToken)
    {
        if (OpenSheetGroupKey is not { } key
            || OpenSheet is not { } otvoren
            || _job.NestingLayout is not { } prije
            || OpenGroupLayoutSheets().Any(s => s.Placements.Any(p => p.LockedByUser)))
        {
            return neuspjeh;
        }

        // Limovi ostaju (margina/razmak i izvor svakog lima se čuvaju, lim ostaje otvoren) — prazne se samo komadi.
        var ids = OpenGroupLayoutSheets().Select(s => s.Id).ToHashSet();
        _job.NestingLayout = prije with
        {
            Sheets = [.. prije.Sheets.Select(s => ids.Contains(s.Id) ? s with { Placements = [] } : s)],
        };
        _job.NotifyEditedWithoutReprocess("Presloži grupu");
        Refresh();

        var grupa = Groups.FirstOrDefault(g => g.Key == key);
        FillGroupOutcome ishod;
        _nasljedniLim = otvoren;   // novi (preljevni) limovi nasljeđuju marginu i razmak otvorenog lima
        try
        {
            ishod = grupa is null
                ? FillGroupOutcome.Unavailable
                : await FillGroupAsync(grupa, cancellationToken).ConfigureAwait(true);
        }
        finally
        {
            _nasljedniLim = null;
        }

        if (ishod is FillGroupOutcome.AllPlaced or FillGroupOutcome.Partial)
        {
            OpenSheetById(otvoren.Id);
            return SheetArrangeOperationOutcome.Success;
        }

        // Nije uspjelo: vrati stari raspored (poruka Popuni ostaje).
        var poruka = ArrangeStatus;
        _job.NestingLayout = prije;
        _job.NotifyEditedWithoutReprocess("Vrati nesting grupe");
        Refresh();
        ArrangeStatus = string.IsNullOrEmpty(poruka) ? "Komadi pojedinačno stanu, ali ne svi zajedno na ovaj lim." : poruka;
        return neuspjeh;
    }

    /// <summary>Uklanja sve nestane limove grupe otvorenog lima. Jedan korak povijesti.</summary>
    public bool ResetGroupNesting()
        => OpenSheetGroupKey is { } key && CanResetGroupNesting() && ResetGroupCore(key);

    /// <summary>Uklanja sve nestane limove zadane grupe (popis limova). Jedan korak povijesti.</summary>
    public bool ResetGroupNesting(NestingGroupViewModel group)
    {
        ArgumentNullException.ThrowIfNull(group);
        return CanResetGroupNesting(group) && ResetGroupCore(group.Key);
    }

    private bool ResetGroupCore(ManufacturingGroupKey key)
    {
        if (_job.NestingLayout is not { } layout)
        {
            return false;
        }

        var ids = GroupLayoutSheets(key).Select(s => s.Id).ToHashSet();
        _job.NestingLayout = layout with { Sheets = [.. layout.Sheets.Where(s => !ids.Contains(s.Id))] };

        _job.NotifyEditedWithoutReprocess("Poništi nesting grupe");
        Refresh();
        return true;
    }
}
