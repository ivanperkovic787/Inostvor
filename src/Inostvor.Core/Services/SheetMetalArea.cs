using Inostvor.Core.Model.Geometry;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Services;

/// <summary>
/// Neto površina metala dijela [mm²]: vanjska kontura minus rupe (točna, uključuje lukove i kružnice), za razliku od
/// gabarita. Iz toga se računa neto iskoristivost lima = metal postavljenih komada / površina lima.
/// </summary>
public static class SheetMetalArea
{
    /// <summary>Površina metala jednog komada: zbroj vanjskih obrisa minus zbroj rupa. Otvorene i neklasificirane konture se ne broje.</summary>
    public static double Net(IReadOnlyList<Contour> contours)
    {
        ArgumentNullException.ThrowIfNull(contours);

        var area = 0.0;
        foreach (var contour in contours)
        {
            switch (contour.Kind)
            {
                case ContourKind.Outer:
                    area += Enclosed(contour);
                    break;
                case ContourKind.Hole:
                    area -= Enclosed(contour);
                    break;
                default:
                    break;
            }
        }

        return Math.Max(0.0, area);
    }

    /// <summary>Neto iskoristivost 0..1: metal komada podijeljen površinom lima. Lim bez površine daje 0.</summary>
    public static double Utilization(double metalAreaMm2, double sheetWidthMm, double sheetHeightMm)
    {
        var sheet = sheetWidthMm * sheetHeightMm;
        return sheet > 0.0 && double.IsFinite(sheet) ? Math.Clamp(metalAreaMm2 / sheet, 0.0, 1.0) : 0.0;
    }

    /// <summary>Apsolutna površina zatvorenog obrisa (Greenova formula po segmentima; lukovi točno).</summary>
    private static double Enclosed(Contour contour)
    {
        var twice = 0.0;
        foreach (var segment in contour.Polyline)
        {
            var a = segment.StartPoint;
            var b = segment.EndPoint;
            if (segment is ArcSeg arc)
            {
                // ∮ (x dy − y dx) po luku: r²·sweep + cx·(y1−y0) − cy·(x1−x0).
                twice += (arc.Radius * arc.Radius * arc.SweepAngle) + (arc.Center.X * (b.Y - a.Y)) - (arc.Center.Y * (b.X - a.X));
            }
            else
            {
                twice += (a.X * b.Y) - (b.X * a.Y);
            }
        }

        return Math.Abs(twice) / 2.0;
    }
}
