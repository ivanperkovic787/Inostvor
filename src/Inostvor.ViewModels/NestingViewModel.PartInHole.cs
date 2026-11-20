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

        var chosen = allowed.Where(r => r is 0.0 or 180.0).ToList();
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
                    path, FormattableString.Invariant($"[{DateTime.Now:HH:mm:ss}]{Environment.NewLine}{text}{Environment.NewLine}"));
            }
            catch (Exception ex)
            {
                System.IO.File.AppendAllText(path, "Greška mjerenja: " + ex.Message + Environment.NewLine);
            }
        });
    }

    private static string RelocatedSuffix(int moved)
        => moved > 0 ? string.Create(CultureInfo.InvariantCulture, $" U rupe je premješteno: {moved}.") : string.Empty;

    /// <summary>Naredba je dostupna kad je opcija uključena, lim otvoren i nema rasporeda u tijeku.</summary>
    public bool CanPlaceInHoles()
        => !IsArranging && OpenSheet is not null && _job.NestingLayout is not null
        && OpenSheetParts.Any(p => p.Placed < p.Required);

    /// <summary>
    /// Smjesti preostale komade (iz trake lima) u rupe postavljenih komada. Nema promjene i nema koraka povijesti kad
    /// ništa ne stane; poruka uvijek kaže što se dogodilo.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanPlaceInHoles))]
    private void PlaceInHoles()
    {
        if (OpenSheet is not { } sheet || _job.NestingLayout is not { } layout)
        {
            return;
        }

        var remaining = OpenSheetParts.Where(p => p.Placed < p.Required).ToList();
        if (remaining.Count == 0)
        {
            ArrangeStatus = "Nema preostalih komada za smještaj u rupe.";
            return;
        }

        // Konture domaćina (komadi na limu) i kandidata (preostale pozicije).
        var items = _job.Parts.ToDictionary(p => p.Part.Id);
        var contours = new Dictionary<Guid, IReadOnlyList<Contour>>();
        foreach (var placement in sheet.Placements)
        {
            if (items.TryGetValue(placement.PartId, out var host))
            {
                contours[placement.PartId] = host.PreviewScene.Contours;
            }
        }

        var candidates = remaining
            .Where(p => p.Item.HasGeometry)
            .Select(p => new PartInHoleCandidate(p.Item.Part.Id, p.Item.PreviewScene.Contours, p.Required - p.Placed))
            .ToList();
        if (candidates.Count == 0)
        {
            ArrangeStatus = "Preostale pozicije nemaju geometriju za smještaj.";
            return;
        }

        var rotations = HoleRotations();

        Aabb? usable = OpenSheetBounds is { } plate
            ? new Aabb(
                plate.MinX + sheet.EdgeMarginMm,
                plate.MinY + sheet.EdgeMarginMm,
                plate.MaxX - sheet.EdgeMarginMm,
                plate.MaxY - sheet.EdgeMarginMm)
            : null;

        // Rupe postavljenih komada I slobodne praznine između komada (i uz rub lima).
        var result = PartInHoleFiller.Fill(sheet, contours, candidates, rotations, PartInHoleMinSizeMm, usable, includeGaps: true);
        if (result.PlacedTotal == 0)
        {
            ArrangeStatus = result.BudgetExhausted
                ? "Pretraga rupa i praznina je prekinuta na granici broja provjera; ništa nije smješteno."
                : "Nijedan preostali komad ne stane ni u rupe ni u praznine između komada (uz razmak lima).";
            return;
        }

        ReplaceSheet(
            layout,
            sheet with { Placements = result.Placements },
            countsChanged: true,
            description: FormattableString.Invariant($"Komadi u rupama i prazninama ({result.PlacedTotal})"));

        var inHoles = result.PlacedTotal - result.GapPlaced;
        ArrangeStatus = string.Create(
            CultureInfo.InvariantCulture,
            $"Smješteno: {result.PlacedTotal} (u rupe: {inHoles}, u praznine: {result.GapPlaced}). Komadi u rupama režu se prije komada u čijoj su rupi, komadi u prazninama na kraju.")
            + (result.BudgetExhausted ? " Pretraga je stala na granici broja provjera; moguće je da je dio ostao." : string.Empty);
    }
}
