using System.Globalization;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;

namespace Inostvor.Core.Services;

/// <summary>Ulaz u <see cref="SheetGCodeReadinessEvaluator"/> — lim i živo stanje posla oko njega.</summary>
public sealed record SheetGCodeReadinessInput
{
    public required NestedSheet Sheet { get; init; }

    /// <summary>Pozicije posla po <c>Part.Id</c>. Placement koji ovdje nema para je zalutao.</summary>
    public required IReadOnlyDictionary<Guid, Part> Parts { get; init; }

    /// <summary>Rezultati obrade po <c>Part.Id</c> — izvor putanje koju će komponirati composer.</summary>
    public required IReadOnlyDictionary<Guid, PartResult> Results { get; init; }
}

/// <summary>Ishod provjere. <see cref="Machine"/> je popunjen SAMO kad je lim spreman.</summary>
public sealed record SheetGCodeReadiness
{
    public required bool Ready { get; init; }

    /// <summary>Konkretan razlog blokade, spreman za prikaz. Prazno kad je lim spreman.</summary>
    public string BlockedReason { get; init; } = "";

    /// <summary>
    /// Snapshot stroja kojim se lim reže — uzet IZ DIJELA (<c>Part.Machine</c>), nikad iz biblioteke.
    /// Popunjen tek kad je dokazano da su svi snapshoti na limu proizvodno isti.
    /// </summary>
    public MachineProfile? Machine { get; init; }
}

/// <summary>
/// N4 gate: smije li se za ovaj lim uopće generirati G-kod. Zrcalo <see cref="ReadyForGCodeEvaluator"/>-a za
/// Single Part — isti oblik (ulaz → ishod), bez novog validacijskog okvira.
///
/// SVE ILI NIŠTA: jedan neispravan placement blokira CIJELI lim. Nema „izvezi što možeš" — polovičan program
/// je gori ishod od nijednog, jer stroj ne zna da mu nešto nedostaje.
///
/// STOJI PRIJE <c>Compose</c>: composer BACA na placement bez rezultata, pa bi bez gatea jedina obrana bila
/// iznimka u UI-ju.
///
/// AUTORITET STROJA (odluka Ivana, N4): <c>NestedSheet.MachineId</c> kaže koji stroj lim OČEKUJE, a stvarni
/// <see cref="MachineProfile"/> dolazi iz <c>Part.Machine</c> snapshota. Biblioteka strojeva se NE čita — tako
/// isti dio daje isti G-kod bez obzira generira li se sam ili kao dio lima (nalaz 10.8).
/// </summary>
public static class SheetGCodeReadinessEvaluator
{
    public static SheetGCodeReadiness Evaluate(SheetGCodeReadinessInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var sheet = input.Sheet;

        if (sheet.Placements.Count == 0)
        {
            return Blocked("Na limu nema nijedne postavljene pozicije.");
        }

        if (sheet.MachineId == Guid.Empty)
        {
            return Blocked("Lim nema određen stroj.");
        }

        MachineProfile? machine = null;

        foreach (var placement in sheet.Placements)
        {
            if (!input.Parts.TryGetValue(placement.PartId, out var part))
            {
                return Blocked("Na limu stoji pozicija koja više ne postoji u poslu.");
            }

            if (part.Machine is null || part.Machine.Id != sheet.MachineId)
            {
                return Blocked(string.Create(
                    CultureInfo.InvariantCulture, $"Pozicija {part.Name} pripada drugom stroju od lima."));
            }

            if (!input.Results.TryGetValue(placement.PartId, out var result)
                || !result.HasToolpath
                || result.Toolpaths.Count == 0)
            {
                return Blocked(string.Create(
                    CultureInfo.InvariantCulture, $"Pozicija {part.Name} nema izrađenu putanju reza."));
            }

            if (!TechnologyCompatibility.IsCompatible(part))
            {
                return Blocked(string.Create(
                    CultureInfo.InvariantCulture,
                    $"Pozicija {part.Name}: tehnologija ne odgovara materijalu i debljini."));
            }

            // Prvi snapshot postaje mjerilo; svaki sljedeći mora mu biti proizvodno jednak. NE bira se
            // „jedan od njih" kad se raziđu — razilaženje je stanje koje operater mora razriješiti.
            if (machine is null)
            {
                machine = part.Machine;
            }
            else if (!MachineProduction.AreEquivalent(machine, part.Machine))
            {
                return Blocked("Strojevi na limu nisu međusobno usklađeni — ponovno odaberi stroj za pozicije.");
            }
        }

        return new SheetGCodeReadiness { Ready = true, Machine = machine };
    }

    private static SheetGCodeReadiness Blocked(string reason)
        => new() { Ready = false, BlockedReason = reason };
}
