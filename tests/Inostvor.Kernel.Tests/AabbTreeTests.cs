using Inostvor.Kernel.Primitives;
using Inostvor.Kernel.Spatial;
using Shouldly;
using Xunit;

namespace Inostvor.Kernel.Tests;

public sealed class AabbTreeTests
{
    [Fact]
    public void PraznoStablo_UpitVracaNista()
    {
        var tree = new AabbTree<int>();
        var results = new List<int>();

        tree.Query(new Aabb(0, 0, 10, 10), results);

        results.ShouldBeEmpty();
        tree.Count.ShouldBe(0);
    }

    [Fact]
    public void Insert_PovecavaCount_ClearResetira()
    {
        var tree = new AabbTree<string>();
        tree.Insert(new Aabb(0, 0, 1, 1), "a");
        tree.Insert(new Aabb(2, 2, 3, 3), "b");

        tree.Count.ShouldBe(2);

        tree.Clear();
        tree.Count.ShouldBe(0);

        var results = new List<string>();
        tree.Query(new Aabb(0, 0, 5, 5), results);
        results.ShouldBeEmpty();
    }

    [Fact]
    public void QueryAabb_VracaSamoPreklapajuce()
    {
        var tree = new AabbTree<string>();
        tree.Insert(new Aabb(0, 0, 1, 1), "lijevo-dolje");
        tree.Insert(new Aabb(5, 5, 6, 6), "desno-gore");
        tree.Insert(new Aabb(0.5, 0.5, 5.5, 5.5), "veliki");

        var results = new List<string>();
        tree.Query(new Aabb(0, 0, 2, 2), results);

        results.ShouldBe(["lijevo-dolje", "veliki"], ignoreOrder: true);
    }

    [Fact]
    public void QueryPoint_UkljucujeRubove()
    {
        var tree = new AabbTree<int>();
        tree.Insert(new Aabb(0, 0, 2, 2), 1);
        tree.Insert(new Aabb(2, 0, 4, 2), 2); // dijele rub x=2
        tree.Insert(new Aabb(10, 10, 11, 11), 3);

        var results = new List<int>();
        tree.Query(new Point2(2, 1), results);

        results.ShouldBe([1, 2], ignoreOrder: true);
    }

    [Fact]
    public void RandomiziranaUsporedba_SBruteForceReferencom()
    {
        // Deterministički seed: rezultati stabla moraju biti IDENTIČNI linearnom skenu.
        var rng = new Random(42);
        var boxes = new List<(Aabb Box, int Id)>();
        var tree = new AabbTree<int>();

        for (var i = 0; i < 300; i++)
        {
            var x = rng.NextDouble() * 100.0;
            var y = rng.NextDouble() * 100.0;
            var w = rng.NextDouble() * 10.0;
            var h = rng.NextDouble() * 10.0;
            var box = new Aabb(x, y, x + w, y + h);
            boxes.Add((box, i));
            tree.Insert(box, i);
        }

        for (var q = 0; q < 30; q++)
        {
            var x = rng.NextDouble() * 100.0;
            var y = rng.NextDouble() * 100.0;
            var area = new Aabb(x, y, x + (rng.NextDouble() * 20.0), y + (rng.NextDouble() * 20.0));

            var expected = boxes.Where(b => b.Box.Intersects(area)).Select(b => b.Id).OrderBy(i => i).ToList();

            var actual = new List<int>();
            tree.Query(area, actual);
            actual.Sort();

            actual.ShouldBe(expected);
        }
    }

    [Fact]
    public void Build_PraznoPolje_PraznoStablo()
    {
        var tree = new AabbTree<int>();
        tree.Insert(new Aabb(0, 0, 1, 1), 99); // postojeći sadržaj se mora zamijeniti

        tree.Build([]);

        tree.Count.ShouldBe(0);
        var results = new List<int>();
        tree.Query(new Aabb(-10, -10, 10, 10), results);
        results.ShouldBeEmpty();
    }

    [Fact]
    public void Build_ZamjenjujePostojeciSadrzaj_ISpremaCount()
    {
        var tree = new AabbTree<string>();
        tree.Insert(new Aabb(0, 0, 1, 1), "staro");

        tree.Build([(new Aabb(0, 0, 1, 1), "a"), (new Aabb(5, 5, 6, 6), "b")]);

        tree.Count.ShouldBe(2);
        var results = new List<string>();
        tree.Query(new Aabb(4, 4, 7, 7), results);
        results.ShouldBe(["b"]);
    }

    [Fact]
    public void Build_RandomiziranaUsporedba_SBruteForceReferencom()
    {
        var rng = new Random(1234);
        var boxes = new List<(Aabb Box, int Id)>();
        for (var i = 0; i < 300; i++)
        {
            var x = rng.NextDouble() * 100.0;
            var y = rng.NextDouble() * 100.0;
            var box = new Aabb(x, y, x + (rng.NextDouble() * 10.0), y + (rng.NextDouble() * 10.0));
            boxes.Add((box, i));
        }

        var tree = new AabbTree<int>();
        tree.Build(boxes);

        for (var q = 0; q < 30; q++)
        {
            var x = rng.NextDouble() * 100.0;
            var y = rng.NextDouble() * 100.0;
            var area = new Aabb(x, y, x + (rng.NextDouble() * 20.0), y + (rng.NextDouble() * 20.0));

            var expected = boxes.Where(b => b.Box.Intersects(area)).Select(b => b.Id).OrderBy(i => i).ToList();

            var actual = new List<int>();
            tree.Query(area, actual);
            actual.Sort();

            actual.ShouldBe(expected);
        }
    }

    [Fact]
    public void Build_PatoloskiLanacSegmenata_KorektanUpit()
    {
        // Regresija za grunf: dugi lanac prostorno-sekvencijalnih sitnih kutija (obris) koji
        // inkrementalni Insert izrodi u O(n²). Build mora dati balansirano stablo i točan upit.
        var items = new List<(Aabb Box, int Id)>();
        for (var i = 0; i < 5000; i++)
        {
            var x = i * 0.1;
            items.Add((new Aabb(x, 0, x + 0.1, 0.01), i));
        }

        var tree = new AabbTree<int>();
        tree.Build(items);
        tree.Count.ShouldBe(5000);

        // Prozor [10, 20) po x → id-jevi 100..199 (kutija i pokriva [i·0.1, i·0.1+0.1]).
        var results = new List<int>();
        tree.Query(new Aabb(10.05, -1, 19.85, 1), results);
        results.ShouldContain(120);
        results.ShouldContain(180);
        results.ShouldNotContain(50);
        results.ShouldNotContain(400);
    }

    [Fact]
    public void DegeneriraneKutije_VodoravneLinije_RadeIspravno()
    {
        // Kutije nulte visine (vodoravni segmenti) — perimetar-heuristika ih mora podnijeti.
        var tree = new AabbTree<int>();
        for (var i = 0; i < 20; i++)
        {
            tree.Insert(new Aabb(0, i, 10, i), i);
        }

        var results = new List<int>();
        tree.Query(new Aabb(3, 4.5, 5, 7.5), results);

        results.ShouldBe([5, 6, 7], ignoreOrder: true);
    }
}
