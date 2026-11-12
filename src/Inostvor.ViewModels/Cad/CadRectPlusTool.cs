using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// RECTP (RECT+): pravokutnik zadanih dimenzija iz dijaloga, s ukošenjima/zaobljenjima, osima i rotacijom. Koraci: točka umetanja
/// (hvatište iz dijaloga stavlja se na nju), zatim kut rotacije mišem (klik), upisom kuta ili Enterom (kut iz dijaloga). Kontura ide na
/// aktivni sloj, osi na sloj AXIS.
/// </summary>
internal sealed class CadRectPlusTool(CadRectPlusSettings settings) : CadTool
{
    private Point2? _at;

    public override string Name => "RECTP";

    public override CadToolWants Wants => CadToolWants.Point;

    public override bool AcceptsNumber => _at is not null;

    public override Point2? BasePoint => _at;

    public override string Prompt => _at is null
        ? Inv($"RECTP Odredite točku umetanja ({settings.Width:0.###} × {settings.Height:0.###}):")
        : Inv($"RECTP Odredite kut rotacije mišem ili upišite kut, Enter = {settings.RotationDegrees:0.###}°:");

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        if (_at is not { } at)
        {
            _at = point;
            return CadToolOutcome.Nothing;
        }

        return Commit(env, at, AngleFrom(at, point) ?? settings.RotationDegrees);
    }

    public override CadToolOutcome Number(CadToolEnv env, double value)
    {
        if (_at is not { } at)
        {
            return base.Number(env, value);
        }

        return double.IsFinite(value) ? Commit(env, at, value) : CadToolOutcome.Say("Kut mora biti broj.");
    }

    public override CadToolOutcome Finish(CadToolEnv env)
        => _at is { } at ? Commit(env, at, settings.RotationDegrees) : new CadToolOutcome(null, null, End: true);

    public override IReadOnlyList<CadEntity> Preview(CadToolEnv env, Point2 cursor)
    {
        var (at, angle) = _at is { } fixedAt
            ? (fixedAt, AngleFrom(fixedAt, cursor) ?? settings.RotationDegrees)
            : (cursor, settings.RotationDegrees);
        return CadRectPlus.Build(env.Layer, CadDimension.AxisLayerName, Cp(at), settings with { RotationDegrees = angle }) is { } r
            ? [r.Contour, .. r.Axes]
            : [];
    }

    private CadToolOutcome Commit(CadToolEnv env, Point2 at, double angleDegrees)
    {
        var result = CadRectPlus.Build(env.Layer, CadDimension.AxisLayerName, Cp(at), settings with { RotationDegrees = angleDegrees });
        if (result is null)
        {
            return CadToolOutcome.Say("RECTP: pravokutnik nije moguće izgraditi (provjerite dimenzije te ukošenje/zaobljenje).");
        }

        var description = Inv($"Crtanje: RECTP ({settings.Width:0.###} × {settings.Height:0.###}, {angleDegrees:0.###}°)");
        return new CadToolOutcome(new CadToolEdit([], [result.Contour, .. result.Axes], [], description), "  " + description, End: true);
    }

    /// <summary>Kut smjera od točke umetanja do pokazivača (stupnjevi, 0° = +X); <c>null</c> kad se točke poklapaju.</summary>
    private static double? AngleFrom(Point2 from, Point2 to)
    {
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        return (dx * dx) + (dy * dy) < 1e-18 ? null : Math.Atan2(dy, dx) * 180.0 / Math.PI;
    }
}
