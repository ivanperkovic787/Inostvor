using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// ADR-045 A-8.3.1: <see cref="ConditionRuleDefValidator"/> — JEDINA (Core) validacija uređivanja pravila.
/// Zaključava semantiku dogovorenu za editor: FeedFactor ∈ (0,1]; Distance ≥ 0 i samo uz kut; WHEN pragovi ≥ 0
/// (NeverMatch = -1 → invalid); Min ≤ Max; pravilo BEZ WHEN uvjeta je VALJANO (globalni feed). Ne dira evaluator.
/// </summary>
public sealed class ConditionRuleDefValidatorTests
{
    private static bool Valid(ConditionRuleDef rule) => ConditionRuleDefValidator.Validate(rule).IsValid;

    // ---- Valjani ekvivalenti legacy pravila (semantika A-8.2a) ----

    [Fact]
    public void SmallHole_Valjan()
        => Valid(new ConditionRuleDef { Kind = ContourKind.Hole, MinSize = 20, FeedFactor = 0.6 }).ShouldBeTrue();

    [Fact]
    public void SmallCircle_Valjan()
        => Valid(new ConditionRuleDef { MaxArcDiameter = 20, FeedFactor = 0.6 }).ShouldBeTrue();

    [Fact]
    public void SharpCorner_Valjan()
        => Valid(new ConditionRuleDef { MaxCornerAngleDeg = 45, FeedFactor = 0.6 }).ShouldBeTrue();

    [Fact]
    public void SharpCorner_SDistancom_Valjan()
        => Valid(new ConditionRuleDef { MaxCornerAngleDeg = 45, FeedFactor = 0.6, DistanceBeforeMm = 10, DistanceAfterMm = 8 }).ShouldBeTrue();

    [Fact]
    public void ScopeKind_Valjan()
        => Valid(new ConditionRuleDef { Kind = ContourKind.Hole, MaxArcDiameter = 20, FeedFactor = 0.6 }).ShouldBeTrue();

    [Fact]
    public void KombinacijaWhenUvjeta_Valjana()
        => Valid(new ConditionRuleDef { Kind = ContourKind.Outer, Shape = ContourShape.Circular, MinSize = 10, MaxSize = 50, FeedFactor = 0.5 }).ShouldBeTrue();

    [Fact]
    public void BezWhenUvjeta_SamoThen_Valjan()  // globalni feed — dozvoljeno (UI to označi „Svi potezi")
        => Valid(new ConditionRuleDef { FeedFactor = 0.8 }).ShouldBeTrue();

    [Fact]
    public void MinJednakMax_Valjan()
        => Valid(new ConditionRuleDef { MinSize = 20, MaxSize = 20, FeedFactor = 0.6 }).ShouldBeTrue();

    [Theory]
    [InlineData(1.0)]
    [InlineData(0.5)]
    [InlineData(0.01)]
    public void FeedFactor_UOpseguDo1_Valjan(double feed)
        => Valid(new ConditionRuleDef { MaxArcDiameter = 20, FeedFactor = feed }).ShouldBeTrue();

    // ---- Nevaljani ----

    [Theory]
    [InlineData(0.0)]
    [InlineData(-0.1)]
    [InlineData(1.5)]
    public void FeedFactor_IzvanOpsega_Nevaljan(double feed)
        => Valid(new ConditionRuleDef { MaxArcDiameter = 20, FeedFactor = feed }).ShouldBeFalse();

    [Fact]
    public void NegativnaDistance_Nevaljana()
        => Valid(new ConditionRuleDef { MaxCornerAngleDeg = 45, FeedFactor = 0.6, DistanceBeforeMm = -5 }).ShouldBeFalse();

    [Fact]
    public void DistanceBezKuta_Nevaljana_SJasnomPorukom()
    {
        var result = ConditionRuleDefValidator.Validate(
            new ConditionRuleDef { FeedFactor = 0.6, DistanceBeforeMm = 5 }); // nema MaxCornerAngleDeg

        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(e => e.Contains("uz uvjet kuta", System.StringComparison.Ordinal));
    }

    [Fact]
    public void MinVeciOdMax_Nevaljan()
        => Valid(new ConditionRuleDef { MinSize = 30, MaxSize = 20, FeedFactor = 0.6 }).ShouldBeFalse();

    [Fact]
    public void NeverMatchSentinel_MinSizeNegativan_Nevaljan()  // -1 je migracijski sentinel, ne normalno stanje editora
        => Valid(new ConditionRuleDef { Kind = ContourKind.Hole, MinSize = -1.0, FeedFactor = 0.6 }).ShouldBeFalse();

    [Theory]
    [InlineData(-1.0, null, null, null)]
    [InlineData(null, -1.0, null, null)]
    [InlineData(null, null, -1.0, null)]
    [InlineData(null, null, null, -1.0)]
    public void NegativanWhenPrag_Nevaljan(double? min, double? max, double? arc, double? angle)
        => Valid(new ConditionRuleDef { MinSize = min, MaxSize = max, MaxArcDiameter = arc, MaxCornerAngleDeg = angle, FeedFactor = 0.6 }).ShouldBeFalse();

    [Fact]
    public void ViseGresaka_SveSakupljene()
    {
        var result = ConditionRuleDefValidator.Validate(
            new ConditionRuleDef { FeedFactor = 0.0, MinSize = 30, MaxSize = 20 });

        result.IsValid.ShouldBeFalse();
        result.Errors.Count.ShouldBeGreaterThanOrEqualTo(2); // feed + min>max
        result.FirstMessage.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public void ValidResult_NemaPoruka()
    {
        var result = ConditionRuleDefValidator.Validate(new ConditionRuleDef { MaxArcDiameter = 20, FeedFactor = 0.6 });
        result.IsValid.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
        result.FirstMessage.ShouldBe(string.Empty);
    }
}
