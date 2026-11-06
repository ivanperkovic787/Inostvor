using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// DIVIDE i MEASURE: odabir jednog objekta (dužina, luk, kružnica, polilinija, elipsa, spline), pa broj segmenata (DIVIDE, 2–32767) ili duljina
/// segmenta (MEASURE). Rezultat su TOČKE (POINT) na krivulji. MEASURE počinje od kraja bližeg kliku (zatvorene krivulje od početka; kružnica od 0°).
/// Opcija Block: u crtežu nema definiranih blokova (BLOCK/INSERT nisu implementirani), pa se javlja „blok nije pronađen” kao u AutoCAD-u kad blok ne postoji.
/// </summary>
internal sealed class CadDivideMeasureTool(bool measure) : CadTool
{
    private CadCurvePath? _path;
    private bool _fromEnd;

    public override string Name => measure ? "MEASURE" : "DIVIDE";

    public override bool AcceptsNumber => _path is not null;

    public override CadToolWants Wants => _path is null ? CadToolWants.Entity : CadToolWants.Point;

    public override string Prompt => (_path, measure) switch
    {
        (null, false) => "DIVIDE Odaberite objekt za dijeljenje:",
        (null, true) => "MEASURE Odaberite objekt za mjerenje:",
        (_, false) => "DIVIDE Unesite broj segmenata ili [Block]:",
        _ => "MEASURE Odredite duljinu segmenta ili [Block]:",
    };

    public override CadToolOutcome Pick(CadToolEnv env, CadEntity entity, Point2 click)
    {
        if (_path is not null)
        {
            return base.Pick(env, entity, click);
        }

        if (!CadCurvePath.TryCreate(entity, out var path) || path is null)
        {
            return CadToolOutcome.Say(Name + ": objekt se ne može " + (measure ? "mjeriti" : "dijeliti") + " (podržano: dužina, luk, kružnica, polilinija, elipsa, spline).");
        }

        _path = path;
        _fromEnd = !path.Closed && Distance(click, ToPoint2(path.At(path.Length).Point)) < Distance(click, ToPoint2(path.At(0).Point));
        return CadToolOutcome.Nothing;
    }

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
        => CadToolOutcome.Say(measure ? "MEASURE: upišite duljinu segmenta (broj)." : "DIVIDE: upišite broj segmenata (cijeli broj 2–32767).");

    public override CadToolOutcome Text(CadToolEnv env, string keyword)
    {
        ArgumentNullException.ThrowIfNull(keyword);
        if (_path is not null && (keyword.Equals("B", StringComparison.OrdinalIgnoreCase) || keyword.Equals("BLOCK", StringComparison.OrdinalIgnoreCase)))
        {
            return CadToolOutcome.Say("  Blok nije pronađen: u crtežu nema definiranih blokova (BLOCK/INSERT još nisu implementirani).");
        }

        return base.Text(env, keyword);
    }

    public override CadToolOutcome Number(CadToolEnv env, double value)
    {
        if (_path is null)
        {
            return base.Number(env, value);
        }

        IReadOnlyList<CadPathSample> samples;
        if (measure)
        {
            if (!(value > 0) || !double.IsFinite(value))
            {
                return CadToolOutcome.Say("MEASURE: duljina segmenta mora biti veća od nule.");
            }

            if (_path.Length / value > 100_000)
            {
                return CadToolOutcome.Say("MEASURE: segment je premalen (više od 100000 točaka).");
            }

            samples = _path.Measure(value, _fromEnd);
        }
        else
        {
            var n = (int)Math.Round(value);
            if (Math.Abs(value - n) > 1e-9 || n is < 2 or > 32767)
            {
                return CadToolOutcome.Say("DIVIDE: broj segmenata mora biti cijeli broj između 2 i 32767.");
            }

            samples = _path.Divide(n);
        }

        if (samples.Count == 0)
        {
            return new CadToolOutcome(null, "  " + Name + ": nema točaka za postaviti (segment je dulji od objekta).", End: true);
        }

        var points = samples.Select(s => (CadEntity)new CadPointMark(0, env.Layer, s.Point)).ToList();
        var description = Inv($"{Name} ({points.Count} točaka)");
        return new CadToolOutcome(new CadToolEdit([], points, [], description), "  " + description, End: true);
    }

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);

    private static Point2 ToPoint2(CadPoint p) => new(p.X, p.Y);
}
