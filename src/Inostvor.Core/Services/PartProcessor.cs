using System.Diagnostics.CodeAnalysis;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Services;

/// <summary>
/// Orkestrator obrade jednog dijela (ADR-010): razrješavanje geometrije → geometrijski
/// cjevovod → CAM s tehnologijom DIJELA → Manufacturing Review → <see cref="PartResult"/>.
/// Ovisi samo o Core.Abstractions sučeljima (implementacije DI-em). UI-neovisan i
/// deterministički; nesting ga kasnije poziva po dijelu.
/// </summary>
public sealed class PartProcessor : IPartProcessor
{
    private readonly IPartGeometryResolver _resolver;
    private readonly IGeometryPipeline _pipeline;
    private readonly IToolpathGenerator _generator;
    private readonly IEnumerable<IManufacturingReviewer> _reviewers;
    private readonly ILeadDiagnostics _leadDiagnostics;

    // ADR-035 Inc 1 (B2): opcijski Layer-1 cache oko SKUPOG koraka (GenerateToolpath), ključ PartProcessingFingerprint.
    // Oba null (npr. legacy DI / postojeći testovi) → ponašanje kao dosad (uvijek generiraj). Oba postavljena →
    // cache-hit preskače generaciju. Jeftini dio (geometrija/validacija) uvijek se izvrši; ovo dira SAMO skupi korak.
    private readonly IPartFingerprintService? _fingerprints;
    private readonly IBaseToolpathCache? _baseToolpaths;

    public PartProcessor(
        IPartGeometryResolver resolver,
        IGeometryPipeline pipeline,
        IToolpathGenerator generator,
        IEnumerable<IManufacturingReviewer> reviewers,
        ILeadDiagnostics leadDiagnostics,
        IPartFingerprintService? fingerprints = null,
        IBaseToolpathCache? baseToolpaths = null)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(generator);
        ArgumentNullException.ThrowIfNull(reviewers);
        ArgumentNullException.ThrowIfNull(leadDiagnostics);
        _resolver = resolver;
        _pipeline = pipeline;
        _generator = generator;
        _reviewers = reviewers;
        _leadDiagnostics = leadDiagnostics;
        _fingerprints = fingerprints;
        _baseToolpaths = baseToolpaths;
    }

    [SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "CAM (kerf/lead) nad NEISPRAVNOM geometrijom (npr. samopresjek vanjske konture) smije baciti bilo koji tip; to NE smije srušiti aplikaciju — dio ostaje na geometriji + nalaz o neuspjehu.")]
    public PartResult Process(Part part, IReadOnlyList<ProjectDxfSource> dxfSources)
    {
        ArgumentNullException.ThrowIfNull(part);
        ArgumentNullException.ThrowIfNull(dxfSources);

        var entities = _resolver.Resolve(part.Source, dxfSources);
        if (part.OriginOffset != Point2.Origin)
        {
            entities = TranslateToOrigin(entities, part.OriginOffset); // ADR-021: pomak nul-točke
        }

        var geometry = _pipeline.Process(entities, ContourBuildSettings.Default);
        var contours = geometry.Contours;

        // ADR-016: bez tehnologije nema CAM-a — samo geometrija/validacija (ispunjeni dio na canvasu).
        var technology = part.Technology;
        if (technology is null)
        {
            return new PartResult
            {
                PartId = part.Id,
                Validation = geometry.Report,
                Contours = contours,
                Review = [],
                Toolpaths = [],
                HasToolpath = false,
            };
        }

        // ADR-024: „NE REZATI" — isključene konture OSTAJU u geometriji/validaciji, ali se za njih
        // NE generira putanja (processor odlučuje rezati/ne-rezati; geometrija se ne dira).
        var cutContours = part.ExcludedContourIds.Count == 0
            ? contours
            : FilterCut(contours, part.ExcludedContourIds);

        // Odluka vlasnika: kontura s BLOKIRAJUĆOM greškom (npr. samopresjek) NE MOŽE se rezati, pa je
        // AUTOMATSKI izostavljamo iz reza — a SVE OSTALE se režu normalno (ne blokira se cijeli dio).
        // Ujedno ubrzava: golema neispravna kontura (grunf #0) ne ulazi u skupi kerf-offset.
        var erroredIds = new HashSet<int>();
        foreach (var issue in geometry.Report.Issues)
        {
            if (issue.Severity == ValidationSeverity.Error && issue.ContourId >= 0)
            {
                erroredIds.Add(issue.ContourId);
            }
        }

        var review = new List<ManufacturingFinding>();
        var cuttable = cutContours;
        if (erroredIds.Count > 0)
        {
            cuttable = cutContours.Where(c => !erroredIds.Contains(c.Id)).ToList();
            foreach (var skippedId in cutContours.Where(c => erroredIds.Contains(c.Id)).Select(c => c.Id).Distinct())
            {
                review.Add(new ManufacturingFinding(
                    ValidationSeverity.Error, "CONTOUR_SKIPPED_ERROR",
                    FormattableString.Invariant(
                        $"Kontura #{skippedId} NIJE u rezu — ima grešku (npr. samopresjek). Popravi u CAD-u; ostale konture se režu normalno."),
                    skippedId, null, []));
            }
        }

        // „Zadrži lim": CAM ulaz se mapira (vanjska kontura = rub lima, ne reže se; unutarnje se režu); geometrija i
        // PartResult.Contours ostaju izvorni. Mapiranje je PRIJE cache-a: otisak sadrži KeepSheetContourIds.
        if (part.KeepSheetContourIds.Count > 0 || part.CutOnLineContourIds.Count > 0 || part.LeadSide != LeadSide.Auto)
        {
            cuttable = ContourPurposeMapper.Apply(
                cuttable, part.KeepSheetContourIds, part.CutOnLineContourIds, part.LeadSide,
                out var ignoredKeepSheet, out var innerKept, out var ignoredOnLine);
            foreach (var ignoredId in ignoredOnLine)
            {
                review.Add(new ManufacturingFinding(
                    ValidationSeverity.Warning, "ONLINE_IGNORED",
                    FormattableString.Invariant(
                        $"Kontura #{ignoredId}: „Rez po liniji“ se ne primjenjuje — kontura nije u rezu. Reže se kao i inače."),
                    ignoredId, null, []));
            }

            foreach (var ignoredId in ignoredKeepSheet)
            {
                review.Add(new ManufacturingFinding(
                    ValidationSeverity.Warning, "KEEPSHEET_IGNORED",
                    FormattableString.Invariant(
                        $"Kontura #{ignoredId}: „Zadrži lim“ se ne primjenjuje — nije zatvorena vanjska kontura u rezu. Reže se kao i inače."),
                    ignoredId, null, []));
            }

            var openingIds = new List<int>();
            foreach (var (ownerId, inner) in innerKept.OrderBy(p => p.Key))
            {
                if (inner > 0)
                {
                    review.Add(new ManufacturingFinding(
                        ValidationSeverity.Info, "KEEPSHEET_OUTER_SKIPPED",
                        FormattableString.Invariant(
                            $"Kontura #{ownerId} (Zadrži lim): rub lima se ne reže; {inner} unutarnjih kontura reže se normalno."),
                        ownerId, null, []));
                }
                else
                {
                    openingIds.Add(ownerId);
                }
            }

            // Jedan sažeti nalaz za sve otvore (npr. perforacija s 300+ kružnica), ne po jedan red po konturi.
            if (openingIds.Count == 1)
            {
                review.Add(new ManufacturingFinding(
                    ValidationSeverity.Info, "KEEPSHEET_AS_OPENING",
                    FormattableString.Invariant(
                        $"Kontura #{openingIds[0]} (Zadrži lim): nema unutarnjih kontura, pa se reže kao otvor u limu (kerf i lead s materijalne strane)."),
                    openingIds[0], null, []));
            }
            else if (openingIds.Count > 1)
            {
                review.Add(new ManufacturingFinding(
                    ValidationSeverity.Info, "KEEPSHEET_AS_OPENING",
                    FormattableString.Invariant(
                        $"Zadrži lim: {openingIds.Count} kontura nema unutarnjih kontura, pa se režu kao otvori u limu (kerf i lead s materijalne strane)."),
                    openingIds[0], null, []));
            }
        }

        try
        {
            // ADR-035 Inc 1 (B2): skupi korak. Ako je Layer-1 cache dostupan, dohvati po PartProcessingFingerprint;
            // miss → generiraj i spremi. Jeftini post-koraci (review + lead dijagnostika) UVIJEK se izvrše nad programom.
            ToolpathProgram program;
            if (_baseToolpaths is not null && _fingerprints is not null)
            {
                var key = _fingerprints.Compute(part, dxfSources);
                if (_baseToolpaths.TryGet(key, out var cached))
                {
                    program = cached;
                }
                else
                {
                    program = _generator.Generate(cuttable, technology);
                    _baseToolpaths.Store(key, program);
                }
            }
            else
            {
                program = _generator.Generate(cuttable, technology);
            }

            foreach (var reviewer in _reviewers)
            {
                review.AddRange(reviewer.Review(cuttable, technology));
            }

            review.AddRange(_leadDiagnostics.Analyze(program, technology, cuttable));

            return new PartResult
            {
                PartId = part.Id,
                Validation = geometry.Report,
                Contours = contours,
                Review = review,
                Toolpaths = [new PartToolpath { Process = technology.Process, Program = program }],
                HasToolpath = true,
            };
        }
        catch (Exception ex)
        {
            // Robusnost: neispravna geometrija u rezu (npr. samopresjek vanjske konture) NE smije
            // srušiti aplikaciju. Zadrži geometriju/validaciju; putanje nema + nalaz o neuspjehu.
            return new PartResult
            {
                PartId = part.Id,
                Validation = geometry.Report,
                Contours = contours,
                Review =
                [
                    .. review,
                    new ManufacturingFinding(
                        ValidationSeverity.Error, "TOOLPATH_FAILED",
                        FormattableString.Invariant($"Putanja nije generirana — neispravna geometrija u rezu: {ex.Message}"),
                        -1, null, []),
                ],
                Toolpaths = [],
                HasToolpath = false,
            };
        }
    }

    /// <summary>ADR-024: konture za rez = sve MINUS isključene (po Id-u). Geometrija ostaje netaknuta.</summary>
    private static List<Contour> FilterCut(IReadOnlyList<Contour> contours, IReadOnlyList<ContourId> excluded)
    {
        var ids = new HashSet<int>(excluded.Count);
        foreach (var id in excluded)
        {
            ids.Add(id.Value);
        }

        var result = new List<Contour>(contours.Count);
        foreach (var contour in contours)
        {
            if (!ids.Contains(contour.Id))
            {
                result.Add(contour);
            }
        }

        return result;
    }

    /// <summary>ADR-021: pomiče entitete za −origin (točka „origin" postaje (0,0)).</summary>
    private static List<ImportedEntity> TranslateToOrigin(IReadOnlyList<ImportedEntity> entities, Point2 origin)
    {
        var offset = new Vector2(origin.X, origin.Y);
        var result = new List<ImportedEntity>(entities.Count);
        foreach (var entity in entities)
        {
            var segments = new List<ISegment>(entity.Segments.Count);
            foreach (var segment in entity.Segments)
            {
                segments.Add(segment switch
                {
                    LineSeg line => new LineSeg(line.StartPoint - offset, line.EndPoint - offset),
                    ArcSeg arc => new ArcSeg(arc.Center - offset, arc.Radius, arc.StartAngle, arc.SweepAngle),
                    _ => segment,
                });
            }

            result.Add(new ImportedEntity(segments, entity.Layer, entity.SourceType, entity.Handle));
        }

        return result;
    }
}
