using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// ZOOM (kao u AutoCAD-u): dvije točke = prozor; broj = faktor prema trenutnom pogledu (2 = povećaj dvaput, 0.5 = smanji);
/// opcije [A]ll i [E]xtents (cijeli crtež), [P]revious (prethodni pogled), [W]indow (prozor), [C]enter (središte i visina),
/// [S]cale (faktor). Ne mijenja dokument: nema Undo koraka.
/// </summary>
internal sealed class CadZoomTool(
    Action extents,
    Action<Point2, Point2> window,
    Func<bool> previous,
    Action<double> scale,
    Action<Point2, double> center) : CadTool
{
    private enum Stage
    {
        Start,
        Corner,
        CenterPoint,
        CenterHeight,
        ScaleValue,
    }

    private Stage _stage = Stage.Start;
    private Point2 _first;
    private Point2 _center;

    public override string Name => "ZOOM";

    public override CadToolWants Wants => CadToolWants.Point;

    public override bool AcceptsNumber => true;

    public override Point2? BasePoint => _stage == Stage.Corner ? _first : null;

    public override string Prompt => _stage switch
    {
        Stage.Corner => "ZOOM Odredite suprotni kut prozora:",
        Stage.CenterPoint => "ZOOM Odredite središte pogleda:",
        Stage.CenterHeight => "ZOOM Unesite visinu pogleda:",
        Stage.ScaleValue => "ZOOM Unesite faktor mjerila (2 = povećaj, 0.5 = smanji):",
        _ => "ZOOM Odredite kut prozora, faktor mjerila ili [A/C/E/P/S/W]:",
    };

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        switch (_stage)
        {
            case Stage.Start:
                _first = point;
                _stage = Stage.Corner;
                return CadToolOutcome.Nothing;
            case Stage.Corner:
                if (Math.Abs(point.X - _first.X) < 1e-9 || Math.Abs(point.Y - _first.Y) < 1e-9)
                {
                    return CadToolOutcome.Say("Prozor mora imati površinu; zadajte drugi kut.");
                }

                window(_first, point);
                return Done("  Zoom: prozor");
            case Stage.CenterPoint:
                _center = point;
                _stage = Stage.CenterHeight;
                return CadToolOutcome.Nothing;
            default:
                return CadToolOutcome.Say("Zadajte broj.");
        }
    }

    public override CadToolOutcome Number(CadToolEnv env, double value)
    {
        if (!(value > 0) || !double.IsFinite(value))
        {
            return CadToolOutcome.Say("Vrijednost mora biti veća od nule.");
        }

        switch (_stage)
        {
            case Stage.CenterHeight:
                center(_center, value);
                return Done("  Zoom: središte");
            case Stage.Start:
            case Stage.ScaleValue:
                scale(value);
                return Done("  Zoom: faktor " + value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
            default:
                return CadToolOutcome.Say("Zadajte točku.");
        }
    }

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        switch (keyword)
        {
            case "A":
            case "ALL":
            case "E":
            case "EXTENTS":
                extents();
                return Done("  Zoom: cijeli crtež");
            case "P":
            case "PREVIOUS":
                return previous() ? Done("  Zoom: prethodni pogled") : CadToolOutcome.Say("Nema prethodnog pogleda.");
            case "W":
            case "WINDOW":
                _stage = Stage.Start;
                return CadToolOutcome.Nothing;
            case "C":
            case "CENTER":
                _stage = Stage.CenterPoint;
                return CadToolOutcome.Nothing;
            case "S":
            case "SCALE":
                _stage = Stage.ScaleValue;
                return CadToolOutcome.Nothing;
            default:
                return base.Text(env, keyword);
        }
    }

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        if (_stage != Stage.Corner)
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

    private static CadToolOutcome Done(string message) => new(null, message, End: true);
}
