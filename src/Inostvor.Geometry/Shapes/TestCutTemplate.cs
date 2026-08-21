using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Import;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Geometry.Shapes;

/// <summary>
/// Kalibracijski uzorak za puštanje stroja: krug, kvadrat i uski prorez poznatih
/// dimenzija u nizu. Operater izreže, izmjeri stvarno vs. nominalno i baždari
/// kerf/feed. Svaka dimenzija je parametar.
/// </summary>
internal sealed class TestCutTemplate : ShapeTemplateBase
{
    public override string Id => "inostvor.shape.testcut";

    public override string DisplayName => "Test cut (kalibracija)";

    public override ShapeCategory Category => ShapeCategory.Utilities;

    public override IReadOnlyList<ShapeParameterDefinition> Parameters { get; } =
    [
        new() { Key = "circle", DisplayName = "Promjer kruga", Unit = "mm", Default = 20.0, Min = 2.0, Max = 500.0 },
        new() { Key = "square", DisplayName = "Stranica kvadrata", Unit = "mm", Default = 20.0, Min = 2.0, Max = 500.0 },
        new() { Key = "slotLen", DisplayName = "Duljina proreza", Unit = "mm", Default = 40.0, Min = 2.0, Max = 1000.0 },
        new() { Key = "slotWid", DisplayName = "Širina proreza", Unit = "mm", Default = 4.0, Min = 0.5, Max = 200.0 },
        new() { Key = "gap", DisplayName = "Razmak", Unit = "mm", Default = 15.0, Min = 2.0, Max = 500.0 },
    ];

    public override IReadOnlyList<ImportedEntity> Generate(ShapeParameterSet values)
    {
        var d = Val(values, "circle");
        var sq = Val(values, "square");
        var sl = Val(values, "slotLen");
        var sw = Val(values, "slotWid");
        var gap = Val(values, "gap");

        var x = 0.0;
        var entities = new List<ImportedEntity>();

        entities.Add(Circle(new Point2(x + (d / 2.0), d / 2.0), d));
        x += d + gap;

        entities.Add(Rect(x, 0.0, sq, sq));
        x += sq + gap;

        entities.Add(Rect(x, 0.0, sl, sw));

        return entities;
    }
}
