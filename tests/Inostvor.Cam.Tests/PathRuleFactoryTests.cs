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
    // A-8.2b.3: Resolve je LEGACY ORACLE — uzima eksplicitnu listu PathRuleDef (storage je sada ConditionRuleDef).
    [Fact]
    public void Resolve_Prazan_DajePrazno()
        => PathRuleFactory.Resolve([]).ShouldBeEmpty();

    [Fact]
    public void Resolve_MapiraVrsteUDeklariranomRedoslijedu()
    {
        var rules = PathRuleFactory.Resolve(
        [
            new PathRuleDef(PathRuleKind.SharpCorner, 90, 0.8),
            new PathRuleDef(PathRuleKind.SmallCircle, 30, 0.5),
        ]);

        rules.Count.ShouldBe(2);
        rules[0].Rule.ShouldBeOfType<SharpCornerRule>(); // redoslijed očuvan
        rules[1].Rule.ShouldBeOfType<SmallCircleRule>();
    }

    [Fact]
    public void Resolve_SharpCorner_BezDistance_JeWholeMove_SDistanceJeDistanceVarijanta()
    {
        // A-7.1: distance parametri biraju izvedbu; A-1 whole-move ostaje default (behavior-preserving).
        PathRuleFactory.Resolve([new PathRuleDef(PathRuleKind.SharpCorner, 90, 0.6)])[0].Rule.ShouldBeOfType<SharpCornerRule>();

        PathRuleFactory.Resolve([new PathRuleDef(PathRuleKind.SharpCorner, 90, 0.6) { DistanceBeforeMm = 10, DistanceAfterMm = 10 }])[0]
            .Rule.ShouldBeOfType<SharpCornerDistanceRule>();
    }

    [Fact]
    public void Resolve_TagNosiIdentitetDefa_IliNazivRuleseta()
    {
        var tag = PathRuleFactory.Resolve([new PathRuleDef(PathRuleKind.SmallCircle, 30, 0.6)], "Fini rezovi")[0].Tag;

        tag.Kind.ShouldBe(PathRuleKind.SmallCircle);
        tag.Threshold.ShouldBe(30);
        tag.FeedFactor.ShouldBe(0.6, 1e-9);
        tag.RuleSetName.ShouldBe("Fini rezovi");
    }
}
