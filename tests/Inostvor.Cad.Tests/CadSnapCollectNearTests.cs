using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Petlja „blizu” s prekidom kad je lista puna mora dati točno isti sadržaj, redoslijed i indekse kao petlja bez prekida.</summary>
public sealed class CadSnapCollectNearTests
{
    private static readonly CadEntity Owner = new CadLine(1, "0", new CadPoint(0, 0), new CadPoint(1, 0));

    // Referentna (stara) petlja: bez prekida, svaki primitiv se računa.
    private static void Reference(List<CadSnap.Item> near, CadEntity e, List<CadSnap.Prim> prims, CadPoint cursor, double tolerance)
    {
        for (var i = 0; i < prims.Count; i++)
        {
            var d = CadSnap.PrimDistance(prims[i], cursor);
            if (d <= tolerance && near.Count < CadSnap.MaxNearItems)
            {
                near.Add(new CadSnap.Item(e, prims[i], i, prims.Count, d));
            }
        }
    }

    private static void AssertParity(IReadOnlyList<(CadEntity E, List<CadSnap.Prim> Prims)> entities, CadPoint cursor, double tolerance)
    {
        var expected = new List<CadSnap.Item>();
        var actual = new List<CadSnap.Item>();
        foreach (var (e, prims) in entities)
        {
            Reference(expected, e, prims, cursor, tolerance);
            _ = CadSnap.CollectNear(actual, e, prims, cursor, tolerance);
        }

        actual.Count.ShouldBe(expected.Count);
        actual.ShouldBe(expected);
        actual.Count.ShouldBeLessThanOrEqualTo(CadSnap.MaxNearItems);
    }

    private static List<CadSnap.Prim> Segments(int count, double y)
    {
        var list = new List<CadSnap.Prim>(count);
        for (var i = 0; i < count; i++)
        {
            list.Add(new CadSnap.Prim(false, i, y, i + 1, y, 0, 0, 0, 0, 0));
        }

        return list;
    }

    [Fact]
    public void Never_fills()
    {
        var entities = new[] { (Owner, Segments(30, 0)) };
        AssertParity(entities, new CadPoint(5, 0), 0.1);
        AssertParity(entities, new CadPoint(5, 1000), 0.1);
    }

    [Fact]
    public void Fills_exactly_at_last_primitive()
    {
        var prims = Segments(CadSnap.MaxNearItems, 0);
        var entities = new[] { (Owner, prims) };
        AssertParity(entities, new CadPoint(24, 0), 1000);
        var actual = new List<CadSnap.Item>();
        CadSnap.CollectNear(actual, Owner, prims, new CadPoint(24, 0), 1000).ShouldBe(CadSnap.MaxNearItems);
        actual.Count.ShouldBe(CadSnap.MaxNearItems);
        actual[^1].Index.ShouldBe(CadSnap.MaxNearItems - 1);
    }

    [Fact]
    public void Fills_long_before_end()
    {
        var prims = Segments(5000, 0);
        var entities = new[] { (Owner, prims) };
        AssertParity(entities, new CadPoint(2500, 0), 1e9);
        var actual = new List<CadSnap.Item>();
        CadSnap.CollectNear(actual, Owner, prims, new CadPoint(2500, 0), 1e9).ShouldBe(CadSnap.MaxNearItems); // prekid nakon 48. primitiva, ne nakon 5000
        actual.Select(x => x.Index).ShouldBe(Enumerable.Range(0, CadSnap.MaxNearItems));
    }

    [Fact]
    public void Already_full_from_earlier_entity_adds_nothing()
    {
        CadEntity other = new CadLine(2, "0", new CadPoint(0, 1), new CadPoint(1, 1));
        var entities = new[] { (Owner, Segments(100, 0)), (other, Segments(100, 1)) };
        AssertParity(entities, new CadPoint(50, 0), 1e9);
    }

    [Fact]
    public void Fills_across_several_entities()
    {
        var entities = new List<(CadEntity, List<CadSnap.Prim>)>();
        for (var k = 0; k < 6; k++)
        {
            entities.Add((new CadLine(10 + k, "0", new CadPoint(0, k), new CadPoint(1, k)), Segments(10, k)));
        }

        AssertParity(entities, new CadPoint(5, 2), 3);
        AssertParity(entities, new CadPoint(5, 2), 0.5);
    }

    [Fact]
    public void Whole_scene_grid_of_cursors_and_tolerances()
    {
        var text = new CadText(2, "0", new CadPoint(1, 1), "Inostvor 12", 3, 10, string.Empty);
        var block = new CadBlockDefinition("B", new CadPoint(0, 0), new List<CadEntity>
        {
            new CadLine(1, "0", new CadPoint(0, 0), new CadPoint(5, 1)),
            text,
            new CadCircle(3, "0", new CadPoint(2, 2), 1.5),
            new CadText(4, "0", new CadPoint(-4, 2), "ARRAY", 2, 0, string.Empty, 1.2, 5),
        });
        var scene = new List<CadEntity>
        {
            new CadLine(100, "0", new CadPoint(-10, -10), new CadPoint(20, 15)),
            new CadCircle(101, "0", new CadPoint(3, 3), 4),
            new CadInsert(102, "0", block, new CadPoint(0, 0)),
            new CadInsert(103, "0", block, new CadPoint(8, -3), 1.5, 30, false),
            new CadInsert(104, "0", block, new CadPoint(-6, 5), 0.8, 200, true),
            new CadText(105, "0", new CadPoint(2, 9), "Parity", 2.5, 0, string.Empty),
        };
        var entities = scene.Select(e => (e, CadSnap.PrimsOfUncached(e))).ToList();
        entities.Sum(x => x.Item2.Count).ShouldBeGreaterThan(CadSnap.MaxNearItems * 4);

        var filled = 0;
        var empty = 0;
        foreach (var tolerance in new[] { 0.001, 0.05, 0.3, 1.0, 3.0, 10.0, 100.0 })
        {
            for (var x = -12.0; x <= 22.0; x += 1.7)
            {
                for (var y = -12.0; y <= 17.0; y += 1.9)
                {
                    var cursor = new CadPoint(x, y);
                    AssertParity(entities, cursor, tolerance);
                    var probe = new List<CadSnap.Item>();
                    foreach (var (e, prims) in entities)
                    {
                        _ = CadSnap.CollectNear(probe, e, prims, cursor, tolerance);
                    }

                    if (probe.Count == CadSnap.MaxNearItems)
                    {
                        filled++;
                    }
                    else if (probe.Count == 0)
                    {
                        empty++;
                    }
                }
            }
        }

        filled.ShouldBeGreaterThan(0);
        empty.ShouldBeGreaterThan(0);
    }
}
