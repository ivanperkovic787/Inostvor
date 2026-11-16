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
}
