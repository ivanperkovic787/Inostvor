using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// HATCH: vrstu, kut, razmak i otoke zadaje prozor (naredba otvara dijalog), a ovdje se samo bira područje: klikom unutar zatvorene konture
/// (<see cref="CadHatchSettings.PickPoint"/>; otoci prema postavci) ili klikom na zatvorene konture (polilinija, pravokutnik, kružnica; ponovni
/// klik poništava odabir). Moguće je dodati više područja; Enter stvara JEDAN blok šrafure (<see cref="CadBlockKind.Hatch"/>) na sloju HATCH.
/// Vrsta 1 (križna) crta i drugi smjer, zakrenut za 90°. EXPLODE blok razbija u polilinije. Jedan blok = jedan korak Undo.
/// </summary>
internal sealed class CadHatchTool(CadHatchSettings settings) : CadTool
{
    private readonly List<IReadOnlyList<IReadOnlyList<CadPoint>>> _regions = [];
    private readonly List<CadEntity> _pickedEntities = [];
    private CadBlock? _cache;
    private string? _cacheLayer;

    public override string Name => "HATCH";

    public override CadToolWants Wants => settings.PickPoint ? CadToolWants.Point : CadToolWants.Entity;

    public override IReadOnlyList<CadEntity> Emphasized => settings.PickPoint ? [] : _pickedEntities;

    public override string Prompt => settings.PickPoint
        ? Inv($"HATCH Kliknite unutar zatvorene konture (područja: {_regions.Count}), Enter za stvaranje:")
        : Inv($"HATCH Odaberite zatvorene konture (odabrano {_pickedEntities.Count}), Enter za stvaranje:");

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (!settings.PickPoint)
        {
            return CadToolOutcome.Say("  HATCH: odaberite objekte klikom na konturu.");
        }

        var region = CadHatchFill.RegionAt(env.Document.Entities.Where(e => IsVisible(env, e)), Cp(point), settings.Islands);
        if (region is null)
        {
            return CadToolOutcome.Say("  HATCH: točka nije unutar zatvorene konture.");
        }

        _regions.Add(region);
        _cache = null;
        return CadToolOutcome.Nothing;
    }

    public override CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click)
    {
        if (settings.PickPoint)
        {
            return CadToolOutcome.Nothing;
        }

        if (CadHatchFill.RingOf(entity) is null)
        {
            return CadToolOutcome.Say("  HATCH: objekt nije zatvorena kontura (podržano: zatvorena polilinija, pravokutnik, kružnica).");
        }

        var existing = _pickedEntities.FindIndex(e => e.Id == entity.Id);
        if (existing >= 0)
        {
            _pickedEntities.RemoveAt(existing); // ponovni klik poništava odabir konture
        }
        else
        {
            _pickedEntities.Add(entity);
        }

        _cache = null;
        return CadToolOutcome.Nothing;
    }

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        if (Build(env.Layer) is { } block)
        {
            var message = Inv($"HATCH: {block.Strokes.Count} linija, razmak {settings.Spacing:0.####}, kut {settings.AngleDegrees:0.####}");
            return new CadToolOutcome(new CadToolEdit([], [block], [], "Crtanje: HATCH"), "  " + message, End: true);
        }

        return _regions.Count == 0 && _pickedEntities.Count == 0
            ? new CadToolOutcome(null, null, End: true)
            : CadToolOutcome.Say("  HATCH: razmak je prevelik ili premalen za ove konture; ponovite naredbu s drugim razmakom.");
    }

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
        => Build(env.Layer) is { } block ? [block] : [];

    private static bool IsVisible(CadToolEnv env, CadEntity entity)
        => env.Document.FindLayer(entity.Layer) is { IsDrawn: true };

    private CadBlock? Build(string layer)
    {
        if (_cache is not null && _cacheLayer == layer)
        {
            return _cache;
        }

        var groups = new List<IReadOnlyList<IReadOnlyList<CadPoint>>>(_regions);
        if (_pickedEntities.Count > 0)
        {
            groups.Add([.. _pickedEntities.Select(CadHatchFill.RingOf).OfType<IReadOnlyList<CadPoint>>()]);
        }

        var lines = new List<IReadOnlyList<CadPoint>>();
        foreach (var rings in groups)
        {
            lines.AddRange(CadHatchFill.Lines(rings, settings.AngleDegrees, settings.Spacing));
            if (settings.Pattern == 1)
            {
                lines.AddRange(CadHatchFill.Lines(rings, settings.AngleDegrees + 90.0, settings.Spacing));
            }
        }

        _cacheLayer = layer;
        _cache = lines.Count == 0 ? null : new CadBlock(0, layer, CadBlockKind.Hatch, lines);
        return _cache;
    }
}
