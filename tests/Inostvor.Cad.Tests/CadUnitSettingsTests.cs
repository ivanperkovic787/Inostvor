using Inostvor.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>UNITS: ispis duljina i kutova po vrsti i točnosti (samo prikaz).</summary>
public sealed class CadUnitSettingsTests
{
    [Fact]
    public void Decimalno_zaokruzuje_na_tocnost_bez_nepotrebnih_nula()
    {
        new CadUnitSettings { LengthPrecision = 2 }.FormatLength(1234.5678).ShouldBe("1234.57");
        new CadUnitSettings { LengthPrecision = 0 }.FormatLength(1234.5678).ShouldBe("1235");
        CadUnitSettings.Default.FormatLength(5).ShouldBe("5");
        CadUnitSettings.Default.FormatLength(-0.0001).ShouldBe("0");
    }

    [Fact]
    public void Znanstveno_koristi_eksponent()
    {
        new CadUnitSettings { LengthFormat = CadLengthFormat.Scientific, LengthPrecision = 2 }.FormatLength(1234.5).ShouldBe("1.23E+03");
    }

    [Fact]
    public void Inzenjersko_daje_stope_i_decimalne_inche()
    {
        new CadUnitSettings { LengthFormat = CadLengthFormat.Engineering, LengthPrecision = 3 }.FormatLength(30.5).ShouldBe("2'-6.5\"");
    }

    [Fact]
    public void Arhitektonsko_daje_stope_inche_i_skraceni_razlomak()
    {
        new CadUnitSettings { LengthFormat = CadLengthFormat.Architectural, LengthPrecision = 3 }.FormatLength(30.375).ShouldBe("2'-6-3/8\"");
    }

    [Fact]
    public void Razlomci_daju_samo_inche()
    {
        var s = new CadUnitSettings { LengthFormat = CadLengthFormat.Fractional, LengthPrecision = 4 };

        s.FormatLength(0.5).ShouldBe("1/2\"");
        s.FormatLength(2.5).ShouldBe("2-1/2\"");
    }

    [Fact]
    public void Kutovi_se_ispisuju_po_vrsti()
    {
        new CadUnitSettings { AnglePrecision = 2 }.FormatAngle(37.4833).ShouldBe("37.48°");
        new CadUnitSettings { AngleFormat = CadAngleFormat.Grads, AnglePrecision = 1 }.FormatAngle(90).ShouldBe("100g");
        new CadUnitSettings { AngleFormat = CadAngleFormat.Radians, AnglePrecision = 4 }.FormatAngle(180).ShouldBe("3.1416r");
        new CadUnitSettings { AngleFormat = CadAngleFormat.DegreesMinutesSeconds, AnglePrecision = 2 }.FormatAngle(37.5).ShouldBe("37°30'0\"");
        new CadUnitSettings { AngleFormat = CadAngleFormat.SurveyorsUnits, AnglePrecision = 0 }.FormatAngle(45).ShouldBe("N45°E");
        new CadUnitSettings { AngleFormat = CadAngleFormat.SurveyorsUnits, AnglePrecision = 0 }.FormatAngle(0).ShouldBe("E");
    }

    [Fact]
    public void Tocnost_se_svodi_u_raspon_0_do_8()
    {
        var n = new CadUnitSettings { LengthPrecision = 99, AnglePrecision = -3 }.Normalized();

        n.LengthPrecision.ShouldBe(8);
        n.AnglePrecision.ShouldBe(0);
    }
}
