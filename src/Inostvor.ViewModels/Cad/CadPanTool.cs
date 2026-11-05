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
        "PAN pomiče pogled: zadajte baznu točku, pa drugu točku; sadržaj se pomiče za taj vektor.\n"
        + "  Pomak se može i stalno raditi povlačenjem srednje tipke miša. Dokument se ne mijenja.";

    public override string Prompt => _first is null ? "PAN Odredite baznu točku pomaka:" : "PAN Odredite drugu točku pomaka:";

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
