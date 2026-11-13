using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Geometry.Contours;
using Inostvor.Geometry.Shapes;
using Shouldly;
using Xunit;

namespace Inostvor.Geometry.Tests;

/// <summary>Proširena biblioteka oblika: svaki oblik s defaultima daje zatvorene, klasificirane konture.</summary>
public sealed class ShapeLibraryTests
{
    private static readonly IReadOnlyList<IShapeTemplate> Library = ShapeLibrary.Create();

    public static TheoryData<string> AllIds()
    {
        var data = new TheoryData<string>();
        foreach (var t in Library)
        {
            data.Add(t.Id);
        }

        return data;
    }

    [Fact]
    public void Biblioteka_Ima_Najmanje175NovihOblika_IJedinstveneId()
    {
        Library.Count.ShouldBeGreaterThanOrEqualTo(175);
        Library.Select(t => t.Id).Distinct(StringComparer.Ordinal).Count().ShouldBe(Library.Count);
    }

    [Fact]
    public void Biblioteka_PokrivaSveNoveGrupe()
    {
        var groups = Library.Select(t => t.Category).Distinct().ToList();
        groups.ShouldContain(ShapeCategory.Polygons);
        groups.ShouldContain(ShapeCategory.Curves);
        groups.ShouldContain(ShapeCategory.Profiles);
        groups.ShouldContain(ShapeCategory.Plates);
        groups.ShouldContain(ShapeCategory.Gears);
        groups.ShouldContain(ShapeCategory.Brackets);
    }

    [Theory]
    [MemberData(nameof(AllIds))]
    public void Oblik_Defaulti_ValidniIZatvoreniKonturi(string id)
    {
        var template = Library.Single(t => t.Id == id);
        var values = ShapeParameterSet.FromDefaults(template.Parameters);

        template.Validate(values).ShouldBeEmpty();

        var entities = template.Generate(values);
        entities.ShouldNotBeEmpty();

        var built = new ContourBuilder().Build(entities, ContourBuildSettings.Default);
        var contours = new ContourClassifier().Classify(built.Contours);

        contours.ShouldNotBeEmpty();
        contours.All(c => c.IsClosed).ShouldBeTrue($"{id}: sve konture moraju biti zatvorene");
        contours.Count(c => c.Kind == ContourKind.Outer).ShouldBeGreaterThanOrEqualTo(1);
    }

    [Theory]
    [MemberData(nameof(AllIds))]
    public void Oblik_Generiranje_JeDeterministicko_IPocinjeUIshodistu(string id)
    {
        var template = Library.Single(t => t.Id == id);
        var values = ShapeParameterSet.FromDefaults(template.Parameters);

        var a = new ContourBuilder().Build(template.Generate(values), ContourBuildSettings.Default).Contours;
        var b = new ContourBuilder().Build(template.Generate(values), ContourBuildSettings.Default).Contours;

        a.Count.ShouldBe(b.Count);
        var minX = a.Min(c => c.Bounds.MinX);
        var minY = a.Min(c => c.Bounds.MinY);
        minX.ShouldBe(0.0, 1e-6);
        minY.ShouldBe(0.0, 1e-6);
    }
}
