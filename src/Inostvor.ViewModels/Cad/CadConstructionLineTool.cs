using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// XLINE (beskonačna linija) i RAY (polupravac). XLINE: točka pa smjer kroz drugu točku (ponavlja se do Entera), ili opcije H (vodoravna),
/// V (okomita), A (kut), B (simetrala kuta zadanog vrhom i dvjema točkama), O (paralela zadanoj dužini ili liniji na odmaku). RAY: početna
/// točka pa točke kroz koje polupravci prolaze. Sve linije jedne naredbe su jedan korak Undo-a.
/// </summary>
internal sealed class CadConstructionLineTool(bool isRay) : CadTool
{
    private enum Stage
    {
        Origin,
        Through,
        Horizontal,
        Vertical,
        AngleValue,
        AngleThrough,
        BisectVertex,
        BisectStart,
        BisectEnd,
        OffsetDistance,
        OffsetEntity,
        OffsetSide,
    }

    private Stage _stage = Stage.Origin;
    private Point2 _origin;
    private Point2 _bisectStart;
    private double _angle;
    private double _distance;
    private CadEntity? _offsetSource;
    private int _count;

    public override string Name => isRay ? "RAY" : "XLINE";

    public override CadToolWants Wants => _stage == Stage.OffsetEntity ? CadToolWants.Entity : CadToolWants.Point;

    public override bool AcceptsNumber => _stage is Stage.AngleValue or Stage.OffsetDistance;

    public override Point2? BasePoint => _stage is Stage.Through or Stage.BisectStart or Stage.BisectEnd ? _origin : null;

    public override string? HelpText => isRay
        ? "RAY: početna točka, pa točke kroz koje prolaze polupravci."
        : "XLINE: točka pa smjer; opcije H (vodoravna), V (okomita), A (kut), B (simetrala), O (odmak).";

    public override string Prompt => _stage switch
    {
        Stage.Origin => isRay ? "RAY Odredite početnu točku:" : "XLINE Odredite točku ili [H/V/A/B/O]:",
        Stage.Through => Name + " Odredite točku kroz koju prolazi:",
        Stage.Horizontal => "XLINE Odredite točku kroz koju prolazi vodoravna linija:",
        Stage.Vertical => "XLINE Odredite točku kroz koju prolazi okomita linija:",
        Stage.AngleValue => "XLINE Unesite kut (stupnjevi):",
        Stage.AngleThrough => "XLINE Odredite točku kroz koju prolazi linija:",
        Stage.BisectVertex => "XLINE Odredite vrh kuta:",
        Stage.BisectStart => "XLINE Odredite početnu točku kuta:",
        Stage.BisectEnd => "XLINE Odredite završnu točku kuta:",
        Stage.OffsetDistance => "XLINE Unesite razmak odmaka:",
        Stage.OffsetEntity => "XLINE Odaberite dužinu ili konstrukcijsku liniju:",
        _ => "XLINE Odredite stranu odmaka:",
    };

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        switch (_stage)
        {
            case Stage.Origin:
                _origin = point;
                _stage = Stage.Through;
                return CadToolOutcome.Nothing;
            case Stage.BisectVertex:
                _origin = point;
                _stage = Stage.BisectStart;
                return CadToolOutcome.Nothing;
            case Stage.BisectStart:
                _bisectStart = point;
                _stage = Stage.BisectEnd;
                return CadToolOutcome.Nothing;
            case Stage.Through:
            case Stage.Horizontal:
            case Stage.Vertical:
            case Stage.AngleThrough:
            case Stage.BisectEnd:
            case Stage.OffsetSide:
                break;
            default:
                return CadToolOutcome.Nothing;
        }

        var line = Build(env, point);
        if (line is null)
        {
            return CadToolOutcome.Say("Smjer nije moguće odrediti (točke se poklapaju).");
        }

        var outcome = new CadToolOutcome(new CadToolEdit([], [line], [], "Crtanje: " + Name, ContinueGroup: _count > 0));
        _count++;
        if (_stage == Stage.OffsetSide)
        {
            _stage = Stage.OffsetEntity;
        }

        return outcome;
    }

    public override CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click)
    {
        if (_stage != Stage.OffsetEntity)
        {
            return CadToolOutcome.Nothing;
        }

        if (entity is not (CadLine or CadConstructionLine))
        {
            return CadToolOutcome.Say("Odaberite dužinu ili konstrukcijsku liniju.");
        }

        _offsetSource = entity;
        _stage = Stage.OffsetSide;
        return CadToolOutcome.Nothing;
    }

    public override CadToolOutcome Number(CadToolEnv env, double value)
    {
        switch (_stage)
        {
            case Stage.AngleValue:
                _angle = value;
                _stage = Stage.AngleThrough;
                return CadToolOutcome.Nothing;
            case Stage.OffsetDistance:
                if (!(value > 0) || !double.IsFinite(value))
                {
                    return CadToolOutcome.Say("Razmak mora biti veći od nule.");
                }

                _distance = value;
                _stage = Stage.OffsetEntity;
                return CadToolOutcome.Nothing;
            default:
                return base.Number(env, value);
        }
    }

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        if (_stage == Stage.Origin && !isRay)
        {
            switch (keyword)
            {
                case "H":
                    _stage = Stage.Horizontal;
                    return CadToolOutcome.Nothing;
                case "V":
                    _stage = Stage.Vertical;
                    return CadToolOutcome.Nothing;
                case "A":
                    _stage = Stage.AngleValue;
                    return CadToolOutcome.Nothing;
                case "B":
                    _stage = Stage.BisectVertex;
                    return CadToolOutcome.Nothing;
                case "O":
                    _stage = Stage.OffsetDistance;
                    return CadToolOutcome.Nothing;
                default:
                    break;
            }
        }

        return base.Text(env, keyword);
    }

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
        => Build(env, cursor) is { } line ? [line] : [];

    private CadConstructionLine? Build(CadToolEnv env, Point2 p) => _stage switch
    {
        Stage.Through => CadConstructionLine.Through(env.Layer, Cp(_origin), Cp(p), isRay),
        Stage.Horizontal => CadConstructionLine.AtAngle(env.Layer, Cp(p), 0, isRay: false),
        Stage.Vertical => CadConstructionLine.AtAngle(env.Layer, Cp(p), 90, isRay: false),
        Stage.AngleThrough => CadConstructionLine.AtAngle(env.Layer, Cp(p), _angle, isRay: false),
        Stage.BisectEnd => Bisect(env, p),
        Stage.OffsetSide => OffsetLine(env, p),
        _ => null,
    };

    /// <summary>Simetrala kuta s vrhom u <c>_origin</c>, jednim krakom kroz <c>_bisectStart</c> i drugim kroz <paramref name="end"/>.</summary>
    private CadConstructionLine? Bisect(CadToolEnv env, Point2 end)
    {
        var a = UnitVector(_origin, _bisectStart);
        var b = UnitVector(_origin, end);
        if (a is not { } u1 || b is not { } u2)
        {
            return null;
        }

        var sx = u1.X + u2.X;
        var sy = u1.Y + u2.Y;
        if (Math.Sqrt((sx * sx) + (sy * sy)) < 1e-9)
        {
            (sx, sy) = (-u1.Y, u1.X); // kraci su suprotni: simetrala je okomita na njih
        }

        return new CadConstructionLine(0, env.Layer, Cp(_origin), new CadPoint(sx, sy), false);
    }

    /// <summary>Linija paralelna odabranoj dužini ili liniji, pomaknuta za zadani razmak na stranu na kojoj je <paramref name="side"/>.</summary>
    private CadConstructionLine? OffsetLine(CadToolEnv env, Point2 side)
    {
        CadPoint origin;
        CadPoint direction;
        switch (_offsetSource)
        {
            case CadLine line:
            {
                var dx = line.End.X - line.Start.X;
                var dy = line.End.Y - line.Start.Y;
                var length = Math.Sqrt((dx * dx) + (dy * dy));
                if (length < 1e-12)
                {
                    return null;
                }

                origin = line.Start;
                direction = new CadPoint(dx / length, dy / length);
                break;
            }

            case CadConstructionLine guide:
                origin = guide.Origin;
                direction = guide.Unit;
                break;
            default:
                return null;
        }

        var sign = ((direction.X * (side.Y - origin.Y)) - (direction.Y * (side.X - origin.X))) >= 0 ? 1.0 : -1.0;
        var moved = new CadPoint(origin.X - (direction.Y * sign * _distance), origin.Y + (direction.X * sign * _distance));
        return new CadConstructionLine(0, env.Layer, moved, direction, false);
    }

    private static (double X, double Y)? UnitVector(Point2 from, Point2 to)
    {
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        var length = Math.Sqrt((dx * dx) + (dy * dy));
        return length < 1e-12 ? null : (dx / length, dy / length);
    }
}
