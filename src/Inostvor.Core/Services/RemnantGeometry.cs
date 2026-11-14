using Inostvor.Core.Model.Project;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Services;

/// <summary>
/// Koristan ostatak lima: dio lima IZA zadnjeg reza (rez ide od ruba do ruba lima). Crta se od gabarita komada
/// pomaknutog za odmak. Koordinate lima: (0,0) je donji lijevi kut, lim je W × H.
/// </summary>
public static class RemnantGeometry
{
    /// <summary>Površina korisnog ostatka [mm²]. 0 za <see cref="RemnantMode.None"/> ili lim bez komada.</summary>
    public static double Area(RemnantMode mode, double width, double height, IReadOnlyList<Aabb> boxes, double offsetMm)
    {
        ArgumentNullException.ThrowIfNull(boxes);
        if (mode == RemnantMode.None || boxes.Count == 0 || width <= 0.0 || height <= 0.0)
        {
            return 0.0;
        }

        var offset = Math.Max(0.0, offsetMm);
        var cutX = Math.Clamp(boxes.Max(b => b.MaxX) + offset, 0.0, width);
        var cutY = Math.Clamp(boxes.Max(b => b.MaxY) + offset, 0.0, height);

        return mode switch
        {
            RemnantMode.Vertical => (width - cutX) * height,
            RemnantMode.Horizontal => width * (height - cutY),
            RemnantMode.LShape => (width * height) - (cutX * cutY),
            RemnantMode.Stepped => SteppedArea(width, height, boxes, offset),
            _ => 0.0,
        };
    }

    /// <summary>
    /// Stepenasta crta (ne raste udesno): visina reza u točki x je najviša gornja strana komada kojem desni rub
    /// (plus odmak) još seže do x. Ostatak je sve iznad crte.
    /// </summary>
    private static double SteppedArea(double width, double height, IReadOnlyList<Aabb> boxes, double offset)
    {
        var edges = boxes
            .Select(b => (Right: Math.Clamp(b.MaxX + offset, 0.0, width), Top: Math.Clamp(b.MaxY + offset, 0.0, height)))
            .OrderBy(e => e.Right)
            .ToList();

        var area = 0.0;
        var x = 0.0;
        for (var i = 0; i < edges.Count; i++)
        {
            var right = edges[i].Right;
            if (right <= x)
            {
                continue;
            }

            // Visina na [x, right]: najviši vrh među komadima kojima desni rub >= right.
            var top = 0.0;
            for (var j = i; j < edges.Count; j++)
            {
                top = Math.Max(top, edges[j].Top);
            }

            area += (right - x) * (height - top);
            x = right;
        }

        return area + ((width - x) * height);
    }
}
