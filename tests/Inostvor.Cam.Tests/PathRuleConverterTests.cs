using Inostvor.Cam.Rules;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;
using Shouldly;
using Xunit;

namespace Inostvor.Cam.Tests;

/// <summary>
/// ADR-045 A-8.2a: <see cref="PathRuleConverter"/> je JEDINI autoritet preslikavanja <see cref="PathRuleDef"/> →
/// <see cref="ConditionRuleDef"/> prema ADR-044 §10. Ovi testovi zaključavaju točno to mapiranje.
/// </summary>
public sealed class PathRuleConverterTests
{
    private static ConditionRuleDef Convert(PathRuleDef def) => PathRuleConverter.ToCondition(def);

    [Fact]
    public void SmallCircle_MapiraNaMaxArcDiameter()
    {
        var c = Convert(new PathRuleDef(PathRuleKind.SmallCircle, 20.0, 0.6));
        c.MaxArcDiameter.ShouldBe(20.0);
        c.FeedFactor.ShouldBe(0.6);
        c.Kind.ShouldBeNull();
        c.MinSize.ShouldBeNull();
        c.MaxCornerAngleDeg.ShouldBeNull();
    }

    [Fact]
    public void SharpCorner_WholeMove_MapiraNaMaxCornerAngle()
    {
        var c = Convert(new PathRuleDef(PathRuleKind.SharpCorner, 45.0, 0.6));
        c.MaxCornerAngleDeg.ShouldBe(45.0);
        c.FeedFactor.ShouldBe(0.6);
        c.DistanceBeforeMm.ShouldBe(0.0);
        c.DistanceAfterMm.ShouldBe(0.0);
    }

    [Fact]
    public void SharpCorner_Distance_ZadrzavaDistance()
    {
        var c = Convert(new PathRuleDef(PathRuleKind.SharpCorner, 45.0, 0.6) { DistanceBeforeMm = 10.0, DistanceAfterMm = 8.0 });
        c.MaxCornerAngleDeg.ShouldBe(45.0);
        c.DistanceBeforeMm.ShouldBe(10.0);
        c.DistanceAfterMm.ShouldBe(8.0);
    }

    [Fact]
    public void SmallHole_MapiraNaKindHole_IMinSize()
    {
        var c = Convert(new PathRuleDef(PathRuleKind.SmallHole, 20.0, 0.6));
        c.Kind.ShouldBe(ContourKind.Hole);
        c.MinSize.ShouldBe(20.0);       // MinSize (NE MaxSize) — min-semantika A-7.2a
        c.MaxSize.ShouldBeNull();
        c.FeedFactor.ShouldBe(0.6);
    }

    [Fact]
    public void Scope_DodajeKindUvjet()
    {
        var c = Convert(new PathRuleDef(PathRuleKind.SmallCircle, 20.0, 0.6) { AppliesTo = RuleScope.Hole });
        c.MaxArcDiameter.ShouldBe(20.0);
        c.Kind.ShouldBe(ContourKind.Hole);   // scope → Kind uvjet
    }

    [Theory]
    [InlineData(RuleScope.All)]
    [InlineData(RuleScope.Hole)]
    public void SmallHole_SKompatibilnimScopeom_OstajeKindHole(RuleScope scope)
    {
        var c = Convert(new PathRuleDef(PathRuleKind.SmallHole, 20.0, 0.6) { AppliesTo = scope });
        c.Kind.ShouldBe(ContourKind.Hole);
        c.MinSize.ShouldBe(20.0);
    }

    [Fact]
    public void SmallHole_ScopeOuter_JeKontradikcija_NikadNeOkida()
    {
        // Stari model: SmallHole zahtijeva Hole, scope zahtijeva Outer → nikad ne okida.
        // Konverter to reproducira nemogućim uvjetom (MinSize ≤ -1 nikad ne vrijedi).
        var c = Convert(new PathRuleDef(PathRuleKind.SmallHole, 20.0, 0.6) { AppliesTo = RuleScope.Outer });
        c.MinSize.ShouldBe(-1.0);
    }
}
