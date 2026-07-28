using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Geometry.Contours;
using Inostvor.Geometry.Shapes;
using Inostvor.Import.NetDxf;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>
/// Ujedinjenje izvora (ADR-010): oblik iz kataloga i DXF datoteka, kroz JEDINSTVENI
/// PartGeometryResolver, oboje daju ImportedEntity koje isti builder+classifier pretvara u
/// klasificirane konture. Dokaz da Template → Contours == DXF → Contours, bez posebnih grana.
/// </summary>
public sealed class PartGeometryResolverIntegrationTests
{
    private static IReadOnlyList<Contour> Classify(IReadOnlyList<ImportedEntity> entities)
    {
        var built = new ContourBuilder().Build(entities, ContourBuildSettings.Default);
        return new ContourClassifier().Classify(built.Contours);
    }

    [Fact]
    public void OblikIDxf_ObaDajuKlasificiraneKonture_IstiPut()
    {
        var catalog = new ShapeTemplateCatalog(new IShapeTemplate[] { new RingTemplate() });
        var resolver = new PartGeometryResolver(new NetDxfImporter(), catalog);

        // Oblik → entities → konture
        var shapeContours = Classify(resolver.Resolve(
            PartSource.FromShape("inostvor.shape.ring", new Dictionary<string, double> { ["outer"] = 80.0, ["inner"] = 40.0 }),
            []));
        shapeContours.Count(c => c.Kind == ContourKind.Outer).ShouldBe(1);
        shapeContours.Count(c => c.Kind == ContourKind.Hole).ShouldBe(1);

        // DXF → entities → konture (isti builder+classifier)
        var dxf = ProjectDxfSource.Create("fi55.dxf", IntegrationChain.ByVendor("fi55.dxf"));
        var dxfContours = Classify(resolver.Resolve(PartSource.FromDxf(dxf.Id), [dxf]));
        dxfContours.ShouldNotBeEmpty();
        dxfContours.Any(c => c.Kind == ContourKind.Outer).ShouldBeTrue();
    }
}
