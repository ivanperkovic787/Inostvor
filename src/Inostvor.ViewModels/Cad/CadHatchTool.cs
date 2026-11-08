using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// HATCH: vrstu, kut, razmak i otoke zadaje prozor (naredba otvara dijalog), a ovdje se samo bira područje: klikom unutar zatvorenog područja
/// (<see cref="CadHatchSettings.PickPoint"/>; otoci prema postavci) ili odabirom objekata (klik ili okvir kao u ostalim naredbama, zatim Enter;
/// podržano: zatvorena polilinija, pravokutnik, kružnica, spline, elipsa, Vector Text). U načinu točke moguće je dodati više područja; Enter
/// stvara JEDAN blok šrafure (<see cref="CadBlockKind.Hatch"/>) na sloju HATCH. EXPLODE blok razbija u polilinije. Jedan blok = jedan korak Undo.
/// </summary>
internal sealed class CadHatchTool(CadHatchSettings settings) : CadTool
{
    private readonly List<IReadOnlyList<IReadOnlyList<CadPoint>>> _regions = [];
    private CadBlock? _cache;
    private string? _cacheLayer;

    public override string Name => "HATCH";

    public override CadToolWants Wants => settings.PickPoint ? CadToolWants.Point : CadToolWants.Selection;

    public override bool ClearsSelectionOnAbort => !settings.PickPoint;

    public override bool ClearsSelectionOnEnd => !settings.PickPoint;

    public override string Prompt => settings.PickPoint
        ? Inv($"HATCH Kliknite unutar zatvorene konture (područja: {_regions.Count}), Enter za stvaranje:")
        : "HATCH Odaberite zatvorene konture (klik ili okvir), Enter za stvaranje:";

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (!settings.PickPoint)
        {
            return CadToolOutcome.Say("  HATCH: odaberite konture klikom ili okvirom, pa Enter.");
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

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        var groups = new List<IReadOnlyList<IReadOnlyList<CadPoint>>>(_regions);
        if (!settings.PickPoint)
        {
            var rings = env.Selected.SelectMany(CadHatchFill.RingsOf).ToList();
            if (rings.Count == 0)
            {
                return CadToolOutcome.Say("  HATCH: u odabiru nema zatvorene konture (podržano: zatvorena polilinija, pravokutnik, kružnica, spline, elipsa, tekst).");
            }

            groups.Add(rings);
        }

        if (groups.Count == 0)
        {
            return new CadToolOutcome(null, null, End: true);
        }

        var block = Build(env.Layer, groups, cache: false);
        if (block is null)
        {
            return CadToolOutcome.Say("  HATCH: razmak je prevelik ili premalen za ove konture; ponovite naredbu s drugim razmakom.");
        }

        var message = Inv($"HATCH: {block.Strokes.Count} linija, razmak {settings.Spacing:0.####}, kut {settings.AngleDegrees:0.####}");
        return new CadToolOutcome(new CadToolEdit([], [block], [], "Crtanje: HATCH"), "  " + message, End: true);
    }

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
        => settings.PickPoint && _regions.Count > 0 && Build(env.Layer, _regions, cache: true) is { } block ? [block] : [];

    private static bool IsVisible(CadToolEnv env, CadEntity entity)
        => env.Document.FindLayer(entity.Layer) is { IsDrawn: true };

    private CadBlock? Build(string layer, IReadOnlyList<IReadOnlyList<IReadOnlyList<CadPoint>>> groups, bool cache)
    {
        if (cache && _cache is not null && _cacheLayer == layer)
        {
            return _cache;
        }

        var definition = new CadHatchDefinition(groups, settings);
        var lines = definition.Generate();
        var block = lines.Count == 0 ? null : new CadBlock(0, layer, CadBlockKind.Hatch, lines, definition);
        if (cache)
        {
            _cacheLayer = layer;
            _cache = block;
        }

        return block;
    }
}
