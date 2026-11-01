using System.Globalization;
using Inostvor.Cad;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// DIMUPDATE bez odabranih kota: traži odabir objekata (klik, okvir, ALL, P), a Enter postavlja odabrane kote prema trenutnom stilu
/// (jedan korak Undo-a). Objekti koji nisu kote se preskaču.
/// </summary>
internal sealed class CadDimUpdateTool(Func<string?> apply, string styleName) : CadSelectTool([])
{
    public override string Name => "DIMUPDATE";

    public override string Prompt => SelectPrompt;

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        var count = env.Selected.Count(e => e is CadDimension);
        if (count == 0)
        {
            return CadToolOutcome.Say("DIMUPDATE: odaberite barem jednu kotu (klik ili okvir), pa Enter.");
        }

        if (apply() is { } problem)
        {
            return new CadToolOutcome(null, problem, End: true);
        }

        return new CadToolOutcome(null, string.Create(CultureInfo.InvariantCulture, $"  DIMUPDATE: {count} kota prema stilu '{styleName}'."), End: true);
    }
}
