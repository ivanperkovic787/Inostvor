using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Services;

/// <summary>
/// Orkestrator nestinga (ADR-011): za svaki dio izvodi OTISAK (okvir svih kontura) preko
/// resolvera + geometrijskog cjevovoda, razriješi strategiju iz profila projekta i pozove je.
/// Ovisi samo o Core.Abstractions sučeljima. Nesting radi nad Parts+Sheets, ne nad JobResult.
/// </summary>
public sealed class NestingService : INestingService
{
    private readonly IPartGeometryResolver _resolver;
    private readonly IGeometryPipeline _pipeline;
    private readonly INestingStrategyProvider _strategies;

    public NestingService(IPartGeometryResolver resolver, IGeometryPipeline pipeline, INestingStrategyProvider strategies)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(strategies);
        _resolver = resolver;
        _pipeline = pipeline;
        _strategies = strategies;
    }

    public NestingLayout Nest(ProjectDocument project)
    {
        ArgumentNullException.ThrowIfNull(project);

        var profile = project.NestingProfile;
        var strategy = _strategies.Find(profile.StrategyId)
            ?? throw new InvalidOperationException(
                FormattableString.Invariant($"Nepoznata nesting strategija: '{profile.StrategyId}'."));

        var parts = new List<NestingPart>();
        foreach (var part in project.Parts)
        {
            var footprint = Footprint(part, project.DxfSources);
            if (footprint is null)
            {
                continue; // dio bez geometrije — preskoči
            }

            parts.Add(new NestingPart { PartId = part.Id, Footprint = footprint.Value, Quantity = part.Quantity });
        }

        // Ručno zaključani placementi iz postojećeg rasporeda (strategija ih smije poštovati).
        var locked = project.NestingLayout?.Sheets
            .SelectMany(s => s.Placements)
            .Where(p => p.LockedByUser)
            .ToList() ?? [];

        return strategy.Nest(new NestingInput
        {
            Parts = parts,
            Sheets = project.Sheets,
            Profile = profile,
            LockedPlacements = locked,
        });
    }

    private Aabb? Footprint(Part part, IReadOnlyList<ProjectDxfSource> dxfSources)
    {
        var entities = _resolver.Resolve(part.Source, dxfSources);
        var contours = _pipeline.Process(entities, ContourBuildSettings.Default).Contours;

        Aabb? box = null;
        foreach (var contour in contours)
        {
            box = box is null ? contour.Bounds : box.Value.Union(contour.Bounds);
        }

        return box;
    }
}
