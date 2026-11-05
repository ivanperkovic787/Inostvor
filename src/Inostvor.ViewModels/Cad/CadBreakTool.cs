using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// BREAK: odaberite objekt (klik je prva točka prekida), pa drugu točku — dio između točaka se briše. Drugu točku zamjenjuje
/// <c>@</c> (prekid u jednoj točki, bez razmaka). F ponovno zadaje prvu točku. Podržano: dužina, luk, kružnica, polilinija
/// (širine W/H i lukovi ostaju). Jedan korak Undo; prvi dio zadržava Id objekta.
/// </summary>
internal sealed class CadBreakTool : CadTool
{
    internal const string HelpMessage =
        "BREAK briše dio objekta između dvije točke ili ga u jednoj točki razdvaja (jedan korak Undo).\n"
        + "  Klik na objekt = prva točka; zatim druga točka. @ = prekid u prvoj točki (objekt se razdvaja bez razmaka).\n"
        + "  F: ponovno zadaj prvu točku. Dužina/luk: ostaju dijelovi izvan točaka. Kružnica: briše se luk suprotno od kazaljke na satu od prve do druge točke.\n"
        + "  Polilinija: širine W/H se interpoliraju na prekidu, lukovi ostaju; zatvorena polilinija se prekidom otvara.";

    private enum Stage
    {
        Object,
        FirstPoint,
        SecondPoint,
    }

    private Stage _stage = Stage.Object;
    private CadEntity? _entity;
    private Point2 _first;

    public override string Name => "BREAK";

    public override string? HelpText => HelpMessage;

    public override CadToolWants Wants => _stage == Stage.Object ? CadToolWants.Entity : CadToolWants.Point;

    public override Point2? BasePoint => _stage == Stage.SecondPoint ? _first : null;

    public override string Prompt => _stage switch
    {
        Stage.Object => "BREAK Odaberite objekt (klik je prva točka prekida):",
        Stage.FirstPoint => "BREAK Odredite prvu točku prekida:",
        _ => "BREAK Odredite drugu točku prekida ili [@ (u prvoj točki)/F (prva točka)]:",
    };

    public override CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click)
    {
        if (_stage != Stage.Object)
        {
            return base.Pick(env, entity, click);
        }

        if (entity is not (CadLine or CadArc or CadCircle or CadPolyline))
        {
            return CadToolOutcome.Say("BREAK: podržane su dužine, lukovi, kružnice i polilinije.");
        }

        _entity = entity;
        _first = click;
        _stage = Stage.SecondPoint;
        return CadToolOutcome.Nothing;
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        switch (_stage)
        {
            case Stage.FirstPoint:
                _first = point;
                _stage = Stage.SecondPoint;
                return CadToolOutcome.Nothing;
            case Stage.SecondPoint:
                return Apply(_entity!, Cp(_first), Cp(point));
            default:
                return CadToolOutcome.Say("Kliknite objekt.");
        }
    }

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        ArgumentNullException.ThrowIfNull(keyword);
        if (_stage == Stage.SecondPoint && keyword is "F" or "FIRST")
        {
            _stage = Stage.FirstPoint;
            return CadToolOutcome.Nothing;
        }

        return base.Text(env, keyword);
    }

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        if (_stage == Stage.Object)
        {
            return new CadToolOutcome(null, null, End: true);
        }

        _stage = Stage.Object;
        _entity = null;
        return CadToolOutcome.Nothing;
    }

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        if (_stage != Stage.SecondPoint || _entity is null)
        {
            return [];
        }

        var result = CadBreak.Break(_entity, Cp(_first), Cp(cursor));
        return result.Success ? result.Pieces : [];
    }

    private CadToolOutcome Apply(CadEntity entity, CadPoint first, CadPoint second)
    {
        var result = CadBreak.Break(entity, first, second);
        if (!result.Success)
        {
            _stage = Stage.Object;
            _entity = null;
            return CadToolOutcome.Say("BREAK: " + result.Failure);
        }

        var description = Inv($"BREAK: {entity.TypeName} #{entity.Id}");
        CadToolEdit edit;
        if (result.Pieces.Count == 0)
        {
            edit = new CadToolEdit([entity.Id], [], [], description + " (uklonjen cijeli objekt)");
        }
        else
        {
            var kept = result.Pieces[0] with { Id = entity.Id }; // prvi dio zadržava Id i mjesto u crtežu
            edit = new CadToolEdit([], [.. result.Pieces.Skip(1)], [kept], description);
        }

        return new CadToolOutcome(edit, "  " + edit.Description, End: true);
    }
}
