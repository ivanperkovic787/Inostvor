using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests.R0;

/// <summary>
/// RG-E (vlasnik, opcija a): selektivni blagoslov provjerava skup ulaza nad SKUPOM R0 (nakon isključenja mapa), isto
/// kao R0 testovi. Razlika samo u isključenoj mapi ne blokira, ali se bilježi; razlika u skupu R0 = STOP.
/// </summary>
public sealed class R0ManifestTests
{
    private const string NoRegions = "tests/TestData/ByVendor/dwg dopuna/LUBANJA_sub_200x190_no_regions.dxf";
    private const string Included = "tests/TestData/ByVendor/novi_crtez.dxf";

    [Fact]
    public void Manifest_RazlikaSamoUIskljucenojMapi_NeBlokiraIBiljezi()
    {
        var stored = File.ReadAllLines(R0Baseline.ManifestPath);
        var fresh = stored.Append(NoRegions).ToList();

        var diff = R0Baseline.CompareManifests(stored, fresh);

        diff.EffectiveIdentical.ShouldBeTrue();
        diff.OnlyFresh.ShouldHaveSingleItem().ShouldBe(NoRegions);
        diff.OnlyStored.ShouldBeEmpty();
        diff.Notes().ShouldHaveSingleItem().ShouldContain("dwg dopuna/LUBANJA_sub_200x190_no_regions.dxf");
    }

    [Fact]
    public void Manifest_RazlikaUSkupuR0_Zaustavlja()
    {
        var stored = File.ReadAllLines(R0Baseline.ManifestPath);

        var added = R0Baseline.CompareManifests(stored, stored.Append(Included));
        added.EffectiveIdentical.ShouldBeFalse();
        added.EffectiveOnlyFresh.ShouldHaveSingleItem().ShouldBe("ByVendor/novi_crtez.dxf");

        var removedPath = R0Baseline.ReadManifest()[0];
        var removed = R0Baseline.CompareManifests(stored, stored.Where(l => !string.Equals(l.Trim(), "tests/TestData/" + removedPath, StringComparison.Ordinal)));
        removed.EffectiveIdentical.ShouldBeFalse();
        removed.EffectiveOnlyStored.ShouldHaveSingleItem().ShouldBe(removedPath);
    }

    /// <summary>Skup R0 ostaje 153 datoteke — i iz manifest.txt i nakon dodavanja datoteke u isključenu mapu.</summary>
    [Fact]
    public void Manifest_SkupR0Je153()
    {
        R0Baseline.ReadManifest().Count.ShouldBe(153);
        var stored = File.ReadAllLines(R0Baseline.ManifestPath);
        R0Baseline.CompareManifests(stored, stored.Append(NoRegions)).EffectiveCount.ShouldBe(153);
    }
}
