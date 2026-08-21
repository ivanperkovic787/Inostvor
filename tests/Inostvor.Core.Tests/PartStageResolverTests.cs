using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// ADR-016: faza dijela je IZVEDENA iz (Part, PartResult?), determinističko preslikavanje.
/// Odluka se temelji na eksplicitnom <see cref="PartResult.HasToolpath"/>, ne na Toolpaths.Count.
/// </summary>
public sealed class PartStageResolverTests
{
    private readonly PartStageResolver _resolver = new();

    private static Part Part(bool withTechnology) => new()
    {
        Name = "P",
        Source = PartSource.FromShape("x", new Dictionary<string, double>()),
        Technology = withTechnology ? TechnologySettings.Default : null,
    };

    private static PartResult Result(bool hasToolpath, params ValidationIssue[] issues) => new()
    {
        PartId = Guid.NewGuid(),
        Validation = new ValidationReport(issues),
        Contours = [],
        Review = [],
        Toolpaths = [],
        HasToolpath = hasToolpath,
    };

    [Fact]
    public void BezRezultata_JeDraft()
        => _resolver.Resolve(Part(withTechnology: false), null).ShouldBe(PartStage.Draft);

    [Fact]
    public void GeometrijaBezTehnologije_JeGeometryReady()
        => _resolver.Resolve(Part(withTechnology: false), Result(hasToolpath: false))
            .ShouldBe(PartStage.GeometryReady);

    [Fact]
    public void TehnologijaBezPutanje_JeAwaitingToolpath()
        => _resolver.Resolve(Part(withTechnology: true), Result(hasToolpath: false))
            .ShouldBe(PartStage.AwaitingToolpath);

    [Fact]
    public void TehnologijaIPutanja_JeToolpathReady()
        => _resolver.Resolve(Part(withTechnology: true), Result(hasToolpath: true))
            .ShouldBe(PartStage.ToolpathReady);

    [Fact]
    public void GreskaValidacije_JeError_NadjacavaFazu()
    {
        var error = new ValidationIssue(ValidationSeverity.Error, "OPEN_CONTOUR", "greška");

        _resolver.Resolve(Part(withTechnology: true), Result(hasToolpath: true, error))
            .ShouldBe(PartStage.Error);
    }
}
