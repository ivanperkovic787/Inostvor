using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;

namespace Inostvor.Core.Services;

/// <summary>
/// Čista, deterministička izvedba <see cref="PartStage"/> (ADR-016). Bez stanja i ovisnosti.
/// Redoslijed odluka: nema rezultata → Draft; greška validacije → Error (nadjačava fazu);
/// bez tehnologije → GeometryReady; ima tehnologiju ali nema putanje → AwaitingToolpath;
/// inače → ToolpathReady.
/// </summary>
public sealed class PartStageResolver : IPartStageResolver
{
    public PartStage Resolve(Part part, PartResult? result)
    {
        ArgumentNullException.ThrowIfNull(part);

        if (result is null)
        {
            return PartStage.Draft;
        }

        if (result.Validation.HasErrors)
        {
            return PartStage.Error;
        }

        if (part.Technology is null)
        {
            return PartStage.GeometryReady;
        }

        return result.HasToolpath ? PartStage.ToolpathReady : PartStage.AwaitingToolpath;
    }
}
