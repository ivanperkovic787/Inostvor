using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Preskakanje poteza i cijelog teksta po okviru u <see cref="CadText"/> ne smije promijeniti minimum koji vidi pozivatelj.</summary>
public sealed class CadTextDistanceTests
{
    private static double Brute(CadText t, CadPoint p)
    {
        var best = CadArcMath.DistanceToSegment(t.Insertion, t.Insertion, p);
        foreach (var stroke in t.Strokes)
        {
            var pts = stroke.Points;
            for (var i = 1; i < pts.Count; i++)
            {
                best = Math.Min(best, CadArcMath.DistanceToSegment(pts[i - 1], pts[i], p));
            }

            if (stroke.Closed && pts.Count > 2)
            {
                best = Math.Min(best, CadArcMath.DistanceToSegment(pts[^1], pts[0], p));
            }
        }

        return best;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void DistanceTo_matches_brute_force_with_and_without_bound(int seed)
    {
        var rnd = new Random(seed);
        double R(double lo, double hi) => lo + (rnd.NextDouble() * (hi - lo));
        var text = new CadText(1, "TEXT", new CadPoint(R(-10, 10), R(-10, 10)), "Inostvor 123 ABC", R(2, 8), R(0, 360), string.Empty);
        for (var t = 0; t < 400; t++)
        {
            var p = new CadPoint(R(-80, 80), R(-80, 80));
            var exact = Brute(text, p);
            text.DistanceTo(p).ShouldBe(exact, 1e-9);

            var bound = R(0, 120);
            Math.Min(bound, text.DistanceTo(p, bound)).ShouldBe(Math.Min(bound, exact), 1e-9);
        }
    }
}
