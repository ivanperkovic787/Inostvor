using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Import;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Geometry.Shapes;

/// <summary>
/// Pločica s 4 rupe (zaobljeni kutovi): pravokutna ploča s radijusom kuta i četiri rupe
/// na centriranom bolt-rasteru (razmak X × Y). Defaulti reproduciraju čest dio
/// 130×130 / R20 / ⌀13 / raster 90×90.
/// </summary>
internal sealed class PlateWith4HolesTemplate : ShapeTemplateBase
{
    public override string Id => "inostvor.shape.plate4holes";

    public override string DisplayName => "Pločica s 4 rupe";

    public override IReadOnlyList<ShapeParameter> Parameters { get; } =
    [
        new("width", "Širina", "mm", 130.0, 10.0, 5000.0),
        new("height", "Visina", "mm", 130.0, 10.0, 5000.0),
        new("corner", "Radijus kuta", "mm", 20.0, 0.0, 2500.0),
        new("hole", "Promjer rupe", "mm", 13.0, 0.5, 500.0),
        new("spacingX", "Razmak rupa X", "mm", 90.0, 1.0, 5000.0),
        new("spacingY", "Razmak rupa Y", "mm", 90.0, 1.0, 5000.0),
    ];

    public override IReadOnlyList<string> Validate(IReadOnlyDictionary<string, double> values)
    {
        var errors = new List<string>();
        var d = Val(values, "hole");
        if (Val(values, "spacingX") + d >= Val(values, "width"))
        {
            errors.Add("Rupe ne stanu unutar širine (razmak + promjer preveliki).");
        }

        if (Val(values, "spacingY") + d >= Val(values, "height"))
        {
            errors.Add("Rupe ne stanu unutar visine (razmak + promjer preveliki).");
        }

        return errors;
    }

    public override IReadOnlyList<ImportedEntity> Generate(IReadOnlyDictionary<string, double> values)
    {
        var w = Val(values, "width");
        var h = Val(values, "height");
        var r = Val(values, "corner");
        var d = Val(values, "hole");
        var sx = Val(values, "spacingX") / 2.0;
        var sy = Val(values, "spacingY") / 2.0;
        var cx = w / 2.0;
        var cy = h / 2.0;

        return
        [
            RoundedRect(0.0, 0.0, w, h, r),
            Circle(new Point2(cx - sx, cy - sy), d),
            Circle(new Point2(cx + sx, cy - sy), d),
            Circle(new Point2(cx - sx, cy + sy), d),
            Circle(new Point2(cx + sx, cy + sy), d),
        ];
    }
}
