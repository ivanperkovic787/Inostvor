using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;

namespace Inostvor.Core.Services;

/// <summary>
/// Komponira SheetProgram po limu (ADR-012): za svaki placement uzme toolpath dijela (lookup po
/// PartId — NEOVISNO o redoslijedu ulaza), transformira na poziciju i doda kao operaciju.
/// Redoslijed operacija = redoslijed placementa. Statistika lima je AGREGAT operacija.
/// </summary>
public sealed class SheetProgramComposer : ISheetProgramComposer
{
    private readonly IToolpathTransformService _transform;

    public SheetProgramComposer(IToolpathTransformService transform)
    {
        ArgumentNullException.ThrowIfNull(transform);
        _transform = transform;
    }

    public IReadOnlyList<SheetProgram> Compose(NestingLayout layout, IReadOnlyList<PartResult> parts)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(parts);

        var byPart = parts.ToDictionary(p => p.PartId);
        var programs = new List<SheetProgram>();

        foreach (var sheet in layout.Sheets)
        {
            var operations = new List<ISheetOperation>();
            foreach (var placement in sheet.Placements)
            {
                if (!byPart.TryGetValue(placement.PartId, out var result))
                {
                    throw new InvalidOperationException(
                        FormattableString.Invariant($"Placement referencira dio bez rezultata: {placement.PartId}."));
                }

                foreach (var toolpath in result.Toolpaths)
                {
                    operations.Add(new PlacementOperation
                    {
                        PlacementId = placement.Id,
                        Toolpath = _transform.Transform(toolpath.Program, placement),
                    });
                }
            }

            programs.Add(new SheetProgram
            {
                SheetId = sheet.Id,
                Placements = sheet.Placements,
                Operations = operations,
                Statistics = Aggregate(operations),
            });
        }

        return programs;
    }

    private static SheetStatistics Aggregate(List<ISheetOperation> operations)
    {
        double cut = 0.0, rapid = 0.0, cutTime = 0.0, rapidTime = 0.0, pierceTime = 0.0;
        var pierces = 0;

        foreach (var op in operations)
        {
            var s = op.Toolpath.Statistics;
            cut += s.CutLength;
            rapid += s.RapidLength;
            cutTime += s.CutTimeSeconds;
            rapidTime += s.RapidTimeSeconds;
            pierceTime += s.PierceTimeSeconds;
            pierces += s.PierceCount;
        }

        return new SheetStatistics(cut, rapid, cutTime, rapidTime, pierceTime, pierces, operations.Count);
    }
}
