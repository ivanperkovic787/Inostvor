using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// HATCH: vrstu, kut, razmak i otoke zadaje panel (naredba ga otvara), a ovdje se samo bira područje: klikom unutar zatvorenog područja
/// (<see cref="CadHatchSettings.PickPoint"/>; otoci prema postavci) ili odabirom objekata (klik ili okvir kao u ostalim naredbama, zatim Enter;
/// podržano: zatvorena polilinija, pravokutnik, kružnica, spline, elipsa, Vector Text). U načinu točke moguće je dodati više područja; Enter
/// stvara JEDAN blok šrafure (<see cref="CadBlockKind.Hatch"/>) na sloju HATCH. Postavke se mogu mijenjati i prije Entera
/// (<see cref="Apply"/>): pregled se odmah preračuna. EXPLODE blok razbija u polilinije. Jedan blok = jedan korak Undo.
/// </summary>
internal sealed class CadHatchTool : CadTool
{
    private readonly List<IReadOnlyList<IReadOnlyList<CadPoint>>> _regions = [];
    private CadHatchSettings _settings;
    private CadBlock? _cache;
    private string? _cacheLayer;

    public CadHatchTool(CadHatchSettings settings)
    {
        _settings = settings;
    }

    public override string Name => "HATCH";

    public override CadToolWants Wants => _settings.PickPoint ? CadToolWants.Point : CadToolWants.Selection;

    public override bool ClearsSelectionOnAbort => !_settings.PickPoint;

    public override bool ClearsSelectionOnEnd => !_settings.PickPoint;

    public override string Prompt => _settings.PickPoint
        ? Inv($"HATCH Kliknite unutar zatvorene konture (područja: {_regions.Count}), Enter za stvaranje:")
        : "HATCH Odaberite zatvorene konture (klik ili okvir), Enter za stvaranje:";

    /// <summary>Mijenja vrstu, kut, razmak i otoke usred naredbe (već odabrana područja ostaju; otoci vrijede za buduće klikove).</summary>
    public void Apply(CadHatchSettings settings)
    {
        _settings = _settings.PickPoint == settings.PickPoint ? settings : settings with { PickPoint = _settings.PickPoint };
        _cache = null;
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (!_settings.PickPoint)
        {
            return CadToolOutcome.Say("  HATCH: odaberite konture klikom ili okvirom, pa Enter.");
        }

        var region = CadHatchFill.RegionAt(env.Document.Entities.Where(e => IsVisible(env, e) && !(_settings.IgnoreAxisLayer && string.Equals(e.Layer, CadDimension.AxisLayerName, StringComparison.OrdinalIgnoreCase))), Cp(point), _settings.Islands);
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
        if (!_settings.PickPoint)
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

        var message = Inv($"HATCH: {block.Strokes.Count} linija, razmak {_settings.Spacing:0.####}, kut {_settings.AngleDegrees:0.####}");
        return new CadToolOutcome(new CadToolEdit([], [block], [], "Crtanje: HATCH"), "  " + message, End: true);
    }

    public override bool PreviewNeedsCursor => false;

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        if (_settings.PickPoint)
        {
            return _regions.Count > 0 && Build(env.Layer, _regions, cache: true) is { } block ? [block] : [];
        }

        var rings = env.Selected.SelectMany(CadHatchFill.RingsOf).ToList();
        return rings.Count > 0 && Build(env.Layer, [rings], cache: false) is { } selected ? [selected] : [];
    }

    private static bool IsVisible(CadToolEnv env, CadEntity entity)
        => env.Document.FindLayer(entity.Layer) is { IsDrawn: true };

    private CadBlock? Build(string layer, IReadOnlyList<IReadOnlyList<IReadOnlyList<CadPoint>>> groups, bool cache)
    {
        if (cache && _cache is not null && _cacheLayer == layer)
        {
            return _cache;
        }

        var definition = new CadHatchDefinition(groups, _settings);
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
