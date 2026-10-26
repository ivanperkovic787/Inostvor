using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// E1a: mjerna traka u jedinicama crteža s vlastitom oznakom (cm/in/… ne smije se nazvati milimetrima). Postojeće izračunavanje
/// u milimetrima (Job, Single Part, Nesting) ostaje nepromijenjeno.
/// </summary>
public sealed class ScaleBarUnitLabelTests
{
    [Theory]
    [InlineData(9.0, "10 cm")]
    [InlineData(18.0, "5 cm")]
    [InlineData(45.0, "2 cm")]
    [InlineData(90.0, "1 cm")]
    [InlineData(0.09, "1000 cm")] // nema prelaska na „m": jedinica crteža ostaje cm
    public void OznakaJedinice_LijepaVrijednost_BezPrijelazaNaM(double pixelsPerUnit, string expectedLabel)
    {
        var (label, pixels) = ScaleBar.Compute(pixelsPerUnit, "cm");

        label.ShouldBe(expectedLabel);
        pixels.ShouldBe(90.0, 1e-9);
    }

    [Fact]
    public void OznakaJedinice_JedinicaCrtezaJed_NeSadrziMm()
    {
        var (label, _) = ScaleBar.Compute(9.0, "jed.");

        label.ShouldBe("10 jed.");
        label.ShouldNotContain("mm");
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void NevaljanaSkala_DajePrazno(double pixelsPerUnit)
    {
        var (label, pixels) = ScaleBar.Compute(pixelsPerUnit, "cm");

        label.ShouldBeEmpty();
        pixels.ShouldBe(0.0);
    }

    [Fact]
    public void PraznaOznaka_JeGreska()
        => Should.Throw<ArgumentException>(() => ScaleBar.Compute(9.0, " "));

    [Fact]
    public void PostojeciMilimetarskiIzracun_JeNepromijenjen()
    {
        ScaleBar.Compute(9.0).ShouldBe(("10 mm", 90.0));
        ScaleBar.Compute(0.09).Label.ShouldBe("1 m");
        ScaleBar.Compute(0.0).ShouldBe((string.Empty, 0.0));
    }
}
