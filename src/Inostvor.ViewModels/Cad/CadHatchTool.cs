using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// HATCH: klikom odaberite zatvorene konture (zatvorena polilinija, kružnica; više njih, rupe ostaju prazne), Enter, zatim razmak i kut
/// linija (Enter prihvaća zadano). Rezultat je JEDAN blok šrafure (<see cref="CadBlockKind.Hatch"/>) na sloju HATCH; EXPLODE ga razbija
/// u dužine. Pregled se vidi dok se zadaju razmak i kut. Jedan blok = jedan korak Undo.
/// </summary>
internal sealed class CadHatchTool : CadTool
{
    private enum Stage
    {
        Pick,
        Spacing,
        Angle,
    }

    private readonly List<CadEntity> _picked = [];
    private Stage _stage = Stage.Pick;
    private double _spacing = 3.0;
    private double _angle = 45.0;

    public override string Name => "HATCH";

    public override CadToolWants Wants => _stage == Stage.Pick ? CadToolWants.Entity : CadToolWants.Point;

    public override bool AcceptsNumber => _stage != Stage.Pick;

    public override IReadOnlyList<CadEntity> Emphasized => _stage == Stage.Pick ? _picked : [];

    public override string Prompt => _stage switch
    {
        Stage.Pick => Inv($"HATCH Odaberite zatvorene konture (odabrano {_picked.Count}), Enter za nastavak:"),
        Stage.Spacing => Inv($"HATCH Odredite razmak linija <{_spacing:0.####}>:"),
        _ => Inv($"HATCH Odredite kut linija <{_angle:0.####}>:"),
    };

    public override CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click)
    {
        if (_stage != Stage.Pick)
        {
            return CadToolOutcome.Nothing;
        }

        if (CadHatchFill.RingOf(entity) is null)
        {
            return CadToolOutcome.Say("  HATCH: objekt nije zatvorena kontura (podržano: zatvorena polilinija, pravokutnik, kružnica).");
        }

        var existing = _picked.FindIndex(e => e.Id == entity.Id);
        if (existing >= 0)
        {
            _picked.RemoveAt(existing); // ponovni klik poništava odabir konture
        }
        else
        {
            _picked.Add(entity);
        }

        return CadToolOutcome.Nothing;
    }

    public override CadToolOutcome Number(CadToolEnv env, double value)
    {
        if (!double.IsFinite(value))
        {
            return CadToolOutcome.Say("  HATCH: neispravan broj.");
        }

        switch (_stage)
        {
            case Stage.Spacing:
                if (!(value > 0))
                {
                    return CadToolOutcome.Say("  HATCH: razmak mora biti veći od nule.");
                }

                _spacing = value;
                _stage = Stage.Angle;
                return CadToolOutcome.Nothing;
            case Stage.Angle:
                _angle = value;
                return Commit(env);
            default:
                return base.Number(env, value);
        }
    }

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        switch (_stage)
        {
            case Stage.Pick:
                if (_picked.Count == 0)
                {
                    return new CadToolOutcome(null, null, End: true);
                }

                var extent = _picked.Select(e => e.Bounds).Aggregate(
                    0.0, (m, b) => Math.Max(m, Math.Max(b.MaxX - b.MinX, b.MaxY - b.MinY)));
                _spacing = Math.Max(0.1, Math.Round(extent / 20.0, 1));
                _stage = Stage.Spacing;
                return CadToolOutcome.Nothing;
            case Stage.Spacing:
                _stage = Stage.Angle;
                return CadToolOutcome.Nothing;
            default:
                return Commit(env);
        }
    }

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
        => _stage != Stage.Pick && Build(env.Layer) is { } block ? [block] : [];

    private CadBlock? Build(string layer)
    {
        var rings = _picked.Select(CadHatchFill.RingOf).OfType<IReadOnlyList<CadPoint>>().ToList();
        var lines = CadHatchFill.Lines(rings, _angle, _spacing);
        return lines.Count == 0 ? null : new CadBlock(0, layer, CadBlockKind.Hatch, lines);
    }

    private CadToolOutcome Commit(CadToolEnv env)
    {
        if (Build(env.Layer) is not { } block)
        {
            return CadToolOutcome.Say("  HATCH: razmak je prevelik ili premalen za ove konture; zadajte drugi razmak.");
        }

        var message = Inv($"HATCH: {block.Strokes.Count} linija, razmak {_spacing:0.####}, kut {_angle:0.####}");
        return new CadToolOutcome(new CadToolEdit([], [block], [], "Crtanje: HATCH"), "  " + message, End: true);
    }
}
