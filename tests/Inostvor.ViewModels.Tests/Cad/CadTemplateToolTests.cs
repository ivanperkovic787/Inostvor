using Inostvor.Cad;
using Inostvor.Core.Model.Import;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests.Cad;

/// <summary>TEMPLATE: pretvorba oblika iz kataloga u CAD objekte i postavljanje klikom.</summary>
public sealed class CadTemplateToolTests
{
    private static IReadOnlyList<ImportedEntity> Shape() =>
    [
        new ImportedEntity([new LineSeg(new Point2(0, 0), new Point2(10, 0))], "0", "SHAPE/LINE", null),
        new ImportedEntity([new ArcSeg(new Point2(5, 5), 2.0, 0.0, Math.Tau)], "0", "SHAPE/CIRCLE", null),
        new ImportedEntity([new ArcSeg(new Point2(0, 0), 4.0, 0.0, Math.PI / 2.0)], "0", "SHAPE/ARC", null),
        new ImportedEntity([new ArcSeg(new Point2(0, 0), 4.0, Math.PI / 2.0, -Math.PI / 2.0)], "0", "SHAPE/ARCCW", null),
    ];

    [Fact]
    public void Convert_maps_lines_circles_and_arcs_including_clockwise()
    {
        var cad = CadTemplateConvert.ToCad(Shape(), "REZ");

        cad.Count.ShouldBe(4);
        cad.ShouldAllBe(e => e.Layer == "REZ");
        cad[0].ShouldBeOfType<CadLine>();
        cad[1].ShouldBeOfType<CadCircle>();
        var arc = cad[2].ShouldBeOfType<CadArc>();
        arc.StartAngle.ShouldBe(0.0, 1e-9);
        arc.EndAngle.ShouldBe(90.0, 1e-9);

        // CW luk od 90° za -90° postaje CCW luk od 0° do 90°.
        var cw = cad[3].ShouldBeOfType<CadArc>();
        cw.StartAngle.ShouldBe(0.0, 1e-9);
        cw.EndAngle.ShouldBe(90.0, 1e-9);
    }

    [Fact]
    public void Tool_places_a_copy_of_the_shape_at_the_clicked_point_in_one_step()
    {
        var doc = new CadDocument();
        var env = new CadToolEnv(doc, "0", () => []);
        var tool = new CadTemplateTool(CadTemplateConvert.ToCad(Shape(), "0"), "Test");

        var outcome = tool.Point(env, new Point2(100, 50));

        outcome.End.ShouldBeTrue();
        var edit = outcome.Edit.ShouldNotBeNull();
        edit.Add.Count.ShouldBe(4);
        var line = edit.Add[0].ShouldBeOfType<CadLine>();
        line.Start.X.ShouldBe(100.0, 1e-9);
        line.Start.Y.ShouldBe(50.0, 1e-9);
        line.End.X.ShouldBe(110.0, 1e-9);
        tool.Preview(env, new Point2(0, 0)).Count.ShouldBe(4);
    }
}
