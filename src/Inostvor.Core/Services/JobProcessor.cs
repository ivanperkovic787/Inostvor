using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;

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
                Result = _partProcessor.Process(part, project.DxfSources),
            })
            .ToList();

        return new JobResult { Parts = parts };
    }
}
