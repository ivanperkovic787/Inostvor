using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// Jedinstveni razrješavač geometrije dijela (ADR-010): DXF i oblik daju ISTI tip
/// (ImportedEntity). Ovdje se testira dispatch i rubni slučajevi s fakeovima (bez datoteka);
/// end-to-end kroz pravi pipeline pokriva integracijski test.
/// </summary>
public sealed class PartGeometryResolverTests
{
    private static ImportedEntity Square()
        => new(
        [
            new LineSeg(new Point2(0, 0), new Point2(10, 0)),
            new LineSeg(new Point2(10, 0), new Point2(10, 10)),
            new LineSeg(new Point2(10, 10), new Point2(0, 10)),
            new LineSeg(new Point2(0, 10), new Point2(0, 0)),
        ], "0", "TEST", null);

    private static readonly ImportResult OkOne = ImportResult.Ok([Square()], [], "Millimeters", 1.0, ["0"]);

    private sealed class FakeImporter(ImportResult result) : IDxfImporter
    {
        public string Name => "fake";

        public ImportResult Import(string filePath) => result;
    }

    private sealed class FakeTemplate(string id, IReadOnlyList<ImportedEntity> entities) : IShapeTemplate
    {
        public string Id => id;

        public string DisplayName => id;

        public ShapeCategory Category => ShapeCategory.Standard;

        public IReadOnlyList<ShapeParameterDefinition> Parameters => [];

        public IReadOnlyList<string> Validate(ShapeParameterSet values) => [];

        public IReadOnlyList<ImportedEntity> Generate(ShapeParameterSet values) => entities;
    }

    private sealed class FakeCatalog(params IShapeTemplate[] templates) : IShapeTemplateCatalog
    {
        public IReadOnlyList<IShapeTemplate> Templates => templates;

        public IShapeTemplate? Find(string id) => templates.FirstOrDefault(t => t.Id == id);
    }

    private static PartGeometryResolver Make(ImportResult import, params IShapeTemplate[] templates)
        => new(new FakeImporter(import), new FakeCatalog(templates));

    [Fact]
    public void Oblik_RazrjesavaKrozKatalog()
    {
        var resolver = Make(OkOne, new FakeTemplate("inostvor.shape.test", [Square(), Square()]));

        var entities = resolver.Resolve(
            PartSource.FromShape("inostvor.shape.test", new Dictionary<string, double>()), []);

        entities.Count.ShouldBe(2);
    }

    [Fact]
    public void Dxf_RazrjesavaKrozImporter()
    {
        var dxf = ProjectDxfSource.Create("part.dxf", @"C:\x\part.dxf");
        var resolver = Make(OkOne);

        var entities = resolver.Resolve(PartSource.FromDxf(dxf.Id), [dxf]);

        entities.ShouldHaveSingleItem();
    }

    [Fact]
    public void Oblik_NijeUKatalogu_Baca()
    {
        var resolver = Make(OkOne);

        Should.Throw<InvalidOperationException>(() =>
            resolver.Resolve(PartSource.FromShape("nepostojeci", new Dictionary<string, double>()), []));
    }

    [Fact]
    public void Dxf_IzvorNijeNaden_Baca()
    {
        var resolver = Make(OkOne);

        Should.Throw<InvalidOperationException>(() =>
            resolver.Resolve(PartSource.FromDxf(Guid.NewGuid()), []));
    }

    [Fact]
    public void Dxf_ImportNeuspio_Baca()
    {
        var dxf = ProjectDxfSource.Create("bad.dxf", @"C:\x\bad.dxf");
        var resolver = Make(ImportResult.Fail("neispravan DXF"));

        Should.Throw<InvalidOperationException>(() =>
            resolver.Resolve(PartSource.FromDxf(dxf.Id), [dxf]));
    }
}
