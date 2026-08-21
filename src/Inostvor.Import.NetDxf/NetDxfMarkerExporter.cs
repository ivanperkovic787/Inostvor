using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Validation;
using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;
using netDxf;
using netDxf.Entities;
using netDxf.Tables;
using Vector2 = netDxf.Vector2;

namespace Inostvor.Import.NetDxf;

/// <summary>
/// ADR-029: izvoz DXF-a s vjernom geometrijom dijela + oznakama grešaka za popravak u CAD-u.
/// Geometrija (linije/lukovi) na editabilnom layeru; oznake (kružić = gap, kvadrat = samopresjek)
/// + tekst na ZAKLJUČANIM layerima (referenca; operater ih obriše kad sve popravi). Boja i oblik
/// razlikuju TIP greške. Determinističko (redoslijed ulaza), UI-neovisno.
/// </summary>
internal sealed class NetDxfMarkerExporter : IMarkerDxfExporter
{
    private const string GeometryLayer = InostvorMarkerLayers.Geometry;

    public void Export(string path, IReadOnlyList<Contour> geometry, IReadOnlyList<ValidationIssue> issues)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(geometry);
        ArgumentNullException.ThrowIfNull(issues);

        var doc = new DxfDocument();

        var geomLayer = new Layer(GeometryLayer); // default boja (bijela/7), editabilan
        doc.Layers.Add(geomLayer);

        foreach (var contour in geometry)
        {
            var poly = contour.Polyline;
            for (var i = 0; i < poly.Count; i++)
            {
                var entity = ToEntity(poly[i]);
                entity.Layer = geomLayer;
                doc.Entities.Add(entity);
            }
        }

        var radius = MarkerRadius(geometry);
        var markerLayers = new Dictionary<string, Layer>(StringComparer.Ordinal);

        foreach (var issue in issues)
        {
            if (issue.Location is not { } loc)
            {
                continue; // bez lokacije nema što označiti
            }

            var style = StyleFor(issue.Code);
            var layer = GetOrCreateLockedLayer(doc, markerLayers, style.Layer, style.Color);
            var center = new Vector2(loc.X, loc.Y);

            // Veliki marker (VIDLJIVOST po tipu): kvadrat = samopresjek, kružić = gap.
            if (style.Shape == MarkerShape.Square)
            {
                foreach (var line in SquareLines(loc, radius))
                {
                    line.Layer = layer;
                    doc.Entities.Add(line);
                }
            }
            else
            {
                doc.Entities.Add(new Circle(center, radius) { Layer = layer });
            }

            // Mali unutarnji kružić — TOČNA lokacija greške (veliki marker samo privlači pogled).
            doc.Entities.Add(new Circle(center, radius * 0.18) { Layer = layer });

            var label = issue.ContourId >= 0
                ? FormattableString.Invariant($"{issue.Code} #{issue.ContourId}")
                : issue.Code;
            doc.Entities.Add(new Text(label, new Vector2(loc.X + radius, loc.Y + radius), radius) { Layer = layer });
        }

        doc.Save(path);
    }

    private static EntityObject ToEntity(ISegment segment) => segment switch
    {
        ArcSeg arc => ArcEntity(arc),
        _ => new Line(
            new Vector2(segment.StartPoint.X, segment.StartPoint.Y),
            new Vector2(segment.EndPoint.X, segment.EndPoint.Y)),
    };

    private static Arc ArcEntity(ArcSeg arc)
    {
        // netDxf Arc crta uvijek CCW (stupnjevi); za CW konturu zamijeni start/end — ista krivulja.
        var startDeg = MathUtil.RadToDeg(arc.StartAngle);
        var endDeg = MathUtil.RadToDeg(arc.EndAngle);
        var center = new Vector2(arc.Center.X, arc.Center.Y);
        return arc.IsCcw
            ? new Arc(center, arc.Radius, startDeg, endDeg)
            : new Arc(center, arc.Radius, endDeg, startDeg);
    }

    private static IEnumerable<Line> SquareLines(Point2 c, double r)
    {
        var p0 = new Vector2(c.X - r, c.Y - r);
        var p1 = new Vector2(c.X + r, c.Y - r);
        var p2 = new Vector2(c.X + r, c.Y + r);
        var p3 = new Vector2(c.X - r, c.Y + r);
        yield return new Line(p0, p1);
        yield return new Line(p1, p2);
        yield return new Line(p2, p3);
        yield return new Line(p3, p0);
    }

    private static Layer GetOrCreateLockedLayer(
        DxfDocument doc, Dictionary<string, Layer> cache, string name, AciColor color)
    {
        if (cache.TryGetValue(name, out var existing))
        {
            return existing;
        }

        var layer = new Layer(name) { Color = color, IsLocked = true };
        doc.Layers.Add(layer);
        cache[name] = layer;
        return layer;
    }

    private static MarkerStyle StyleFor(string code) => code switch
    {
        // Boje biramo tako da su vidljive na CRNOJ podlozi (AutoCAD model space): crvena, žuta, cyan.
        "SELF_INTERSECTION" => new MarkerStyle(InostvorMarkerLayers.SelfIntersection, AciColor.Red, MarkerShape.Square),
        "OPEN_CONTOUR" => new MarkerStyle(InostvorMarkerLayers.Gap, AciColor.Yellow, MarkerShape.Circle),
        "AUTO_JOINED_GAP" => new MarkerStyle(InostvorMarkerLayers.GapClosed, AciColor.Cyan, MarkerShape.Circle),
        _ => new MarkerStyle(InostvorMarkerLayers.Other, AciColor.Yellow, MarkerShape.Circle),
    };

    private static double MarkerRadius(IReadOnlyList<Contour> geometry)
    {
        if (geometry.Count == 0)
        {
            return 2.0;
        }

        var minX = double.MaxValue;
        var minY = double.MaxValue;
        var maxX = double.MinValue;
        var maxY = double.MinValue;
        foreach (var c in geometry)
        {
            var b = c.Bounds;
            minX = Math.Min(minX, b.MinX);
            minY = Math.Min(minY, b.MinY);
            maxX = Math.Max(maxX, b.MaxX);
            maxY = Math.Max(maxY, b.MaxY);
        }

        var diag = Math.Sqrt(((maxX - minX) * (maxX - minX)) + ((maxY - minY) * (maxY - minY)));
        return Math.Clamp(diag * 0.01, 0.5, 5.0);
    }

    private enum MarkerShape
    {
        Circle,
        Square,
    }

    private readonly record struct MarkerStyle(string Layer, AciColor Color, MarkerShape Shape);
}
