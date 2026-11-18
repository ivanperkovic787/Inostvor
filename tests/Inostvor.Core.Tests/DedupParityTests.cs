using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>Dedup s jednokratnim ključem rešetke mora dati ISTI skup i ISTI redoslijed (Y, X) kao izvorna verzija — uključujući točke u istoj ćeliji.</summary>
public sealed class DedupParityTests
{
    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 5000)]
    [InlineData(3, 100000)]
    [InlineData(4, 100000)]
    public void Dedup_Isti_KaoReferentni(int seed, int count)
    {
        var rnd = new Random(seed);
        var tocke = new List<Point2>(count * 2);
        for (var i = 0; i < count; i++)
        {
            // Rešetka od 200 x 200 ćelija po 0,001 mm: mnogo duplikata i točaka unutar iste ćelije, ali s različitim stvarnim koordinatama.
            var x = Math.Round(rnd.NextDouble() * 200) * 0.001;
            var y = Math.Round(rnd.NextDouble() * 200) * 0.001;
            tocke.Add(new Point2(x, y));
            tocke.Add(new Point2(x + (rnd.NextDouble() * 1e-5), y - (rnd.NextDouble() * 1e-5)));
        }

        var expected = NfpSheetArrangeStrategy.DedupReferentno(tocke);
        var actual = NfpSheetArrangeStrategy.Dedup(tocke);

        Assert.Equal(expected.Count, actual.Count);
        for (var i = 0; i < expected.Count; i++)
        {
            Assert.Equal(expected[i].X, actual[i].X);
            Assert.Equal(expected[i].Y, actual[i].Y);
        }
    }

    /// <summary>Pakirani 64-bitni ključ: negativne koordinate i oba predznaka moraju sortirati isto kao (Y, X) n-torka.</summary>
    [Theory]
    [InlineData(11, 20000, 5000.0)]
    [InlineData(12, 20000, 150000.0)]   // blizu granice ±2^31 ćelija (1e-4 mm → ±214 748 mm)
    public void Dedup_NegativneKoordinate_IstiKaoReferentni(int seed, int count, double raspon)
    {
        var rnd = new Random(seed);
        var tocke = new List<Point2>(count * 2);
        for (var i = 0; i < count; i++)
        {
            var x = Math.Round(((rnd.NextDouble() * 2.0) - 1.0) * 40) * 0.001 * (raspon / 40.0);
            var y = Math.Round(((rnd.NextDouble() * 2.0) - 1.0) * 40) * 0.001 * (raspon / 40.0);
            tocke.Add(new Point2(x, y));
            tocke.Add(new Point2(x + (rnd.NextDouble() * 1e-5), y - (rnd.NextDouble() * 1e-5)));
        }

        AssertIsto(NfpSheetArrangeStrategy.DedupReferentno(tocke), NfpSheetArrangeStrategy.Dedup(tocke));
    }

    /// <summary>Ključ izvan 32-bitnog raspona rešetke ne smije se tiho prelomiti — ide opći put s istim ishodom.</summary>
    [Fact]
    public void Dedup_IzvanRaspona_OpciPut_IstiKaoReferentni()
    {
        var tocke = new List<Point2>
        {
            new(1.0e6, -1.0e6),
            new(-1.0e6, 1.0e6),
            new(1.0e6, -1.0e6),
            new(0.0, 0.0),
            new(5.0e5, 5.0e5),
            new(-5.0e5, -5.0e5),
            new(0.00001, 0.00001),
        };

        AssertIsto(NfpSheetArrangeStrategy.DedupReferentno(tocke), NfpSheetArrangeStrategy.Dedup(tocke));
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
}
