using System.Globalization;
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
            if (OpenSheet is not { } open || OpenSheetBounds is not { } sheet || OpenSheetPlacements.Count == 0)
            {
                return 0.0;
            }

            return RemnantGeometry.Area(
                open.RemnantMode, sheet.Width, sheet.Height,
                [.. OpenSheetPlacements.Select(p => p.Placement.BoundingBox)], open.RemnantOffsetMm);
        }
    }

    /// <summary>Linija zadnjeg reza za koristan ostatak otvorenog lima (od ruba do ruba) ili <c>null</c> kad ostatka nema.</summary>
    public IReadOnlyList<Inostvor.Kernel.Primitives.Point2>? OpenSheetRemnantLine
    {
        get
        {
            if (OpenSheet is not { } open || OpenSheetBounds is not { } sheet || OpenSheetPlacements.Count == 0)
            {
                return null;
            }

            var line = RemnantGeometry.CutLine(
                open.RemnantMode, sheet.Width, sheet.Height,
                [.. OpenSheetPlacements.Select(p => p.Placement.BoundingBox)], open.RemnantOffsetMm);
            return line.Count >= 2 ? line : null;
        }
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

    /// <summary>Indeks scenarija ostatka (0 = bez, 1 = okomita, 2 = vodoravna, 3 = L, 4 = stepenasta) za birač u Svojstvima lima.</summary>
    public int SheetRemnantModeIndex
    {
        get => OpenSheet is { } s ? (int)s.RemnantMode : 0;
        set
        {
            if (value < 0 || value > (int)RemnantMode.Stepped
                || OpenSheet is not { } sheet || _job.NestingLayout is not { } layout
                || (int)sheet.RemnantMode == value)
            {
                return;
            }

            ReplaceSheet(layout, sheet with { RemnantMode = (RemnantMode)value }, countsChanged: false, description: "Koristan ostatak lima");
            OnPropertyChanged();
            OnPropertyChanged(nameof(OpenSheetMassLabel));
            OnPropertyChanged(nameof(OpenSheetUtilizationWithoutRemnantLabel));
        }
    }
}
