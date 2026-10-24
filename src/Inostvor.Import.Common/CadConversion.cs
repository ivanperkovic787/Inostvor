// ============================================================================
// R1 (ADR-047 §4, §10.3): ZAJEDNIČKA pretvorba neutralnih CAD primitiva u reznu geometriju.
// Kod je DOSLOVNO premješten iz NetDxfImporter-a (stanje commita R0): isti redoslijed obilaska, isti redoslijed
// upozorenja unutar entiteta, isti redoslijed računskih operacija, iste poruke. Mijenja se samo izvor podataka
// (neutralni primitiv umjesto netDxf tipa). Sudac je R0 zlatna baza — svaka razlika u zadnjem bitu je greška.
// Nijedan tip iz konkretne CAD biblioteke ne smije se pojaviti u ovom projektu.
// ============================================================================
using Inostvor.Core.Model.Import;
using Inostvor.Import.Common.Acis;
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
    // v3: RG — REGION (SAT 400, jedna ploha / jedna petlja) uvozi se kao zatvorene ulančane petlje (jedan ImportedEntity
    //     po petlji, na kraju, redom datoteke); REGION_UNSUPPORTED / REGION_IMPORTED; 3DSOLID/BODY i tijela u blokovima
    //     javljaju se (jednom po izvornom entitetu). R0: samo LUBANJA_sub (docs/design/RG-REGION-PLAN.md).
    // v4: R2 — SPLINE se uzorkuje zajedničkim evaluatorom (NurbsCurve) nad sirovim podacima umjesto netDxf-ovog;
    //     zatvoreni po R2-D6; neispravni podaci → DEGENERATE_ENTITY (docs/design/R2-TESELACIJA-PLAN.md).
    // v5: R3 P-C — periodični DXF SPLINE (kod 70 bit 2) uvozi se iz IZVORNIH podataka (netDxf ih može preoblikovati, S1);
    //     neispravni ili nejednoznačni periodični zapis → DEGENERATE_ENTITY (CadRejected), bez zamjene netDxf geometrijom
    //     (docs/design/R3-DWG-PLAN.md §12.16–12.16b). R0 nepromijenjen (nema periodičnih).
    // v6: Common v5.1 (docs/design/R3-DWG-PLAN.md §16.19) — ELLIPSE i luk pod neuniformnim INSERT-om uzorkuju se sa
    //     sigurnim brojem tetiva iz ograde σ_M·a·Δt²/8 ≤ ε u SVJETSKIM koordinatama (ε = tolerancija/2); N > 4096 ili
    //     ulaz izvan domene D2–D6 → UNSUPPORTED_ENTITY; kut INSERT-a u stupnjevima reducira se modulo 360.
    //     R0: LUBANJA_sub, sub_93x51, ellipse_arc, ellipse_full, insert_nonuniform_scale.
    // v7: B1 (docs/design/R3-DWG-PLAN.md §16.20) — SPLINE (DXF i DWG, periodični i standardni) uzorkuje se po rasponima
    //     čvorova iz ograde |C″| (neracionalno i racionalno) uz siguran broj tetiva u svjetskim koordinatama; R-1 domena
    //     međurezultata, R-2 racionalni član zaokruživanja, R-3 provjera stvarnih koraka; zbroj > 4096 ili izvan domene →
    //     UNSUPPORTED_ENTITY. SAT intcurve nepromijenjen. R0: grunf_boljenesto, grunf_hajduk, hajduk_210x210, sub_93x51,
    //     spline_closed, spline_wave.
    public const int Version = 7;

    /// <summary>
    /// I-5 (vlasnik, 2026-10-18, §16.19.6 B2 (a)): tolerancija tessellacije [mm] je KONSTANTA pravila pretvorbe. Promjena
    /// vrijednosti zahtijeva novi <see cref="Version"/>. Postavka <c>ImportSettings.TessellationTolerance</c> različita od
    /// ove vrijednosti odbija se iznimkom (nikad tiho ignoriranje). Zaštitni test fiksira vrijednost.
    /// </summary>
    public const double TessellationToleranceMm = 0.01;

    /// <summary>I-5: baca iznimku ako postavka nije konstanta pravila.</summary>
    public static void RequireRuleTolerance(ImportSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.TessellationTolerance != TessellationToleranceMm)
        {
            throw new ArgumentOutOfRangeException(
                nameof(settings),
                settings.TessellationTolerance,
                FormattableString.Invariant($"TessellationTolerance je pravilo pretvorbe (v{Version}) i mora biti {TessellationToleranceMm} mm; promjena zahtijeva novu verziju pravila."));
        }
    }
}

/// <summary>
/// Pretvara <see cref="CadDocument"/> u <see cref="ImportResult"/>: milimetri, world koordinate, razriješene INSERT
/// transformacije i nasljeđivanje slojeva. Iznimke ne hvata — granica sustava (Fail poruka) je u adapteru.
/// </summary>
internal sealed class CadConversion
{
    private const string SplineTessellatedMessage = "SPLINE tesselliran u linijske segmente.";

    private readonly ImportSettings _settings;

    // RG: tijela u blokovima javljaju se JEDNOM po izvornom entitetu (RG-D10), neovisno o broju INSERT-a.
    private readonly HashSet<(string Block, string Handle)> _reportedBlockSolids = [];
    private CadSolids? _solids;

    private CadConversion(ImportSettings settings) => _settings = settings;

    public static ImportResult Convert(CadDocument document, ImportSettings settings)
    {
        ArgumentNullException.ThrowIfNull(document);
        CadConversionRules.RequireRuleTolerance(settings);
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
        _solids = doc.Solids;

        // v5.1 (§16.19.5.3): ovojnica lanca transformacija; korijen = mjerilo jedinica.
        var rootEnvelope = TransformEnvelope.Root(scale);

        foreach (var entity in doc.Entities)
        {
            MapEntity(entity, rootMatrix, rootEnvelope, inheritedLayer: null, sourcePrefix: string.Empty, entities, warnings, blockStack, depth: 0);
        }

        // RG: REGION-i (i 3DSOLID/BODY) koje parser odbacuje — NAKON svih entiteta parsera, redom datoteke.
        MapSolids(doc.Solids, rootMatrix, entities, warnings);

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
        in TransformEnvelope envelope,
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

        // OCS je Identity ili S(−1, 1): umnožak mijenja samo predznake (točno), pa ovojnica ostaje ista.
        var matrix = ocs * parentMatrix;

        switch (entity)
        {
            case CadInsert insert:
                MapInsert(insert, matrix, envelope, layer, sourcePrefix, output, warnings, blockStack, depth);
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
                // R3-D13: stupnjevi (netDxf) — ista aritmetika kao prije; radijani (ACadSharp) — bez pretvorbe.
                var start = ToRadians(arc.StartAngle, arc.AngleUnit);
                var sweep = MathUtil.NormalizeAngle(ToRadians(arc.EndAngle, arc.AngleUnit) - start);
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

            case CadRejected rejected:
                // R3 P-C: adapter je odbio entitet s razlogom — bez geometrije, bez zamjene.
                warnings.Add(ImportWarningCodes.DegenerateEntity, rejected.Message, rejected.Handle);
                break;

            case CadSpline { Form: CadSplineForm.PeriodicOnePeriod } periodic:
            {
                // R3 P-B (§12.14): V1 ovdje, V2–V8 u NurbsCurve.TryCreatePeriodic. Samo DWG put (R3-C) predaje ovaj oblik.
                NurbsCurve? curve = null;
                var problem = periodic.Closure != CadClosure.Closed ? "periodični zapis bez oznake zatvorenosti" : null;
                if (problem is null)
                {
                    _ = NurbsCurve.TryCreatePeriodic(periodic.Degree, periodic.Knots, periodic.ControlPoints, periodic.Weights, out curve, out problem);
                }

                if (problem is not null || curve is null)
                {
                    warnings.Add(ImportWarningCodes.DegenerateEntity, "Periodični SPLINE: " + (problem ?? "neispravni podaci") + " — preskočen.", periodic.Handle);
                    break;
                }

                // B1 (§16.20): parametri po rasponima iz ograde |C″|; N > 4096 ili izvan domene → UNSUPPORTED_ENTITY.
                if (!TrySampleSpline(curve, closed: true, matrix, envelope, out var periodicPoints, out var periodicRejection))
                {
                    warnings.Add(ImportWarningCodes.UnsupportedEntity, periodicRejection!, periodic.Handle);
                    break;
                }

                MapSampledCurve(
                    periodicPoints, true, periodic, "SPLINE",
                    ImportWarningCodes.SplineTessellated, "SPLINE tesselliran u linijske segmente.",
                    matrix, layer, sourcePrefix, output, warnings);
                break;
            }

            case CadSpline spline:
            {
                if (spline.Closure == CadClosure.Unknown)
                {
                    // R3-B PRIVREMENO (R3-D7 otvoren): nepoznata zatvorenost se NE pretpostavlja ni otvorenom ni zatvorenom;
                    // spline se odbija (fail-closed). DXF adapter nikad ne predaje Unknown (arhitekturni test).
                    warnings.Add(ImportWarningCodes.UnsupportedEntity, "SPLINE nepoznate zatvorenosti preskočen.", spline.Handle);
                    break;
                }

                if (!TryCreateCurve(spline, out var curve))
                {
                    // R2-D3: neispravni podaci splinea — postojeći kod i poruka, entitet preskočen.
                    warnings.Add(ImportWarningCodes.DegenerateEntity, "SPLINE bez upotrebljive geometrije preskočen.", spline.Handle);
                    break;
                }

                var splineClosed = spline.Closure == CadClosure.Closed;
                if (!TrySampleSpline(curve!, splineClosed, matrix, envelope, out var splinePoints, out var splineRejection))
                {
                    warnings.Add(ImportWarningCodes.UnsupportedEntity, splineRejection!, spline.Handle);
                    break;
                }

                MapSampledCurve(
                    splinePoints, splineClosed, spline, "SPLINE",
                    ImportWarningCodes.SplineTessellated, "SPLINE tesselliran u linijske segmente.",
                    matrix, layer, sourcePrefix, output, warnings);
                break;
            }

            case CadEllipse ellipse:
            {
                // v5.1 (§16.19.3): siguran N iz ukupne matrice; izvan domene D2–D6 ili N > 4096 → UNSUPPORTED_ENTITY (I-2).
                if (!TrySampleEllipse(ellipse, matrix, envelope, out var points, out var rejection)
                    || !WorldPointsInDomain(points, matrix, EllipseDomain, out rejection))
                {
                    warnings.Add(ImportWarningCodes.UnsupportedEntity, rejection!, ellipse.Handle);
                    break;
                }

                MapSampledCurve(
                    points, ellipse.IsFull, ellipse, "ELLIPSE",
                    ImportWarningCodes.EllipseTessellated, "ELLIPSE tessellirana u linijske segmente.",
                    matrix, layer, sourcePrefix, output, warnings);
                break;
            }

            case CadUnsupported { Reason: { } reason } unsupported:
                // R3-D13: razlog adaptera u poruci (samo DWG put; DXF ga ne postavlja).
                warnings.Add(
                    ImportWarningCodes.UnsupportedEntity,
                    FormattableString.Invariant($"Entitet tipa '{unsupported.TypeName}' nije podržan ({reason}) i preskočen je."),
                    unsupported.Handle);
                break;

            default:
                warnings.Add(
                    ImportWarningCodes.UnsupportedEntity,
                    FormattableString.Invariant($"Entitet tipa '{entity.TypeName}' nije podržan i preskočen je."),
                    entity.Handle);
                break;
        }
    }

    /// <summary>R3-D13: jedina pretvorba jedinice kuta. Stupnjevi kroz <see cref="MathUtil.DegToRad"/> (doslovno kao prije).</summary>
    private static double ToRadians(double angle, CadAngleUnit unit)
        => unit == CadAngleUnit.Degrees ? MathUtil.DegToRad(angle) : angle;

    /// <summary>
    /// v5.1 D2 (vlasnik, 2026-10-18): kut rotacije INSERT-a. Stupnjevi se reduciraju modulo 360 PRIJE pretvorbe; binary64
    /// ostatak je točan, a 360 je točno prikaziv, pa je to ista rotacija. Za |kut| &lt; 360 ostatak je sam kut, pa je
    /// rezultat bitovno isti kao prije. Radijani se ne reduciraju (ostatak po τ̂ nije točna redukcija): izvan ±2π bilježi
    /// se kršenje domene (odbija samo elipse u grani, ne cijelu granu).
    /// </summary>
    private static double InsertRotationRadians(CadInsert insert, out string? violation)
    {
        violation = null;
        if (insert.RotationUnit == CadAngleUnit.Degrees)
        {
            var reduced = insert.Rotation % 360.0;
            if (!SafeTessellation.IsOperand(reduced))
            {
                violation = "kut rotacije INSERT-a izvan podržanog numeričkog raspona";
            }

            return MathUtil.DegToRad(reduced);
        }

        if (!(Math.Abs(insert.Rotation) <= Math.Tau))
        {
            violation = FormattableString.Invariant($"INSERT s kutom rotacije {insert.Rotation:R} rad izvan podržanog raspona [-2π, 2π]");
        }
        else if (!SafeTessellation.IsOperand(insert.Rotation))
        {
            violation = "kut rotacije INSERT-a izvan podržanog numeričkog raspona";
        }

        return insert.Rotation;
    }

    // ------------------------------------------------------------------ pojedinačni mapperi

    private void MapInsert(
        CadInsert insert,
        in Matrix3x2d matrix,
        in TransformEnvelope envelope,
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
            // v5.1: isti umnošci istim redoslijedom (s lijeva na desno) kao prije, samo s imenovanim međurezultatima
            // za provjeru D6; rezultat je bitovno isti.
            var translatedScaled = Matrix3x2d.CreateTranslation(-block.Origin.X, -block.Origin.Y)
                                 * Matrix3x2d.CreateScale(insert.ScaleX, insert.ScaleY);
            var rotated = translatedScaled * Matrix3x2d.CreateRotation(InsertRotationRadians(insert, out var angleViolation));
            var local = rotated * Matrix3x2d.CreateTranslation(insert.Position.X, insert.Position.Y);

            var total = local * matrix;
            var childPrefix = string.IsNullOrEmpty(sourcePrefix) ? "INSERT/" : sourcePrefix + "INSERT/";
            ReportBlockSolids(blockName, warnings);

            var domainViolation = angleViolation
                ?? (SafeTessellation.IsMatrixInDomain(translatedScaled) && SafeTessellation.IsMatrixInDomain(rotated)
                    && SafeTessellation.IsMatrixInDomain(local) && SafeTessellation.IsMatrixInDomain(total)
                        ? null
                        : "međurezultat transformacije INSERT-a izvan podržanog numeričkog raspona");
            var localNorm = SafeTessellation.LinearNorm(local);
            var localTranslation = (Math.Max(Math.Abs(block.Origin.X), Math.Abs(block.Origin.Y)) * localNorm)
                                 + Math.Max(Math.Abs(insert.Position.X), Math.Abs(insert.Position.Y));
            var childEnvelope = new TransformEnvelope(localNorm, localTranslation, null)
                .ThenParent(envelope)
                .WithViolation(domainViolation);

            foreach (var child in block.Entities)
            {
                // Nasljeđivanje: entiteti bloka na layeru "0" preuzimaju layer INSERT-a.
                MapEntity(child, total, childEnvelope, inheritedLayer: effectiveLayer, childPrefix, output, warnings, blockStack, depth + 1);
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

    private static void MapArcLike(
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

        // v5.1 podcjelina B (§16.19.4, I-7 (a)): N za luk pod nekonformnom matricom računa se PRIJE poziva; N > 4096
        // odbija entitet (UNSUPPORTED_ENTITY), nikad tiho ograničavanje. Tolerancija je svjetska, ε = tol/2 (I-3).
        if (!TryNonUniformArcChords(raw, matrix, out var required))
        {
            warnings.Add(
                ImportWarningCodes.UnsupportedEntity,
                sourceType + " pod neuniformnom skalom zahtijeva " + SafeTessellation.Format(required) + " tetiva (najviše 4096) i preskočen je.",
                source.Handle);
            return;
        }

        var segments = SegmentTransform.Transform(raw, matrix, ArcEpsilon, out var tessellated);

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

    /// <summary>v5.1: svjetska ciljna tolerancija tetiva ε = tolerancija pravila/2 (§16.19.1, I-3, I-5).</summary>
    private static double ArcEpsilon => CadConversionRules.TessellationToleranceMm * 0.5;

    /// <summary>
    /// v5.1 pred-provjera (I-7 (a)): isti izraz istim redoslijedom kao <c>SegmentTransform.SafeChordCount</c> u Kernelu,
    /// pa je odluka o 4096 ista kao broj koji će Kernel upotrijebiti. Konformna matrica: luk ostaje luk, uvijek true.
    /// </summary>
    private static bool TryNonUniformArcChords(ArcSeg arc, in Matrix3x2d matrix, out double required)
    {
        required = 0.0;
        if (SegmentTransform.IsConformal(matrix, out _))
        {
            return true;
        }

        var sigma = SafeTessellation.SigmaUpper(matrix, SafeTessellation.LinearNorm(matrix));
        return SafeTessellation.TryChordCount(Math.Abs(arc.SweepAngle), sigma, arc.Radius, ArcEpsilon, minChords: 1, out _, out required);
    }

    private static void MapPolyline2D(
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

            // v5.1 podcjelina B: bulge-luk pod nekonformnom matricom s N > 4096 odbija cijelu poliliniju (bez djelomične geometrije).
            if (local is ArcSeg bulgeArc && !TryNonUniformArcChords(bulgeArc, matrix, out var required))
            {
                warnings.Add(
                    ImportWarningCodes.UnsupportedEntity,
                    "LWPOLYLINE: bulge segment pod neuniformnom skalom zahtijeva " + SafeTessellation.Format(required)
                    + " tetiva (najviše 4096), polilinija preskočena.",
                    poly.Handle);
                return;
            }

            var transformed = SegmentTransform.Transform(local, matrix, ArcEpsilon, out var tess);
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

        var segments = BuildSampledSegments(localPoints, isClosed, matrix);

        if (segments.Count == 0)
        {
            warnings.Add(ImportWarningCodes.DegenerateEntity, FormattableString.Invariant($"{sourceType} degenerirao pri tessellaciji."), source.Handle);
            return;
        }

        warnings.Add(warningCode, warningMessage, source.Handle);
        output.Add(new ImportedEntity(segments, layer, sourcePrefix + sourceType, source.Handle));
    }

    /// <summary>
    /// Segmenti iz uzoraka (preskok točaka bližih od <see cref="Tolerance.Geometric"/>, segment zatvaranja za zatvorene).
    /// R2: izdvojeno doslovno iz <see cref="MapSampledCurve"/> da diferencijalni test broji segmente ISTIM pravilom.
    /// </summary>
    internal static List<ISegment> BuildSampledSegments(List<Point2> localPoints, bool isClosed, in Matrix3x2d matrix)
    {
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

        return segments;
    }

    // ------------------------------------------------------------------ uzorkovanje krivulja

    /// <summary>
    /// Adaptivno uzorkovanje splinea: broj uzoraka se udvostručuje dok duljina
    /// poligona ne konvergira. Evaluator (poligonalna aproksimacija za zadani broj točaka)
    /// je parserov (D-R1-2); ovdje je samo petlja.
    /// </summary>
    /// <summary>R2: zajednički evaluator nad sirovim podacima (isti put za DXF i, u R3, DWG).</summary>
    internal static bool TryCreateCurve(CadSpline spline, out NurbsCurve? curve)
        => spline.Form == CadSplineForm.PeriodicOnePeriod
            ? NurbsCurve.TryCreatePeriodic(spline.Degree, spline.Knots, spline.ControlPoints, spline.Weights, out curve, out _)
            : NurbsCurve.TryCreate(spline.Degree, spline.Knots, spline.ControlPoints, spline.Weights, out curve, out _);

    /// <summary>
    /// B1 (§16.20): uzorkovanje splinea (lokalne točke) uz korijensku transformaciju mjerila jedinica
    /// <paramref name="unitScale"/> — isto pravilo kao pretvorba bez INSERT-a; za testove. Zatvoreni: bez krajnje točke
    /// (R2-D6). Baca ako pravilo odbije krivulju.
    /// </summary>
    internal static List<Point2> SampleSpline(NurbsCurve curve, bool isClosed, double unitScale = 1.0)
        => TrySampleSpline(
               curve, isClosed, Matrix3x2d.CreateScale(unitScale, unitScale), TransformEnvelope.Root(unitScale), out var points, out var rejection)
            ? points
            : throw new ArgumentException(rejection, nameof(curve));

    /// <summary>B1: parametri uzorkovanja splinea uz korijensko mjerilo jedinica (kao <see cref="SampleSpline"/>) — za testove.</summary>
    internal static List<double> SplineParameters(NurbsCurve curve, bool isClosed, double unitScale = 1.0)
        => SplineTessellation.TryParameters(
               curve,
               isClosed,
               SafeTessellation.SigmaUpper(Matrix3x2d.CreateScale(unitScale, unitScale), TransformEnvelope.Root(unitScale).LinearNorm),
               SplineEpsilon,
               out var u,
               out _,
               out var rejection)
            ? u
            : throw new ArgumentException(rejection, nameof(curve));

    private static double SplineEpsilon => CadConversionRules.TessellationToleranceMm * 0.5;

    private const string SplineDomain = "SPLINE: numerički međurezultat izvan podržanog raspona, preskočen.";

    private const string EllipseDomain = "ELLIPSE: numerički međurezultat izvan podržanog raspona, preskočena.";

    /// <summary>
    /// B1 (docs/design/R3-DWG-PLAN.md §16.20): točke splinea u lokalnim koordinatama u parametrima
    /// <see cref="SplineTessellation.TryParameters"/> uz σ̄_M ukupne matrice i ε = TessellationTolerance/2.
    /// Odbijanje (false, <paramref name="rejection"/>): ovojnica INSERT-a izvan domene, matrica izvan domene, ograda
    /// nije konačna, zbroj tetiva &gt; 4096 ili točka izvan domene. SAT intcurve ostaje na <see cref="SampleAdaptive"/>.
    /// </summary>
    internal static bool TrySampleSpline(
        NurbsCurve curve, bool closed, in Matrix3x2d matrix, in TransformEnvelope envelope, out List<Point2> points, out string? rejection)
    {
        points = [];
        if (envelope.Violation is not null)
        {
            rejection = "SPLINE: " + envelope.Violation + ", preskočen.";
            return false;
        }

        if (!SafeTessellation.IsMatrixInDomain(matrix))
        {
            rejection = SplineDomain;
            return false;
        }

        var sigma = SafeTessellation.SigmaUpper(matrix, envelope.LinearNorm);
        if (!SplineTessellation.TryParameters(curve, closed, sigma, SplineEpsilon, out var parameters, out _, out rejection))
        {
            return false;
        }

        var sampled = new List<Point2>(parameters.Count);
        foreach (var u in parameters)
        {
            var c = curve.Evaluate(u);
            if (!SafeTessellation.IsOperand(c.X) || !SafeTessellation.IsOperand(c.Y))
            {
                rejection = SplineDomain;
                return false;
            }

            sampled.Add(new Point2(c.X, c.Y));
        }

        if (!WorldPointsInDomain(sampled, matrix, SplineDomain, out rejection))
        {
            return false;
        }

        points = sampled;
        return true;
    }

    /// <summary>
    /// Adaptivna petlja nad bilo kojim evaluatorom (n točaka); dijele je SPLINE i SAT intcurve. R2: <c>internal</c> da
    /// diferencijalni test koristi ISTU petlju (bez prepisivanja).
    /// </summary>
    internal static List<Point2> SampleAdaptive(Func<int, List<Point2>> sample)
    {
        List<Point2> Sample(int precision) => sample(precision);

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
    /// v5.1 (docs/design/R3-DWG-PLAN.md §16.19): uzorkovanje elipse u lokalnim koordinatama s brojem tetiva iz
    /// ograde σ_M·a·Δt²/8 ≤ ε (§16.19.2), gdje je σ_M norma UKUPNE matrice (INSERT, mjerilo jedinica), ε =
    /// TessellationTolerance/2, a N je siguran broj tetiva (§16.19.5.2). Prije v5.1 korak se birao iz b²/a kao da je
    /// kut, pa je odstupanje raslo s (a/b)² (§16.17).
    /// Odbijanje (false, <paramref name="rejection"/>): N &gt; 4096 ili ulaz izvan domene D2–D6 (§16.19.5.1, §16.19.9).
    /// Prazna lista uz true: postojeći put za osi kraće od <see cref="Tolerance.Geometric"/> (DEGENERATE_ENTITY).
    /// NAPOMENA: MajorAxisFull/MinorAxisFull su PUNE duljine osi (ne polu-osi).
    /// E1: granice se pretvaraju u parametar prema njihovoj izričitoj semantici (<see cref="ToParameter"/>).
    /// </summary>
    private static bool TrySampleEllipse(
        CadEllipse ellipse, in Matrix3x2d matrix, in TransformEnvelope envelope, out List<Point2> points, out string? rejection)
    {
        const string Domain = "ELLIPSE: numerički međurezultat izvan podržanog raspona, preskočena.";
        points = [];
        rejection = null;

        var a = ellipse.MajorAxisFull / 2.0;
        var b = ellipse.MinorAxisFull / 2.0;
        if (a < Tolerance.Geometric || b < Tolerance.Geometric)
        {
            return true;
        }

        if (envelope.Violation is not null)
        {
            rejection = "ELLIPSE: " + envelope.Violation + ", preskočena.";
            return false;
        }

        // D3: parametri u radijanima |t| ≤ 64 (polarni kutovi daju atan2 ∈ [−π, π]).
        if (ellipse.Bounds == CadEllipseBounds.ParameterRadians)
        {
            var outside = !(Math.Abs(ellipse.Start) <= SafeTessellation.MaxParameterRad) ? ellipse.Start
                : !(Math.Abs(ellipse.End) <= SafeTessellation.MaxParameterRad) ? ellipse.End
                : (double?)null;
            if (outside is { } p)
            {
                rejection = FormattableString.Invariant($"ELLIPSE s parametrom {p:R} rad izvan [-64, 64] i preskočena je.");
                return false;
            }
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

        // D2: rotacija elipse u stupnjevima reducira se modulo 360 (točno; ista rotacija). D6 za kut: zamjenski uvjet
        // |kut| ≥ 2⁻⁴⁹⁰ pokriva i operand atan2 iz CadEllipseAxisForm.
        var rotationDeg = ellipse.RotationDeg % 360.0;
        if (rotationDeg != 0.0 && !(Math.Abs(rotationDeg) >= SafeTessellation.MinRotationDeg))
        {
            rejection = Domain;
            return false;
        }

        var rotation = MathUtil.DegToRad(rotationDeg);
        var cosR = Math.Cos(rotation);
        var sinR = Math.Sin(rotation);
        var cx = ellipse.Center.X;
        var cy = ellipse.Center.Y;
        if (!SafeTessellation.IsOperand(a) || !SafeTessellation.IsOperand(b) || !SafeTessellation.IsOperand(cosR)
            || !SafeTessellation.IsOperand(sinR) || !SafeTessellation.IsMatrixInDomain(matrix))
        {
            rejection = Domain;
            return false;
        }

        // D5 i siguran N (§16.19.5.2). max(a, b): omjer smije biti do 1 + Tolerance.Relative.
        var axis = Math.Max(a, b);
        var sigma = SafeTessellation.SigmaUpper(matrix, envelope.LinearNorm);
        var scaledAxis = sigma * axis;
        if (!(scaledAxis >= SafeTessellation.MinScaledAxisMm && scaledAxis <= SafeTessellation.MaxScaledAxisMm))
        {
            rejection = "ELLIPSE: veličina pod transformacijom " + SafeTessellation.Format(scaledAxis) + " mm izvan [1e-6, 1e6], preskočena.";
            return false;
        }

        // D4: ovojnica X = (|c|∞ + 2a)·Π_lin + Σ translacija (I-1 nacrt §4.3), zaokružena prema gore.
        var envelopeMm = (((Math.Max(Math.Abs(cx), Math.Abs(cy)) + (2.0 * axis)) * envelope.LinearNorm) + envelope.Translation)
                         * SafeTessellation.EnvelopeSlack;
        if (!(envelopeMm <= SafeTessellation.MaxEnvelopeMm))
        {
            rejection = "ELLIPSE: koordinate izvan podržanog raspona (ovojnica " + SafeTessellation.Format(envelopeMm) + " mm > 1e9 mm), preskočena.";
            return false;
        }

        var epsilon = CadConversionRules.TessellationToleranceMm * 0.5;
        if (!SafeTessellation.TryChordCount(range, sigma, axis, epsilon, minChords: 8, out var steps, out var required))
        {
            rejection = "ELLIPSE zahtijeva " + SafeTessellation.Format(required) + " tetiva za toleranciju "
                        + SafeTessellation.Format(epsilon) + " mm (najviše 4096) i preskočena je.";
            return false;
        }

        var sampled = new List<Point2>(steps + 1);
        for (var i = 0; i <= steps; i++)
        {
            var t = startParam + (range * i / steps);
            var cosT = Math.Cos(t);
            var sinT = Math.Sin(t);
            var ex = a * cosT;
            var ey = b * sinT;
            var x = cx + (ex * cosR) - (ey * sinR);
            var y = cy + (ex * sinR) + (ey * cosR);
            if (!SafeTessellation.IsOperand(cosT) || !SafeTessellation.IsOperand(sinT) || !SafeTessellation.IsOperand(ex)
                || !SafeTessellation.IsOperand(ey) || !SafeTessellation.IsOperand(x) || !SafeTessellation.IsOperand(y))
            {
                rejection = Domain;
                return false;
            }

            sampled.Add(new Point2(x, y));
        }

        points = sampled;
        return true;
    }

    /// <summary>
    /// v5.1 D6 za svjetsku točku: ista transformacija kao <see cref="BuildSampledSegments"/> (TransformPoint), samo provjera.
    /// </summary>
    private static bool WorldPointsInDomain(List<Point2> localPoints, in Matrix3x2d matrix, string domainMessage, out string? rejection)
    {
        foreach (var p in localPoints)
        {
            var w = matrix.TransformPoint(p);
            if (!SafeTessellation.IsOperand(w.X) || !SafeTessellation.IsOperand(w.Y))
            {
                rejection = domainMessage;
                return false;
            }
        }

        rejection = null;
        return true;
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

    // ------------------------------------------------------------------ RG: ACIS tijela (REGION, 3DSOLID, BODY)

    /// <summary>
    /// RG (docs/design/RG-REGION-PLAN.md §3–§5). REGION: paper space se ne uvozi (RG-11); skriven/zamrznut sloj →
    /// <c>HIDDEN_LAYER_SKIPPED</c> bez čitanja SAT-a; inače SAT → <see cref="AcisRegionReader"/> → jedan
    /// <see cref="ImportedEntity"/> po petlji ILI <c>REGION_UNSUPPORTED</c> s razlogom (sve ili ništa).
    /// 3DSOLID/BODY → <c>UNSUPPORTED_ENTITY</c> (RG-8). Na kraju najviše jedan <c>REGION_IMPORTED</c>.
    /// </summary>
    private static void MapSolids(CadSolids? solids, in Matrix3x2d matrix, List<ImportedEntity> output, WarningCollector warnings)
    {
        if (solids is null)
        {
            return;
        }

        int imported = 0, loops = 0, rejected = 0, layerNotFound = 0;
        foreach (var region in solids.Regions)
        {
            if (region.PaperSpace || CadMarkerLayers.IsMarkerLayer(region.LayerName))
            {
                continue;
            }

            if (region.LayerFrozen || !region.LayerVisible)
            {
                warnings.Add(
                    ImportWarningCodes.HiddenLayerSkipped,
                    FormattableString.Invariant($"Entitet na zamrznutom/skrivenom layeru '{region.LayerName}' preskočen."),
                    region.Handle);
                continue;
            }

            var result = AcisRegionReader.Read(region.SatLines);
            string reason;
            string detail;
            if (result.IsAccepted)
            {
                var mapped = new List<ImportedEntity>(result.Loops.Count);
                var splineEdges = 0;
                var failure = MapRegionLoops(region, result.Loops, matrix, mapped, ref splineEdges);
                if (failure is null)
                {
                    output.AddRange(mapped);
                    for (var i = 0; i < splineEdges; i++)
                    {
                        warnings.Add(ImportWarningCodes.SplineTessellated, SplineTessellatedMessage, region.Handle);
                    }

                    imported++;
                    loops += mapped.Count;
                    if (!region.LayerFound)
                    {
                        layerNotFound++;
                    }

                    continue;
                }

                reason = AcisRejectReason.SatInvalid;
                detail = failure;
            }
            else
            {
                reason = result.RejectReason!;
                var full = result.RejectDetail ?? "";
                var prefix = reason + ": ";
                detail = full.StartsWith(prefix, StringComparison.Ordinal) ? full[prefix.Length..] : full;
            }

            rejected++;
            var note = region.LayerFound ? "" : " (sloj nije nađen u tablici slojeva)";
            warnings.Add(
                ImportWarningCodes.RegionUnsupported,
                FormattableString.Invariant($"REGION {region.Handle} (sloj {region.LayerName}){note} nije uvezen [{reason}]: {detail}"),
                region.Handle);
        }

        foreach (var solid in solids.Entities)
        {
            if (solid.PaperSpace || CadMarkerLayers.IsMarkerLayer(solid.LayerName))
            {
                continue;
            }

            if (solid.LayerFrozen || !solid.LayerVisible)
            {
                warnings.Add(
                    ImportWarningCodes.HiddenLayerSkipped,
                    FormattableString.Invariant($"Entitet na zamrznutom/skrivenom layeru '{solid.LayerName}' preskočen."),
                    solid.Handle);
                continue;
            }

            warnings.Add(
                ImportWarningCodes.UnsupportedEntity,
                FormattableString.Invariant($"Entitet tipa '{solid.TypeName}' nije podržan i preskočen je."),
                solid.Handle);
        }

        if (imported > 0)
        {
            var message = FormattableString.Invariant($"Uvezeno {imported} REGION-a ({loops} petlji); odbijeno {rejected}.");
            if (layerNotFound > 0)
            {
                // Vlasnik (RG-D, 1a): informativno, u postojećem sažetku — ne kao zasebno upozorenje.
                message += FormattableString.Invariant($" Sloj nije nađen u tablici slojeva za {layerNotFound} REGION-a — tretirani kao vidljivi i nezamrznuti.");
            }

            warnings.Add(ImportWarningCodes.RegionImported, message);
        }
    }

    /// <summary>Petlje → segmenti kroz postojeća pravila (matrica, transformacija luka, adaptivno uzorkovanje). Vraća razlog neuspjeha ili null.</summary>
    private static string? MapRegionLoops(
        CadRegion region, IReadOnlyList<AcisLoop> loops, in Matrix3x2d matrix, List<ImportedEntity> mapped, ref int splineEdges)
    {
        foreach (var loop in loops)
        {
            var segments = new List<ISegment>();
            foreach (var curve in loop.Curves)
            {
                switch (curve)
                {
                    case AcisLine line:
                    {
                        var p1 = matrix.TransformPoint(new Point2(line.Start.X, line.Start.Y));
                        var p2 = matrix.TransformPoint(new Point2(line.End.X, line.End.Y));
                        if (p1.DistanceTo(p2) < Tolerance.Geometric)
                        {
                            return "dužina degenerirala pod transformacijom";
                        }

                        segments.Add(new LineSeg(p1, p2));
                        break;
                    }

                    case AcisArc arc:
                    {
                        var raw = new ArcSeg(new Point2(arc.Center.X, arc.Center.Y), arc.Radius, arc.StartAngle, arc.Sweep);
                        var transformed = SegmentTransform.Transform(raw, matrix, CadConversionRules.TessellationToleranceMm, out _);
                        if (transformed.Count == 0)
                        {
                            return "luk degenerirao pod transformacijom";
                        }

                        segments.AddRange(transformed);
                        break;
                    }

                    case AcisSpline spline:
                    {
                        var points = SampleAdaptive(spline.SamplePolygon);
                        var added = 0;
                        var previous = matrix.TransformPoint(points[0]);
                        for (var i = 1; i < points.Count; i++)
                        {
                            var current = matrix.TransformPoint(points[i]);
                            if (previous.DistanceTo(current) >= Tolerance.Geometric)
                            {
                                segments.Add(new LineSeg(previous, current));
                                previous = current;
                                added++;
                            }
                        }

                        if (added == 0)
                        {
                            return "spline degenerirao pri teselaciji";
                        }

                        splineEdges++;
                        break;
                    }

                    default:
                        return "nepoznata vrsta ruba " + curve.GetType().Name;
                }
            }

            mapped.Add(new ImportedEntity(segments, region.LayerName, "REGION", region.Handle));
        }

        return null;
    }

    /// <summary>RG-12 / RG-D10: tijela u bloku koji se upravo razvija — jednom po izvornom entitetu (blok + handle).</summary>
    private void ReportBlockSolids(string blockName, WarningCollector warnings)
    {
        if (_solids is null)
        {
            return;
        }

        foreach (var solid in _solids.BlockSolids)
        {
            if (!string.Equals(solid.BlockName, blockName, StringComparison.OrdinalIgnoreCase)
                || !_reportedBlockSolids.Add((solid.BlockName, solid.Handle ?? "")))
            {
                continue;
            }

            if (string.Equals(solid.TypeName, "REGION", StringComparison.Ordinal))
            {
                warnings.Add(
                    ImportWarningCodes.RegionUnsupported,
                    FormattableString.Invariant($"REGION {solid.Handle} u bloku {blockName} nije uvezen [{AcisRejectReason.InBlock}]"),
                    solid.Handle);
            }
            else
            {
                warnings.Add(
                    ImportWarningCodes.UnsupportedEntity,
                    FormattableString.Invariant($"Entitet tipa '{solid.TypeName}' nije podržan i preskočen je (u bloku {blockName})."),
                    solid.Handle);
            }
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
