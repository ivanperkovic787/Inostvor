using System.Globalization;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Cam.Review;

/// <summary>
/// Manufacturing Review (ADR-007): detektira mjesta gdje kerf MIJENJA TOPOLOGIJU —
/// offset zatvorene konture raspada se na više otoka ili potpuno nestaje. Koristi
/// ISTI IKerfOffsetService kao ToolpathGenerator, pa je nalaz po definiciji
/// konzistentan sa stvarnim rezom. RC1: samo dijagnostika (Warning) + prijedlozi.
/// </summary>
internal sealed class KerfTopologyReviewer : IManufacturingReviewer
{
    private readonly IKerfOffsetService _kerf;

    public KerfTopologyReviewer(IKerfOffsetService kerf)
    {
        ArgumentNullException.ThrowIfNull(kerf);
        _kerf = kerf;
    }

    public IReadOnlyList<ManufacturingFinding> Review(IReadOnlyList<Contour> contours, TechnologySettings technology)
    {
        ArgumentNullException.ThrowIfNull(contours);
        ArgumentNullException.ThrowIfNull(technology);

        if (technology.KerfWidth <= 0.0)
        {
            return []; // bez kerfa nema topoloških promjena
        }

        var findings = new List<ManufacturingFinding>();
        foreach (var contour in contours)
        {
            if (contour.Kind == ContourKind.Open || contour.CutOnLine)
            {
                continue; // otvorene konture i „Rez po liniji" režu se po nominalnoj liniji bez kerfa (M5)
            }

            var rings = _kerf.Offset(contour, technology.KerfWidth, technology.OffsetTessellationTolerance);
            if (rings.Count == 1)
            {
                continue; // topologija očuvana
            }

            findings.Add(rings.Count == 0
                ? VanishFinding(contour, technology)
                : SplitFinding(contour, technology, rings));
        }

        return findings;
    }

    /// <summary>Offset potpuno nestao: detalj uži od kerfa — NEĆE se izrezati nikad.</summary>
    private static ManufacturingFinding VanishFinding(Contour contour, TechnologySettings technology)
    {
        var kerf = Mm(technology.KerfWidth);
        var subject = contour.Kind == ContourKind.Hole ? "Rupa" : "Kontura";
        var frame = FrameOf(contour);

        return new ManufacturingFinding(
            ValidationSeverity.Warning,
            "KERF_REMOVES_CONTOUR",
            FormattableString.Invariant(
                $"{subject} #{contour.Id} ({frame}) uža je od kerfa {kerf} mm — offset nestaje i detalj se NEĆE izrezati. Rezultat neće odgovarati DXF-u."),
            contour.Id,
            contour.Bounds.Center,
            [
                new GeometryRepairSuggestion(RepairKind.WidenChannelToKerf,
                    FormattableString.Invariant($"Proširi detalj na najmanje {kerf} mm da ga kerf može izrezati.")),
                new GeometryRepairSuggestion(RepairKind.ReplaceWithSingleSlot,
                    FormattableString.Invariant($"Zamijeni detalj jednim prorezom širine kerfa ({kerf} mm) po središnjici.")),
                new GeometryRepairSuggestion(RepairKind.RemoveTinyHole,
                    "Ukloni detalj iz reza ako na dijelu nije nužan."),
            ]);
    }

    /// <summary>Offset se raspao na N otoka: N pierceva, a dio proreza između njih ostaje neizrezan.</summary>
    private static ManufacturingFinding SplitFinding(
        Contour contour, TechnologySettings technology, IReadOnlyList<IReadOnlyList<Point2>> rings)
    {
        var kerf = Mm(technology.KerfWidth);

        return new ManufacturingFinding(
            ValidationSeverity.Warning,
            "KERF_SPLITS_CONTOUR",
            FormattableString.Invariant(
                $"Kerf {kerf} mm razdvaja konturu #{contour.Id} ({FrameOf(contour)}) na {rings.Count} odvojena reza ({rings.Count} pierca). Dio proreza uži od kerfa ostaje NEIZREZAN — na dijelu ostaje most materijala kojeg u DXF-u nema."),
            contour.Id,
            CollapseMidpoint(rings),
            [
                new GeometryRepairSuggestion(RepairKind.BridgeIslands,
                    FormattableString.Invariant($"Spoji otoke jednim rezom kroz kanal — jedan pierce, kanal postaje širine kerfa ({kerf} mm).")),
                new GeometryRepairSuggestion(RepairKind.MergeIslands,
                    "Geometrijski sjedini otoke u jednu konturu (mijenja DXF geometriju)."),
                new GeometryRepairSuggestion(RepairKind.WidenChannelToKerf,
                    FormattableString.Invariant($"Proširi uski kanal na najmanje {kerf} mm — kontura se tada reže jednim rezom.")),
                new GeometryRepairSuggestion(RepairKind.ReplaceWithSingleSlot,
                    FormattableString.Invariant($"Zamijeni detalj jednim prorezom širine kerfa ({kerf} mm).")),
            ]);
    }

    /// <summary>
    /// Reprezentativna točka raspada: sredina najkraće spojnice između prva dva
    /// otoka — upravo mjesto gdje je offset propao (zoom-to meta).
    /// </summary>
    private static Point2 CollapseMidpoint(IReadOnlyList<IReadOnlyList<Point2>> rings)
    {
        var best = double.MaxValue;
        var a = rings[0][0];
        var b = rings[1][0];
        foreach (var p in rings[0])
        {
            foreach (var q in rings[1])
            {
                var d = p.DistanceTo(q);
                if (d < best)
                {
                    best = d;
                    a = p;
                    b = q;
                }
            }
        }

        return new Point2((a.X + b.X) / 2.0, (a.Y + b.Y) / 2.0);
    }

    private static string FrameOf(Contour contour)
        => FormattableString.Invariant($"okvir {Mm(contour.Bounds.Width)}×{Mm(contour.Bounds.Height)} mm");

    private static string Mm(double value) => value.ToString("0.0#", CultureInfo.InvariantCulture);
}
