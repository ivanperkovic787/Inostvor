using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Preskakanje dijelova po okviru u <see cref="CadInsert.DistanceTo"/> ne smije promijeniti rezultat u odnosu na prolaz kroz sve dijelove.</summary>
public sealed class CadInsertDistanceTests
{
    private static double Brute(CadInsert insert, CadPoint p)
    {
        var best = double.PositiveInfinity;
        foreach (var e in insert.Explode())
        {
            best = Math.Min(best, e.DistanceTo(p));
        }

        return double.IsPositiveInfinity(best) ? Math.Sqrt(((p.X - insert.Insertion.X) * (p.X - insert.Insertion.X)) + ((p.Y - insert.Insertion.Y) * (p.Y - insert.Insertion.Y))) : best;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void DistanceTo_equals_brute_force(int seed)
    {
        var rnd = new Random(seed);
        double R(double lo, double hi) => lo + (rnd.NextDouble() * (hi - lo));
        CadPoint P() => new(R(-50, 50), R(-50, 50));
        var entities = new List<CadEntity>();
        for (var i = 0; i < 200; i++)
        {
            switch (rnd.Next(5))
            {
                case 0:
                    entities.Add(new CadLine(0, "0", P(), P()));
                    break;
                case 1:
                    entities.Add(new CadCircle(0, "0", P(), R(0.5, 10)));
                    break;
                case 2:
                    entities.Add(new CadArc(0, "0", P(), R(0.5, 10), R(0, 360), R(0, 360)));
                    break;
                case 3:
                    entities.Add(new CadPolyline(0, "0", [new CadVertex(R(-50, 50), R(-50, 50), R(-1, 1)), new CadVertex(R(-50, 50), R(-50, 50), 0), new CadVertex(R(-50, 50), R(-50, 50), R(-1, 1))], rnd.Next(2) == 0));
                    break;
                default:
                    entities.Add(new CadPointMark(0, "0", P()));
                    break;
            }
        }

        var definition = new CadBlockDefinition("B", new CadPoint(0, 0), entities);
        var insert = new CadInsert(1, "0", definition, new CadPoint(10, -5), R(0.5, 2), R(0, 360), seed == 2);
        for (var t = 0; t < 500; t++)
        {
            var p = new CadPoint(R(-150, 150), R(-150, 150));
            insert.DistanceTo(p).ShouldBe(Brute(insert, p), 1e-9);
        }
    }
}
