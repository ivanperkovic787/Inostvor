using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Import;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Geometry.Shapes;

/// <summary>Prsten / podloška: vanjski krug + (opcionalno) unutarnji krug kao rupa.</summary>
internal sealed class RingTemplate : ShapeTemplateBase
{
    public override string Id => "inostvor.shape.ring";

    public override string DisplayName => "Prsten / podloška";

    public override ShapeCategory Category => ShapeCategory.Mechanical;

    public override IReadOnlyList<ShapeParameterDefinition> Parameters { get; } =
    [
        new() { Key = "outer", DisplayName = "Vanjski promjer", Unit = "mm", Default = 80.0, Min = 1.0, Max = 5000.0, Group = "Geometrija" },
        new() { Key = "inner", DisplayName = "Unutarnji promjer", Unit = "mm", Default = 40.0, Min = 0.0, Max = 5000.0, Group = "Geometrija" },
    ];

    public override IReadOnlyList<string> Validate(ShapeParameterSet values)
    {
        var inner = Val(values, "inner");
        return Positive(inner) && inner >= Val(values, "outer")
            ? ["Unutarnji promjer mora biti manji od vanjskog."]
            : [];
    }

    public override IReadOnlyList<ImportedEntity> Generate(ShapeParameterSet values)
    {
        var outer = Val(values, "outer");
        var inner = Val(values, "inner");
        var center = new Point2(outer / 2.0, outer / 2.0);

        var entities = new List<ImportedEntity> { Circle(center, outer) };
        if (Positive(inner) && inner < outer)
        {
            entities.Add(Circle(center, inner));
        }

        return entities;
    }
}
