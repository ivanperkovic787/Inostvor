using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Validation;
using Inostvor.ViewModels;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// ADR-017 Faza B: vizualni katalog gradi unose iz svih oblika, poredane po kategoriji pa nazivu,
/// s preview scenom iz Generate(Default). Kategorija se izlaže kao prikazna labela.
/// </summary>
public sealed class ShapeCatalogViewModelTests
{
    private static IShapeTemplate Template(string id, string name, ShapeCategory category)
    {
        var t = Substitute.For<IShapeTemplate>();
        t.Id.Returns(id);
        t.DisplayName.Returns(name);
        t.Category.Returns(category);
        t.Parameters.Returns([]);
        t.Generate(Arg.Any<ShapeParameterSet>()).Returns([]);
        return t;
    }

    [Fact]
    public void GradiUnose_PoredaneKategorijaPaNaziv_SLabelom()
    {
        // Napravi templatee PRIJE .Returns (NSubstitute ne dopušta konfiguraciju unutar Returns argumenta).
        var washer = Template("mech.washer", "Podloška", ShapeCategory.Mechanical);
        var circle = Template("std.circle", "Krug", ShapeCategory.Standard);
        var catalog = Substitute.For<IShapeTemplateCatalog>();
        catalog.Templates.Returns([washer, circle]);
        var pipeline = Substitute.For<IGeometryPipeline>();
        pipeline.Process(Arg.Any<IReadOnlyList<ImportedEntity>>(), Arg.Any<ContourBuildSettings>())
            .Returns(new GeometryPipelineResult([], [], new ValidationReport([])));

        var vm = new ShapeCatalogViewModel(catalog, pipeline);

        vm.Entries.Select(e => e.Id).ShouldBe(["std.circle", "mech.washer"]); // Standard prije Mechanical
        vm.Entries[0].Category.ShouldBe("Standardni");
        vm.Entries[1].Category.ShouldBe("Mehanički");
        vm.Entries[0].Preview.ShouldNotBeNull();
    }
}
