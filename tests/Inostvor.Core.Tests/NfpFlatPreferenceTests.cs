using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// Preferencija „izduženi komad leži uz X" (iza zastavice INOSTVOR_NFP_FLAT, zadano isključeno): izduženost je omjer stranica ≥ 3:1,
/// a komparator uspoređuje GORNJU stranicu okvira prije (Y, X). Ovdje se provjeravaju čiste funkcije, bez globalnog stanja.
/// </summary>
public sealed class NfpFlatPreferenceTests
{
    private static (SheetArrangeInput Ulaz, Guid Id) Ulaz(double sirina, double visina)
    {
        var placement = new Placement { Id = Guid.NewGuid(), PartId = Guid.NewGuid(), SheetId = Guid.NewGuid() };
        var kutovi = new double[] { 0.0, 90.0 };
        var okviri = new Dictionary<SheetArrangeOrientationKey, Aabb>
        {
            [new SheetArrangeOrientationKey(placement.Id, 0.0)] = new Aabb(0.0, 0.0, sirina, visina),
            [new SheetArrangeOrientationKey(placement.Id, 90.0)] = new Aabb(0.0, 0.0, visina, sirina),
        };

        var ulaz = new SheetArrangeInput
        {
            UsableSheetBounds = new Aabb(0.0, 0.0, 2000.0, 1000.0),
            SpacingBetweenPartsMm = 5.0,
            AllowedRotationsDegrees = kutovi,
            Placements = [placement],
            OrientedBounds = okviri,
        };
        return (ulaz, placement.Id);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("1", true)]
    [InlineData("0", false)]
    public void Zastavica_ZadanoUkljucena_SamoNulaIskljucuje(string? vrijednost, bool ocekivano)
        => NfpSheetArrangeStrategy.ParseFlat(vrijednost).ShouldBe(ocekivano);

    [Fact]
    public void Prag_JeJedanIPolNaJedan() => NfpSheetArrangeStrategy.ElongatedRatio.ShouldBe(1.5);

    [Fact]
    public void JeIzduzen_JedanIPolNaJedan_Da()
    {
        var (ulaz, id) = Ulaz(100.0, 150.0);
        NfpSheetArrangeStrategy.JeIzduzen(ulaz, id).ShouldBeTrue();
    }

    [Fact]
    public void JeIzduzen_ManjeOdJedanIPolNaJedan_Ne()
    {
        var (ulaz, id) = Ulaz(100.0, 149.0);
        NfpSheetArrangeStrategy.JeIzduzen(ulaz, id).ShouldBeFalse();
    }

    [Fact]
    public void ManjiRavno_NizaGornjaStranicaPobjedjujeIPrijeNizegY()
    {
        var uspravan = new Aabb(0.0, 0.0, 100.0, 400.0);   // Y = 0, vrh = 400
        var lezeci = new Aabb(0.0, 0.0, 400.0, 100.0);     // Y = 50, vrh = 150

        NfpSheetArrangeStrategy.ManjiRavno(new Point2(0.0, 50.0), lezeci, new Point2(0.0, 0.0), uspravan).ShouldBeTrue();
        NfpSheetArrangeStrategy.ManjiRavno(new Point2(0.0, 0.0), uspravan, new Point2(0.0, 50.0), lezeci).ShouldBeFalse();
    }

    [Fact]
    public void ManjiRavno_JednakaGornjaStranica_OdlucujeNiziY()
    {
        var a = new Aabb(0.0, 0.0, 100.0, 400.0);   // Y = 0 → vrh 400
        var b = new Aabb(0.0, 0.0, 100.0, 300.0);   // Y = 100 → vrh 400

        NfpSheetArrangeStrategy.ManjiRavno(new Point2(0.0, 0.0), a, new Point2(0.0, 100.0), b).ShouldBeTrue();
        NfpSheetArrangeStrategy.ManjiRavno(new Point2(0.0, 100.0), b, new Point2(0.0, 0.0), a).ShouldBeFalse();
    }

    [Fact]
    public void ManjiRavno_PotpunoIzjednaceno_NijeStrogoManji()
    {
        var a = new Aabb(0.0, 0.0, 100.0, 400.0);

        NfpSheetArrangeStrategy.ManjiRavno(new Point2(5.0, 0.0), a, new Point2(5.0, 0.0), a).ShouldBeFalse();
    }
}
