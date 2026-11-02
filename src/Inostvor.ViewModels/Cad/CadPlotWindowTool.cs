using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>PLOT → Window: dva kuta prozora klikom na crtežu (kao ZOOM prozor); javlja ih natrag plot dijalogu. Ne mijenja dokument.</summary>
internal sealed class CadPlotWindowTool(Action<Point2, Point2> picked) : CadTool
{
    private bool _hasFirst;
    private Point2 _first;

    public override string Name => "PLOTWINDOW";

    public override CadToolWants Wants => CadToolWants.Point;

    public override Point2? BasePoint => _hasFirst ? _first : null;

    public override string Prompt => _hasFirst
        ? "PLOT Odredite suprotni kut područja ispisa:"
        : "PLOT Odredite prvi kut područja ispisa:";

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (!_hasFirst)
        {
            _first = point;
            _hasFirst = true;
            return CadToolOutcome.Nothing;
        }

        if (Math.Abs(point.X - _first.X) < 1e-9 || Math.Abs(point.Y - _first.Y) < 1e-9)
        {
            return CadToolOutcome.Say("Područje mora imati površinu; zadajte drugi kut.");
        }

        picked(_first, point);
        return new CadToolOutcome(null, "  Plot: područje odabrano", End: true);
    }

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        if (!_hasFirst)
        {
            return [];
        }

        return
        [
            new CadPolyline(
                0,
                env.Layer,
                [
                    new CadVertex(_first.X, _first.Y, 0),
                    new CadVertex(cursor.X, _first.Y, 0),
                    new CadVertex(cursor.X, cursor.Y, 0),
                    new CadVertex(_first.X, cursor.Y, 0),
                ],
                true),
        ];
    }
}
