using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>Zadani ostatak iz tehnologije ulazi u NOVI lim (lim ga kasnije može promijeniti); nezadano ostavlja zadane vrijednosti lima.</summary>
public sealed class SheetNestingDefaultsRemnantTests
{
    private static NestedSheet Blank() => new() { SheetStockId = Guid.NewGuid() };

    private static NestedSheet Apply(TechnologyEntry tech)
        => SheetNestingDefaults.Apply(Blank(), [tech], tech.Material, tech.ThicknessMm, new NestingProfile { Name = "test" });

    private static TechnologyEntry Tech() => new() { Name = "Čelik 5", Material = "Čelik", ThicknessMm = 5.0 };

    [Fact]
    public void BezZadanogOstatka_LimOstajeBezOstatka()
    {
        var sheet = Apply(Tech());

        sheet.RemnantMode.ShouldBe(RemnantMode.None);
        sheet.RemnantOffsetMm.ShouldBe(Blank().RemnantOffsetMm);
        sheet.RemnantCutInGCode.ShouldBe(Blank().RemnantCutInGCode);
    }

    [Fact]
    public void ZadaniOstatak_PrenosiSeNaNoviLim()
    {
        var sheet = Apply(Tech() with
        {
            DefaultRemnantMode = RemnantMode.LShape,
            RemnantOffsetMm = 15.0,
            RemnantMinWidthMm = 150.0,
            RemnantMinStripXMm = 120.0,
            RemnantMinStripYMm = 130.0,
            RemnantCornerRadiusMm = 8.0,
            RemnantCutInGCode = false,
        });

        sheet.RemnantMode.ShouldBe(RemnantMode.LShape);
        sheet.RemnantOffsetMm.ShouldBe(15.0);
        sheet.RemnantMinWidthMm.ShouldBe(150.0);
        sheet.RemnantMinStripXMm.ShouldBe(120.0);
        sheet.RemnantMinStripYMm.ShouldBe(130.0);
        sheet.RemnantCornerRadiusMm.ShouldBe(8.0);
        sheet.RemnantCutInGCode.ShouldBeFalse();
    }

    [Fact]
    public void SlobodnaLinija_SeNeZadajeUTehnologiji()
    {
        Apply(Tech() with { DefaultRemnantMode = RemnantMode.Manual }).RemnantMode.ShouldBe(RemnantMode.None);
        TechnologyEntryValidator.Validate(Tech() with { DefaultRemnantMode = RemnantMode.Manual }).IsValid.ShouldBeFalse();
    }

    [Fact]
    public void NegativanRazmakOstatka_BlokiraSpremanje()
    {
        TechnologyEntryValidator.Validate(Tech() with { RemnantOffsetMm = -1.0 }).IsValid.ShouldBeFalse();
    }
}
