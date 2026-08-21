using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Import;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Geometry.Shapes;

/// <summary>
/// Pločica s 4 rupe (zaobljeni kutovi): pravokutna ploča s radijusom kuta i četiri rupe
/// pozicionirane ODMAKOM OD RUBA (centar rupe je „edgeX" od lijevog/desnog i „edgeY" od
/// gornjeg/donjeg ruba). Tako rupe ostaju vezane uz rub bez obzira na dimenzije ploče.
/// Defaulti: 130×130 / R20 / ⌀13 / odmak 20.
/// </summary>
internal sealed class PlateWith4HolesTemplate : ShapeTemplateBase
{
    public override string Id => "inostvor.shape.plate4holes";

    public override string DisplayName => "Pločica s 4 rupe";

    public override ShapeCategory Category => ShapeCategory.Mechanical;

    public override IReadOnlyList<ShapeParameterDefinition> Parameters { get; } =
    [
        new() { Key = "width", DisplayName = "Širina", Unit = "mm", Default = 130.0, Min = 10.0, Max = 5000.0, Group = "Geometrija" },
        new() { Key = "height", DisplayName = "Visina", Unit = "mm", Default = 130.0, Min = 10.0, Max = 5000.0, Group = "Geometrija" },
        new() { Key = "corner", DisplayName = "Radijus kuta", Unit = "mm", Default = 20.0, Min = 0.0, Max = 2500.0, Group = "Geometrija" },
        new() { Key = "hole", DisplayName = "Promjer rupe", Unit = "mm", Default = 13.0, Min = 0.5, Max = 500.0, Group = "Rupe" },
        new() { Key = "edgeX", DisplayName = "Odmak rupe od ruba (X)", Unit = "mm", Default = 20.0, Min = 0.5, Max = 2500.0, Group = "Rupe" },
        new() { Key = "edgeY", DisplayName = "Odmak rupe od ruba (Y)", Unit = "mm", Default = 20.0, Min = 0.5, Max = 2500.0, Group = "Rupe" },
    ];

    public override IReadOnlyList<string> Validate(ShapeParameterSet values)
    {
        var errors = new List<string>();
        var w = Val(values, "width");
        var h = Val(values, "height");
        var c = Val(values, "corner");
        var d = Val(values, "hole");
        var ex = Val(values, "edgeX");
        var ey = Val(values, "edgeY");
        var rHole = d / 2.0;

        if (ex < rHole)
        {
            errors.Add("Rupa prelazi lijevi/desni rub (odmak manji od polumjera rupe).");
        }

        if (ey < rHole)
        {
            errors.Add("Rupa prelazi gornji/donji rub (odmak manji od polumjera rupe).");
        }

        if ((2.0 * ex) + d > w)
        {
            errors.Add("Rupe se preklapaju po širini (odmak prevelik za ovu širinu).");
        }

        if ((2.0 * ey) + d > h)
        {
            errors.Add("Rupe se preklapaju po visini (odmak prevelik za ovu visinu).");
        }

        // Zaobljeni kut: ako je rupa u zoni kuta (ex<c i ey<c), mora u cijelosti stati unutar luka
        // kuta (centar luka je u (c, c) polumjera c). Inače rupa prelazi odrezani zaobljeni kut.
        if (c > 0.0 && ex < c && ey < c)
        {
            var toCorner = Math.Sqrt(((c - ex) * (c - ex)) + ((c - ey) * (c - ey)));
            if (toCorner + rHole > c)
            {
                errors.Add("Rupa prelazi zaobljeni kut (premali odmak za ovaj radijus kuta).");
            }
        }

        return errors;
    }

    public override IReadOnlyList<ImportedEntity> Generate(ShapeParameterSet values)
    {
        var w = Val(values, "width");
        var h = Val(values, "height");
        var r = Val(values, "corner");
        var d = Val(values, "hole");
        var ex = Val(values, "edgeX");
        var ey = Val(values, "edgeY");

        return
        [
            RoundedRect(0.0, 0.0, w, h, r),
            Circle(new Point2(ex, ey), d),
            Circle(new Point2(w - ex, ey), d),
            Circle(new Point2(ex, h - ey), d),
            Circle(new Point2(w - ex, h - ey), d),
        ];
    }
}
