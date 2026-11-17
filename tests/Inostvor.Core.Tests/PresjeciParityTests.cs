using Inostvor.Core.Services;
using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>Prostorno preskakanje parova u <c>Presjeci</c> mora dati ISTE točke ISTIM redom kao naivna petlja (uključujući dodire unutar tolerancije).</summary>
public sealed class PresjeciParityTests
{
    private static List<LineSeg> Random(Random rnd, int n, double scale, bool grid)
    {
        var list = new List<LineSeg>(n);
        while (list.Count < n)
        {
            double Coord() => grid ? Math.Round(rnd.NextDouble() * scale) : rnd.NextDouble() * scale;
            var a = new Point2(Coord(), Coord());
            var b = new Point2(Coord(), Coord());
            if (a.DistanceTo(b) >= Tolerance.Geometric)
            {
                list.Add(new LineSeg(a, b));
            }
        }

        return list;
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(4, true)]
    public void PrunedIsti_KaoNaivno(int seed, bool grid)
    {
        var rnd = new Random(seed);
        var a = Random(rnd, 150, 200, grid);
        var b = Random(rnd, 170, 200, grid);

        var expected = NfpSheetArrangeStrategy.PresjeciReferentno(a, b);
        var actual = NfpSheetArrangeStrategy.Presjeci(a, b);

        Assert.Equal(expected.Count, actual.Count);
        for (var i = 0; i < expected.Count; i++)
        {
            Assert.Equal(expected[i].X, actual[i].X);
            Assert.Equal(expected[i].Y, actual[i].Y);
        }
    }

    [Fact]
    public void RubniSlucajevi_Mreza_IstiKaoNaivno()
    {
        var rnd = new Random(7);

        // Svi segmenti b na jednoj vodoravnoj liniji (nulta visina okvira), a a su dugi i uglavnom ih sijeku.
        var b = new List<LineSeg>();
        for (var i = 0; i < 60; i++)
        {
            b.Add(new LineSeg(new Point2(i * 3.0, 5.0), new Point2((i * 3.0) + 2.0, 5.0)));
        }

        var a = new List<LineSeg>();
        for (var i = 0; i < 80; i++)
        {
            a.Add(new LineSeg(new Point2(rnd.NextDouble() * 180.0, -50.0), new Point2(rnd.NextDouble() * 180.0, 60.0)));
        }

        AssertIsto(NfpSheetArrangeStrategy.PresjeciReferentno(a, b), NfpSheetArrangeStrategy.Presjeci(a, b));

        // Veliki ulaz s vrlo dugim i vrlo kratkim segmentima zajedno.
        var velikiA = Random(rnd, 400, 1000, false);
        var velikiB = Random(rnd, 500, 1000, true);
        AssertIsto(NfpSheetArrangeStrategy.PresjeciReferentno(velikiA, velikiB), NfpSheetArrangeStrategy.Presjeci(velikiA, velikiB));

        // Obrnuti redoslijed argumenata (a i b zamijene uloge).
        AssertIsto(NfpSheetArrangeStrategy.PresjeciReferentno(velikiB, velikiA), NfpSheetArrangeStrategy.Presjeci(velikiB, velikiA));
    }

    private static void AssertIsto(List<Point2> expected, List<Point2> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (var i = 0; i < expected.Count; i++)
        {
            Assert.Equal(expected[i].X, actual[i].X);
            Assert.Equal(expected[i].Y, actual[i].Y);
        }
    }

    [Fact]
    public void DodirUnutarTolerancije_Zadrzan()
    {
        // b završava u Geometric/2 od a: TryIntersect ga prihvaća, pa ga mora prihvatiti i preskakanje po okvirima.
        var eps = Tolerance.Geometric / 2.0;
        var a = new List<LineSeg> { new(new Point2(0, 0), new Point2(10, 0)) };
        var b = new List<LineSeg> { new(new Point2(5, -10), new Point2(5, -eps)) };

        Assert.Equal(NfpSheetArrangeStrategy.PresjeciReferentno(a, b).Count, NfpSheetArrangeStrategy.Presjeci(a, b).Count);
        Assert.Single(NfpSheetArrangeStrategy.Presjeci(a, b));
    }
}
