using Inostvor.Cad;

namespace Inostvor.ViewModels;

/// <summary>Izrezi ostatka lima iz DXF-a (sloj REZ): zatvoreni poligoni kao ravni nizovi x0, y0, x1, y1, …</summary>
public static class SheetCutouts
{
    private const string CutLayer = NestingViewModel.SheetCutoutLayer;

    /// <summary>
    /// Zatvorene polilinije (lukovi izbočenjem se razlažu) i kružnice sloja REZ; obris lima (sloj LIM) i vodovi (LEAD) se preskaču.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<double>> FromDocument(CadDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var result = new List<IReadOnlyList<double>>();
        foreach (var entity in document.Entities)
        {
            if (!string.Equals(entity.Layer, CutLayer, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            switch (entity)
            {
                case CadCircle circle:
                    result.Add(Circle(circle));
                    break;
                case CadPolyline { Closed: true } polyline:
                    result.Add(Polygon(polyline));
                    break;
            }
        }

        return result;
    }

    /// <summary>
    /// Obris ostatka iz sloja LIM (zatvorena polilinija) kad NIJE pravokutnik (stepeničasti rez); za pravokutnik prazno.
    /// </summary>
    public static IReadOnlyList<double> OutlineFromDocument(CadDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var outline = document.Entities
            .OfType<CadPolyline>()
            .FirstOrDefault(p => p.Closed && string.Equals(p.Layer, NestingViewModel.SheetOutlineLayer, StringComparison.OrdinalIgnoreCase));
        if (outline is null)
        {
            return [];
        }

        var points = Polygon(outline);
        var isRectangle = points.Count == 8
            && (Math.Abs(points[0] - points[2]) < 1e-6 || Math.Abs(points[1] - points[3]) < 1e-6)
            && (Math.Abs(points[2] - points[4]) < 1e-6 || Math.Abs(points[3] - points[5]) < 1e-6);
        return isRectangle ? [] : points;
    }

    private static List<double> Circle(CadCircle circle)
    {
        const int Steps = 72;
        var points = new List<double>(Steps * 2);
        for (var i = 0; i < Steps; i++)
        {
            var a = 2.0 * Math.PI * i / Steps;
            points.Add(circle.Center.X + (circle.Radius * Math.Cos(a)));
            points.Add(circle.Center.Y + (circle.Radius * Math.Sin(a)));
        }

        return points;
    }

    private static List<double> Polygon(CadPolyline polyline)
    {
        var vertices = polyline.Vertices;
        var points = new List<double>(vertices.Count * 2);
        for (var i = 0; i < vertices.Count; i++)
        {
            var from = vertices[i];
            var to = vertices[(i + 1) % vertices.Count];
            points.Add(from.X);
            points.Add(from.Y);

            if (Math.Abs(from.Bulge) < 1e-9)
            {
                continue;
            }

            // Luk između vrhova: sweep = 4·atan(bulge); točke po luku (korak ≤ ~5°).
            var sweep = 4.0 * Math.Atan(from.Bulge);
            var chord = Math.Sqrt(((to.X - from.X) * (to.X - from.X)) + ((to.Y - from.Y) * (to.Y - from.Y)));
            if (chord < 1e-9)
            {
                continue;
            }

            var radius = chord / (2.0 * Math.Sin(Math.Abs(sweep) / 2.0));
            var mx = (from.X + to.X) / 2.0;
            var my = (from.Y + to.Y) / 2.0;
            var d = radius * Math.Cos(sweep / 2.0);
            var nx = -(to.Y - from.Y) / chord;
            var ny = (to.X - from.X) / chord;
            var sign = Math.Sign(sweep);
            var cx = mx + (sign * d * nx);
            var cy = my + (sign * d * ny);
            var start = Math.Atan2(from.Y - cy, from.X - cx);
            var steps = Math.Max(2, (int)Math.Ceiling(Math.Abs(sweep) / (Math.PI / 36.0)));
            for (var s = 1; s < steps; s++)
            {
                var a = start + (sweep * s / steps);
                points.Add(cx + (radius * Math.Cos(a)));
                points.Add(cy + (radius * Math.Sin(a)));
            }
        }

        return points;
    }
}
