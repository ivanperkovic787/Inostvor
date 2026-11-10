using Shouldly;
using Xunit;

namespace Inostvor.Kernel.Tests;

/// <summary>Dijagnostika otvaranja samo mjeri: isključena ne daje ništa, uključena bilježi faze, ugniježđenje i bilješke bez prisilnog GC-a.</summary>
public sealed class OpenProfileTests
{
    [Fact]
    public void Disabled_profile_records_nothing()
    {
        OpenProfile.Begin("x.dwg", enabled: false);
        using (OpenProfile.Phase("faza"))
        {
            OpenProfile.Note("bilješka");
        }

        OpenProfile.Enabled.ShouldBeFalse();
        OpenProfile.End().ShouldBeEmpty();
    }

    [Fact]
    public void Enabled_profile_reports_phases_nesting_and_notes()
    {
        OpenProfile.Begin("veliki.dwg", enabled: true);
        using (OpenProfile.Phase("vanjska"))
        {
            using (OpenProfile.Phase("unutarnja"))
            {
                _ = new byte[4 * 1024 * 1024];
            }
        }

        OpenProfile.Note("entiteta 42");
        var report = OpenProfile.End();

        report.ShouldContain("OTVARANJE veliki.dwg");
        report.ShouldContain("  vanjska:");
        report.ShouldContain("    unutarnja:");
        report.ShouldContain("# entiteta 42");
        report.ShouldContain("MEMORIJA");
        OpenProfile.Enabled.ShouldBeFalse();
    }
}
