using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Import;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Geometry.Shapes;

/// <summary>Krug zadan promjerom (ADR-017, kategorija Standard).</summary>
internal sealed class CircleTemplate : ShapeTemplateBase
{
    public override string Id => "std.circle";

    public override string DisplayName => "Krug";

    public override ShapeCategory Category => ShapeCategory.Standard;

    public override IReadOnlyList<ShapeParameterDefinition> Parameters { get; } =
    [
        new() { Key = "diameter", DisplayName = "Promjer", Unit = "mm", Default = 100.0, Min = 1.0, Max = 5000.0 },
    ];

    public override IReadOnlyList<ImportedEntity> Generate(ShapeParameterSet values)
    {
        var d = Val(values, "diameter");
        return [Circle(new Point2(d / 2.0, d / 2.0), d)];
    }
}

/// <summary>Pravokutnik (opcionalno zaobljeni kutovi) zadan širinom, visinom i radijusom kuta.</summary>
internal sealed class RectangleTemplate : ShapeTemplateBase
{
    public override string Id => "std.rectangle";

    public override string DisplayName => "Pravokutnik";

    public override ShapeCategory Category => ShapeCategory.Standard;

    public override IReadOnlyList<ShapeParameterDefinition> Parameters { get; } =
    [
        new() { Key = "width", DisplayName = "Širina", Unit = "mm", Default = 100.0, Min = 1.0, Max = 5000.0 },
        new() { Key = "height", DisplayName = "Visina", Unit = "mm", Default = 60.0, Min = 1.0, Max = 5000.0 },
        new() { Key = "corner", DisplayName = "Radijus kuta", Unit = "mm", Default = 0.0, Min = 0.0, Max = 2500.0 },
    ];

    public override IReadOnlyList<ImportedEntity> Generate(ShapeParameterSet values)
        => [RoundedRect(0.0, 0.0, Val(values, "width"), Val(values, "height"), Val(values, "corner"))];
}

/// <summary>Prorez / slot: „stadion" (pravokutnik s polukružnim krajevima). Radijus = širina/2.</summary>
internal sealed class SlotTemplate : ShapeTemplateBase
{
    public override string Id => "std.slot";

    public override string DisplayName => "Prorez (slot)";

    public override ShapeCategory Category => ShapeCategory.Standard;

    public override IReadOnlyList<ShapeParameterDefinition> Parameters { get; } =
    [
        new() { Key = "length", DisplayName = "Duljina", Unit = "mm", Default = 80.0, Min = 2.0, Max = 5000.0 },
        new() { Key = "width", DisplayName = "Širina", Unit = "mm", Default = 20.0, Min = 1.0, Max = 2000.0 },
    ];

    public override IReadOnlyList<string> Validate(ShapeParameterSet values)
        => Val(values, "length") <= Val(values, "width")
            ? ["Duljina mora biti veća od širine."]
            : [];

    public override IReadOnlyList<ImportedEntity> Generate(ShapeParameterSet values)
    {
        var len = Val(values, "length");
        var wid = Val(values, "width");
        return [RoundedRect(0.0, 0.0, len, wid, wid / 2.0)]; // r = wid/2 → puni stadion
    }
}

/// <summary>Pravilni šesterokut zadan otvorom ključa (across-flats, S). Ravne stranice gore i dolje.</summary>
internal sealed class HexagonTemplate : ShapeTemplateBase
{
    public override string Id => "std.hexagon";

    public override string DisplayName => "Šesterokut";

    public override ShapeCategory Category => ShapeCategory.Standard;

    public override IReadOnlyList<ShapeParameterDefinition> Parameters { get; } =
    [
        new() { Key = "acrossFlats", DisplayName = "Otvor ključa (S)", Unit = "mm", Default = 50.0, Min = 2.0, Max = 5000.0 },
    ];

    public override IReadOnlyList<ImportedEntity> Generate(ShapeParameterSet values)
    {
        var af = Val(values, "acrossFlats");
        var r = af / Math.Sqrt(3.0); // opisani polumjer: across-flats = R·√3
        var center = new Point2(r, r);

        var vertices = new Point2[6];
        for (var i = 0; i < 6; i++)
        {
            var angle = i * Math.PI / 3.0; // 0°,60°,… → ravne stranice gore/dolje
            vertices[i] = new Point2(center.X + (r * Math.Cos(angle)), center.Y + (r * Math.Sin(angle)));
        }

        var segments = new List<ISegment>(6);
        for (var i = 0; i < 6; i++)
        {
            segments.Add(new LineSeg(vertices[i], vertices[(i + 1) % 6]));
        }

        return [new ImportedEntity(segments, "0", "SHAPE/HEX", null)];
    }
}
