using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Review;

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

    public PartProcessor(
        IPartGeometryResolver resolver,
        IGeometryPipeline pipeline,
        IToolpathGenerator generator,
        IEnumerable<IManufacturingReviewer> reviewers,
        ILeadDiagnostics leadDiagnostics)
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
    }

    public PartResult Process(Part part, IReadOnlyList<ProjectDxfSource> dxfSources)
    {
        ArgumentNullException.ThrowIfNull(part);
        ArgumentNullException.ThrowIfNull(dxfSources);

        var technology = part.Technology;

        var entities = _resolver.Resolve(part.Source, dxfSources);
        var geometry = _pipeline.Process(entities, ContourBuildSettings.Default);
        var contours = geometry.Contours;

        var program = _generator.Generate(contours, technology);

        var review = new List<ManufacturingFinding>();
        foreach (var reviewer in _reviewers)
        {
            review.AddRange(reviewer.Review(contours, technology));
        }

        review.AddRange(_leadDiagnostics.Analyze(program, technology, contours));

        return new PartResult
        {
            PartId = part.Id,
            Validation = geometry.Report,
            Contours = contours,
            Review = review,
            Toolpaths = [new PartToolpath { Process = technology.Process, Program = program }],
        };
    }
}
