using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Preskakanje poteza po okviru u <see cref="CadBlock.DistanceTo"/> ne smije promijeniti rezultat u odnosu na prolaz kroz sve segmente.</summary>
public sealed class CadBlockDistanceTests
{
    private static double Brute(CadBlock block, CadPoint p)
    {
        var best = double.PositiveInfinity;
        foreach (var stroke in block.Strokes)
        {
            for (var i = 1; i < stroke.Count; i++)
            {
                best = Math.Min(best, CadArcMath.DistanceToSegment(stroke[i - 1], stroke[i], p));
            }
        }

        return best;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void DistanceTo_equals_brute_force(int seed)
    {
        var rnd = new Random(seed);
        double R(double lo, double hi) => lo + (rnd.NextDouble() * (hi - lo));
        var strokes = new List<IReadOnlyList<CadPoint>>();
        for (var s = 0; s < 400; s++)
        {
            var n = rnd.Next(0, 6); // ukljucuje prazne poteze i potez s jednom tockom
            var cx = R(-100, 100);
            var cy = R(-100, 100);
            var pts = new List<CadPoint>();
            for (var k = 0; k < n; k++)
            {
                pts.Add(new CadPoint(cx + R(-5, 5), cy + R(-5, 5)));
            }

            strokes.Add(pts);
        }

        var block = new CadBlock(1, "0", CadBlockKind.Text, strokes);
        for (var t = 0; t < 500; t++)
        {
            var p = new CadPoint(R(-130, 130), R(-130, 130));
            block.DistanceTo(p).ShouldBe(Brute(block, p), 1e-9);
        }
    }

    [Fact]
    public void DistanceTo_of_empty_block_is_infinite()
    {
        new CadBlock(1, "0", CadBlockKind.Text, []).DistanceTo(new CadPoint(1, 2)).ShouldBe(double.PositiveInfinity);
    }
}
