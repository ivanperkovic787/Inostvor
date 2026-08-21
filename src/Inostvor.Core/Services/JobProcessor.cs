using System.Diagnostics.CodeAnalysis;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Validation;

namespace Inostvor.Core.Services;

/// <summary>
/// Obrada posla (ADR-010): za svaki dio projekta poziva <see cref="IPartProcessor"/> uz DXF
/// izvore projekta i pari definiciju s rezultatom. Redoslijed dijelova je očuvan;
/// deterministički. Agregacija/izvještaj su odvojen korak (ReportBuilder).
/// </summary>
public sealed class JobProcessor : IJobProcessor
{
    private readonly IPartProcessor _partProcessor;

    public JobProcessor(IPartProcessor partProcessor)
    {
        ArgumentNullException.ThrowIfNull(partProcessor);
        _partProcessor = partProcessor;
    }

    public JobResult Process(ProjectDocument project)
    {
        ArgumentNullException.ThrowIfNull(project);

        var parts = project.Parts
            .Select(part => new JobPartResult
            {
                Part = part,
                Result = ProcessSafe(part, project.DxfSources),
            })
            .ToList();

        return new JobResult { Parts = parts };
    }

    /// <summary>
    /// Backstop robusnosti: obrada JEDNOG dijela NE smije srušiti cijeli posao ni aplikaciju
    /// (npr. učitani projekt referencira slomljen/nedostupan DXF → resolver baci). Pri grešci dio
    /// dobije prazan rezultat s nalazom, ostali se obrade normalno.
    /// </summary>
    [SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "Izolacija po dijelu: bilo koja greška obrade jednog dijela ne smije srušiti cijeli posao; dio dobije error-rezultat, posao se nastavlja.")]
    private PartResult ProcessSafe(Part part, IReadOnlyList<ProjectDxfSource> dxfSources)
    {
        try
        {
            return _partProcessor.Process(part, dxfSources);
        }
        catch (Exception ex)
        {
            return new PartResult
            {
                PartId = part.Id,
                Validation = new ValidationReport(
                    [new ValidationIssue(ValidationSeverity.Error, "PART_PROCESSING_FAILED", ex.Message, -1)]),
                Contours = [],
                Review = [],
                Toolpaths = [],
                HasToolpath = false,
            };
        }
    }
}
