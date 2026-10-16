using System.Globalization;
using System.Text;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Validation;
using Inostvor.Geometry.Contours;
using Inostvor.Geometry.Rules;
using Inostvor.Geometry.Validation;
using Inostvor.Import.NetDxf;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Integration.Tests.R0;

/// <summary>Rezultat kanonizacije jedne datoteke: zapisi L1 i L2 + sažetak.</summary>
internal sealed record R0Result(string L1, string L2, R0Summary Summary);

/// <summary>
/// R0 kanonski zapis (plan §4.3). Redoslijed entiteta, segmenata, upozorenja i kontura je ONAJ koji daje kod —
/// ništa se ne sortira. Brojevi u formatu <c>"R"</c> + InvariantCulture (egzaktni bitovi, bez zaokruživanja).
/// Normalizira se SAMO nestabilni dio poruka: apsolutna putanja datoteke i njezine mape.
/// </summary>
internal static class R0Canonical
{
    public const string L1Header = "#R0 L1 v1";
    public const string L2Header = "#R0 L2 v1";

    private const string TimeoutMarker = "prekinut nakon";

    public static R0Result Compute(string relative, string absolutePath) => Compute(relative, absolutePath, null);

    /// <summary>R3-E (E-T9): isti kanonski zapis kroz zadani importer (npr. usmjerivač); <c>null</c> = netDxf kao prije.</summary>
    public static R0Result Compute(string relative, string absolutePath, Inostvor.Core.Abstractions.IDxfImporter? importer)
    {
        var bytes = File.ReadAllBytes(absolutePath);
        var inputSha = R0Baseline.Sha256Hex(bytes);

        ImportResult? import = null;
        string status;
        string? error = null;
        try
        {
            import = (importer ?? new NetDxfImporter()).Import(absolutePath);
            status = import.Success ? "OK" : "FAIL";
            error = import.Success ? null : import.Error;
        }
        catch (Exception ex)
        {
            status = "EXCEPTION:" + ex.GetType().FullName;
            error = ex.Message;
        }

        if (error is not null && error.Contains(TimeoutMarker, StringComparison.Ordinal))
        {
            // Ishod ovisi o opterećenju računala, ne o ulazu — ne smije ući u bazu ni proći kao usporedba.
            throw new InvalidOperationException("R0: uvoz je prekinut vremenskim limitom (nedeterministički ishod): " + relative);
        }

        var l1 = BuildL1(relative, absolutePath, status, error, import);
        var (l2, outer, hole, open) = BuildL2(relative, absolutePath, import);

        var entities = import?.Success == true ? import.Entities.Count : 0;
        var segments = import?.Success == true ? import.TotalSegmentCount : 0;
        var warnings = import?.Success == true ? import.Warnings.Count : 0;

        var summary = new R0Summary(
            relative, bytes.LongLength, inputSha, status, entities, segments, warnings,
            R0Baseline.Sha256Hex(l1), outer, hole, open, R0Baseline.Sha256Hex(l2));
        return new R0Result(l1, l2, summary);
    }

    private static string BuildL1(string relative, string absolutePath, string status, string? error, ImportResult? import)
    {
        var sb = new StringBuilder();
        sb.Append(L1Header).Append('\n');
        Line(sb, "file", relative);
        Line(sb, "status", status);
        if (error is not null)
        {
            Line(sb, "error", Normalize(error, absolutePath));
        }

        if (import is null || !import.Success)
        {
            return sb.ToString();
        }

        Line(sb, "units", import.SourceUnits, Num(import.UnitScaleToMm));
        for (var i = 0; i < import.Layers.Count; i++)
        {
            Line(sb, "layer", Int(i), import.Layers[i]);
        }

        for (var i = 0; i < import.Warnings.Count; i++)
        {
            var w = import.Warnings[i];
            Line(sb, "warning", Int(i), w.Code, w.Handle, Normalize(w.Message, absolutePath));
        }

        for (var i = 0; i < import.Entities.Count; i++)
        {
            var e = import.Entities[i];
            Line(sb, "entity", Int(i), e.SourceType, e.Layer, e.Handle, Int(e.Segments.Count));
            for (var j = 0; j < e.Segments.Count; j++)
            {
                Segment(sb, "seg", Int(i), Int(j), e.Segments[j]);
            }
        }

        return sb.ToString();
    }

    private static (string Text, int Outer, int Hole, int Open) BuildL2(string relative, string absolutePath, ImportResult? import)
    {
        var sb = new StringBuilder();
        sb.Append(L2Header).Append('\n');
        Line(sb, "file", relative);
        if (import is null || !import.Success)
        {
            Line(sb, "status", "NO_IMPORT");
            return (sb.ToString(), 0, 0, 0);
        }

        IReadOnlyList<Contour> contours;
        ContourBuildResult built;
        ValidationReport report;
        try
        {
            built = new ContourBuilder().Build(import.Entities, ContourBuildSettings.Default);
            contours = new ContourClassifier().Classify(built.Contours);
            var validator = new ToolpathValidator(
            [
                new OpenContourRule(),
                new JoinedGapsRule(),
                new SelfIntersectionRule(),
                new DuplicateGeometryRule(),
            ]);
            report = validator.Validate(new ValidationContext(contours, built.Joins, ContourBuildSettings.Default));
        }
        catch (Exception ex)
        {
            Line(sb, "status", "EXCEPTION:" + ex.GetType().FullName);
            Line(sb, "error", Normalize(ex.Message, absolutePath));
            return (sb.ToString(), 0, 0, 0);
        }

        Line(sb, "status", "OK");
        foreach (var c in contours)
        {
            Line(sb, "contour", Int(c.Id), c.Kind.ToString(), Bool(c.IsClosed), Bool(c.ClosedByTolerance), c.Layer, Int(c.SegmentCount));
            for (var j = 0; j < c.Polyline.Count; j++)
            {
                Segment(sb, "cseg", Int(c.Id), Int(j), c.Polyline[j]);
            }
        }

        for (var k = 0; k < built.Joins.Count; k++)
        {
            var join = built.Joins[k];
            Line(sb, "join", Int(k), Int(join.ContourId), Num(join.Location.X), Num(join.Location.Y), Num(join.GapSize), Bool(join.IsClosingJoin));
        }

        for (var k = 0; k < report.Issues.Count; k++)
        {
            var issue = report.Issues[k];
            Line(sb, "finding", Int(k), issue.Severity.ToString(), issue.Code, Int(issue.ContourId),
                issue.Location is { } p ? Num(p.X) : null, issue.Location is { } q ? Num(q.Y) : null,
                Normalize(issue.Message, absolutePath));
        }

        return (sb.ToString(),
            contours.Count(c => c.Kind == ContourKind.Outer),
            contours.Count(c => c.Kind == ContourKind.Hole),
            contours.Count(c => c.Kind == ContourKind.Open));
    }

    private static void Segment(StringBuilder sb, string type, string a, string b, ISegment segment)
    {
        switch (segment)
        {
            case LineSeg l:
                Line(sb, type, a, b, "L", Num(l.StartPoint.X), Num(l.StartPoint.Y), Num(l.EndPoint.X), Num(l.EndPoint.Y));
                break;
            case ArcSeg arc:
                Line(sb, type, a, b, "A", Num(arc.Center.X), Num(arc.Center.Y), Num(arc.Radius), Num(arc.StartAngle), Num(arc.SweepAngle));
                break;
            default:
                Line(sb, type, a, b, "?" + segment.GetType().Name);
                break;
        }
    }

    /// <summary>Jedan zapis = jedan redak. <c>null</c> se piše kao <c>\N</c> (escapeani podaci to ne mogu proizvesti kao cijelo polje).</summary>
    private static void Line(StringBuilder sb, string type, params string?[] fields)
    {
        sb.Append(type);
        foreach (var f in fields)
        {
            sb.Append('\t').Append(f is null ? NullField : Escape(f));
        }

        sb.Append('\n');
    }

    public const string NullField = "\\N";

    public static string Num(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static string Int(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Bool(bool value) => value ? "1" : "0";

    /// <summary>Tab, novi red i kosa crta se escapeaju — jedan zapis je uvijek jedan redak s fiksnim brojem polja.</summary>
    private static string Escape(string value)
        => value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);

    /// <summary>Uklanja samo nestabilni dio: apsolutnu putanju datoteke i njezine mape (oba oblika kose crte).</summary>
    public static string Normalize(string message, string absolutePath)
    {
        var directory = Path.GetDirectoryName(absolutePath) ?? "";
        var result = message;
        foreach (var (value, token) in new[]
                 {
                     (absolutePath, "<putanja>"),
                     (absolutePath.Replace('\\', '/'), "<putanja>"),
                     (directory, "<mapa>"),
                     (directory.Replace('\\', '/'), "<mapa>"),
                 })
        {
            if (value.Length > 0)
            {
                result = result.Replace(value, token, StringComparison.OrdinalIgnoreCase);
            }
        }

        return result;
    }
}
