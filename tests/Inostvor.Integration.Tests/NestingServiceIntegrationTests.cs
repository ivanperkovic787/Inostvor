using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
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
/// End-to-end nesting (ADR-011 korak 3) kroz PRAVI graf: otisci dijelova iz stvarne geometrije
/// (oblici) → Shelf strategija → raspored s placementima. Dokaz da nesting radi nad Parts+Sheets
/// bez posebnih grana.
/// </summary>
public sealed class NestingServiceIntegrationTests
{
    private static NestingService BuildService()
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

        return new NestingService(resolver, pipeline, new NestingStrategyProvider([new ShelfNestingStrategy()]));
    }

    [Fact]
    public void Nest_ObliciDijelovi_DajeRasporedSaSvimKomadima()
    {
        var ring = new Part
        {
            Name = "Prsten",
            Source = PartSource.FromShape("inostvor.shape.ring", new Dictionary<string, double> { ["outer"] = 80.0, ["inner"] = 40.0 }),
            Quantity = 3,
        };
        var plate = new Part
        {
            Name = "Pločica",
            Source = PartSource.FromShape("inostvor.shape.plate4holes", new Dictionary<string, double>()),
            Quantity = 2,
        };
        var project = new ProjectDocument
        {
            Name = "Posao",
            Parts = [ring, plate],
            Sheets = [new SheetStock { Width = 1000.0, Height = 1000.0, Quantity = 0 }],
        };

        var layout = BuildService().Nest(project);

        layout.Unplaced.ShouldBeEmpty();
        var placements = layout.Sheets.SelectMany(s => s.Placements).ToList();
        placements.Count.ShouldBe(5); // 3 prstena + 2 pločice

        // Svi placementi unutar lima (0..1000), s pozitivnim okvirom.
        foreach (var p in placements)
        {
            p.BoundingBox.MinX.ShouldBeGreaterThanOrEqualTo(-1e-6);
            p.BoundingBox.MaxX.ShouldBeLessThanOrEqualTo(1000.0 + 1e-6);
            p.BoundingBox.Width.ShouldBeGreaterThan(0.0);
        }
    }
}
