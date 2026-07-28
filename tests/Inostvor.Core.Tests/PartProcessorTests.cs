using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// Orkestracija obrade dijela (ADR-010): PartProcessor spaja resolver → pipeline → generator →
/// review u PartResult. Fakeovi izoliraju ORKESTRACIJU (ispravan PartId, prijenos validacije/
/// kontura, sklop toolpatha s procesom dijela, agregacija review-nalaza iz svih izvora).
/// </summary>
public sealed class PartProcessorTests
{
    private static readonly TechnologySettings Tech = TechnologySettings.Default with { Process = CutProcess.Plasma };

    private static readonly string[] KerfLeadCodes = ["KERF", "LEAD"];

    private static readonly string[] AbCodes = ["A", "B"];

    private static ToolpathProgram EmptyProgram()
        => new([], [], Tech, new ToolpathStatistics(0, 0, 0, 0, 0, 0));

    private static ManufacturingFinding Finding(string code)
        => new(ValidationSeverity.Info, code, "poruka", 0, null, []);

    private static Part ShapePart()
        => new()
        {
            Name = "P",
            Source = PartSource.FromShape("x", new Dictionary<string, double>()),
            Technology = Tech,
        };

    private sealed class FakeResolver : IPartGeometryResolver
    {
        public IReadOnlyList<ImportedEntity> Resolve(PartSource source, IReadOnlyList<ProjectDxfSource> dxfSources) => [];
    }

    private sealed class FakePipeline(GeometryPipelineResult result) : IGeometryPipeline
    {
        public GeometryPipelineResult Process(IReadOnlyList<ImportedEntity> entities, ContourBuildSettings settings) => result;
    }

    private sealed class FakeGenerator(ToolpathProgram program) : IToolpathGenerator
    {
        public ToolpathProgram Generate(IReadOnlyList<Contour> contours, TechnologySettings technology) => program;
    }

    private sealed class FakeReviewer(IReadOnlyList<ManufacturingFinding> findings) : IManufacturingReviewer
    {
        public IReadOnlyList<ManufacturingFinding> Review(IReadOnlyList<Contour> contours, TechnologySettings technology) => findings;
    }

    private sealed class FakeLead(IReadOnlyList<ManufacturingFinding> findings) : ILeadDiagnostics
    {
        public IReadOnlyList<ManufacturingFinding> Analyze(ToolpathProgram program, TechnologySettings technology, IReadOnlyList<Contour> contours)
            => findings;
    }

    [Fact]
    public void Process_SastavljaPartResult_IzSvihFaza()
    {
        var part = ShapePart();
        var report = new ValidationReport([]);
        var geometry = new GeometryPipelineResult([], [], report);
        var program = EmptyProgram();

        var processor = new PartProcessor(
            new FakeResolver(),
            new FakePipeline(geometry),
            new FakeGenerator(program),
            [new FakeReviewer([Finding("KERF")])],
            new FakeLead([Finding("LEAD")]));

        var result = processor.Process(part, []);

        result.PartId.ShouldBe(part.Id);
        result.Validation.ShouldBeSameAs(report);
        result.Contours.ShouldBeSameAs(geometry.Contours);

        var toolpath = result.Toolpaths.ShouldHaveSingleItem();
        toolpath.Program.ShouldBeSameAs(program);
        toolpath.Process.ShouldBe(CutProcess.Plasma);

        result.Review.Select(f => f.Code).ShouldBe(KerfLeadCodes, ignoreOrder: true);
    }

    [Fact]
    public void Process_ViseReviewera_AgregiraSveNalaze()
    {
        var processor = new PartProcessor(
            new FakeResolver(),
            new FakePipeline(new GeometryPipelineResult([], [], new ValidationReport([]))),
            new FakeGenerator(EmptyProgram()),
            [new FakeReviewer([Finding("A")]), new FakeReviewer([Finding("B")])],
            new FakeLead([]));

        var result = processor.Process(ShapePart(), []);

        result.Review.Select(f => f.Code).ShouldBe(AbCodes, ignoreOrder: true);
    }
}
