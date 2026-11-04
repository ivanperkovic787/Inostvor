using Inostvor.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Standardna AutoCAD ACI paleta (0–255): poznate vrijednosti, rubovi i jedinstvenost.</summary>
public sealed class CadAciPaletteTests
{
    [Theory]
    [InlineData(1, 0xFF0000u)]
    [InlineData(2, 0xFFFF00u)]
    [InlineData(3, 0x00FF00u)]
    [InlineData(4, 0x00FFFFu)]
    [InlineData(5, 0x0000FFu)]
    [InlineData(6, 0xFF00FFu)]
    [InlineData(7, 0xFFFFFFu)]
    [InlineData(8, 0x808080u)]
    [InlineData(9, 0xC0C0C0u)]
    [InlineData(10, 0xFF0000u)]
    [InlineData(11, 0xFF7F7Fu)]
    [InlineData(12, 0xCC0000u)]
    [InlineData(13, 0xCC6666u)]
    [InlineData(14, 0x990000u)]
    [InlineData(15, 0x994C4Cu)]
    [InlineData(16, 0x7F0000u)]
    [InlineData(17, 0x7F3F3Fu)]
    [InlineData(18, 0x4C0000u)]
    [InlineData(19, 0x4C2626u)]
    [InlineData(20, 0xFF3F00u)]
    [InlineData(21, 0xFF9F7Fu)]
    [InlineData(40, 0xFFBF00u)]
    [InlineData(50, 0xFFFF00u)]
    [InlineData(250, 0x333333u)]
    [InlineData(251, 0x505050u)]
    [InlineData(252, 0x696969u)]
    [InlineData(253, 0x828282u)]
    [InlineData(254, 0xBEBEBEu)]
    [InlineData(255, 0xFFFFFFu)]
    public void ToRgb_PoznateVrijednostiAutoCadPalete(int index, uint rgb)
    {
        CadAci.ToRgb(index).ShouldBe(rgb);
    }

    [Fact]
    public void ToRgb_RubniIndeksi_ByBlockINeispravniDajuBijelu()
    {
        CadAci.ToRgb(0).ShouldBe(0xFFFFFFu);
        CadAci.ToRgb(-1).ShouldBe(0xFFFFFFu);
        CadAci.ToRgb(256).ShouldBe(0xFFFFFFu);
        CadAci.Count.ShouldBe(256);
    }

    [Fact]
    public void ToRgb_Raspon10Do249_Je24TonaPo10Varijanti_BezCrneIBezDuplikataUnutarTona()
    {
        for (var hue = 0; hue < 24; hue++)
        {
            var tone = Enumerable.Range(0, 10).Select(step => CadAci.ToRgb(10 + (hue * 10) + step)).ToArray();
            tone.Distinct().Count().ShouldBe(10);
            tone.ShouldAllBe(c => c != 0u);
        }
    }

    [Fact]
    public void ToRgb_SvaBojaJeIspravanRgb_ISamoSedamIDvjestoPetdesetPetSuBijele()
    {
        var whites = Enumerable.Range(0, CadAci.Count).Where(i => CadAci.ToRgb(i) == 0xFFFFFFu).ToArray();

        whites.ShouldBe([0, 7, 255]);
        for (var i = 0; i < CadAci.Count; i++)
        {
            CadAci.ToRgb(i).ShouldBeLessThanOrEqualTo(0xFFFFFFu);
        }
    }
}
