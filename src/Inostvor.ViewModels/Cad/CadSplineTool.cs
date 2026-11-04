using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// SPLINE kao u AutoCAD-u: niz fit točaka kroz koje prolazi glatka krivulja. Enter završava točke, pa se traže početna i završna
/// tangenta (točka određuje smjer; Enter = zadano, procjena iz susjednih točaka). C zatvara krivulju (jedna tangenta na spoju), U poništava
/// zadnju točku. Rezultat je jedan kubični SPLINE koji se sprema u DXF.
/// </summary>
internal sealed class CadSplineTool : CadTool
{
    private enum Stage
    {
        Points,
        StartTangent,
        EndTangent,
        ClosedTangent,
    }

    private readonly List<Point2> _points = [];
    private Stage _stage = Stage.Points;
    private Point2? _startTangentPoint;

    public override string Name => "SPLINE";

    public override CadToolWants Wants => CadToolWants.Point;

    public override Point2? BasePoint => _stage switch
    {
        Stage.StartTangent or Stage.ClosedTangent => _points.Count > 0 ? _points[0] : null,
        Stage.EndTangent => _points.Count > 0 ? _points[^1] : null,
        _ => _points.Count > 0 ? _points[^1] : null,
    };

    public override string Prompt => _stage switch
    {
        Stage.StartTangent => "SPLINE Odredite početnu tangentu <zadano>:",
        Stage.EndTangent => "SPLINE Odredite završnu tangentu <zadano>:",
        Stage.ClosedTangent => "SPLINE Odredite tangentu <zadano>:",
        _ => _points.Count == 0
            ? "SPLINE Odredite prvu točku:"
            : _points.Count >= 3
                ? "SPLINE Odredite sljedeću točku ili [C/U] <početna tangenta>:"
                : "SPLINE Odredite sljedeću točku ili [U] <početna tangenta>:",
    };

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        switch (_stage)
        {
            case Stage.Points:
                if (_points.Count > 0 && Distance(_points[^1], point) < 1e-9)
                {
                    return CadToolOutcome.Say("Točka se poklapa s prethodnom.");
                }

                _points.Add(point);
                return CadToolOutcome.Nothing;
            case Stage.StartTangent:
                _startTangentPoint = point;
                _stage = Stage.EndTangent;
                return CadToolOutcome.Nothing;
            case Stage.EndTangent:
                return Create(env, closed: false, startTangent: Direction(_points[0], _startTangentPoint), endTangent: Direction(_points[^1], point));
            default:
                return Create(env, closed: true, startTangent: Direction(_points[0], point), endTangent: null);
        }
    }

    public override CadToolOutcome? UndoStep(CadToolEnv env) => _stage == Stage.Points && _points.Count > 0 ? Text(env, "U") : null;

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        if (_stage != Stage.Points)
        {
            return base.Text(env, keyword);
        }

        switch (keyword)
        {
            case "U":
                if (_points.Count == 0)
                {
                    return CadToolOutcome.Say("Nema točke za poništavanje.");
                }

                _points.RemoveAt(_points.Count - 1);
                return CadToolOutcome.Say("  Zadnja točka poništena.");
            case "C":
                if (_points.Count < 3)
                {
                    return CadToolOutcome.Say("Za zatvaranje trebaju barem tri točke.");
                }

                _stage = Stage.ClosedTangent;
                return CadToolOutcome.Nothing;
            default:
                return base.Text(env, keyword);
        }
    }

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        switch (_stage)
        {
            case Stage.Points:
                if (_points.Count == 0)
                {
                    return new CadToolOutcome(null, null, End: true);
                }

                if (_points.Count < 2)
                {
                    return CadToolOutcome.Say("Spline traži najmanje dvije točke.");
                }

                _stage = Stage.StartTangent;
                return CadToolOutcome.Nothing;
            case Stage.StartTangent:
                _startTangentPoint = null;
                _stage = Stage.EndTangent;
                return CadToolOutcome.Nothing;
            case Stage.EndTangent:
                return Create(env, closed: false, startTangent: Direction(_points[0], _startTangentPoint), endTangent: null);
            default:
                return Create(env, closed: true, startTangent: null, endTangent: null);
        }
    }

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        switch (_stage)
        {
            case Stage.Points:
            {
                if (_points.Count == 0 || Distance(_points[^1], cursor) < 1e-9)
                {
                    return [];
                }

                if (_points.Count == 1)
                {
                    return [new CadLine(0, env.Layer, Cp(_points[0]), Cp(cursor))];
                }

                var through = _points.Select(Cp).Append(Cp(cursor)).ToList();
                return Fit(env, through, closed: false, null, null);
            }

            case Stage.StartTangent:
                return Fit(env, _points.Select(Cp).ToList(), closed: false, Direction(_points[0], cursor), null);
            case Stage.EndTangent:
                return Fit(env, _points.Select(Cp).ToList(), closed: false, Direction(_points[0], _startTangentPoint), Direction(_points[^1], cursor));
            default:
                return Fit(env, _points.Select(Cp).ToList(), closed: true, Direction(_points[0], cursor), null);
        }
    }

    private static CadPoint? Direction(Point2 from, Point2? to)
        => to is { } t && Distance(from, t) > 1e-9 ? new CadPoint(t.X - from.X, t.Y - from.Y) : null;

    private static IReadOnlyList<CadEntity> Fit(CadToolEnv env, IReadOnlyList<CadPoint> through, bool closed, CadPoint? start, CadPoint? end)
        => CadSplineFit.TryFit(env.Layer, through, closed, start, end, out var spline, out _) && spline is not null ? [spline] : [];

    private CadToolOutcome Create(CadToolEnv env, bool closed, CadPoint? startTangent, CadPoint? endTangent)
    {
        var through = _points.Select(Cp).ToList();
        if (!CadSplineFit.TryFit(env.Layer, through, closed, startTangent, endTangent, out var spline, out var error) || spline is null)
        {
            _stage = Stage.Points;
            _startTangentPoint = null;
            return CadToolOutcome.Say("SPLINE: " + error);
        }

        return new CadToolOutcome(new CadToolEdit([], [spline], [], "Crtanje: SPLINE"), null, End: true);
    }
}
