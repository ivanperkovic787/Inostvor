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

    public override IReadOnlyList<ShapeParameter> Parameters { get; } =
    [
        new("circle", "Promjer kruga", "mm", 20.0, 2.0, 500.0),
        new("square", "Stranica kvadrata", "mm", 20.0, 2.0, 500.0),
        new("slotLen", "Duljina proreza", "mm", 40.0, 2.0, 1000.0),
        new("slotWid", "Širina proreza", "mm", 4.0, 0.5, 200.0),
        new("gap", "Razmak", "mm", 15.0, 2.0, 500.0),
    ];

    public override IReadOnlyList<ImportedEntity> Generate(IReadOnlyDictionary<string, double> values)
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
