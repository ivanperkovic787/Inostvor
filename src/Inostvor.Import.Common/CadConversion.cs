// ============================================================================
// R1 (ADR-047 §4, §10.3): ZAJEDNIČKA pretvorba neutralnih CAD primitiva u reznu geometriju.
// Kod je DOSLOVNO premješten iz NetDxfImporter-a (stanje commita R0): isti redoslijed obilaska, isti redoslijed
// upozorenja unutar entiteta, isti redoslijed računskih operacija, iste poruke. Mijenja se samo izvor podataka
// (neutralni primitiv umjesto netDxf tipa). Sudac je R0 zlatna baza — svaka razlika u zadnjem bitu je greška.
// Nijedan tip iz konkretne CAD biblioteke ne smije se pojaviti u ovom projektu.
// ============================================================================
using Inostvor.Core.Model.Import;
using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;
using Inostvor.Kernel.Transforms;

namespace Inostvor.Import.Common;

/// <summary>
/// Verzija pravila zajedničke pretvorbe (D-R1-3). POVEĆATI pri svakoj promjeni koja može promijeniti
/// <c>ImportedEntity</c> — i tada podići <c>ConversionRulesVersion</c> SVAKOG importera koji je koristi, da se
/// promijeni identitet uvoza (F0). Zaštitni test fiksira par (Common, netDxf).
/// </summary>
internal static class CadConversionRules
{
    // v1: R1 — pravila premještena doslovno iz NetDxfImporter-a (izlaz identičan R0).
    // v2: E1 — granice eliptičnog luka po IZRIČITOJ semantici (CadEllipseBounds); polarni kut netDxf-a pretvara se u
    //     parametar t = atan2(a·sin θ, b·cos θ). Mijenja krajeve lukova izvan osi (R0: sub_93x51, LUBANJA_sub).
    public const int Version = 2;
}

/// <summary>
/// Pretvara <see cref="CadDocument"/> u <see cref="ImportResult"/>: milimetri, world koordinate, razriješene INSERT
/// transformacije i nasljeđivanje slojeva. Iznimke ne hvata — granica sustava (Fail poruka) je u adapteru.
/// </summary>
internal sealed class CadConversion
{
    private readonly ImportSettings _settings;

    private CadConversion(ImportSettings settings) => _settings = settings;

    public static ImportResult Convert(CadDocument document, ImportSettings settings)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(settings);
        return new CadConversion(settings).MapDocument(document);
    }

    // ------------------------------------------------------------------ mapiranje

    private ImportResult MapDocument(CadDocument doc)
    {
        var warnings = new WarningCollector(_settings.MaxWarnings);
        var (unitsName, scale) = ResolveUnits(doc, warnings);
        var rootMatrix = Matrix3x2d.CreateScale(scale, scale);

        var entities = new List<ImportedEntity>();
        var blockStack = new HashSet<string>(StringComparer.Ordinal);

        foreach (var entity in doc.Entities)
        {
            MapEntity(entity, rootMatrix, inheritedLayer: null, sourcePrefix: string.Empty, entities, warnings, blockStack, depth: 0);
        }

        var layers = entities.Select(e => e.Layer).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        return ImportResult.Ok(entities, warnings.Items, unitsName, scale, layers);
    }

    private static (string Name, double ScaleToMm) ResolveUnits(CadDocument doc, WarningCollector warnings)
    {
        switch (doc.Units)
        {
            case CadUnits.Millimeters: return ("Millimeters", 1.0);
            case CadUnits.Centimeters: return ("Centimeters", 10.0);
            case CadUnits.Meters: return ("Meters", 1000.0);
            case CadUnits.Inches: return ("Inches", 25.4);
            case CadUnits.Feet: return ("Feet", 304.8);
            case CadUnits.Unitless:
                warnings.Add(ImportWarningCodes.UnitlessAssumedMm, "Datoteka nema definirane jedinice ($INSUNITS=0) — pretpostavljeni milimetri.");
                return ("Unitless", 1.0);
            default:
                warnings.Add(
                    ImportWarningCodes.UnknownUnitsAssumedMm,
                    FormattableString.Invariant($"Jedinice '{doc.UnitsName}' nisu podržane — pretpostavljeni milimetri."));
                return (doc.UnitsName, 1.0);
        }
    }

    private void MapEntity(
        CadEntity entity,
        in Matrix3x2d parentMatrix,
        string? inheritedLayer,
        string sourcePrefix,
        List<ImportedEntity> output,
        WarningCollector warnings,
        HashSet<string> blockStack,
        int depth)
    {
        var layer = ResolveEffectiveLayer(entity, inheritedLayer);

        if (CadMarkerLayers.IsMarkerLayer(layer))
        {
            // ADR-029: vlastite (zaključane) oznake grešaka iz gap-report DXF-a preskačemo pri
            // ponovnom uvozu popravljenog crteža — uvozi se SAMO geometrija, bez ručnog brisanja u CAD-u.
            return;
        }

        if (entity.LayerName is not null && (entity.LayerFrozen || !entity.LayerVisible))
        {
            warnings.Add(
                ImportWarningCodes.HiddenLayerSkipped,
                FormattableString.Invariant($"Entitet na zamrznutom/skrivenom layeru '{entity.LayerName}' preskočen."),
                entity.Handle);
            return;
        }

        if (!TryGetOcsMatrix(entity, warnings, out var ocs))
        {
            return;
        }

        var matrix = ocs * parentMatrix;

        switch (entity)
        {
            case CadInsert insert:
                MapInsert(insert, matrix, layer, sourcePrefix, output, warnings, blockStack, depth);
                break;

            case CadLine line:
                MapLine(line, matrix, layer, sourcePrefix, output, warnings);
                break;

            case CadCircle circle:
                MapArcLike(
                    new Point2(circle.Center.X, circle.Center.Y), circle.Radius, 0.0, Math.Tau,
                    circle, "CIRCLE", matrix, layer, sourcePrefix, output, warnings);
                CheckPlanar(circle.Center.Z, circle, warnings);
                break;

            case CadArc arc:
            {
                var start = MathUtil.DegToRad(arc.StartAngleDeg);
                var sweep = MathUtil.NormalizeAngle(MathUtil.DegToRad(arc.EndAngleDeg) - start);
                if (sweep * arc.Radius < Tolerance.Geometric)
                {
                    // DXF ARC s jednakim kutovima: dogovorno puni krug, uz upozorenje.
                    sweep = Math.Tau;
                    warnings.Add(ImportWarningCodes.ArcEqualAngles, "ARC s jednakim početnim i krajnjim kutom tretiran kao puni krug.", arc.Handle);
                }

                MapArcLike(new Point2(arc.Center.X, arc.Center.Y), arc.Radius, start, sweep, arc, "ARC", matrix, layer, sourcePrefix, output, warnings);
                CheckPlanar(arc.Center.Z, arc, warnings);
                break;
            }

            case CadPolyline2D poly:
                MapPolyline2D(poly, matrix, layer, sourcePrefix, output, warnings);
                break;

            case CadPolyline3D poly3:
                MapPolyline3D(poly3, matrix, layer, sourcePrefix, output, warnings);
                break;

            case CadSpline spline:
                MapSampledCurve(
                    SampleSpline(spline), spline.IsClosed, spline, "SPLINE",
                    ImportWarningCodes.SplineTessellated, "SPLINE tesselliran u linijske segmente.",
                    matrix, layer, sourcePrefix, output, warnings);
                break;

            case CadEllipse ellipse:
                MapSampledCurve(
                    SampleEllipse(ellipse), ellipse.IsFull, ellipse, "ELLIPSE",
                    ImportWarningCodes.EllipseTessellated, "ELLIPSE tessellirana u linijske segmente.",
                    matrix, layer, sourcePrefix, output, warnings);
                break;

            default:
                warnings.Add(
                    ImportWarningCodes.UnsupportedEntity,
                    FormattableString.Invariant($"Entitet tipa '{entity.TypeName}' nije podržan i preskočen je."),
                    entity.Handle);
                break;
        }
    }

    // ------------------------------------------------------------------ pojedinačni mapperi

    private void MapInsert(
        CadInsert insert,
        in Matrix3x2d matrix,
        string effectiveLayer,
        string sourcePrefix,
        List<ImportedEntity> output,
        WarningCollector warnings,
        HashSet<string> blockStack,
        int depth)
    {
        if (depth >= _settings.MaxInsertDepth)
        {
            warnings.Add(
                ImportWarningCodes.InsertDepthExceeded,
                FormattableString.Invariant($"INSERT dubina veća od {_settings.MaxInsertDepth} — grana preskočena."),
                insert.Handle);
            return;
        }

        var block = insert.Block.Value;
        var blockName = block.Name;
        if (!blockStack.Add(blockName))
        {
            warnings.Add(
                ImportWarningCodes.CyclicBlock,
                FormattableString.Invariant($"Ciklična referenca bloka '{blockName}' — grana preskočena."),
                insert.Handle);
            return;
        }

        try
        {
            // Blok koordinate → world: p' = InsertPos + Rot·Scale·(p − BasePoint)
            var local = Matrix3x2d.CreateTranslation(-block.Origin.X, -block.Origin.Y)
                      * Matrix3x2d.CreateScale(insert.ScaleX, insert.ScaleY)
                      * Matrix3x2d.CreateRotation(MathUtil.DegToRad(insert.RotationDeg))
                      * Matrix3x2d.CreateTranslation(insert.Position.X, insert.Position.Y);

            var total = local * matrix;
            var childPrefix = string.IsNullOrEmpty(sourcePrefix) ? "INSERT/" : sourcePrefix + "INSERT/";

            foreach (var child in block.Entities)
            {
                // Nasljeđivanje: entiteti bloka na layeru "0" preuzimaju layer INSERT-a.
                MapEntity(child, total, inheritedLayer: effectiveLayer, childPrefix, output, warnings, blockStack, depth + 1);
            }
        }
        finally
        {
            blockStack.Remove(blockName);
        }
    }

    private static void MapLine(
        CadLine line, in Matrix3x2d matrix, string layer, string sourcePrefix,
        List<ImportedEntity> output, WarningCollector warnings)
    {
        CheckPlanar(line.Start.Z, line, warnings);
        var p1 = matrix.TransformPoint(new Point2(line.Start.X, line.Start.Y));
        var p2 = matrix.TransformPoint(new Point2(line.End.X, line.End.Y));

        if (p1.DistanceTo(p2) < Tolerance.Geometric)
        {
            warnings.Add(ImportWarningCodes.DegenerateEntity, "LINE nulte duljine preskočena.", line.Handle);
            return;
        }

        output.Add(new ImportedEntity([new LineSeg(p1, p2)], layer, sourcePrefix + "LINE", line.Handle));
    }

    private void MapArcLike(
        Point2 center, double radius, double startAngle, double sweep,
        CadEntity source, string sourceType, in Matrix3x2d matrix, string layer,
        string sourcePrefix, List<ImportedEntity> output, WarningCollector warnings)
    {
        if (radius < Tolerance.Geometric)
        {
            warnings.Add(
                ImportWarningCodes.DegenerateEntity,
                FormattableString.Invariant($"{sourceType} polumjera ~0 preskočen."),
                source.Handle);
            return;
        }

        var raw = new ArcSeg(center, radius, startAngle, sweep);
        var segments = SegmentTransform.Transform(raw, matrix, _settings.TessellationTolerance, out var tessellated);

        if (segments.Count == 0)
        {
            warnings.Add(ImportWarningCodes.DegenerateEntity, FormattableString.Invariant($"{sourceType} degenerirao pod transformacijom."), source.Handle);
            return;
        }

        if (tessellated)
        {
            warnings.Add(
                ImportWarningCodes.NonUniformScale,
                FormattableString.Invariant($"{sourceType} pod neuniformnom skalom tesselliran u {segments.Count} linijskih segmenata."),
                source.Handle);
        }

        output.Add(new ImportedEntity(segments, layer, sourcePrefix + sourceType, source.Handle));
    }

    private void MapPolyline2D(
        CadPolyline2D poly, in Matrix3x2d matrix, string layer, string sourcePrefix,
        List<ImportedEntity> output, WarningCollector warnings)
    {
        var vertices = poly.Vertices;
        if (vertices.Count < 2)
        {
            warnings.Add(ImportWarningCodes.DegenerateEntity, "LWPOLYLINE s manje od 2 vrha preskočena.", poly.Handle);
            return;
        }

        var segments = new List<ISegment>();
        var pairCount = poly.IsClosed ? vertices.Count : vertices.Count - 1;

        for (var i = 0; i < pairCount; i++)
        {
            var v0 = vertices[i];
            var v1 = vertices[(i + 1) % vertices.Count];
            var a = new Point2(v0.X, v0.Y);
            var b = new Point2(v1.X, v1.Y);

            if (a.DistanceTo(b) < Tolerance.Geometric)
            {
                warnings.Add(ImportWarningCodes.DegenerateEntity, "Duplicirani vrh polyline preskočen.", poly.Handle);
                continue;
            }

            ISegment local = Math.Abs(v0.Bulge) < Tolerance.Angular
                ? new LineSeg(a, b)
                : ArcSeg.FromBulge(a, b, v0.Bulge);

            var transformed = SegmentTransform.Transform(local, matrix, _settings.TessellationTolerance, out var tess);
            if (tess)
            {
                warnings.Add(ImportWarningCodes.NonUniformScale, "Bulge segment polyline tesselliran (neuniformna skala).", poly.Handle);
            }

            segments.AddRange(transformed);
        }

        if (segments.Count == 0)
        {
            warnings.Add(ImportWarningCodes.DegenerateEntity, "LWPOLYLINE bez validnih segmenata preskočena.", poly.Handle);
            return;
        }

        output.Add(new ImportedEntity(segments, layer, sourcePrefix + "LWPOLYLINE", poly.Handle));
    }

    private static void MapPolyline3D(
        CadPolyline3D poly, in Matrix3x2d matrix, string layer, string sourcePrefix,
        List<ImportedEntity> output, WarningCollector warnings)
    {
        var vertices = poly.Vertices;
        if (vertices.Count < 2)
        {
            warnings.Add(ImportWarningCodes.DegenerateEntity, "POLYLINE s manje od 2 vrha preskočena.", poly.Handle);
            return;
        }

        var nonPlanar = false;
        var segments = new List<ISegment>();
        var pairCount = poly.IsClosed ? vertices.Count : vertices.Count - 1;

        for (var i = 0; i < pairCount; i++)
        {
            var v0 = vertices[i];
            var v1 = vertices[(i + 1) % vertices.Count];
            nonPlanar |= Math.Abs(v0.Z) > Tolerance.Geometric;

            var a = matrix.TransformPoint(new Point2(v0.X, v0.Y));
            var b = matrix.TransformPoint(new Point2(v1.X, v1.Y));
            if (a.DistanceTo(b) >= Tolerance.Geometric)
            {
                segments.Add(new LineSeg(a, b));
            }
        }

        if (nonPlanar)
        {
            warnings.Add(ImportWarningCodes.NonPlanarFlattened, "3D POLYLINE spljoštena u XY ravninu (Z odbačen).", poly.Handle);
        }

        if (segments.Count == 0)
        {
            warnings.Add(ImportWarningCodes.DegenerateEntity, "POLYLINE bez validnih segmenata preskočena.", poly.Handle);
            return;
        }

        output.Add(new ImportedEntity(segments, layer, sourcePrefix + "POLYLINE", poly.Handle));
    }

    private static void MapSampledCurve(
        List<Point2> localPoints, bool isClosed, CadEntity source, string sourceType,
        string warningCode, string warningMessage, in Matrix3x2d matrix, string layer,
        string sourcePrefix, List<ImportedEntity> output, WarningCollector warnings)
    {
        if (localPoints.Count < 2)
        {
            warnings.Add(ImportWarningCodes.DegenerateEntity, FormattableString.Invariant($"{sourceType} bez upotrebljive geometrije preskočen."), source.Handle);
            return;
        }

        var segments = new List<ISegment>(localPoints.Count);
        var previous = matrix.TransformPoint(localPoints[0]);
        var first = previous;

        for (var i = 1; i < localPoints.Count; i++)
        {
            var current = matrix.TransformPoint(localPoints[i]);
            if (previous.DistanceTo(current) >= Tolerance.Geometric)
            {
                segments.Add(new LineSeg(previous, current));
                previous = current;
            }
        }

        if (isClosed && previous.DistanceTo(first) >= Tolerance.Geometric)
        {
            segments.Add(new LineSeg(previous, first));
        }

        if (segments.Count == 0)
        {
            warnings.Add(ImportWarningCodes.DegenerateEntity, FormattableString.Invariant($"{sourceType} degenerirao pri tessellaciji."), source.Handle);
            return;
        }

        warnings.Add(warningCode, warningMessage, source.Handle);
        output.Add(new ImportedEntity(segments, layer, sourcePrefix + sourceType, source.Handle));
    }

    // ------------------------------------------------------------------ uzorkovanje krivulja

    /// <summary>
    /// Adaptivno uzorkovanje splinea: broj uzoraka se udvostručuje dok duljina
    /// poligona ne konvergira. Evaluator (poligonalna aproksimacija za zadani broj točaka)
    /// je parserov (D-R1-2); ovdje je samo petlja.
    /// </summary>
    private static List<Point2> SampleSpline(CadSpline spline)
    {
        List<Point2> Sample(int precision) => spline.SamplePolygon(precision);

        static double PolyLength(List<Point2> pts)
        {
            var len = 0.0;
            for (var i = 1; i < pts.Count; i++)
            {
                len += pts[i - 1].DistanceTo(pts[i]);
            }

            return len;
        }

        // Preciznost primjerena plazmi (kerf ~1.5 mm): konvergencija duljine 1e-3 i cap 256 točaka po
        // splineu. Ranije 1e-5/1024 je davalo do ~1000+ segmenata po splineu (stotine tisuća ukupno na
        // detaljnim crtežima) — nepotrebno fino za rez, a ubija geometrijski cjevovod.
        var precision = 32;
        var points = Sample(precision);
        var length = PolyLength(points);

        while (precision < 256)
        {
            precision *= 2;
            var refined = Sample(precision);
            var refinedLength = PolyLength(refined);
            var converged = Math.Abs(refinedLength - length) <= Math.Max(refinedLength, 1.0) * 1e-3;
            points = refined;
            length = refinedLength;
            if (converged)
            {
                break;
            }
        }

        return points;
    }

    /// <summary>
    /// Uzorkovanje elipse s korakom izvedenim iz najmanjeg polumjera zakrivljenosti
    /// (b²/a na krajevima velike osi) — sagitta tetive ostaje unutar tolerancije.
    /// NAPOMENA: MajorAxisFull/MinorAxisFull su PUNE duljine osi (ne polu-osi).
    /// E1: granice se pretvaraju u parametar prema njihovoj izričitoj semantici (<see cref="ToParameter"/>).
    /// </summary>
    private List<Point2> SampleEllipse(CadEllipse ellipse)
    {
        var a = ellipse.MajorAxisFull / 2.0;
        var b = ellipse.MinorAxisFull / 2.0;
        if (a < Tolerance.Geometric || b < Tolerance.Geometric)
        {
            return [];
        }

        var startParam = ToParameter(ellipse.Bounds, ellipse.Start, a, b);
        var endParam = ToParameter(ellipse.Bounds, ellipse.End, a, b);
        double range;
        if (ellipse.IsFull)
        {
            range = Math.Tau;
        }
        else
        {
            range = MathUtil.NormalizeAngle(endParam - startParam);
            if (range < Tolerance.Angular)
            {
                range = Math.Tau;
            }
        }

        var minCurvatureRadius = (b * b) / a;
        var ratio = Math.Min(_settings.TessellationTolerance / minCurvatureRadius, 1.0);
        var maxStep = 2.0 * Math.Acos(1.0 - ratio);
        var steps = Math.Clamp((int)Math.Ceiling(range / maxStep), 8, Tessellation.MaxChordsPerArc);

        var rotation = MathUtil.DegToRad(ellipse.RotationDeg);
        var cosR = Math.Cos(rotation);
        var sinR = Math.Sin(rotation);
        var cx = ellipse.Center.X;
        var cy = ellipse.Center.Y;

        var points = new List<Point2>(steps + 1);
        for (var i = 0; i <= steps; i++)
        {
            var t = startParam + (range * i / steps);
            var ex = a * Math.Cos(t);
            var ey = b * Math.Sin(t);
            points.Add(new Point2(cx + (ex * cosR) - (ey * sinR), cy + (ex * sinR) + (ey * cosR)));
        }

        return points;
    }

    /// <summary>
    /// E1: granica luka → parametar elipse t (radijani). Polarni kut θ točke na elipsi (poluosi a, b) odgovara
    /// parametru t = atan2(a·sin θ, b·cos θ); na osima i kod kružnice t = θ. Nema grananja po vrijednosti kuta.
    /// </summary>
    private static double ToParameter(CadEllipseBounds bounds, double value, double a, double b)
    {
        switch (bounds)
        {
            case CadEllipseBounds.PolarAngleDegrees:
                var theta = MathUtil.DegToRad(value);
                return Math.Atan2(a * Math.Sin(theta), b * Math.Cos(theta));
            case CadEllipseBounds.ParameterRadians:
                return value;
            default:
                throw new ArgumentOutOfRangeException(nameof(bounds), bounds, "Nepoznata semantika granica elipse.");
        }
    }

    // ------------------------------------------------------------------ pomoćne

    private static string ResolveEffectiveLayer(CadEntity entity, string? inheritedLayer)
    {
        var own = entity.LayerName ?? "0";

        // AutoCAD pravilo: entiteti bloka na layeru "0" nasljeđuju layer INSERT-a.
        return own == "0" && inheritedLayer is not null ? inheritedLayer : own;
    }

    /// <summary>
    /// OCS (Object Coordinate System): podržane su normale ±Z. Normala -Z znači
    /// zrcaljenje po X osi (npr. MIRROR u AutoCAD-u); proizvoljne 3D normale se preskaču.
    /// </summary>
    private static bool TryGetOcsMatrix(CadEntity entity, WarningCollector warnings, out Matrix3x2d ocs)
    {
        var n = entity.Normal;
        if (Math.Abs(n.X) < Tolerance.Relative && Math.Abs(n.Y) < Tolerance.Relative)
        {
            ocs = n.Z < 0 ? Matrix3x2d.CreateScale(-1.0, 1.0) : Matrix3x2d.Identity;
            return true;
        }

        warnings.Add(
            ImportWarningCodes.UnsupportedNormal,
            FormattableString.Invariant($"Entitet s proizvoljnom 3D normalom ({n.X:0.###}, {n.Y:0.###}, {n.Z:0.###}) preskočen — plazma radi u XY ravnini."),
            entity.Handle);
        ocs = Matrix3x2d.Identity;
        return false;
    }

    private static void CheckPlanar(double z, CadEntity entity, WarningCollector warnings)
    {
        if (Math.Abs(z) > Tolerance.Geometric)
        {
            warnings.Add(ImportWarningCodes.NonPlanarFlattened, "Entitet s Z ≠ 0 spljošten u XY ravninu.", entity.Handle);
        }
    }
}
