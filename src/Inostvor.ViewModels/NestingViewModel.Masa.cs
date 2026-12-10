using System.Globalization;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;

namespace Inostvor.ViewModels;

/// <summary>
/// Mase i ostatak otvorenog lima: neto pozicije, korisni ostatak (iza zadnjeg reza), otpad i cijeli lim.
/// Masa = površina × debljina × gustoća; otpad = lim − pozicije − ostatak.
/// </summary>
public sealed partial class NestingViewModel
{
    /// <summary>
    /// Gustoća [kg/m³] iz tehnologije za materijal i debljinu grupe (prvi kandidat, kao margina i razmak).
    /// <c>null</c> = nije zadana — mase se NE računaju (bez pogađanja po nazivu).
    /// </summary>
    private double? DensityKgPerM3For(string material, double thicknessMm)
    {
        var kandidati = TechnologyProfileLookup.Find(_job.Technologies, material, thicknessMm);
        return kandidati.Select(t => t.DensityKgPerM3).FirstOrDefault(d => d is > 0.0);
    }

    /// <summary>Masa [kg] = površina [mm²] × debljina [mm] × gustoća [kg/m³] / 10⁹.</summary>
    private static double MassKg(double areaMm2, double thicknessMm, double densityKgPerM3)
        => areaMm2 * thicknessMm * densityKgPerM3 / 1.0e9;

    /// <summary>Površina korisnog ostatka otvorenog lima [mm²] (0 bez ostatka).</summary>
    public double OpenSheetRemnantAreaMm2
    {
        get
        {
            return OpenSheetRemnantPlan().AreaMm2;
        }
    }

    /// <summary>Postavke ostatka iz otvorenog lima kao pravila za izračun.</summary>
    private static RemnantOptions RemnantOptionsOf(NestedSheet s) => new()
    {
        OffsetMm = s.RemnantOffsetMm,
        MinWidthMm = s.RemnantMinWidthMm,
        MinStripXMm = s.RemnantMinStripXMm,
        MinStripYMm = s.RemnantMinStripYMm,
        CornerRadiusMm = s.RemnantCornerRadiusMm,
        ManualPath = s.RemnantPath,
        IncludeCutInGCode = s.RemnantCutInGCode,
    };

    private RemnantPlan OpenSheetRemnantPlan()
        => OpenSheet is { } open ? RemnantPlanFor(open.RemnantMode, RemnantOptionsOf(open)) : RemnantPlan.Empty;

    private RemnantPlan RemnantPlanFor(RemnantMode mode, RemnantOptions options)
    {
        if (OpenSheetBounds is not { } sheet
            || (OpenSheetPlacements.Count == 0 && mode != RemnantMode.Manual))
        {
            return RemnantPlan.Empty;
        }

        return RemnantGeometry.Plan(
            mode, sheet.Width, sheet.Height,
            [.. OpenSheetPlacements.Select(p => p.Placement.BoundingBox)], options);
    }

    // Neprimijenjeni pretpregled reza ostatka (dijalog „Ostatak" je otvoren): crta se na limu, ali se NE sprema,
    // ne ulazi u povijest, G-kod ni izračun ostatka. Primijeni ga zamjenjuje stvarnom postavkom; zatvaranje briše.
    private (RemnantMode Mode, RemnantOptions Options)? _remnantPreview;

    /// <summary>Prikaži neprimijenjeni scenarij ostatka na limu (interaktivni pretpregled iz dijaloga).</summary>
    public void SetRemnantPreview(RemnantMode mode, RemnantOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _remnantPreview = (mode, options);
        PlacementsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Ukloni pretpregled: lim opet prikazuje samo primijenjenu liniju.</summary>
    public void ClearRemnantPreview()
    {
        if (_remnantPreview is null)
        {
            return;
        }

        _remnantPreview = null;
        PlacementsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Linije zadnjih rezova za koristan ostatak otvorenog lima (od ruba do ruba) ili <c>null</c> kad ostatka nema.</summary>
    public IReadOnlyList<IReadOnlyList<Inostvor.Kernel.Primitives.Point2>>? OpenSheetRemnantLines
    {
        get
        {
            var plan = _remnantPreview is { } preview
                ? RemnantPlanFor(preview.Mode, preview.Options)
                : OpenSheetRemnantPlan();
            return plan.CutLines.Count > 0 ? plan.CutLines : null;
        }
    }

    /// <summary>Trenutni scenarij ostatka otvorenog lima (za dijalog).</summary>
    public RemnantMode GetRemnantMode() => OpenSheet?.RemnantMode ?? RemnantMode.None;

    /// <summary>Trenutna pravila ostatka otvorenog lima (za dijalog).</summary>
    public RemnantOptions GetRemnantOptions() => OpenSheet is { } s ? RemnantOptionsOf(s) : new RemnantOptions();

    /// <summary>Ostatak se uređuje kad je lim otvoren i ništa se ne raspoređuje.</summary>
    public bool CanEditRemnant => OpenSheet is not null && !IsArranging;

    /// <summary>Primijeni scenarij i pravila ostatka na otvoreni lim. Jedan korak povijesti; bez promjene nema koraka.</summary>
    public void ApplyRemnantSettings(RemnantMode mode, RemnantOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!CanEditRemnant || OpenSheet is not { } sheet || _job.NestingLayout is not { } layout)
        {
            return;
        }

        static double NonNegative(double v) => double.IsFinite(v) ? Math.Max(0.0, v) : 0.0;

        var hadPreview = _remnantPreview is not null;
        _remnantPreview = null; // primijenjena postavka zamjenjuje pretpregled (stara linija nestaje, nova ostaje)

        var updated = sheet with
        {
            RemnantMode = mode,
            RemnantOffsetMm = NonNegative(options.OffsetMm),
            RemnantMinWidthMm = NonNegative(options.MinWidthMm),
            RemnantMinStripXMm = NonNegative(options.MinStripXMm),
            RemnantMinStripYMm = NonNegative(options.MinStripYMm),
            RemnantCornerRadiusMm = NonNegative(options.CornerRadiusMm),
            RemnantPath = options.ManualPath,
            RemnantCutInGCode = options.IncludeCutInGCode,
        };

        if (updated == sheet)
        {
            if (hadPreview)
            {
                PlacementsChanged?.Invoke(this, EventArgs.Empty); // pretpregled je isti kao primijenjeno: samo ponovno iscrtaj
            }

            return;
        }

        ReplaceSheet(layout, updated, countsChanged: false, description: "Koristan ostatak lima");
        OnPropertyChanged(nameof(OpenSheetMassLabel));
        OnPropertyChanged(nameof(OpenSheetUtilizationWithoutRemnantLabel));

        // Rez ostatka je zadnja operacija programa: putanja (vrijeme, duljina, G-code) se preračuna.
        RebuildSheetToolpath();
        PlacementsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Prostoručna polilinija reza (točke redom, koordinate lima): postavlja scenarij <see cref="RemnantMode.Manual"/>.
    /// Krajevi se produžuju do ruba lima, višak izvan lima se odreže.
    /// </summary>
    public void SetRemnantManualPath(IReadOnlyList<Inostvor.Kernel.Primitives.Point2> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        var current = GetRemnantOptions();
        ApplyRemnantSettings(
            RemnantMode.Manual,
            new RemnantOptions
            {
                OffsetMm = current.OffsetMm,
                MinWidthMm = current.MinWidthMm,
                MinStripXMm = current.MinStripXMm,
                MinStripYMm = current.MinStripYMm,
                CornerRadiusMm = current.CornerRadiusMm,
                IncludeCutInGCode = current.IncludeCutInGCode,
                ManualPath = [.. points],
            });
    }

    /// <summary>Broj ponavljanja otvorenog lima za izvještaj (zadano 1).</summary>
    public int OpenSheetRepeatCount => Math.Max(1, OpenSheet?.RepeatCount ?? 1);

    /// <summary>Postavi broj ponavljanja otvorenog lima (najmanje 1). Jedan korak povijesti; bez promjene nema koraka.</summary>
    public void SetOpenSheetRepeatCount(int count)
    {
        if (OpenSheet is not { } sheet || _job.NestingLayout is not { } layout)
        {
            return;
        }

        var value = Math.Clamp(count, 1, 100000);
        if (value == sheet.RepeatCount)
        {
            return;
        }

        ReplaceSheet(layout, sheet with { RepeatCount = value }, countsChanged: false, description: "Broj ponavljanja lima");
        OnPropertyChanged(nameof(OpenSheetRepeatCount));
    }

    /// <summary>
    /// Podaci za A4 izvještaj rezanja OTVORENOG lima (<c>null</c> bez lima ili bez komada). <paramref name="jobName"/> i
    /// <paramref name="printedAt"/> dolaze od pozivatelja (naziv posla i trenutak ispisa).
    /// </summary>
    public Inostvor.Rendering.Report.CuttingReport? BuildCuttingReport(string jobName, DateTime printedAt, byte[]? logo = null)
    {
        ArgumentNullException.ThrowIfNull(jobName);
        if (OpenSheet is not { } sheet || OpenSheetBounds is not { } bounds || OpenSheetGroupKey is not { } key
            || OpenSheetPlacements.Count == 0)
        {
            return null;
        }

        var density = DensityKgPerM3For(key.Material, key.ThicknessMm);
        double? Mass(double areaMm2) => density is { } d ? MassKg(areaMm2, key.ThicknessMm, d) : null;

        var parts = new List<Inostvor.Rendering.Report.CuttingReportPart>();
        foreach (var placed in OpenSheetPlacements.OrderBy(p => p.CutOrder))
        {
            var transform = new PlacementTransform(placed.Placement);
            var contours = placed.Item.PreviewScene.Contours.Select(transform.Apply).ToList();
            var area = SheetMetalArea.Net(placed.Item.PreviewScene.Contours);
            var box = PlacementOrientation.Bounds(placed.Placement, placed.Item.PreviewScene.Contours) ?? placed.Placement.BoundingBox;
            parts.Add(new Inostvor.Rendering.Report.CuttingReportPart(
                placed.CutOrder, placed.Item.Part.Name, box.Width, box.Height, area, Mass(area), contours));
        }

        var siblings = SiblingSheets();
        var position = siblings.FindIndex(s => s.Id == sheet.Id);
        var label = siblings.Count > 1 && position >= 0
            ? string.Create(CultureInfo.InvariantCulture, $"Lim {position + 1} od {siblings.Count}")
            : "Lim 1";

        var metal = OpenSheetMetalAreaMm2;
        var sheetArea = bounds.Width * bounds.Height;
        var remnantArea = OpenSheetRemnantAreaMm2;
        var partsMass = Mass(metal);
        var sheetMass = Mass(sheetArea);
        double? remnantMass = null;
        if (density is not null)
        {
            remnantMass = remnantArea > 0.0 ? Mass(remnantArea) : 0.0;
        }
        double? scrap = partsMass is { } pm && sheetMass is { } sm ? Math.Max(0.0, sm - pm - (remnantMass ?? 0.0)) : null;
        var usable = sheetArea - remnantArea;

        // Putanja se u izvještaj uključuje samo ako je za ovaj lim izričito izrađena („Kreiraj putanju").
        var program = sheet.PathCreated ? SheetToolpath : null;
        var between = program?.Rapids.Where(r => r.Kind == Inostvor.Core.Model.Toolpath.RapidKind.BetweenParts).Sum(r => r.Length) ?? 0.0;
        var matching = TechnologyProfileLookup.Find(_job.Technologies, key.Material, key.ThicknessMm);
        var technology = matching.Count > 0 ? matching[0] : null;

        return new Inostvor.Rendering.Report.CuttingReport
        {
            JobName = jobName,
            SheetLabel = label,
            RepeatCount = Math.Max(1, sheet.RepeatCount),
            SheetWidthMm = bounds.Width,
            SheetHeightMm = bounds.Height,
            Material = key.Material,
            ThicknessMm = key.ThicknessMm,
            Machine = OpenSheetPlacements.Select(p => p.Item.MachineName).FirstOrDefault(n => !string.IsNullOrEmpty(n)) ?? "—",
            Technology = technology?.Name ?? "",
            PrintedAt = printedAt,
            Parts = parts,
            RemnantLines = OpenSheetRemnantLines ?? [],
            TotalTimeSeconds = program?.Statistics.TotalTimeSeconds,
            PierceCount = program?.Statistics.PierceCount ?? 0,
            CutLengthMm = program?.Statistics.CutLength ?? 0.0,
            RapidLengthMm = program?.Statistics.RapidLength ?? 0.0,
            EmptyTravelMm = between,
            PartsMassKg = partsMass,
            RemnantMassKg = remnantMass,
            ScrapMassKg = scrap,
            SheetMassKg = sheetMass,
            UtilizationPercent = sheetArea > 0.0 ? Math.Clamp(metal / sheetArea, 0.0, 1.0) * 100.0 : 0.0,
            UtilizationWithoutRemnantPercent = remnantArea > 0.0 && usable > 0.0 ? Math.Clamp(metal / usable, 0.0, 1.0) * 100.0 : null,
            RemnantAreaMm2 = remnantArea,
            LogoImage = logo,
        };
    }

    /// <summary>
    /// Izvještaj cijelog JOB-a: izvještaj SVAKOG lima rasporeda (poredano po stroju, materijalu, debljini) i rekapitulacija pozicija —
    /// traženo / složeno, na kojim limovima, i što (ako išta) ostaje nerezano. Neklasificirane pozicije i pozicije bez geometrije
    /// ulaze u popis kao nesložene. Lim se za izradu privremeno otvara, pa se na kraju vraća otvoren onaj koji je bio otvoren.
    /// </summary>
    public Inostvor.Rendering.Report.JobReport BuildJobReport(string jobName, DateTime printedAt, byte[]? logo = null)
    {
        ArgumentNullException.ThrowIfNull(jobName);
        var layoutSheets = _job.NestingLayout?.Sheets ?? [];
        var originalId = OpenSheet?.Id;

        var built = new List<(ManufacturingGroupKey Key, NestedSheet Sheet, Inostvor.Rendering.Report.CuttingReport Report)>();
        foreach (var sheet in layoutSheets.Where(s => s.Placements.Count > 0))
        {
            if (!OpenSheetById(sheet.Id))
            {
                continue;
            }

            if (OpenSheetGroupKey is { } key && BuildCuttingReport(jobName, printedAt, logo) is { } report)
            {
                built.Add((key, sheet, report));
            }
        }

        if (originalId is { } restore)
        {
            OpenSheetById(restore);
        }

        var ordered = built
            .OrderBy(b => b.Report.Machine, StringComparer.OrdinalIgnoreCase)
            .ThenBy(b => b.Report.Material, StringComparer.OrdinalIgnoreCase)
            .ThenBy(b => b.Report.ThicknessMm)
            .ToList();

        var positions = new List<Inostvor.Rendering.Report.JobReportPosition>();
        var groups = new List<Inostvor.Rendering.Report.JobReportGroup>();
        foreach (var group in Groups)
        {
            var key = group.Key;
            var stockIds = _job.Sheets
                .Where(s => string.Equals(s.Material.Trim(), key.Material, StringComparison.Ordinal) && s.ThicknessMm.Equals(key.ThicknessMm))
                .Select(s => s.Id)
                .ToHashSet();
            var groupSheets = layoutSheets.Where(s => s.MachineId == key.MachineId && stockIds.Contains(s.SheetStockId)).ToList();
            var machine = group.Parts.Select(p => p.Item.MachineName).FirstOrDefault(n => !string.IsNullOrEmpty(n)) ?? "—";

            var required = 0;
            var placed = 0;
            foreach (var part in group.Parts)
            {
                var need = part.Item.Part.Quantity;
                if (need <= 0)
                {
                    continue;
                }

                var perSheet = new List<string>();
                var total = 0;
                foreach (var entry in ordered.Where(b => b.Key == key))
                {
                    var count = entry.Sheet.Placements.Count(p => p.PartId == part.Item.Part.Id);
                    if (count == 0)
                    {
                        continue;
                    }

                    total += count;
                    var repeat = Math.Max(1, entry.Sheet.RepeatCount);
                    var text = string.Create(CultureInfo.InvariantCulture, $"{entry.Report.SheetLabel}: {count}");
                    if (repeat > 1)
                    {
                        text += string.Create(CultureInfo.InvariantCulture, $" (×{repeat})");
                    }

                    perSheet.Add(text);
                }

                required += need;
                placed += total;
                positions.Add(new Inostvor.Rendering.Report.JobReportPosition(
                    part.Item.Part.Name, machine, key.Material, key.ThicknessMm, need, total,
                    perSheet.Count == 0 ? "—" : string.Join(" · ", perSheet)));
            }

            var groupReports = ordered.Where(b => b.Key == key).Select(b => b.Report).ToList();
            double? time = groupReports.Count > 0 && groupReports.All(r => r.TotalTimeSeconds is not null)
                ? groupReports.Sum(r => r.TotalTimeSeconds!.Value * r.RepeatCount)
                : null;
            double? partsMass = groupReports.Count > 0 && groupReports.All(r => r.PartsMassKg is not null)
                ? groupReports.Sum(r => r.PartsMassKg!.Value * r.RepeatCount)
                : null;
            double? sheetsMass = groupReports.Count > 0 && groupReports.All(r => r.SheetMassKg is not null)
                ? groupReports.Sum(r => r.SheetMassKg!.Value * r.RepeatCount)
                : null;
            groups.Add(new Inostvor.Rendering.Report.JobReportGroup(
                machine, key.Material, key.ThicknessMm, groupSheets.Count, required, placed, time, partsMass, sheetsMass));
        }

        foreach (var part in Unclassified)
        {
            if (part.Item.Part.Quantity > 0)
            {
                positions.Add(new Inostvor.Rendering.Report.JobReportPosition(
                    part.Item.Part.Name,
                    string.IsNullOrEmpty(part.Reason) ? "nije klasificirano" : "nije klasificirano: " + part.Reason,
                    string.Empty, 0.0, part.Item.Part.Quantity, 0, "—"));
            }
        }

        return new Inostvor.Rendering.Report.JobReport
        {
            JobName = jobName,
            PrintedAt = printedAt,
            LogoImage = logo,
            Groups = groups,
            Positions = positions,
            Sheets = [.. ordered.Select(b => b.Report)],
        };
    }

    /// <summary>
    /// Zadnji rez: linija(e) ostatka, od ruba do ruba, kao POSLJEDNJA operacija programa lima — ulazi u G-code, vrijeme,
    /// duljinu reza i simulaciju. Samo kad je ostatak odabran i rez uključen (<see cref="NestedSheet.RemnantCutInGCode"/>).
    /// Operacija nosi <c>PlacementId = Guid.Empty</c> (nije komad); post je obrađuje kao i svaku drugu.
    /// </summary>
    private SheetProgram WithRemnantCut(SheetProgram program)
    {
        if (OpenSheet is not { RemnantMode: not RemnantMode.None, RemnantCutInGCode: true }
            || program.Operations.Count == 0)
        {
            return program;
        }

        var plan = OpenSheetRemnantPlan();
        if (plan.CutLines.Count == 0)
        {
            return program;
        }

        var technology = program.Operations[0].Toolpath.Technology;
        var sequences = new List<Inostvor.Core.Model.Toolpath.CutSequence>();
        foreach (var line in plan.CutLines)
        {
            var moves = new List<Inostvor.Core.Model.Toolpath.CutMove>();
            for (var i = 0; i + 1 < line.Count; i++)
            {
                if (line[i].DistanceTo(line[i + 1]) < 1e-6)
                {
                    continue;
                }

                moves.Add(new Inostvor.Core.Model.Toolpath.CutMove(
                    new Inostvor.Kernel.Primitives.LineSeg(line[i], line[i + 1]),
                    Inostvor.Core.Model.Toolpath.MoveKind.Cut,
                    technology.FeedRate));
            }

            if (moves.Count > 0)
            {
                sequences.Add(new Inostvor.Core.Model.Toolpath.CutSequence(-1, line[0], moves));
            }
        }

        if (sequences.Count == 0)
        {
            return program;
        }

        var rapids = SheetToolpathBuilder.ChainRapids(sequences);
        var cutLength = sequences.Sum(q => q.CutLength);
        var cutTime = sequences.Sum(q => q.Moves.Sum(m => m.Duration));
        var rapidLength = rapids.Sum(r => r.Length);
        var rapidTime = technology.RapidRate > 0.0 ? rapidLength / technology.RapidRate * 60.0 : 0.0;
        var statistics = new Inostvor.Core.Model.Toolpath.ToolpathStatistics(
            cutLength, rapidLength, cutTime, rapidTime, sequences.Sum(q => q.PierceTime), sequences.Count);

        var operations = new List<ISheetOperation>(program.Operations)
        {
            new PlacementOperation
            {
                PlacementId = Guid.Empty,
                Toolpath = new Inostvor.Core.Model.Toolpath.ToolpathProgram(sequences, rapids, technology, statistics),
            },
        };

        return program with { Operations = operations, Statistics = SheetToolpathBuilder.Aggregate(operations) };
    }

    /// <summary>
    /// Mase otvorenog lima, npr. „Pozicije 12,4 kg · Ostatak 5,0 kg · Otpad 3,3 kg · Lim 20,7 kg".
    /// Ostatak se ispisuje samo kad postoji. Prazno bez lima ili komada.
    /// </summary>
    public string OpenSheetMassLabel
    {
        get
        {
            if (OpenSheetBounds is not { } sheet || OpenSheetGroupKey is not { } key || OpenSheetPlacements.Count == 0)
            {
                return "";
            }

            if (DensityKgPerM3For(key.Material, key.ThicknessMm) is not { } gustoca)
            {
                return "Gustoća materijala nije zadana (Biblioteka tehnologija) — mase se ne računaju.";
            }

            var pozicije = MassKg(OpenSheetMetalAreaMm2, key.ThicknessMm, gustoca);
            var lim = MassKg(sheet.Width * sheet.Height, key.ThicknessMm, gustoca);
            var ostatakMm2 = OpenSheetRemnantAreaMm2;
            var ostatak = MassKg(ostatakMm2, key.ThicknessMm, gustoca);
            var otpad = Math.Max(0.0, lim - pozicije - ostatak);
            var ostatakTekst = ostatakMm2 > 0.0
                ? string.Create(CultureInfo.InvariantCulture, $" · Ostatak {ostatak:0.0} kg")
                : string.Empty;
            return string.Create(CultureInfo.InvariantCulture,
                $"Pozicije {pozicije:0.0} kg{ostatakTekst} · Otpad {otpad:0.0} kg · Lim {lim:0.0} kg");
        }
    }

    /// <summary>Neto iskoristivost bez ostatka: pozicije / (lim − ostatak). Prazno kad ostatka nema.</summary>
    public string OpenSheetUtilizationWithoutRemnantLabel
    {
        get
        {
            var ostatak = OpenSheetRemnantAreaMm2;
            if (ostatak <= 0.0 || OpenSheetBounds is not { } sheet)
            {
                return "";
            }

            var koristan = (sheet.Width * sheet.Height) - ostatak;
            var net = koristan > 0.0 ? Math.Clamp(OpenSheetMetalAreaMm2 / koristan, 0.0, 1.0) : 0.0;
            return string.Create(CultureInfo.InvariantCulture, $"Iskoristivost bez ostatka {net * 100.0:0.0} %");
        }
    }

}
