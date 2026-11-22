using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// Opća naredba „odaberi objekte, pa zadaj parametre, pa primijeni" (OVERKILL, CORRECTOR, BRIDGEAUTO). Prazan odabir uz Enter znači cijeli
/// crtež kad je to dopušteno. Svaki parametar: broj ili Enter za zadanu vrijednost u zagradi.
/// </summary>
internal sealed class CadParamActionTool(
    string name,
    IReadOnlyList<CadEntity> preselected,
    bool wholeIfEmpty,
    IReadOnlyList<(string Label, double Value)> parameters,
    Func<IReadOnlyList<CadEntity>, double[], CadToolOutcome> run) : CadSelectTool(preselected)
{
    private readonly double[] _values = [.. parameters.Select(p => p.Value)];
    private int _index;
    private bool _whole;

    public override string Name => name;

    public override bool AcceptsNumber => CurrentPhase != Phase.Select && parameters.Count > 0;

    public override string Prompt => CurrentPhase == Phase.Select || parameters.Count == 0
        ? SelectPrompt + (wholeIfEmpty ? " (Enter bez odabira = cijeli crtež)" : string.Empty)
        : Inv($"{Name} {parameters[Math.Min(_index, parameters.Count - 1)].Label} <{_values[Math.Min(_index, parameters.Count - 1)]:0.####}>:");

    public override CadToolOutcome Number(CadToolEnv env, double value)
    {
        if (CurrentPhase == Phase.Select || parameters.Count == 0)
        {
            return base.Number(env, value);
        }

        if (!double.IsFinite(value) || value < 0)
        {
            return CadToolOutcome.Say(Name + ": vrijednost mora biti broj, najmanje nula.");
        }

        _values[_index] = value;
        return Advance(env);
    }

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        if (CurrentPhase == Phase.Select)
        {
            if (env.Selected.Count == 0)
            {
                if (!wholeIfEmpty)
                {
                    return CadToolOutcome.Say(Name + ": odaberite barem jedan objekt (klik ili okvir), pa Enter.");
                }

                _whole = true;
                CurrentPhase = Phase.First;
            }
            else
            {
                var picked = base.Finish(env);
                if (parameters.Count > 0)
                {
                    return picked;
                }
            }

            if (parameters.Count > 0)
            {
                return CadToolOutcome.Say("  Cijeli crtež");
            }

            return Run(env);
        }

        return Advance(env);
    }

    private CadToolOutcome Advance(CadToolEnv env)
    {
        _index++;
        return _index >= parameters.Count ? Run(env) : CadToolOutcome.Nothing;
    }

    private CadToolOutcome Run(CadToolEnv env)
    {
        IReadOnlyList<CadEntity> objects = _whole ? [.. env.Document.Entities] : Items;
        return run(objects, _values);
    }
}

/// <summary>ALIGNGROUP: odabrane objekte (grupe kao cjelinu) poravnava prema sidru: strane L/R/T/B, središta CX/CY ili C. Sidro je klik na objekt ili Enter = zadnji odabrani.</summary>
internal sealed class CadAlignGroupTool(IReadOnlyList<CadEntity> preselected, Func<IReadOnlyList<IReadOnlyCollection<int>>> groups, CadAlignMode? preset = null) : CadSelectTool(preselected)
{
    private CadEntity? _anchor;
    private IReadOnlyList<CadEntity>? _documentEntities;

    public override string Name => "ALIGNGROUP";

    public override CadToolWants Wants => CurrentPhase switch
    {
        Phase.Select => CadToolWants.Selection,
        Phase.First => CadToolWants.Entity,
        _ => CadToolWants.Point,
    };

    public override string Prompt => CurrentPhase switch
    {
        Phase.Select => SelectPrompt,
        Phase.First => "ALIGNGROUP Kliknite sidro (objekt prema kojem se poravnava) ili Enter za zadnji odabrani:",
        _ => "ALIGNGROUP Poravnanje [L/R/T/B/CX/CY/C] <C>:",
    };

    public override CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click)
    {
        if (CurrentPhase != Phase.First)
        {
            return CadToolOutcome.Nothing;
        }

        _anchor = entity;
        _documentEntities = [.. env.Document.Entities];
        CurrentPhase = Phase.Second;
        return preset is { } chosen ? Apply(chosen) : CadToolOutcome.Say(Inv($"  Sidro: {entity.TypeName} #{entity.Id}"));
    }

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        switch (CurrentPhase)
        {
            case Phase.Select:
                return base.Finish(env);
            case Phase.First:
                _anchor = Items[^1];
                _documentEntities = [.. env.Document.Entities];
                CurrentPhase = Phase.Second;
                return preset is { } chosenLast ? Apply(chosenLast) : CadToolOutcome.Say(Inv($"  Sidro: {_anchor.TypeName} #{_anchor.Id} (zadnji odabrani)"));
            default:
                return Apply(CadAlignMode.Center);
        }
    }

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        if (CurrentPhase != Phase.Second)
        {
            return base.Text(env, keyword);
        }

        CadAlignMode? mode = keyword.Trim().ToUpperInvariant() switch
        {
            "L" => CadAlignMode.Left,
            "R" => CadAlignMode.Right,
            "T" => CadAlignMode.Top,
            "B" => CadAlignMode.Bottom,
            "CX" => CadAlignMode.CenterX,
            "CY" => CadAlignMode.CenterY,
            "C" => CadAlignMode.Center,
            _ => null,
        };
        return mode is { } m ? Apply(m) : CadToolOutcome.Say("Nepoznata opcija. Upišite L, R, T, B, CX, CY ili C.");
    }

    private CadToolOutcome Apply(CadAlignMode mode)
    {
        if (_anchor is null)
        {
            return new CadToolOutcome(null, "ALIGNGROUP: nema sidra.", End: true);
        }

        var moved = new List<CadEntity>();
        foreach (var (entity, dx, dy) in CadAlign.Offsets(Items, _anchor, mode, groups(), _documentEntities))
        {
            if (Math.Abs(dx) < 1e-12 && Math.Abs(dy) < 1e-12)
            {
                continue;
            }

            if (CadTransforms.Move(entity, dx, dy) is { } m)
            {
                moved.Add(m);
            }
        }

        if (moved.Count == 0)
        {
            return new CadToolOutcome(null, "ALIGNGROUP: objekti su već poravnati.", End: true);
        }

        var description = Inv($"ALIGNGROUP ({moved.Count})");
        return new CadToolOutcome(new CadToolEdit([], [], moved, description), "  " + description, End: true);
    }
}

/// <summary>BOUNDARY: klik unutar zatvorenog područja stvara zatvorenu poliliniju po njegovom rubu (kao HATCH određuje granicu); Enter završava.</summary>
internal sealed class CadBoundaryTool : CadTool
{
    public override string Name => "BOUNDARY";

    public override string Prompt => "BOUNDARY Kliknite unutar zatvorenog područja ili Enter za kraj:";

    public override CadToolWants Wants => CadToolWants.Point;

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        var ring = CadHatchBoundary.Find(env.Document.Entities, Cp(point));
        if (ring is null || ring.Count < 3)
        {
            return CadToolOutcome.Say("BOUNDARY: ovdje nema zatvorenog područja.");
        }

        var poly = new CadPolyline(0, env.Layer, [.. ring.Select(p => new CadVertex(p.X, p.Y, 0))], true);
        return new CadToolOutcome(new CadToolEdit([], [poly], [], "BOUNDARY"), "  BOUNDARY: stvorena zatvorena polilinija.");
    }

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);
}

/// <summary>BRIDGE: ručni mostić. Klik na konturu prekida je na tom mjestu (širina mostića iz postavki); može se više puta, Enter završava.</summary>
internal sealed class CadBridgeTool(Func<double> width) : CadTool
{
    public override string Name => "BRIDGE";

    public override string Prompt => Inv($"BRIDGE Kliknite konturu na mjestu mostića (širina {width():0.###}) ili Enter za kraj:");

    public override CadToolWants Wants => CadToolWants.Entity;

    public override CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click)
    {
        if (CadBridges.BridgeAt([.. env.Document.Entities], entity, Cp(click), width()) is not { } result || result.Add.Count == 0)
        {
            return CadToolOutcome.Say("BRIDGE: kliknite na otok (unutarnju konturu) ili vanjsku konturu dijela s rupom; most nije moguć na ovom mjestu.");
        }

        return new CadToolOutcome(new CadToolEdit([.. result.Remove], [.. result.Add], [], "BRIDGE"), "  BRIDGE: most postavljen.");
    }

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);
}
