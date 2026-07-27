using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Import;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Geometry.Shapes;

/// <summary>Prsten / podloška: vanjski krug + (opcionalno) unutarnji krug kao rupa.</summary>
internal sealed class RingTemplate : ShapeTemplateBase
{
    public override string Id => "inostvor.shape.ring";

    public override string DisplayName => "Prsten / podloška";

    public override IReadOnlyList<ShapeParameter> Parameters { get; } =
    [
        new("outer", "Vanjski promjer", "mm", 80.0, 1.0, 5000.0),
        new("inner", "Unutarnji promjer", "mm", 40.0, 0.0, 5000.0),
    ];

    public override IReadOnlyList<string> Validate(IReadOnlyDictionary<string, double> values)
    {
        var inner = Val(values, "inner");
        return Positive(inner) && inner >= Val(values, "outer")
            ? ["Unutarnji promjer mora biti manji od vanjskog."]
            : [];
    }

    public override IReadOnlyList<ImportedEntity> Generate(IReadOnlyDictionary<string, double> values)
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
