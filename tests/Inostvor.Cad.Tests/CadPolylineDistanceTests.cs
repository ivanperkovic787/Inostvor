using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Preskakanje skupina segmenata u <see cref="CadPolyline.DistanceTo"/> ne smije promijeniti rezultat u odnosu na prolaz kroz sve segmente.</summary>
public sealed class CadPolylineDistanceTests
{
    private static double Brute(CadPolyline poly, CadPoint p)
    {
        var v = poly.Vertices;
        var n = v.Count < 2 ? 0 : (poly.Closed ? v.Count : v.Count - 1);
        var best = double.PositiveInfinity;
        for (var i = 0; i < n; i++)
        {
            var a = new CadPoint(v[i].X, v[i].Y);
            var w = v[(i + 1) % v.Count];
            var b = new CadPoint(w.X, w.Y);
            var d = CadArcMath.TryBulgeArc(a, b, v[i].Bulge, out var cx, out var cy, out var r, out var s, out var sw)
                ? CadArcMath.DistanceToArc(cx, cy, r, s, sw, p)
                : CadArcMath.DistanceToSegment(a, b, p);
            best = Math.Min(best, d);
        }

        return best;
    }

    [Theory]
    [InlineData(1, 200, false)]
    [InlineData(2, 500, true)]
    [InlineData(3, 70, true)]
    public void DistanceTo_equals_brute_force(int seed, int vertexCount, bool closed)
    {
        var rnd = new Random(seed);
        double R(double lo, double hi) => lo + (rnd.NextDouble() * (hi - lo));
        var vertices = new List<CadVertex>();
        double x = 0, y = 0;
        for (var i = 0; i < vertexCount; i++)
        {
            x += R(-3, 3);
            y += R(-3, 3);
            vertices.Add(new CadVertex(x, y, rnd.Next(4) == 0 ? R(-1, 1) : 0));
        }

        var poly = new CadPolyline(1, "0", vertices, closed);
        for (var t = 0; t < 500; t++)
        {
            var p = new CadPoint(R(-80, 80), R(-80, 80));
            poly.DistanceTo(p).ShouldBe(Brute(poly, p), 1e-9);
        }
    }
}
