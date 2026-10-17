using Inostvor.Kernel;

namespace Inostvor.Import.Common;

/// <summary>
/// R3-D15 (docs/design/R3-DWG-PLAN.md §16.17): ELLIPSE u obliku zapisa DXF/DWG (kodovi 10/11/40/41/42) — središte,
/// vektor velike osi od središta, omjer osi i PARAMETRI t u radijanima. Ovo je JEDINO mjesto semantičke pretvorbe tog
/// oblika u <see cref="CadEllipse"/> (D15-a): adapter predaje izvorne vrijednosti bez obrade. Neispravan zapis daje
/// <see cref="CadRejected"/> (pretvorba: <c>DEGENERATE_ENTITY</c>) — bez tihe korekcije i bez stvaranja geometrije (D15-b).
/// </summary>
internal static class CadEllipseAxisForm
{
    /// <summary>
    /// Pune osi = 2·|v| i 2·|v|·omjer, kut velike osi = atan2(v.Y, v.X) u stupnjevima, granice kao
    /// <see cref="CadEllipseBounds.ParameterRadians"/> (parametar raste; kraj manji od početka = luk preko nule, D15-d).
    /// Puna elipsa SAMO kad je |kraj − početak| = 2π (kanonski zapis); jednaki parametri inače su neispravan zapis (D15-c).
    /// Normala nije +Z/−Z: vraća se elipsa bez provjere osi — pretvorba je odbija s <c>UNSUPPORTED_NORMAL</c> kao i druge.
    /// </summary>
    public static CadEntity Create(
        string? handle, string? layerName, bool layerFrozen, bool layerVisible, CadPoint3 normal, string typeName,
        CadPoint3 center, CadPoint3 majorAxisEnd, double radiusRatio, double startParameter, double endParameter)
    {
        CadRejected Reject(string reason)
            => new(handle, layerName, layerFrozen, layerVisible, normal, typeName, "ELLIPSE: " + reason + " — preskočena.");

        if (!IsFinite(center) || !IsFinite(majorAxisEnd)
            || !double.IsFinite(radiusRatio) || !double.IsFinite(startParameter) || !double.IsFinite(endParameter))
        {
            return Reject("vrijednost zapisa nije konačan broj");
        }

        var axisNormal = Math.Abs(normal.X) < Tolerance.Relative && Math.Abs(normal.Y) < Tolerance.Relative;
        if (axisNormal && Math.Abs(majorAxisEnd.Z) > Tolerance.Geometric)
        {
            return Reject("velika os nije u ravnini elipse");
        }

        var a = Math.Sqrt((majorAxisEnd.X * majorAxisEnd.X) + (majorAxisEnd.Y * majorAxisEnd.Y));
        if (a < Tolerance.Geometric)
        {
            return Reject("velika os duljine nula");
        }

        if (!(radiusRatio > 0.0) || radiusRatio > 1.0 + Tolerance.Relative)
        {
            return Reject(FormattableString.Invariant($"omjer osi {radiusRatio:R} izvan intervala (0, 1]"));
        }

        if (a * radiusRatio < Tolerance.Geometric)
        {
            return Reject("mala os duljine nula");
        }

        var sweep = endParameter - startParameter;
        var isFull = Math.Abs(Math.Abs(sweep) - Math.Tau) <= Tolerance.Angular;
        if (!isFull && MathUtil.NormalizeAngle(sweep) < Tolerance.Angular)
        {
            return Reject("početni i završni parametar su jednaki, a zapis nije kanonska puna elipsa");
        }

        var rotationDeg = Math.Atan2(majorAxisEnd.Y, majorAxisEnd.X) * 180.0 / Math.PI;
        return new CadEllipse(
            handle, layerName, layerFrozen, layerVisible, normal, typeName,
            center, 2.0 * a, 2.0 * a * radiusRatio, rotationDeg,
            CadEllipseBounds.ParameterRadians, startParameter, endParameter, isFull);
    }

    private static bool IsFinite(CadPoint3 p) => double.IsFinite(p.X) && double.IsFinite(p.Y) && double.IsFinite(p.Z);
}
