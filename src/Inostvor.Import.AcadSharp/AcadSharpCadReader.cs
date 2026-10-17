using System.Globalization;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.Tables;
using ACadSharp.Types.Units;
using CSMath;
using Inostvor.Import.Common;
using AcadDocument = ACadSharp.CadDocument;
using CadDocument = Inostvor.Import.Common.CadDocument;

namespace Inostvor.Import.AcadSharp;

/// <summary>
/// R3-C (docs/design/R3-DWG-PLAN.md §13.4; odluke R3-D10, R3-D11, R3-D13): preslikava ACadSharp model u neutralne CAD
/// zapise. SAMO kopira vrijednosti i izričito kaže što one znače (jedinica kuta, oblik i porijeklo zatvorenosti splinea).
/// Nema aritmetike nad koordinatama ni kutovima, nema transformacija, teselacije, upozorenja ni evaluatora
/// (<c>PolygonalVertexes</c>, <c>PointOnSpline</c> se nikad ne zovu) — sve to radi <see cref="CadConversion"/>.
/// <para>
/// Jedine odluke ovdje su GRANICE OPSEGA iz odobrenog plana: što nije dokazano, predaje se kao
/// <see cref="CadUnsupported"/> s razlogom (nikad tiha zamjena). Redoslijed je redoslijed ACadSharpa:
/// <c>doc.Entities</c> (model), pa <c>BlockRecord.Entities</c>.
/// </para>
/// </summary>
internal sealed class AcadSharpCadReader
{
    /// <summary>R3-D10: periodični SPLINE samo iz ove verzije (dokazano P-A2 na S1, S2, S3).</summary>
    internal const ACadVersion PeriodicVersion = ACadVersion.AC1027;

    /// <summary>R3-D10: stupnjevi periodičnog SPLINE-a u opsegu (S3: 2; S1, S2: 3).</summary>
    private static readonly int[] PeriodicDegrees = [2, 3];

    // Blok se preslikava jednom i dijeli među INSERT-ima; lijeno (tek kad pretvorba dođe do INSERT-a), kao netDxf adapter.
    private readonly Dictionary<BlockRecord, Lazy<CadBlock>> _blocks = new(ReferenceEqualityComparer.Instance);
    private readonly ACadVersion _version;

    private AcadSharpCadReader(ACadVersion version) => _version = version;

    public static CadDocument Read(AcadDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        var reader = new AcadSharpCadReader(doc.Header.Version);
        var units = doc.Header.InsUnits;
        var entities = doc.Entities.Select(reader.ReadEntity).ToList();
        return new CadDocument(MapUnits(units), units.ToString(), entities);
    }

    private static CadUnits MapUnits(UnitsType units) => units switch
    {
        UnitsType.Millimeters => CadUnits.Millimeters,
        UnitsType.Centimeters => CadUnits.Centimeters,
        UnitsType.Meters => CadUnits.Meters,
        UnitsType.Inches => CadUnits.Inches,
        UnitsType.Feet => CadUnits.Feet,
        UnitsType.Unitless => CadUnits.Unitless,
        _ => CadUnits.Other,
    };

    private CadEntity ReadEntity(Entity entity)
    {
        var handle = entity.Handle.ToString("X", CultureInfo.InvariantCulture);
        var layer = entity.Layer;
        var layerName = layer?.Name;
        var frozen = layer is not null && layer.Flags.HasFlag(LayerFlags.Frozen);
        var visible = layer is null || layer.IsOn;
        var typeName = entity.GetType().Name;
        var normal = NormalOf(entity);

        CadUnsupported Unsupported(string reason) => new(handle, layerName, frozen, visible, normal, typeName, reason);

        // §10.3: normala −Z iz DWG-a nije provjerena (uzorak S4 ne postoji) — ne predaje se OCS pravilu.
        // Kose normale prolaze do pretvorbe i dobivaju UNSUPPORTED_NORMAL kao u DXF-u.
        if (normal.Z < 0)
        {
            return Unsupported("normala -Z iz DWG-a, neprovjereno");
        }

        switch (entity)
        {
            case Insert insert:
                return InsertLimit(insert) is { } insertReason
                    ? Unsupported(insertReason)
                    : new CadInsert(handle, layerName, frozen, visible, normal, typeName,
                        BlockOf(insert), Point3(insert.InsertPoint), insert.XScale, insert.YScale, insert.Rotation, CadAngleUnit.Radians);

            case Line line:
                return new CadLine(handle, layerName, frozen, visible, normal, typeName,
                    Point3(line.StartPoint), Point3(line.EndPoint));

            // Arc nasljeđuje Circle — mora biti prije njega.
            case Arc arc:
                return new CadArc(handle, layerName, frozen, visible, normal, typeName,
                    Point3(arc.Center), arc.Radius, arc.StartAngle, arc.EndAngle, CadAngleUnit.Radians);

            case Circle circle:
                return new CadCircle(handle, layerName, frozen, visible, normal, typeName,
                    Point3(circle.Center), circle.Radius);

            case LwPolyline poly:
                return new CadPolyline2D(handle, layerName, frozen, visible, normal, typeName,
                    poly.Vertices.Select(v => new CadPolylineVertex(v.Location.X, v.Location.Y, v.Bulge)).ToList(),
                    poly.IsClosed);

            case Spline spline:
                // Zatvorenost iz ZASTAVICE zapisa (SourceFlag). Ostale proturječnosti (broj čvorova, težine, periodičan bez
                // oznake zatvoren) provjerava Common (NurbsCurve.TryCreate / TryCreatePeriodic, V1–V8) — adapter ne nagađa.
                return SplineLimit(spline, _version) is { } splineReason
                    ? Unsupported(splineReason)
                    : new CadSpline(handle, layerName, frozen, visible, normal, typeName,
                        spline.Degree,
                        spline.Knots.ToArray(),
                        spline.ControlPoints.Select(Point3).ToArray(),
                        spline.Weights.ToArray(),
                        spline.Flags.HasFlag(SplineFlags.Closed) ? CadClosure.Closed : CadClosure.Open,
                        CadClosureSource.SourceFlag,
                        spline.Flags.HasFlag(SplineFlags.Periodic) ? CadSplineForm.PeriodicOnePeriod : CadSplineForm.Standard);

            case Ellipse ellipse:
                // R3-D15 (D15-a): IZVORNI zapis (središte, vektor velike osi, omjer, parametri u radijanima) bez obrade;
                // pretvorbu i odbijanje neispravnog zapisa radi isključivo Common (CadEllipseAxisForm).
                return CadEllipseAxisForm.Create(handle, layerName, frozen, visible, normal, typeName,
                    Point3(ellipse.Center), Point3(ellipse.MajorAxisEndPoint), ellipse.RadiusRatio,
                    ellipse.StartParameter, ellipse.EndParameter);

            case Polyline2D or Polyline3D:
                return Unsupported("stari POLYLINE iz DWG-a, neprovjereno");

            case ModelerGeometry:
                return Unsupported("ACIS tijelo iz DWG-a se ne uvozi");

            case ProxyEntity or UnknownEntity:
                return Unsupported("proxy ili nepoznat objekt; proxy grafika se ne koristi");

            default:
                return new CadUnsupported(handle, layerName, frozen, visible, normal, typeName);
        }
    }

    /// <summary>
    /// §13.4: neprovjereni oblici INSERT-a. Napomena: <c>Insert.HasDynamicSubclass</c> u ACadSharpu 3.8.0 je UVIJEK
    /// <c>true</c> (podrazred ovisi o MINSERT-u), pa se dinamički blok prepoznaje po <c>BlockRecord.IsDynamic</c>.
    /// </summary>
    internal static string? InsertLimit(Insert insert)
    {
        if (insert.Block is { IsDynamic: true })
        {
            return "dinamički blok, neprovjereno";
        }

        if (insert.IsMultiple)
        {
            return "MINSERT s redovima ili stupcima, neprovjereno";
        }

        return insert.SpatialFilter is not null ? "izrezani blok (XCLIP), neprovjereno" : null;
    }

    /// <summary>
    /// Granice opsega SPLINE-a (R3-D7, R3-D10; plan §13.4). <c>null</c> = u opsegu:
    /// standardni CV spline bez zastavica Closed/Periodic, ili periodični stupnja 2–3 iz verzije AC1027.
    /// </summary>
    internal static string? SplineLimit(Spline spline, ACadVersion version)
    {
        if (spline.ControlPoints.Count == 0)
        {
            return "SPLINE samo s fit točkama";
        }

        if (spline.Flags.HasFlag(SplineFlags.Periodic))
        {
            return version == PeriodicVersion && PeriodicDegrees.Contains(spline.Degree)
                ? null
                : string.Create(CultureInfo.InvariantCulture,
                    $"periodični SPLINE izvan provjerenog opsega: stupanj {spline.Degree}, verzija {version}");
        }

        return spline.Flags.HasFlag(SplineFlags.Closed) ? "zatvoren neperiodični SPLINE, neprovjereno" : null;
    }

    private Lazy<CadBlock> BlockOf(Insert insert)
    {
        // Pristup bloku i njegovom sadržaju odgađa se do trenutka u kojem ga pretvorba čita (kao netDxf adapter).
        return new Lazy<CadBlock>(() =>
        {
            var block = insert.Block;
            if (!_blocks.TryGetValue(block, out var lazy))
            {
                lazy = new Lazy<CadBlock>(
                    () => new CadBlock(block.Name, Point3(block.BlockEntity.BasePoint), block.Entities.Select(ReadEntity).ToList()),
                    LazyThreadSafetyMode.None);
                _blocks[block] = lazy;
            }

            return lazy.Value;
        }, LazyThreadSafetyMode.None);
    }

    /// <summary>Normala entiteta kako je zapisana; entiteti bez normale u ACadSharpu dobivaju +Z (kao netDxf zadano).</summary>
    private static CadPoint3 NormalOf(Entity entity) => entity switch
    {
        Line e => Point3(e.Normal),
        Circle e => Point3(e.Normal), // uključuje Arc
        LwPolyline e => Point3(e.Normal),
        Spline e => Point3(e.Normal),
        Ellipse e => Point3(e.Normal),
        Insert e => Point3(e.Normal),
        _ => new CadPoint3(0, 0, 1),
    };

    private static CadPoint3 Point3(XYZ v) => new(v.X, v.Y, v.Z);
}
