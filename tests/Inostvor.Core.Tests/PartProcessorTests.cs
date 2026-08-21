using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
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

    private static Part ShapePartNoTech()
        => new()
        {
            Name = "P",
            Source = PartSource.FromShape("x", new Dictionary<string, double>()),
            // ADR-016: bez tehnologije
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

    private sealed class ThrowingGenerator : IToolpathGenerator
    {
        public ToolpathProgram Generate(IReadOnlyList<Contour> contours, TechnologySettings technology)
            => throw new InvalidOperationException("neispravna geometrija u rezu");
    }

    private sealed class RecordingGenerator : IToolpathGenerator
    {
        public IReadOnlyList<Contour>? LastContours { get; private set; }

        public ToolpathProgram Generate(IReadOnlyList<Contour> contours, TechnologySettings technology)
        {
            LastContours = contours;
            return new ToolpathProgram([], [], technology, new ToolpathStatistics(0, 0, 0, 0, 0, 0));
        }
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

        result.HasToolpath.ShouldBeTrue();
        var toolpath = result.Toolpaths.ShouldHaveSingleItem();
        toolpath.Program.ShouldBeSameAs(program);
        toolpath.Process.ShouldBe(CutProcess.Plasma);

        result.Review.Select(f => f.Code).ShouldBe(KerfLeadCodes, ignoreOrder: true);
    }

    [Fact]
    public void Process_BezTehnologije_RacunaSamoGeometriju_BezToolpatha()
    {
        // ADR-016: dio bez tehnologije daje geometriju/validaciju, ali NEMA putanje ni review-a.
        var report = new ValidationReport([]);
        var geometry = new GeometryPipelineResult([], [], report);

        var processor = new PartProcessor(
            new FakeResolver(),
            new FakePipeline(geometry),
            new FakeGenerator(EmptyProgram()),
            [new FakeReviewer([Finding("KERF")])],
            new FakeLead([Finding("LEAD")]));

        var result = processor.Process(ShapePartNoTech(), []);

        result.HasToolpath.ShouldBeFalse();
        result.Toolpaths.ShouldBeEmpty();
        result.Review.ShouldBeEmpty();
        result.Contours.ShouldBeSameAs(geometry.Contours);
        result.Validation.ShouldBeSameAs(report);
    }

    [Fact]
    public void Process_GeneratorBaci_NeRusi_ZadrziGeometriju_TOOLPATH_FAILED()
    {
        // Robusnost: neispravna geometrija u rezu → generator baci → dio OSTAJE na geometriji, bez
        // putanje, uz nalaz TOOLPATH_FAILED. Aplikacija se NE ruši (prije: crash pri „Vrati u rez").
        var report = new ValidationReport([]);
        var geometry = new GeometryPipelineResult([], [], report);

        var processor = new PartProcessor(
            new FakeResolver(),
            new FakePipeline(geometry),
            new ThrowingGenerator(),
            [new FakeReviewer([Finding("KERF")])],
            new FakeLead([Finding("LEAD")]));

        var result = processor.Process(ShapePart(), []);

        result.HasToolpath.ShouldBeFalse();
        result.Toolpaths.ShouldBeEmpty();
        result.Contours.ShouldBeSameAs(geometry.Contours); // geometrija očuvana
        result.Validation.ShouldBeSameAs(report);
        result.Review.ShouldContain(f => f.Code == "TOOLPATH_FAILED" && f.Severity == ValidationSeverity.Error);
    }

    private static Contour Square(int id)
    {
        var poly = new Polyline2(
        [
            new LineSeg(new Point2(0, 0), new Point2(10, 0)),
            new LineSeg(new Point2(10, 0), new Point2(10, 10)),
            new LineSeg(new Point2(10, 10), new Point2(0, 10)),
            new LineSeg(new Point2(0, 10), new Point2(0, 0)),
        ]);
        return new Contour(id, poly, "0", ContourKind.Outer, false);
    }

    [Fact]
    public void Process_GreskaUKonturiURezu_IzostaviJuIzReza_OstaleSeRezu()
    {
        // Kontura #0 ima Error (samopresjek) → AUTO izostavljena iz reza; #1 (ispravna) se REŽE.
        // Putanja se GENERIRA (za ostale), dio nije blokiran; #0 dobije nalaz CONTOUR_SKIPPED_ERROR.
        var report = new ValidationReport(
            [new ValidationIssue(ValidationSeverity.Error, "SELF_INTERSECTION", "siječe se", 0)]);
        var geometry = new GeometryPipelineResult([Square(0), Square(1)], [], report);
        var gen = new RecordingGenerator();

        var processor = new PartProcessor(
            new FakeResolver(), new FakePipeline(geometry), gen, [], new FakeLead([]));

        var result = processor.Process(ShapePart(), []);

        result.HasToolpath.ShouldBeTrue();
        gen.LastContours.ShouldNotBeNull().Select(c => c.Id).ShouldBe([1]); // #0 izostavljen, #1 rezan
        result.Review.ShouldContain(f => f.Code == "CONTOUR_SKIPPED_ERROR" && f.ContourId == 0);
    }

    [Fact]
    public void Process_GreskaNaISKLJUCENOJKonturi_NePravi_SkipNalaz()
    {
        // Preciznost: greška je na konturi koju je operater VEĆ isključio iz reza → nije u rezu, pa
        // NEMA CONTOUR_SKIPPED_ERROR nalaza; ostale se režu normalno.
        var report = new ValidationReport(
            [new ValidationIssue(ValidationSeverity.Error, "SELF_INTERSECTION", "x", 0)]);
        var geometry = new GeometryPipelineResult([Square(0), Square(1)], [], report);
        var gen = new RecordingGenerator();
        var part = ShapePart() with { ExcludedContourIds = [new Core.Model.Geometry.ContourId(0)] };

        var processor = new PartProcessor(
            new FakeResolver(), new FakePipeline(geometry), gen, [], new FakeLead([]));

        var result = processor.Process(part, []);

        result.HasToolpath.ShouldBeTrue();
        gen.LastContours.ShouldNotBeNull().Select(c => c.Id).ShouldBe([1]);
        result.Review.ShouldNotContain(f => f.Code == "CONTOUR_SKIPPED_ERROR"); // #0 već isključen ručno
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
