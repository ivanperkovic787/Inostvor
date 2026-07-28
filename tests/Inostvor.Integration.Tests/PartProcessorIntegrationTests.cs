using Inostvor.Cam.Fitting;
using Inostvor.Cam.Generation;
using Inostvor.Cam.Offset;
using Inostvor.Cam.Review;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Inostvor.Geometry.Contours;
using Inostvor.Geometry.Rules;
using Inostvor.Geometry.Shapes;
using Inostvor.Geometry.Validation;
using Inostvor.Import.NetDxf;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>
/// End-to-end obrada jednog dijela (ADR-010 korak 2) kroz PRAVI graf komponenata:
/// oblik i DXF, isti PartProcessor, oboje daje PartResult s klasificiranim konturama i
/// toolpathom (lead uključen). Dokaz da per-dio servis radi bez posebnih grana.
/// </summary>
public sealed class PartProcessorIntegrationTests
{
    private static PartProcessor BuildProcessor()
    {
        var resolver = new PartGeometryResolver(
            new NetDxfImporter(),
            new ShapeTemplateCatalog(new IShapeTemplate[] { new RingTemplate(), new PlateWith4HolesTemplate() }));

        var pipeline = new GeometryPipeline(
            new ContourBuilder(),
            new ContourClassifier(),
            new ToolpathValidator(
            [
                new OpenContourRule(),
                new JoinedGapsRule(),
                new SelfIntersectionRule(),
                new DuplicateGeometryRule(),
                new ZeroLengthSegmentRule(),
            ]));

        var generator = new ToolpathGenerator(
            new KerfOffsetService(),
            new ArcFitter(),
            new OvercutService(),
            new CutOrderStrategyProvider([new DefaultCutOrderStrategy()]));

        return new PartProcessor(
            resolver,
            pipeline,
            generator,
            [new KerfTopologyReviewer(new KerfOffsetService())],
            new LeadDiagnostics());
    }

    [Fact]
    public void Oblik_DajePartResultSKonturamaIToolpathom()
    {
        var part = new Part
        {
            Name = "Prsten",
            Source = PartSource.FromShape(
                "inostvor.shape.ring",
                new Dictionary<string, double> { ["outer"] = 80.0, ["inner"] = 40.0 }),
            Material = "S235",
            ThicknessMm = 3.0,
            Technology = TechnologySettings.Default with { KerfWidth = 1.5, LeadInStyle = LeadStyle.Arc, LeadInLength = 4.0 },
        };

        var result = BuildProcessor().Process(part, []);

        result.PartId.ShouldBe(part.Id);
        result.Contours.Count(c => c.Kind == ContourKind.Outer).ShouldBe(1);
        result.Contours.Count(c => c.Kind == ContourKind.Hole).ShouldBe(1);

        var toolpath = result.Toolpaths.ShouldHaveSingleItem();
        toolpath.Program.Sequences.ShouldNotBeEmpty();
        toolpath.Program.Sequences.Any(s => s.Moves.Any(m => m.Kind == MoveKind.LeadIn)).ShouldBeTrue();
    }

    [Fact]
    public void Dxf_DajePartResult()
    {
        var dxf = ProjectDxfSource.Create("fi55.dxf", IntegrationChain.ByVendor("fi55.dxf"));
        var part = new Part
        {
            Name = "fi55",
            Source = PartSource.FromDxf(dxf.Id),
            Technology = TechnologySettings.Default with { KerfWidth = 1.5 },
        };

        var result = BuildProcessor().Process(part, [dxf]);

        result.Contours.ShouldNotBeEmpty();
        result.Toolpaths.ShouldHaveSingleItem().Program.Sequences.ShouldNotBeEmpty();
    }
}
