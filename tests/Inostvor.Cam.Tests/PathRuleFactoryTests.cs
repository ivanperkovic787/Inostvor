using Inostvor.Cam.Rules;
using Inostvor.Core.Model.Toolpath;
using Shouldly;
using Xunit;

namespace Inostvor.Cam.Tests;

/// <summary>
/// ADR-040 A-3: <see cref="PathRuleFactory"/> mapira deklarativne <see cref="PathRuleDef"/> (Core) u izvršne
/// <see cref="IPathRule"/> (interne CAM), u DEKLARIRANOM redoslijedu. Nepoznata/prazna → prazno.
/// </summary>
public sealed class PathRuleFactoryTests
{
    [Fact]
    public void Resolve_Prazan_DajePrazno()
        => PathRuleFactory.Resolve(PathRuleSet.Empty).ShouldBeEmpty();

    [Fact]
    public void Resolve_MapiraVrsteUDeklariranomRedoslijedu()
    {
        var set = new PathRuleSet
        {
            Rules =
            [
                new PathRuleDef(PathRuleKind.SharpCorner, 90, 0.8),
                new PathRuleDef(PathRuleKind.SmallCircle, 30, 0.5),
            ],
        };

        var rules = PathRuleFactory.Resolve(set);

        rules.Count.ShouldBe(2);
        rules[0].Rule.ShouldBeOfType<SharpCornerRule>(); // redoslijed očuvan
        rules[1].Rule.ShouldBeOfType<SmallCircleRule>();
    }

    [Fact]
    public void Resolve_SharpCorner_BezDistance_JeWholeMove_SDistanceJeDistanceVarijanta()
    {
        // A-7.1: distance parametri biraju izvedbu; A-1 whole-move ostaje default (behavior-preserving).
        var whole = new PathRuleSet { Rules = [new PathRuleDef(PathRuleKind.SharpCorner, 90, 0.6)] };
        PathRuleFactory.Resolve(whole)[0].Rule.ShouldBeOfType<SharpCornerRule>();

        var dist = new PathRuleSet
        {
            Rules = [new PathRuleDef(PathRuleKind.SharpCorner, 90, 0.6) { DistanceBeforeMm = 10, DistanceAfterMm = 10 }],
        };
        PathRuleFactory.Resolve(dist)[0].Rule.ShouldBeOfType<SharpCornerDistanceRule>();
    }

    [Fact]
    public void Resolve_TagNosiIdentitetDefa_IliNazivRuleseta()
    {
        var set = new PathRuleSet
        {
            Name = "Fini rezovi",
            Rules = [new PathRuleDef(PathRuleKind.SmallCircle, 30, 0.6)],
        };

        var tag = PathRuleFactory.Resolve(set)[0].Tag;

        tag.Kind.ShouldBe(PathRuleKind.SmallCircle);
        tag.Threshold.ShouldBe(30);
        tag.FeedFactor.ShouldBe(0.6, 1e-9);
        tag.RuleSetName.ShouldBe("Fini rezovi");
    }
}
