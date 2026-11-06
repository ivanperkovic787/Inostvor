using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// DONUT: unutarnji promjer (broj ili dvije točke), vanjski promjer, pa središta dok se ne pritisne Enter. Svaki donut je zatvorena polilinija
/// od dva luka s konstantnom širinom (kao u AutoCAD-u), pa se uređuje kao PLINE. Unutarnji promjer 0 daje puni disk. Zadane vrijednosti kao u
/// AutoCAD-u: DONUTID 0.5, DONUTOD 1. Svi donuti jedne naredbe su jedan korak Undo.
/// </summary>
internal sealed class CadDonutTool : CadTool
{
    private enum Stage
    {
        Inside,
        Outside,
        Center,
    }

    private Stage _stage = Stage.Inside;
    private double _inside = 0.5;
    private double _outside = 1.0;
    private Point2? _diameterStart;
    private int _count;

    public override string Name => "DONUT";

    public override bool AcceptsNumber => _stage != Stage.Center;

    public override CadToolWants Wants => CadToolWants.Point;

    public override Point2? BasePoint => _diameterStart;

    public override string Prompt => _stage switch
    {
        Stage.Inside => Inv($"DONUT Odredite unutarnji promjer donuta <{_inside}>:"),
        Stage.Outside => Inv($"DONUT Odredite vanjski promjer donuta <{_outside}>:"),
        _ => "DONUT Odredite središte donuta ili <izlaz>:",
    };

    public override CadToolOutcome Number(CadToolEnv env, double value)
    {
        switch (_stage)
        {
            case Stage.Inside:
                if (value < 0 || !double.IsFinite(value))
                {
                    return CadToolOutcome.Say("DONUT: unutarnji promjer ne smije biti negativan.");
                }

                _inside = value;
                _stage = Stage.Outside;
                _diameterStart = null;
                return CadToolOutcome.Nothing;
            case Stage.Outside:
                if (!(value > 0) || !double.IsFinite(value))
                {
                    return CadToolOutcome.Say("DONUT: vanjski promjer mora biti veći od nule.");
                }

                if (value < _inside)
                {
                    return CadToolOutcome.Say("DONUT: vanjski promjer ne smije biti manji od unutarnjeg.");
                }

                _outside = value;
                _stage = Stage.Center;
                _diameterStart = null;
                return CadToolOutcome.Nothing;
            default:
                return base.Number(env, value);
        }
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (_stage == Stage.Center)
        {
            return Place(env.Layer, point);
        }

        // Promjer se može zadati i dvjema točkama.
        if (_diameterStart is null)
        {
            _diameterStart = point;
            return CadToolOutcome.Nothing;
        }

        var d = Distance(_diameterStart.Value, point);
        return Number(env, d);
    }

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        switch (_stage)
        {
            case Stage.Inside:
                _stage = Stage.Outside; // Enter prihvaća zadano
                _diameterStart = null;
                return CadToolOutcome.Nothing;
            case Stage.Outside:
                if (_outside < _inside)
                {
                    return CadToolOutcome.Say("DONUT: zadani vanjski promjer je manji od unutarnjeg; zadajte vanjski promjer.");
                }

                _stage = Stage.Center;
                _diameterStart = null;
                return CadToolOutcome.Nothing;
            default:
                return new CadToolOutcome(null, null, End: true);
        }
    }

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
        => _stage == Stage.Center && CadDonut.Create(env.Layer, Cp(cursor), _inside, _outside) is { } donut ? [donut] : [];

    private CadToolOutcome Place(string layer, Point2 center)
    {
        var donut = CadDonut.Create(layer, Cp(center), _inside, _outside);
        if (donut is null)
        {
            return CadToolOutcome.Say("DONUT: neispravni promjeri.");
        }

        var outcome = new CadToolOutcome(new CadToolEdit([], [donut], [], "Crtanje: DONUT", ContinueGroup: _count > 0));
        _count++;
        return outcome;
    }
}
