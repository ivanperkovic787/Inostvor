using System.Globalization;
using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// TEXT: početna točka, visina, kut, tekst. MTEXT: prvi kut okvira, suprotni kut (širina prelamanja), pa retci teksta;
/// prazan Enter završava. Font, visina, širina i nagib dolaze iz stila teksta crteža (Opcije → Stil teksta); poravnanje je lijevo.
/// Rezultat je jedan <see cref="CadText"/>, crta se konturama slova, a EXPLODE ga razbija u konture za rezanje.
/// </summary>
internal sealed class CadTextTool(bool multi, Func<CadTextStyle> currentStyle) : CadTool
{
    private enum Stage
    {
        Insertion,
        Height,
        Rotation,
        Content,
        Corner2,
        Lines,
    }

    private Stage _stage = Stage.Insertion;
    private double? _heightOverride;
    private Point2 _insertion;
    private Point2 _corner2;
    private double _rotation;
    private readonly List<string> _lines = [];

    public override string Name => multi ? "MTEXT" : "TEXT";

    public override CadToolWants Wants => CadToolWants.Point;

    public override bool AcceptsNumber => _stage is Stage.Height or Stage.Rotation;

    public override bool AcceptsFreeText => _stage is Stage.Content or Stage.Lines;

    public override Point2? BasePoint => _stage is Stage.Rotation or Stage.Corner2 ? _insertion : null;

    public override string Prompt => _stage switch
    {
        Stage.Insertion => Name + (multi ? " Odredite prvi kut:" : " Odredite početnu točku teksta:"),
        Stage.Height => Inv($"TEXT Odredite visinu <{Fmt(Height)}>:"),
        Stage.Rotation => "TEXT Odredite kut teksta <0>:",
        Stage.Corner2 => "MTEXT Odredite suprotni kut okvira:",
        Stage.Lines => "MTEXT Upišite tekst (prazan Enter = kraj):",
        _ => "TEXT Upišite tekst:",
    };

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        switch (_stage)
        {
            case Stage.Insertion:
                _insertion = point;
                _stage = multi ? Stage.Corner2 : Stage.Height;
                return CadToolOutcome.Nothing;
            case Stage.Corner2:
                _corner2 = point;
                _stage = Stage.Lines;
                return CadToolOutcome.Nothing;
            case Stage.Rotation:
                _rotation = Math.Atan2(point.Y - _insertion.Y, point.X - _insertion.X) * 180.0 / Math.PI;
                _stage = Stage.Content;
                return CadToolOutcome.Nothing;
            default:
                return CadToolOutcome.Nothing;
        }
    }

    public override CadToolOutcome Number(CadToolEnv env, double value)
    {
        switch (_stage)
        {
            case Stage.Height:
                if (!(value > 0) || !double.IsFinite(value))
                {
                    return CadToolOutcome.Say("Visina mora biti veća od nule.");
                }

                _heightOverride = value;
                _stage = Stage.Rotation;
                return CadToolOutcome.Nothing;
            case Stage.Rotation:
                _rotation = value;
                _stage = Stage.Content;
                return CadToolOutcome.Nothing;
            default:
                return base.Number(env, value);
        }
    }

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        ArgumentNullException.ThrowIfNull(keyword);
        switch (_stage)
        {
            case Stage.Content:
                return Create(env, keyword);
            case Stage.Lines:
                _lines.Add(keyword);
                return CadToolOutcome.Say(Inv($"  Redak {_lines.Count}: {keyword}"));
            default:
                return base.Text(env, keyword);
        }
    }

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        switch (_stage)
        {
            case Stage.Height:
                // Enter = zadana visina iz stila teksta.
                _stage = Stage.Rotation;
                return CadToolOutcome.Nothing;
            case Stage.Rotation:
                // Enter = kut 0.
                _rotation = 0.0;
                _stage = Stage.Content;
                return CadToolOutcome.Nothing;
            case Stage.Lines when _lines.Count > 0:
                return Create(env, string.Join('\n', _lines));
            default:
                return new CadToolOutcome(null, null, End: true);
        }
    }

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
        => _stage == Stage.Corner2 && CadShapes.Rectangle(env.Layer, Cp(_insertion), Cp(cursor)) is { } frame ? [frame] : [];

    private double Height => _heightOverride ?? currentStyle().Height;

    private static string Fmt(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    private CadToolOutcome Create(CadToolEnv env, string content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return CadToolOutcome.Say("  Tekst je prazan.");
        }

        var style = currentStyle();
        var width = Math.Clamp(style.WidthFactor, 0.01, 100.0);
        var oblique = Math.Clamp(style.ObliqueDegrees, -85.0, 85.0);
        CadText text;
        if (multi)
        {
            // Okvir: širina određuje prelamanje; točka umetanja je gornji lijevi kut.
            var minX = Math.Min(_insertion.X, _corner2.X);
            var maxX = Math.Max(_insertion.X, _corner2.X);
            var top = Math.Max(_insertion.Y, _corner2.Y);
            text = new CadText(0, env.Layer, Cp(new Point2(minX, top)), content, Height, 0.0, style.Family,
                width, oblique, CadTextHorizontal.Left, CadTextVertical.Top, IsMulti: true, BoxWidth: maxX - minX);
        }
        else
        {
            text = new CadText(0, env.Layer, Cp(_insertion), content, Height, _rotation, style.Family,
                width, oblique, CadTextHorizontal.Left, CadTextVertical.Baseline);
        }

        return new CadToolOutcome(new CadToolEdit([], [text], [], "Tekst: " + Name), null, End: true);
    }
}
