using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// ADR-045 A-8.3.9: validator hvata kombinacije Vrste i Oblika koje su DOKAZIVO nemoguće, pa bi pravilo bilo
/// tiho mrtvo. Izvor istine je <c>ContourClass.DetectShape</c>:
///
/// <code>
/// otvorena kontura  → Open
/// zatvorena kontura → Circular ili Polygonal
/// </code>
///
/// Iz toga slijedi: zatvorena vrsta (Outer/Hole) NIKAD nema oblik Open, a otvorena putanja NIKAD nema
/// Circular/Polygonal. Nađeno u praksi — pravilo „vanjska kontura + otvoreni oblik" u legendi je pokazivalo
/// „ne pogađa nijednu konturu", a validator ga je propuštao kao valjano.
///
/// GRANICA: uska kombinacija (npr. kut + veličina) NIJE nemoguća i NE SMIJE se blokirati — za nju je odgovor
/// broj pogodaka (A-8.3.8), ne validacija.
/// </summary>
public sealed class ConditionRuleContradictionTests
{
    private static ValidationResult Validate(ContourKind? kind, ContourShape? shape)
        => ConditionRuleDefValidator.Validate(new ConditionRuleDef { Kind = kind, Shape = shape, FeedFactor = 0.6 });

    // ---- Nemoguće: zatvorena vrsta + otvoreni oblik ----

    [Theory]
    [InlineData(ContourKind.Outer)]
    [InlineData(ContourKind.Hole)]
    public void ZatvorenaVrsta_SOtvorenimOblikom_Nevaljano(ContourKind kind)
    {
        var result = Validate(kind, ContourShape.Open);

        result.IsValid.ShouldBeFalse();
        result.FirstMessage.ShouldBe("Zatvorena kontura ne može imati otvoreni oblik.");
    }

    // ---- Nemoguće: otvorena putanja + zatvoreni oblik ----

    [Theory]
    [InlineData(ContourShape.Circular)]
    [InlineData(ContourShape.Polygonal)]
    public void OtvorenaPutanja_SZatvorenimOblikom_Nevaljano(ContourShape shape)
    {
        var result = Validate(ContourKind.Open, shape);

        result.IsValid.ShouldBeFalse();
        result.FirstMessage.ShouldBe("Otvorena putanja uvijek ima otvoreni oblik.");
    }

    // ---- Sve ostvarive kombinacije ostaju valjane ----

    [Theory]
    [InlineData(ContourKind.Outer, ContourShape.Circular)]
    [InlineData(ContourKind.Outer, ContourShape.Polygonal)]
    [InlineData(ContourKind.Hole, ContourShape.Circular)]
    [InlineData(ContourKind.Hole, ContourShape.Polygonal)]
    [InlineData(ContourKind.Open, ContourShape.Open)]
    public void OstvariveKombinacije_Valjane(ContourKind kind, ContourShape shape)
        => Validate(kind, shape).IsValid.ShouldBeTrue();

    [Theory]
    [InlineData(null, ContourShape.Open)]
    [InlineData(ContourKind.Outer, null)]
    [InlineData(ContourKind.Open, null)]
    [InlineData(null, null)]
    public void JedanUvjetNepostavljen_NemaKontradikcije(ContourKind? kind, ContourShape? shape)
        => Validate(kind, shape).IsValid.ShouldBeTrue();

    // ---- Granica: usko NIJE nemoguće ----

    /// <summary>Kut + veličina u istom pravilu je AND, dakle usko — ali ostvarivo. Validator ga NE SMIJE blokirati.</summary>
    [Fact]
    public void KutIVelicina_UIstomPravilu_OstajeValjano()
        => ConditionRuleDefValidator.Validate(new ConditionRuleDef
        {
            Kind = ContourKind.Hole,
            MinSize = 10,
            MaxCornerAngleDeg = 30,
            FeedFactor = 0.6,
        }).IsValid.ShouldBeTrue();

    /// <summary>Stvarni slučaj iz grunfa: pravilo koje je legenda prijavila kao „ne pogađa nijednu konturu".</summary>
    [Fact]
    public void StvarniSlucaj_VanjskaKonturaOtvoreniOblik_Nevaljano()
        => ConditionRuleDefValidator.Validate(new ConditionRuleDef
        {
            Kind = ContourKind.Outer,
            Shape = ContourShape.Open,
            MinSize = 9,
            MaxCornerAngleDeg = 30,
            DistanceBeforeMm = 10,
            DistanceAfterMm = 5,
            FeedFactor = 0.6,
        }).IsValid.ShouldBeFalse();
}
