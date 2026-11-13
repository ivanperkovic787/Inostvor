using Inostvor.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>ISO 286: granična odstupanja i dosjedi iz standardnih tablica.</summary>
public sealed class CadIso286Tests
{
    [Theory]
    [InlineData(25.0, "H7", 21.0, 0.0)]
    [InlineData(25.0, "g6", -7.0, -20.0)]
    [InlineData(25.0, "f7", -20.0, -41.0)]
    [InlineData(25.0, "h6", 0.0, -13.0)]
    [InlineData(25.0, "k6", 15.0, 2.0)]
    [InlineData(10.0, "h6", 0.0, -9.0)]
    [InlineData(25.0, "G7", 28.0, 7.0)]
    public void Deviations_match_the_standard_tables(double nominal, string designation, double upper, double lower)
    {
        CadIso286.TryTolerance(nominal, designation, out var tolerance, out _).ShouldBeTrue();
        tolerance.ShouldNotBeNull().UpperMicrons.ShouldBe(upper, 1e-9);
        tolerance.LowerMicrons.ShouldBe(lower, 1e-9);
    }

    [Fact]
    public void Js_is_symmetric()
    {
        CadIso286.TryTolerance(25.0, "js6", out var tolerance, out _).ShouldBeTrue();
        tolerance.ShouldNotBeNull().UpperMicrons.ShouldBe(6.5, 1e-9);
        tolerance.LowerMicrons.ShouldBe(-6.5, 1e-9);
    }

    [Fact]
    public void Unsupported_input_is_rejected_with_a_message()
    {
        CadIso286.TryTolerance(25.0, "K7", out _, out var holeError).ShouldBeFalse();
        holeError.ShouldNotBeEmpty();
        CadIso286.TryTolerance(600.0, "H7", out _, out var sizeError).ShouldBeFalse();
        sizeError.ShouldNotBeEmpty();
        CadIso286.TryTolerance(25.0, "H12", out _, out var gradeError).ShouldBeFalse();
        gradeError.ShouldNotBeEmpty();
        CadIso286.TryTolerance(25.0, "x6", out _, out var letterError).ShouldBeFalse();
        letterError.ShouldNotBeEmpty();
    }

    [Fact]
    public void Fit_text_lists_both_fields()
    {
        CadIso286.TryFormat("25 H7/g6", out var title, out var deviations, out _).ShouldBeTrue();

        title.ShouldBe("Ø25 H7/g6");
        deviations.ShouldBe("H7 (+0.021/0)  g6 (-0.007/-0.02)");
    }

    [Fact]
    public void Mechanic_aliases_are_registered()
    {
        CadAliasTable.DefaultAliases["FIT"].ShouldBe("MECH_DIM_FIT");
        CadAliasTable.DefaultAliases["SRF"].ShouldBe("MECH_SURF_TEXT");
        CadAliasTable.DefaultAliases["BAL"].ShouldBe("MECH_BALLOON");
        CadAliasTable.DefaultAliases["BOM"].ShouldBe("MECH_BOM");
        CadAliasTable.Commands.ShouldContain("MECH_BOM");
    }
}
