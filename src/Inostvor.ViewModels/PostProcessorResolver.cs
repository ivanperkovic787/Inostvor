using Inostvor.Core.Model.Machines;
using Inostvor.Sdk.Post;

namespace Inostvor.ViewModels;

/// <summary>
/// Jedno mjesto koje od SNAPSHOTA STROJA napravi postprocesor. Prije N4 je isti trokorak
/// (<c>Find</c> → <c>DefaultDialect</c> → <c>Create</c>) stajao doslovno dvaput — u Jobu i u Single Partu —
/// pa bi treći mod bio treća kopija. Generiranje ostaje po modu (Job nosi <c>PausePolicy</c>, lim ne).
///
/// Prima PROFIL, ne Id stroja: razrješenje iz biblioteke po Id-u je upravo ono što nalaz 10.8 zabranjuje.
/// </summary>
public static class PostProcessorResolver
{
    /// <summary><c>null</c> kad postprocesor stroja nije registriran — pozivatelj to prijavljuje.</summary>
    public static IPostProcessor? Resolve(IPostProcessorCatalog catalog, MachineProfile machine)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(machine);

        var plugin = catalog.Find(machine.PostProcessorId);
        return plugin?.Create(plugin.DefaultDialect, machine);
    }
}
