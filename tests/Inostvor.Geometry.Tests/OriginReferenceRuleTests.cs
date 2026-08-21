using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Validation;
using Inostvor.Geometry.Contours;
using Inostvor.Geometry.Rules;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Geometry.Tests;

/// <summary>
/// ADR-020: upozorenje kad je geometrija odmaknuta od nul-točke (0,0) — origin izvan gabarita.
/// </summary>
public sealed class OriginReferenceRuleTests
{
    private static List<ValidationIssue> Run(double x, double y)
    {
        static LineSeg L(double x1, double y1, double x2, double y2) => new(new Point2(x1, y1), new Point2(x2, y2));
        var entities = new[]
        {
            new ImportedEntity(
                [L(x, y, x + 100, y), L(x + 100, y, x + 100, y + 100), L(x + 100, y + 100, x, y + 100), L(x, y + 100, x, y)],
                "0", "TEST", null),
        };
        var contours = new ContourClassifier().Classify(
            new ContourBuilder().Build(entities, ContourBuildSettings.Default).Contours);
        var context = new ValidationContext(contours, [], ContourBuildSettings.Default);
        return new OriginReferenceRule().Evaluate(context).ToList();
    }

    [Fact]
    public void DioNaIshodistu_BezUpozorenja()
        => Run(0.0, 0.0).ShouldBeEmpty();

    [Fact]
    public void DioObuhvacaIshodiste_BezUpozorenja()
        => Run(-50.0, -50.0).ShouldBeEmpty(); // bbox (-50..50) obuhvaća (0,0)

    [Fact]
    public void DioOdmaknutOdIshodista_Upozorenje()
    {
        var issues = Run(500.0, 500.0); // bbox (500..600) — origin daleko izvan
        var issue = issues.ShouldHaveSingleItem();
        issue.Code.ShouldBe("PART_OFFSET_FROM_ORIGIN");
        issue.Severity.ShouldBe(ValidationSeverity.Warning);
    }
}
