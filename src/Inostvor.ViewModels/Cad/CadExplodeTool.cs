using Inostvor.Cad;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// EXPLODE: razbija kote (u dužine, lukove te blokove teksta i strelica) i tekst-blokove (u dužine). Rezultat ide na TRENUTNI sloj,
/// kao u AutoCAD-u, i može se dalje kotirati kao obična geometrija. Ostali objekti se ne mijenjaju.
/// </summary>
internal sealed class CadExplodeTool() : CadSelectTool([])
{
    public override string Name => "EXPLODE";

    public override string Prompt => SelectPrompt;

    public override bool ClearsSelectionOnEnd => true;

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        ArgumentNullException.ThrowIfNull(env);
        return Explode(env.Selected, env.Layer);
    }

    /// <summary>Razbija zadane objekte; razlog u poruci kad nijedan nije razbitljiv.</summary>
    internal static CadToolOutcome Explode(IReadOnlyList<CadEntity> chosen, string layer)
    {
        ArgumentNullException.ThrowIfNull(chosen);
        if (chosen.Count == 0)
        {
            return CadToolOutcome.Say("EXPLODE: odaberite barem jedan objekt (klik ili okvir), pa Enter.");
        }

        var remove = new List<int>();
        var add = new List<CadEntity>();
        foreach (var entity in chosen)
        {
            if (CadExplode.Of(entity, layer) is { Count: > 0 } parts)
            {
                remove.Add(entity.Id);
                add.AddRange(parts);
            }
        }

        if (remove.Count == 0)
        {
            return CadToolOutcome.Say("EXPLODE: odabrani objekti se ne mogu razbiti (polilinije, pravokutnici, kote i tekst kota).");
        }

        var description = Inv($"EXPLODE ({remove.Count})");
        return new CadToolOutcome(new CadToolEdit(remove, add, [], description), "  " + description, End: true);
    }
}
