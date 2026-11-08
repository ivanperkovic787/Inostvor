using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// Međuspremnik CAD objekata unutar programa: objekti, bazna točka i slojevi iz izvornog crteža. Dijele ga sve kartice crteža u sesiji,
/// pa se detalj iz jednog crteža može zalijepiti u drugi (PASTECLIP stvara sloj koji u ciljnom crtežu ne postoji).
/// </summary>
internal sealed record CadClipboard(IReadOnlyList<CadEntity> Entities, Point2 Base, IReadOnlyList<CadLayer> Layers);

/// <summary>COPYCLIP (Ctrl+C): odabir objekata (ili već odabrani), pa bazna točka; objekti idu u međuspremnik programa.</summary>
internal sealed class CadCopyClipTool(IReadOnlyList<CadEntity> preselected, Action<CadClipboard> store) : CadSelectTool(preselected)
{
    public override string Name => "COPYCLIP";

    public override string Prompt => CurrentPhase == Phase.Select ? SelectPrompt : "COPYCLIP Odredite baznu točku:";

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (CurrentPhase != Phase.First)
        {
            return CadToolOutcome.Nothing;
        }

        List<CadLayer> layers = [];
        foreach (var name in Items.Select(e => e.Layer).Distinct(StringComparer.Ordinal))
        {
            if (env.Document.FindLayer(name) is { } layer)
            {
                layers.Add(layer);
            }
        }

        store(new CadClipboard([.. Items], point, layers));
        var dimensions = Items.OfType<CadDimension>().Count();
        var warning = dimensions > 0
            ? Inv($"\n  UPOZORENJE: među objektima je kota: {dimensions}. Zalijepljene kote neće pratiti promjene geometrije (veza s izvornim objektima se gubi).")
            : string.Empty;
        return new CadToolOutcome(null, Inv($"  COPYCLIP: u međuspremniku je objekata: {Items.Count}. Zalijepite ih s Ctrl+V (PASTECLIP), i u drugom crtežu.") + warning, End: true);
    }
}

/// <summary>PASTECLIP (Ctrl+V): zalijepi sadržaj međuspremnika; bazna točka objekata postavlja se na kliknutu točku (preview prati pokazivač).</summary>
internal sealed class CadPasteTool(CadClipboard clipboard) : CadTool
{
    private const int MaxPreview = 5000;

    public override string Name => "PASTECLIP";

    public override CadToolWants Wants => CadToolWants.Point;

    public override string Prompt => "PASTECLIP Odredite točku umetanja:";

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        if (clipboard.Entities.Count > MaxPreview)
        {
            return [];
        }

        var dx = cursor.X - clipboard.Base.X;
        var dy = cursor.Y - clipboard.Base.Y;
        return [.. clipboard.Entities.Select(e => CadTransforms.Move(e, dx, dy)).OfType<CadEntity>()];
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        var dx = point.X - clipboard.Base.X;
        var dy = point.Y - clipboard.Base.Y;
        var pasted = new List<CadEntity>(clipboard.Entities.Count);
        var skipped = 0;
        foreach (var entity in clipboard.Entities)
        {
            if (CadTransforms.Move(entity, dx, dy) is { } moved)
            {
                pasted.Add(moved);
            }
            else
            {
                skipped++;
            }
        }

        if (pasted.Count == 0)
        {
            return new CadToolOutcome(null, "PASTECLIP: nijedan objekt iz međuspremnika nije podržan.", End: true);
        }

        var description = Inv($"PASTECLIP ({pasted.Count})");
        var note = skipped > 0 ? Inv($"\n  Preskočeno (nije podržano): {skipped}") : string.Empty;
        var dimensions = pasted.OfType<CadDimension>().Count();
        if (dimensions > 0)
        {
            note += Inv($"\n  UPOZORENJE: zalijepljeno je kota: {dimensions}. Kote su izgubile vezu s izvornim objektima (ne prate više promjene geometrije); po potrebi ih ponovno zadajte ili ažurirajte.");
        }

        return new CadToolOutcome(new CadToolEdit([], pasted, [], description), "  " + description + note, End: true);
    }
}
