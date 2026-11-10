using System.Runtime.CompilerServices;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>LRU spremnik primitiva za INSERT/BLOCK: izbacivanje i ponovna izgradnja ne smiju promijeniti nijedan primitiv ni rezultat SNAP-a.</summary>
public sealed class CadPrimLruTests
{
    private static readonly CadSnapKinds AllKinds =
        CadSnapKinds.Endpoint | CadSnapKinds.Midpoint | CadSnapKinds.Center | CadSnapKinds.Quadrant
        | CadSnapKinds.Intersection | CadSnapKinds.Perpendicular | CadSnapKinds.Tangent;

    private static CadBlockDefinition SimpleBlock() => new("B", new CadPoint(0, 0), new List<CadEntity>
    {
        new CadLine(1, "0", new CadPoint(0, 0), new CadPoint(5, 1)),
        new CadText(2, "0", new CadPoint(1, 1), "Inostvor 12", 3, 10, string.Empty),
        new CadCircle(3, "0", new CadPoint(2, 2), 1.5),
        new CadText(4, "0", new CadPoint(-4, 2), "ARRAY", 2, 0, string.Empty, 1.2, 5),
    });

    private static CadInsert Insert(int id, double x, double y, CadBlockDefinition? block = null, double scale = 1, double rot = 0, bool mirror = false)
        => new(id, "0", block ?? SimpleBlock(), new CadPoint(x, y), scale, rot, mirror);

    private static List<CadSnap.Prim> Build(CadEntity e) => CadSnap.PrimsOfUncached(e);

    [Fact]
    public void Rebuilt_after_eviction_equals_original_including_nested_and_mirrored()
    {
        var inner = SimpleBlock();
        var outer = new CadBlockDefinition("OUT", new CadPoint(0, 0), new List<CadEntity>
        {
            new CadInsert(50, "0", inner, new CadPoint(3, 0), 0.5, 30, false),
            new CadInsert(51, "0", inner, new CadPoint(-3, 2), 1.2, 200, true),
            new CadLine(52, "0", new CadPoint(-10, -10), new CadPoint(10, 10)),
        });
        var entities = new CadEntity[]
        {
            Insert(10, 0, 0),
            Insert(11, 8, -3, null, 1.5, 30),
            Insert(12, -6, 5, null, 0.8, 200, true),
            new CadInsert(13, "0", outer, new CadPoint(20, 20), 1, 45, false),
        };

        var lru = new CadPrimLru(0); // proračun 0: svaki poziv izbacuje, pa se svaki put gradi iznova
        foreach (var e in entities)
        {
            var expected = Build(e);
            var first = lru.GetOrAdd(e, Build);
            var second = lru.GetOrAdd(e, Build);
            first.ShouldBe(expected);
            second.ShouldBe(expected);
            second.ShouldNotBeSameAs(first); // doista je ponovno izgrađena
            lru.Contains(e).ShouldBeFalse();
        }

        lru.TotalBytes.ShouldBe(0);
        lru.Count.ShouldBe(0);
        lru.Evictions.ShouldBe(entities.Length * 2);
    }

    [Fact]
    public void Evicts_oldest_not_most_recently_used_and_accounting_matches_remaining()
    {
        var a = Insert(1, 0, 0);
        var b = Insert(2, 10, 0);
        var c = Insert(3, 20, 0);
        var d = Insert(4, 30, 0);
        var bytes = (long)Build(a).Capacity * Unsafe.SizeOf<CadSnap.Prim>();
        var lru = new CadPrimLru(bytes * 3);

        _ = lru.GetOrAdd(a, Build);
        _ = lru.GetOrAdd(b, Build);
        _ = lru.GetOrAdd(c, Build);
        _ = lru.GetOrAdd(a, Build); // a je ponovno najnoviji; najstariji je b
        lru.TotalBytes.ShouldBe(bytes * 3);

        _ = lru.GetOrAdd(d, Build);

        lru.Contains(b).ShouldBeFalse();
        lru.Contains(a).ShouldBeTrue();
        lru.Contains(c).ShouldBeTrue();
        lru.Contains(d).ShouldBeTrue();
        lru.LiveByAge().ShouldBe(new CadEntity[] { c, a, d });
        lru.Evictions.ShouldBe(1);
        lru.TotalBytes.ShouldBe(bytes * 3);
        lru.RecomputeBytes().ShouldBe(lru.TotalBytes);
        lru.Count.ShouldBe(3);
    }

    [Fact]
    public void Lowering_budget_evicts_oldest_first_and_keeps_accounting()
    {
        var items = Enumerable.Range(0, 5).Select(i => (CadEntity)Insert(100 + i, i * 10, 0)).ToList();
        var bytes = (long)Build(items[0]).Capacity * Unsafe.SizeOf<CadSnap.Prim>();
        var lru = new CadPrimLru(bytes * 10);
        foreach (var e in items)
        {
            _ = lru.GetOrAdd(e, Build);
        }

        lru.Budget = bytes * 2;

        lru.LiveByAge().ShouldBe(new[] { items[3], items[4] });
        lru.TotalBytes.ShouldBe(bytes * 2);
        lru.RecomputeBytes().ShouldBe(bytes * 2);
        lru.Evictions.ShouldBe(3);
    }

    [Fact]
    public void Entry_larger_than_budget_is_returned_but_not_kept()
    {
        var lru = new CadPrimLru(16);
        var e = Insert(1, 0, 0);

        var list = lru.GetOrAdd(e, Build);

        list.ShouldBe(Build(e));
        lru.Count.ShouldBe(0);
        lru.TotalBytes.ShouldBe(0);
    }

    [Fact]
    public void Already_handed_out_list_survives_eviction_unchanged()
    {
        var a = Insert(1, 0, 0);
        var b = Insert(2, 10, 0);
        var bytes = (long)Build(a).Capacity * Unsafe.SizeOf<CadSnap.Prim>();
        var lru = new CadPrimLru(bytes);

        var held = lru.GetOrAdd(a, Build);
        var snapshot = held.ToArray();
        _ = lru.GetOrAdd(b, Build); // izbacuje a
        lru.Contains(a).ShouldBeFalse();

        held.ShouldBe(snapshot);
        held.ShouldBe(Build(a));
    }

    [Fact]
    public void Trim_and_snap_do_not_change_a_list_obtained_from_the_cache()
    {
        var doc = new CadDocument();
        var insert = doc.Add(Insert(0, 0, 0));
        var line = doc.Add(new CadLine(0, "0", new CadPoint(-20, 1), new CadPoint(20, 1)));
        var cached = CadSnap.PrimsOf(insert);
        var snapshot = cached.ToArray();

        _ = CadTrim.Trim(doc, line, new CadPoint(15, 1));
        _ = CadSnap.Find(doc, new CadPoint(2, 2), 2, AllKinds);

        cached.ShouldBe(snapshot);
        cached.ShouldBe(Build(insert));
    }

    [Fact]
    public void Find_is_identical_with_budget_zero_and_default_budget_over_whole_scene()
    {
        var doc = new CadDocument();
        var block = SimpleBlock();
        _ = doc.Add(new CadLine(0, "0", new CadPoint(-10, -10), new CadPoint(25, 18)));
        _ = doc.Add(new CadCircle(0, "0", new CadPoint(3, 3), 4));
        _ = doc.Add(Insert(0, 0, 0, block));
        _ = doc.Add(Insert(0, 8, -3, block, 1.5, 30));
        _ = doc.Add(Insert(0, -6, 5, block, 0.8, 200, true));
        _ = doc.Add(Insert(0, 14, 6, block, 1, 90));

        var cursors = new List<CadPoint>();
        for (var x = -12.0; x <= 24.0; x += 2.3)
        {
            for (var y = -12.0; y <= 17.0; y += 2.1)
            {
                cursors.Add(new CadPoint(x, y));
            }
        }

        List<CadSnapResult?> Run()
        {
            var results = new List<CadSnapResult?>();
            foreach (var tolerance in new[] { 0.05, 0.5, 2.0, 8.0 })
            {
                foreach (var cursor in cursors)
                {
                    results.Add(CadSnap.Find(doc, cursor, tolerance, AllKinds));
                    results.Add(CadSnap.Find(doc, cursor, tolerance, AllKinds, new CadPoint(1, 1)));
                }
            }

            return results;
        }

        var cache = CadSnap.BlockCache;
        var before = cache.Budget;
        List<CadSnapResult?> unlimited;
        List<CadSnapResult?> zero;
        try
        {
            cache.Budget = long.MaxValue;
            unlimited = Run();
            cache.Budget = 0; // izbacuje svaki zapis: svaki Find gradi blokove iznova
            zero = Run();
        }
        finally
        {
            cache.Budget = before;
        }

        zero.Count.ShouldBe(unlimited.Count);
        zero.ShouldBe(unlimited);
        unlimited.Count(static r => r is not null).ShouldBeGreaterThan(50); // test doista nešto hvata
    }

    [Fact]
    public void Concurrent_calls_with_tiny_budget_return_correct_lists_and_keep_accounting()
    {
        var entities = Enumerable.Range(0, 12).Select(i => (CadEntity)Insert(200 + i, i * 7, i % 3 * 5, null, 1 + (i % 4 * 0.25), i * 17)).ToList();
        var expected = entities.ToDictionary(static e => e, Build);
        var bytes = (long)expected.Values.Max(static l => l.Capacity) * Unsafe.SizeOf<CadSnap.Prim>();
        var lru = new CadPrimLru(bytes * 3);
        var failures = 0;

        Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 8 }, worker =>
        {
            var rnd = new Random(worker);
            for (var i = 0; i < 1500; i++)
            {
                var e = entities[rnd.Next(entities.Count)];
                var list = lru.GetOrAdd(e, Build);
                if (!list.SequenceEqual(expected[e]))
                {
                    Interlocked.Increment(ref failures);
                }
            }
        });

        failures.ShouldBe(0);
        lru.TotalBytes.ShouldBe(lru.RecomputeBytes());
        lru.TotalBytes.ShouldBeLessThanOrEqualTo(bytes * 3);
        var live = lru.LiveByAge();
        live.Distinct().Count().ShouldBe(live.Count); // nijedan entitet nije registriran dvaput
        lru.Count.ShouldBe(live.Count);
    }

    [Fact]
    public void Concurrent_first_build_of_same_entity_is_registered_once()
    {
        var e = Insert(1, 0, 0);
        var bytes = (long)Build(e).Capacity * Unsafe.SizeOf<CadSnap.Prim>();
        var lru = new CadPrimLru(bytes * 10);
        using var barrier = new Barrier(8);

        Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 8 }, worker =>
        {
            barrier.SignalAndWait();
            _ = worker;
            _ = lru.GetOrAdd(e, Build);
        });

        lru.Count.ShouldBe(1);
        lru.TotalBytes.ShouldBe(bytes);
        lru.RecomputeBytes().ShouldBe(bytes);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void FillAndForget(CadPrimLru lru, int count)
    {
        for (var i = 0; i < count; i++)
        {
            _ = lru.GetOrAdd(Insert(900 + i, i, 0), Build);
        }
    }

    [Fact]
    public void Dead_entities_are_purged_and_bytes_corrected()
    {
        var lru = new CadPrimLru(long.MaxValue);
        var keep = Insert(1, 0, 0);
        _ = lru.GetOrAdd(keep, Build);
        FillAndForget(lru, 20);
        lru.TotalBytes.ShouldBeGreaterThan(0);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        lru.PurgeDead();

        lru.Count.ShouldBe(1);
        lru.LiveByAge().ShouldBe(new CadEntity[] { keep });
        lru.TotalBytes.ShouldBe(lru.RecomputeBytes());
        GC.KeepAlive(keep);
    }
}
