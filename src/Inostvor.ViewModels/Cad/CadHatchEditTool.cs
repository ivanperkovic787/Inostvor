using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// HATCHEDIT (HE): odabrana ili kliknuta šrafura mijenja se u nemodalnom prozoru. Dok se mijenjaju vrsta, kut, razmak i otoci, na crtežu je
/// odmah pregled nove šrafure (<see cref="Apply"/>); Enter („Primijeni”) upisuje izmjenu kao jedan korak Undo, Esc odustaje bez promjene.
/// Šrafura koja nema zapamćeno područje (nastala prije spremanja područja ili učitana iz tuđe datoteke) ne može se uređivati.
/// </summary>
internal sealed class CadHatchEditTool : CadTool
{
    private readonly Action<CadBlock> _picked;
    private List<CadBlock> _targets;
    private CadHatchSettings _settings;
    private IReadOnlyList<CadEntity>? _cache;

    public CadHatchEditTool(Action<CadBlock> picked, IReadOnlyList<CadBlock> targets, CadHatchSettings settings)
    {
        _picked = picked;
        _targets = [.. targets];
        _settings = settings with { PickPoint = true };
    }

    /// <summary>Šrafura je već odabrana i prozor je otvoren (inače se čeka klik na šrafuru).</summary>
    public bool IsEditing => _targets.Count > 0;

    public override string Name => "HATCHEDIT";

    public override CadToolWants Wants => IsEditing ? CadToolWants.Point : CadToolWants.Entity;

    public override string Prompt => IsEditing
        ? "HATCHEDIT Mijenjajte postavke u prozoru; Enter primjenjuje, Esc odustaje:"
        : "HATCHEDIT Odaberite šrafuru:";

    /// <summary>Nove postavke iz prozora: pregled se preračuna pri sljedećem iscrtavanju.</summary>
    public void Apply(CadHatchSettings settings)
    {
        _settings = settings with { PickPoint = true };
        _cache = null;
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point) => CadToolOutcome.Nothing;

    public override CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click)
    {
        if (IsEditing)
        {
            return CadToolOutcome.Nothing;
        }

        if (entity is not CadBlock { Kind: CadBlockKind.Hatch } hatch)
        {
            return CadToolOutcome.Say("  HATCHEDIT: odaberite šrafuru.");
        }

        if (hatch.Hatch is null)
        {
            return new CadToolOutcome(null, "  HATCHEDIT: ova šrafura nema zapamćeno područje, pa se ne može uređivati. Obrišite je i napravite novu (H).", End: true);
        }

        _targets = [hatch];
        _settings = hatch.Hatch.Settings with { PickPoint = true };
        _cache = null;
        _picked(hatch);
        return CadToolOutcome.Nothing;
    }

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        if (!IsEditing)
        {
            return new CadToolOutcome(null, null, End: true);
        }

        var replaced = new List<CadEntity>();
        foreach (var target in _targets)
        {
            if (env.Document.FindEntity(target.Id) is not CadBlock { Hatch: { } current } live)
            {
                continue;
            }

            var definition = current with { Settings = _settings };
            var lines = definition.Generate();
            if (lines.Count == 0)
            {
                return CadToolOutcome.Say("  HATCHEDIT: razmak je prevelik ili premalen za ovu šrafuru; promijenite ga pa ponovno Enter.");
            }

            replaced.Add(live with { Strokes = lines, Hatch = definition });
        }

        if (replaced.Count == 0)
        {
            return new CadToolOutcome(null, "  HATCHEDIT: šrafura više ne postoji.", End: true);
        }

        var message = Inv($"HATCHEDIT: izmijenjeno šrafura: {replaced.Count}");
        return new CadToolOutcome(new CadToolEdit([], [], replaced, "Izmjena: HATCH"), "  " + message, End: true);
    }

    public override bool PreviewNeedsCursor => false;

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        if (!IsEditing)
        {
            return [];
        }

        if (_cache is not null)
        {
            return _cache;
        }

        var preview = new List<CadEntity>();
        foreach (var target in _targets)
        {
            if (target.Hatch is not { } definition)
            {
                continue;
            }

            var changed = definition with { Settings = _settings };
            var lines = changed.Generate();
            if (lines.Count > 0)
            {
                preview.Add(new CadBlock(0, target.Layer, CadBlockKind.Hatch, lines, changed));
            }
        }

        _cache = preview;
        return preview;
    }
}
