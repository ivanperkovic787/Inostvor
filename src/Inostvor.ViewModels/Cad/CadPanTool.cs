using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// PAN: pomak pogleda zadavanjem dviju točaka (sadržaj se pomiče za vektor od prve do druge točke). Ručni pomak (srednja tipka,
/// povlačenje) ostaje dostupan cijelo vrijeme. Ne mijenja dokument: nema Undo koraka.
/// </summary>
internal sealed class CadPanTool(Action<double, double> pan) : CadTool
{
    private Point2? _first;

    public override string Name => "PAN";

    public override CadToolWants Wants => CadToolWants.Point;

    public override Point2? BasePoint => _first;

    public override string? HelpText =>
        "PAN pomiče pogled: pokazivač je ručica, a crtež se pomiče držanjem lijeve tipke i pomicanjem miša.\n"
        + "  Esc ili Enter završava naredbu. Točke se mogu i zadati tipkovnicom (bazna i druga točka). Dokument se ne mijenja.";

    public override string Prompt => _first is null ? "PAN Povucite crtež lijevom tipkom (Esc = kraj) ili odredite baznu točku:" : "PAN Odredite drugu točku pomaka:";

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (_first is not { } first)
        {
            _first = point;
            return CadToolOutcome.Nothing;
        }

        pan(point.X - first.X, point.Y - first.Y);
        return new CadToolOutcome(null, null, End: true);
    }

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);
}
