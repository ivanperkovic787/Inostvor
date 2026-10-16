using netDxf;
using netDxf.Blocks;
using netDxf.Entities;
using netDxf.Units;
using Inostvor.Import.Common;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Import.NetDxf;

/// <summary>
/// R1 (ADR-047 §10.3): preslikava netDxf model u neutralne CAD primitive. SAMO kopira vrijednosti — nema
/// aritmetike, transformacija, filtriranja, odluka o slojevima ni upozorenja (to je <see cref="CadConversion"/>).
/// Redoslijed je redoslijed parsera: <c>doc.Entities.All</c>, pa <c>Block.Entities</c>.
/// Granica tipova je ISTA kao u pretvorbi prije R1 (isti redoslijed provjera tipova); sve ostalo je
/// <see cref="CadUnsupported"/> s nazivom netDxf tipa.
/// </summary>
internal sealed class NetDxfCadReader
{
    // Blok se preslikava jednom i dijeli među INSERT-ima; lijeno (tek kad pretvorba dođe do INSERT-a).
    private readonly Dictionary<Block, Lazy<CadBlock>> _blocks = new(ReferenceEqualityComparer.Instance);
    private readonly PeriodicSplineResolver? _periodic;

    private NetDxfCadReader(PeriodicSplineResolver? periodic) => _periodic = periodic;

    public static CadDocument Read(DxfDocument doc) => Read(doc, null);

    /// <summary>
    /// R3 P-C: s <paramref name="periodic"/> se periodični SPLINE preuzima iz izvornog zapisa (ili odbija s razlogom);
    /// nepovezani periodični zapisi (P6′) dodaju se na kraj kao odbijeni. Bez njega ponašanje je kao prije.
    /// </summary>
    public static CadDocument Read(DxfDocument doc, PeriodicSplineResolver? periodic)
    {
        ArgumentNullException.ThrowIfNull(doc);
        var reader = new NetDxfCadReader(periodic);
        var units = doc.DrawingVariables.InsUnits;
        var entities = doc.Entities.All.Select(reader.ReadEntity).ToList();
        if (periodic is not null)
        {
            entities.AddRange(periodic.UnpairedRejections(name => doc.Layers.TryGetValue(name, out var layer) && layer is not null
                ? (layer.IsFrozen, layer.IsVisible)
                : (false, true)));
        }

        return new CadDocument(MapUnits(units), units.ToString(), entities);
    }

    private static CadUnits MapUnits(DrawingUnits units) => units switch
    {
        DrawingUnits.Millimeters => CadUnits.Millimeters,
        DrawingUnits.Centimeters => CadUnits.Centimeters,
        DrawingUnits.Meters => CadUnits.Meters,
        DrawingUnits.Inches => CadUnits.Inches,
        DrawingUnits.Feet => CadUnits.Feet,
        DrawingUnits.Unitless => CadUnits.Unitless,
        _ => CadUnits.Other,
    };

    private CadEntity ReadEntity(EntityObject entity)
    {
        var handle = entity.Handle;
        var layerName = entity.Layer?.Name;
        var frozen = entity.Layer is not null && entity.Layer.IsFrozen;
        var visible = entity.Layer is null || entity.Layer.IsVisible;
        var normal = Point3(entity.Normal);
        var typeName = entity.GetType().Name;

        switch (entity)
        {
            case Insert insert:
                return new CadInsert(handle, layerName, frozen, visible, normal, typeName,
                    BlockOf(insert), Point3(insert.Position), insert.Scale.X, insert.Scale.Y, insert.Rotation);

            case Line line:
                return new CadLine(handle, layerName, frozen, visible, normal, typeName,
                    Point3(line.StartPoint), Point3(line.EndPoint));

            case Circle circle:
                return new CadCircle(handle, layerName, frozen, visible, normal, typeName,
                    Point3(circle.Center), circle.Radius);

            case Arc arc:
                return new CadArc(handle, layerName, frozen, visible, normal, typeName,
                    Point3(arc.Center), arc.Radius, arc.StartAngle, arc.EndAngle);

            case Polyline2D poly:
                return new CadPolyline2D(handle, layerName, frozen, visible, normal, typeName,
                    poly.Vertexes.Select(v => new CadPolylineVertex(v.Position.X, v.Position.Y, v.Bulge)).ToList(),
                    poly.IsClosed);

            case Polyline3D poly3:
                return new CadPolyline3D(handle, layerName, frozen, visible, normal, typeName,
                    poly3.Vertexes.Select(Point3).ToList(), poly3.IsClosed);

            case Spline spline when _periodic?.Resolve(spline, handle, layerName, frozen, visible, normal, typeName) is { } resolved:
                // R3 P-C: periodični — izvorni zapis ili odbijanje (nikad netDxf geometrija).
                return resolved;

            case Spline spline:
                // R2: sirovi podaci (bez netDxf evaluatora). R3-B: netDxf IsClosed se prepisuje bez vlastite odluke kao
                // Closed/Open s porijeklom ParserRule — nikad Unknown (isti bool kao prije → DXF izlaz nepromijenjen).
                return new CadSpline(handle, layerName, frozen, visible, normal, typeName,
                    spline.Degree,
                    (spline.Knots ?? []).ToArray(),
                    (spline.ControlPoints ?? []).Select(Point3).ToArray(),
                    (spline.Weights ?? []).ToArray(),
                    spline.IsClosed ? CadClosure.Closed : CadClosure.Open,
                    CadClosureSource.ParserRule);

            case Ellipse ellipse:
                return new CadEllipse(handle, layerName, frozen, visible, normal, typeName,
                    Point3(ellipse.Center), ellipse.MajorAxis, ellipse.MinorAxis, ellipse.Rotation,
                    // E1: netDxf StartAngle/EndAngle su POLARNI kutovi (potvrđeno testom T-E1) — predaju se kakvi jesu.
                    CadEllipseBounds.PolarAngleDegrees, ellipse.StartAngle, ellipse.EndAngle, ellipse.IsFullEllipse);

            default:
                return new CadUnsupported(handle, layerName, frozen, visible, normal, typeName);
        }
    }

    private Lazy<CadBlock> BlockOf(Insert insert)
    {
        // Pristup insert.Block i njegovom sadržaju odgađa se do trenutka u kojem ga je pretvorba i prije R1 čitala.
        return new Lazy<CadBlock>(() =>
        {
            var block = insert.Block;
            if (!_blocks.TryGetValue(block, out var lazy))
            {
                lazy = new Lazy<CadBlock>(
                    () => new CadBlock(block.Name, Point3(block.Origin), block.Entities.Select(ReadEntity).ToList()),
                    LazyThreadSafetyMode.None);
                _blocks[block] = lazy;
            }

            return lazy.Value;
        }, LazyThreadSafetyMode.None);
    }

    private static CadPoint3 Point3(Vector3 v) => new(v.X, v.Y, v.Z);
}
