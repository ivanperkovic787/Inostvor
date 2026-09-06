using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;

namespace Inostvor.Core.Services;

/// <summary>
/// Čista, deterministička izvedba <see cref="PartStage"/> (ADR-016). Bez stanja i ovisnosti.
/// Redoslijed odluka: nema rezultata → Draft; greška validacije → Error (nadjačava fazu);
/// bez tehnologije → GeometryReady; snimka NEKOMPATIBILNA s klasifikacijom → AwaitingToolpath;
/// ima tehnologiju ali nema putanje → AwaitingToolpath; inače → ToolpathReady.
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

        // Nalaz 7.3a (ADR-033/034): postojanje putanje NIJE dovoljno — ako je klasifikacija promijenjena nakon
        // primjene, ta je putanja izračunata s tuđim parametrima. Prije ovoga su badge u stablu, galerija i
        // Properties tvrdili „Spremno za rez" dok je Single Part istovremeno blokirao izvoz.
        // „Čeka putanju" je istinito stanje: dio ima tehnologiju, ali važeće putanje nema dok se ne odabere
        // odgovarajući profil. Dio BEZ proveniencije (legacy) namjerno prolazi — nema s čime usporediti.
        if (!TechnologyCompatibility.IsCompatible(part))
        {
            return PartStage.AwaitingToolpath;
        }

        return result.HasToolpath ? PartStage.ToolpathReady : PartStage.AwaitingToolpath;
    }
}
