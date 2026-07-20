using Inostvor.Core.Model.Toolpath;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// Fiksira zadane tehnološke vrijednosti (Ivanov stroj: UC300ETH/UCCNC plazma).
/// Promjena defaulta je svjesna odluka, ne slučajnost — mijenja izlaz putanje i
/// G-koda za svaki dokument bez eksplicitno postavljene tehnologije.
/// </summary>
public sealed class TechnologyDefaultsTests
{
    [Fact]
    public void Default_KerfIFeed_OcekivaneVrijednosti()
    {
        var t = TechnologySettings.Default;

        t.KerfWidth.ShouldBe(1.5);       // širina reza plazme [mm]
        t.FeedRate.ShouldBe(750.0);      // posmak rezanja [mm/min]
        t.Process.ShouldBe(CutProcess.Plasma);
    }
}
