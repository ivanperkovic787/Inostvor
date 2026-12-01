using Inostvor.Core.Model.Project;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>Razmak unutar rupe/udubine = razmak komada × postotak (zadano 90 %), ograničen na 0..100 %.</summary>
public sealed class NestedSheetHoleSpacingTests
{
    private static NestedSheet Lim(double razmak, double postotak)
        => new() { SheetStockId = Guid.NewGuid(), PartSpacingMm = razmak, HoleSpacingPercent = postotak };

    [Fact]
    public void Zadano_JeDevedesetPostoRazmaka()
    {
        var lim = new NestedSheet { SheetStockId = Guid.NewGuid(), PartSpacingMm = 10.0 };

        lim.HoleSpacingPercent.ShouldBe(90.0);
        lim.HoleSpacingMm.ShouldBe(9.0, 1e-9);
    }

    [Theory]
    [InlineData(10.0, 100.0, 10.0)]
    [InlineData(10.0, 50.0, 5.0)]
    [InlineData(10.0, 0.0, 0.0)]
    [InlineData(10.0, 150.0, 10.0)]
    [InlineData(10.0, -20.0, 0.0)]
    [InlineData(10.0, double.NaN, 10.0)]
    [InlineData(-5.0, 90.0, 0.0)]
    public void HoleSpacingMm_OgranicenNaRaspon(double razmak, double postotak, double ocekivano)
        => Lim(razmak, postotak).HoleSpacingMm.ShouldBe(ocekivano, 1e-9);
}
