namespace Inostvor.Cad;

/// <summary>Način zadavanja kružnice u CIRCLE+: središte i polumjer, dvije točke (promjer), tri točke ili dvije tangente i polumjer.</summary>
public enum CadCircleDefinition
{
    CenterRadius,
    TwoPoint,
    ThreePoint,
    TangentTangentRadius,
}

/// <summary>
/// Postavke CIRCLE+: način zadavanja, produžetak krakova osi preko ruba kružnice (<see cref="Overshoot"/>) i praznina u središtu križa
/// (<see cref="CenterGap"/> = ukupna širina praznine; krakovi počinju na pola praznine od središta).
/// </summary>
public sealed record CadCirclePlusSettings(
    CadCircleDefinition Definition = CadCircleDefinition.CenterRadius,
    double Overshoot = 3.0,
    double CenterGap = 0.0,
    bool OvershootIsPercent = false);

/// <summary>CIRCLE+: četiri kraka osi (0°, 90°, 180°, 270°) oko središta kružnice, na sloju osi.</summary>
public static class CadCirclePlus
{
    /// <summary>Produžetak krakova u jedinicama crteža: zadana vrijednost ili postotak promjera kružnice (kružnica ima samo tu dimenziju).</summary>
    public static double OvershootFor(CadCirclePlusSettings settings, double radius)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.OvershootIsPercent ? settings.Overshoot / 100.0 * 2 * radius : settings.Overshoot;
    }

    /// <summary>Četiri linije osi; <c>null</c> kad su ulazi nevaljani ili je praznina veća od kraka.</summary>
    public static IReadOnlyList<CadLine>? Axes(string axisLayer, CadPoint center, double radius, double overshoot, double centerGap)
    {
        if (!double.IsFinite(center.X) || !double.IsFinite(center.Y) || !double.IsFinite(radius) || !(radius > 0)
            || !double.IsFinite(overshoot) || overshoot < 0 || !double.IsFinite(centerGap) || centerGap < 0)
        {
            return null;
        }

        var inner = centerGap / 2;
        var outer = radius + overshoot;
        if (!(inner < outer))
        {
            return null;
        }

        return
        [
            new CadLine(0, axisLayer, new CadPoint(center.X + inner, center.Y), new CadPoint(center.X + outer, center.Y)),
            new CadLine(0, axisLayer, new CadPoint(center.X, center.Y + inner), new CadPoint(center.X, center.Y + outer)),
            new CadLine(0, axisLayer, new CadPoint(center.X - inner, center.Y), new CadPoint(center.X - outer, center.Y)),
            new CadLine(0, axisLayer, new CadPoint(center.X, center.Y - inner), new CadPoint(center.X, center.Y - outer)),
        ];
    }
}
