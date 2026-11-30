using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels;

/// <summary>
/// ADR-049: smještaj preostalih komada u rupe već postavljenih komada na OTVORENOM limu.
///
/// <para>Opcija je zadano ISKLJUČENA (profil posla, <see cref="PartInHoleSettings"/>) i naredba radi samo kad je uključena.
/// Rezultat je JEDAN korak povijesti; smješteni komadi stoje u redoslijedu rezanja PRIJE komada u čijoj su rupi.
/// Valjanost odlučuje <see cref="PlacedMetal.Overlaps"/> (pravi oblik) uz razmak lima — vidi <see cref="PartInHoleFiller"/>.</para>
/// </summary>
public sealed partial class NestingViewModel
{
    /// <summary>Uključena je opcija „komad u rupi" (zadano isključeno). Promjena je vlastiti korak povijesti.</summary>
    public bool PartInHoleEnabled
    {
        get => PartInHoleSettings.IsEnabled(_job.NestingProfile);
        set
        {
            if (PartInHoleSettings.IsEnabled(_job.NestingProfile) == value)
            {
                return;
            }

            _job.SetNestingProfile(
                PartInHoleSettings.WithEnabled(_job.NestingProfile, value),
                value ? "Uključi komad u rupi" : "Isključi komad u rupi");
            OnPropertyChanged();
            PlaceInHolesCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>
    /// Ponovno objavi odabrane strategije (rasporeda i redoslijeda). Prekidači u traci se ponovno usklade i kad je
    /// klik pokušao otpustiti već odabranu strategiju (točno jedna ostaje pritisnuta).
    /// </summary>
    public void RefreshStrategySelection()
    {
        OnPropertyChanged(nameof(SelectedArrangeStrategyId));
        OnPropertyChanged(nameof(SelectedCutOrderStrategyId));
        OnPropertyChanged(nameof(AppliedCutOrderStrategyId));
        RaiseStrategyFlags();
    }

    partial void OnSelectedCutOrderStrategyIdChanged(string value) => RaiseStrategyFlags();

    private static bool IsId(string? current, string id) => string.Equals(current, id, StringComparison.Ordinal);

    /// <summary>Prekidači redoslijeda rezanja (pritisnut = odabrano).</summary>
    public bool CutOrderIsManual => IsId(SelectedCutOrderStrategyId, "manual");

    /// <inheritdoc cref="CutOrderIsManual"/>
    public bool CutOrderIsRowByRow => IsId(SelectedCutOrderStrategyId, "row-by-row");

    /// <inheritdoc cref="CutOrderIsManual"/>
    public bool CutOrderIsZigZag => IsId(SelectedCutOrderStrategyId, "zig-zag");

    /// <inheritdoc cref="CutOrderIsManual"/>
    public bool CutOrderIsNearest => IsId(SelectedCutOrderStrategyId, "nearest-neighbor");

    /// <summary>Prekidači načina rasporeda (pritisnut = odabrano).</summary>
    public bool ArrangeIsRows => IsId(SelectedArrangeStrategyId, "inostvor.arrange.rows");

    /// <inheritdoc cref="ArrangeIsRows"/>
    public bool ArrangeIsNfp => IsId(SelectedArrangeStrategyId, "inostvor.arrange.nfp");

    /// <summary>Odabrani redoslijed razlikuje se od primijenjenog (strelice zelene).</summary>
    public bool CutOrderChangePending
        => !IsId(SelectedCutOrderStrategyId, AppliedCutOrderStrategyId);

    private void RaiseStrategyFlags()
    {
        OnPropertyChanged(nameof(CutOrderIsManual));
        OnPropertyChanged(nameof(CutOrderIsRowByRow));
        OnPropertyChanged(nameof(CutOrderIsZigZag));
        OnPropertyChanged(nameof(CutOrderIsNearest));
        OnPropertyChanged(nameof(ArrangeIsRows));
        OnPropertyChanged(nameof(ArrangeIsNfp));
        OnPropertyChanged(nameof(CutOrderChangePending));
    }

    /// <summary>Minimalna uporabiva širina prostora u rupi [mm], iz profila posla (zadano 20).</summary>
    public double PartInHoleMinSizeMm => PartInHoleSettings.MinSizeMm(_job.NestingProfile);

    /// <summary>
    /// Kad je „Komad u rupi" uključen, premješta komade lima u rupe drugih komada (poslije Presloži/Rasporedi/Popuni).
    /// Isključeno ili ništa ne stane → isti lim, <paramref name="moved"/> = 0.
    /// </summary>
    private NestedSheet RelocateIntoHoles(NestedSheet sheet, Aabb? plate, out int moved)
    {
        moved = 0;
        if (!PartInHoleEnabled || sheet.Placements.Count < 2)
        {
            return sheet;
        }

        var items = _job.Parts.ToDictionary(p => p.Part.Id);
        var contours = new Dictionary<Guid, IReadOnlyList<Contour>>();
        foreach (var placement in sheet.Placements)
        {
            if (items.TryGetValue(placement.PartId, out var item) && item.HasGeometry)
            {
                contours[placement.PartId] = item.PreviewScene.Contours;
            }
        }

        var rotations = HoleRotations();
        Aabb? usable = plate is { } p
            ? new Aabb(p.MinX + sheet.EdgeMarginMm, p.MinY + sheet.EdgeMarginMm, p.MaxX - sheet.EdgeMarginMm, p.MaxY - sheet.EdgeMarginMm)
            : null;

        var result = PartInHoleFiller.Relocate(sheet, contours, rotations, PartInHoleMinSizeMm, usable);
        if (result.PlacedTotal == 0)
        {
            return sheet;
        }

        moved = result.PlacedTotal;
        return sheet with { Placements = result.Placements };
    }

    /// <summary>
    /// Rotacije za smještaj u rupe i praznine: pretraga je skupa i raste s brojem rotacija, pa se uz više od dvije dopuštene
    /// ograničava na dvije (0° i 180° kad su dopuštene, inače prve dvije). Glavni NFP raspored koristi sve odabrane rotacije.
    /// </summary>
    private List<double> HoleRotations()
        => CapHoleRotations(_job.NestingProfile.AllowedRotations.Select(r => (double)r).ToList());

    /// <inheritdoc cref="HoleRotations"/>
    private static List<double> CapHoleRotations(IReadOnlyList<double> dopustene)
    {
        var allowed = dopustene.ToList();
        if (allowed.Count == 0)
        {
            return [0.0];
        }

        if (allowed.Count <= 2)
        {
            return allowed;
        }

        // 0° i 90° (ne 0° i 180°): 180° daje isti otisak kao 0°, a bez 90° izduženi komadi u prazninama ne mogu leći
        // (nalaz s probe: uspravni „ovali" iznad reda pločica umjesto položenih, veći škart lima).
        var chosen = allowed.Where(r => r is 0.0 or 90.0).ToList();
        return chosen.Count >= 2 ? chosen : allowed.Take(2).ToList();
    }

    /// <summary>
    /// DIJAGNOSTIKA, samo uz <c>INOSTVOR_POCKET_REPORT=1</c>: nakon rasporeda/popune mjeri koliko bi se komada dodatno uklopilo u
    /// rupe i udubine (<see cref="PartInHoleFiller.MeasureMissed"/>) i dodaje izvješće u <c>%TEMP%\inostvor-pocket-report.txt</c>.
    /// Ne mijenja raspored; radi na pozadinskoj dretvi.
    /// </summary>
    private void WritePocketReport(NestedSheet sheet, Aabb? plate)
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("INOSTVOR_POCKET_REPORT"), "1", StringComparison.Ordinal)
            || sheet.Placements.Count < 2)
        {
            return;
        }

        var items = _job.Parts.ToDictionary(p => p.Part.Id);
        var contours = new Dictionary<Guid, IReadOnlyList<Contour>>();
        var names = new Dictionary<Guid, string>();
        foreach (var placement in sheet.Placements)
        {
            if (items.TryGetValue(placement.PartId, out var item) && item.HasGeometry)
            {
                contours[placement.PartId] = item.PreviewScene.Contours;
                names[placement.PartId] = item.Part.Name;
            }
        }

        var rotations = HoleRotations();
        var minMm = PartInHoleMinSizeMm;
        Aabb? usable = plate is { } p
            ? new Aabb(p.MinX + sheet.EdgeMarginMm, p.MinY + sheet.EdgeMarginMm, p.MaxX - sheet.EdgeMarginMm, p.MaxY - sheet.EdgeMarginMm)
            : null;
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "inostvor-pocket-report.txt");

        _ = Task.Run(() =>
        {
            try
            {
                var text = PartInHoleFiller.MeasureMissed(
                    sheet, contours, rotations, minMm, usable, id => names.TryGetValue(id, out var n) ? n : id.ToString("N")[..6]);
                System.IO.File.AppendAllText(
                    path, FormattableString.Invariant($"[{DateTime.Now:HH:mm:ss}] lim {sheet.Id.ToString("N")[..6]}, komada {sheet.Placements.Count}{Environment.NewLine}{text}{Environment.NewLine}"),
                    System.Text.Encoding.UTF8);
            }
            catch (Exception ex)
            {
                System.IO.File.AppendAllText(path, "Greška mjerenja: " + ex.Message + Environment.NewLine);
            }
        });
    }

    private static string RelocatedSuffix(int moved)
        => moved > 0 ? string.Create(CultureInfo.InvariantCulture, $" U rupe je premješteno: {moved}.") : string.Empty;

    /// <summary>
    /// Naredba je dostupna kad je lim otvoren, nema rasporeda u tijeku i ima što raditi: preostali komadi iz trake ILI
    /// barem dva komada na limu (već složeni komadi mogu se premjestiti u rupe drugih komada).
    /// </summary>
    public bool CanPlaceInHoles()
        => !IsArranging && OpenSheet is { } sheet && _job.NestingLayout is not null
        && (OpenSheetParts.Any(p => p.Placed < p.Required) || sheet.Placements.Count >= 2);

    /// <summary>
    /// Popuni rupe: (1) već složene nezaključane komade premjesti u rupe drugih komada na limu, (2) preostale komade iz trake
    /// smjesti u rupe i praznine. Sve je JEDAN korak povijesti (Undo vraća prijašnji lim); nema promjene kad ništa ne stane.
    /// Poruka uvijek kaže što se dogodilo.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanPlaceInHoles))]
    private void PlaceInHoles()
    {
        if (OpenSheet is not { } sheet || _job.NestingLayout is not { } layout)
        {
            return;
        }

        var items = _job.Parts.ToDictionary(p => p.Part.Id);
        var contours = new Dictionary<Guid, IReadOnlyList<Contour>>();
        foreach (var placement in sheet.Placements)
        {
            if (items.TryGetValue(placement.PartId, out var host) && host.HasGeometry)
            {
                contours[placement.PartId] = host.PreviewScene.Contours;
            }
        }

        var rotations = HoleRotations();
        Aabb? usable = OpenSheetBounds is { } plate
            ? new Aabb(
                plate.MinX + sheet.EdgeMarginMm,
                plate.MinY + sheet.EdgeMarginMm,
                plate.MaxX - sheet.EdgeMarginMm,
                plate.MaxY - sheet.EdgeMarginMm)
            : null;

        // 1. Već složeni komadi u rupe drugih komada (zaključani i zrcaljeni ostaju na mjestu).
        var current = sheet;
        var moved = 0;
        if (current.Placements.Count >= 2)
        {
            var rel = PartInHoleFiller.Relocate(current, contours, rotations, PartInHoleMinSizeMm, usable);
            if (rel.PlacedTotal > 0)
            {
                moved = rel.PlacedTotal;
                current = current with { Placements = rel.Placements };
            }
        }

        // 2. Preostali komadi iz trake u rupe i praznine (između komada i uz rub lima).
        var remaining = OpenSheetParts.Where(p => p.Placed < p.Required && p.Item.HasGeometry).ToList();
        var added = 0;
        var gaps = 0;
        var budget = false;
        if (remaining.Count > 0)
        {
            var candidates = remaining
                .Select(p => new PartInHoleCandidate(p.Item.Part.Id, p.Item.PreviewScene.Contours, p.Required - p.Placed))
                .ToList();
            foreach (var c in candidates)
            {
                contours[c.PartId] = c.Contours;
            }

            var result = PartInHoleFiller.Fill(current, contours, candidates, rotations, PartInHoleMinSizeMm, usable, includeGaps: true);
            budget = result.BudgetExhausted;
            if (result.PlacedTotal > 0)
            {
                added = result.PlacedTotal;
                gaps = result.GapPlaced;
                current = current with { Placements = result.Placements };
            }
        }

        if (moved == 0 && added == 0)
        {
            ArrangeStatus = budget
                ? "Pretraga rupa i praznina je prekinuta na granici broja provjera; ništa nije promijenjeno."
                : remaining.Count > 0
                    ? "Nijedan komad ne stane ni u rupe ni u praznine između komada (uz razmak lima). Ništa nije promijenjeno."
                    : "Nijedan složeni komad ne stane u rupe drugih komada (uz razmak lima). Ništa nije promijenjeno.";
            return;
        }

        ReplaceSheet(
            layout,
            current,
            countsChanged: added > 0,
            description: FormattableString.Invariant($"Popuni rupe (premješteno {moved}, dodano {added})"));

        ArrangeStatus = string.Create(
            CultureInfo.InvariantCulture,
            $"Premješteno u rupe: {moved}. Dodano iz trake: {added} (u rupe: {added - gaps}, u praznine: {gaps}). Komadi u rupama režu se prije komada u čijoj su rupi. Undo vraća prijašnji raspored.")
            + (budget ? " Pretraga je stala na granici broja provjera; moguće je da je dio ostao." : string.Empty);
    }
}
