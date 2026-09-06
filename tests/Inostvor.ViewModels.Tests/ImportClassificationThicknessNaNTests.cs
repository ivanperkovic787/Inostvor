using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Nalaz 3.1, TREĆI ulaz istog razreda kvara (dijalog klasifikacije pri uvozu DXF-a). Isti obrazac kao editor
/// tehnologije i Properties: <c>NumberBox</c> → <c>double</c> → model. Ovdje NaN prolazi kroz
/// <c>ToClassification()</c> u SVAKI uvezeni <c>Part</c> i ruši spremanje projekta.
///
/// Ovime su svi trenutno poznati UI ulazi za Debljinu/Tehnologiju zaštićeni.
/// </summary>
public sealed class ImportClassificationThicknessNaNTests
{
    private static ImportClassificationViewModel Vm(double defaultThickness = 2.0)
        => new([], ["čelik"], defaultThicknessMm: defaultThickness);

    [Fact]
    public void PraznoPolje_NeProlaziUKlasifikaciju()
    {
        var vm = Vm(3.0);

        vm.ThicknessMm = double.NaN;

        double.IsFinite(vm.ToClassification().ThicknessMm).ShouldBeTrue();
        vm.ToClassification().ThicknessMm.ShouldBe(3.0);
    }

    [Fact]
    public void PraznoPolje_VracaPrikazNaZadnjuValjanu()
    {
        var vm = Vm(3.0);
        vm.ThicknessMm = 5.0;

        vm.ThicknessMm = double.NaN;

        vm.ThicknessMm.ShouldBe(5.0);
    }

    [Fact]
    public void Beskonacno_SeOdbija()
    {
        var vm = Vm(3.0);

        vm.ThicknessMm = double.PositiveInfinity;
        vm.ThicknessMm.ShouldBe(3.0);

        vm.ThicknessMm = double.NegativeInfinity;
        vm.ThicknessMm.ShouldBe(3.0);
    }

    [Fact]
    public void NegativnaDebljina_SeOdbija()
    {
        var vm = Vm(3.0);

        vm.ThicknessMm = -1.0;

        vm.ThicknessMm.ShouldBe(3.0);
    }

    [Fact]
    public void ValjanaVrijednost_ProlaziKaoIPrije()
    {
        var vm = Vm(3.0);

        vm.ThicknessMm = 8.0;

        vm.ToClassification().ThicknessMm.ShouldBe(8.0);
    }

    /// <summary>Ni pozivatelj ne smije ubaciti NaN kao početnu vrijednost dijaloga.</summary>
    [Fact]
    public void NevaljanDefault_PadaNaSigurnuVrijednost()
    {
        var vm = Vm(double.NaN);

        double.IsFinite(vm.ThicknessMm).ShouldBeTrue();
    }

    /// <summary>Prazna količina daje NaN u istom NumberBoxu — već je bila sigurna, ovo je regresijska brava.</summary>
    [Fact]
    public void PraznaKolicina_OstajeNajmanjeJedan()
    {
        var vm = Vm(3.0);

        vm.QuantityValue = double.NaN;

        vm.Quantity.ShouldBe(1);
    }
}
