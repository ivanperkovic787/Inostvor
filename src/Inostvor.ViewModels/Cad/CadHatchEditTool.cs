using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// HATCHEDIT (HE): klik na šrafuru je odabire i otvara prozor za izmjenu (vrsta, kut, razmak, otoci). Šrafura koja nema zapamćeno područje
/// (nastala prije spremanja područja ili učitana iz tuđe datoteke) ne može se uređivati; za nju se nudi brisanje i ponovno crtanje.
/// </summary>
internal sealed class CadHatchEditTool(Action<int> picked) : CadTool
{
    public override string Name => "HATCHEDIT";

    public override CadToolWants Wants => CadToolWants.Entity;

    public override string Prompt => "HATCHEDIT Odaberite šrafuru:";

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);

    public override CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click)
    {
        if (entity is not CadBlock { Kind: CadBlockKind.Hatch } hatch)
        {
            return CadToolOutcome.Say("  HATCHEDIT: odaberite šrafuru.");
        }

        if (hatch.Hatch is null)
        {
            return new CadToolOutcome(null, "  HATCHEDIT: ova šrafura nema zapamćeno područje, pa se ne može uređivati. Obrišite je i napravite novu (H).", End: true);
        }

        picked(hatch.Id);
        return new CadToolOutcome(null, null, End: true);
    }
}
