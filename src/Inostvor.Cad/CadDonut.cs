namespace Inostvor.Cad;

/// <summary>DONUT: zatvorena polilinija od dva luka (bulge 1) s konstantnom širinom — kao u AutoCAD-u, ne poseban tip entiteta.</summary>
public static class CadDonut
{
    /// <summary>
    /// Središnji promjer = (unutarnji + vanjski)/2, širina = (vanjski − unutarnji)/2. Unutarnji 0 daje puni disk; jednaki promjeri daju
    /// kružnicu bez širine. <c>null</c> kad je vanjski ≤ 0, unutarnji &lt; 0 ili unutarnji &gt; vanjski.
    /// </summary>
    public static CadPolyline? Create(string layer, CadPoint center, double insideDiameter, double outsideDiameter)
    {
        ArgumentNullException.ThrowIfNull(layer);
        if (!(outsideDiameter > 0) || insideDiameter < 0 || insideDiameter > outsideDiameter
            || !double.IsFinite(insideDiameter) || !double.IsFinite(outsideDiameter))
        {
            return null;
        }

        var radius = (insideDiameter + outsideDiameter) / 4.0;
        var width = (outsideDiameter - insideDiameter) / 2.0;
        return new CadPolyline(
            0,
            layer,
            [
                new CadVertex(center.X - radius, center.Y, 1.0, width, width),
                new CadVertex(center.X + radius, center.Y, 1.0, width, width),
            ],
            true);
    }
}
