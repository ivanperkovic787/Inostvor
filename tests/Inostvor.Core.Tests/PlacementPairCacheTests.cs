using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// <see cref="PlacementPairCache"/> mora dati ISTE oznake kolizije i razmaka kao referentna puna dvostruka petlja
/// (staro ponašanje <c>RebuildPlacements</c>), uz računanje samo parova s promijenjenim komadom.
/// </summary>
public sealed class PlacementPairCacheTests
{
    private const double Tol = 0.1;
    private static readonly Guid Lim = Guid.NewGuid();

    // ---- referentni oracle: staro ponašanje (sve parove, i < j) -------------------------------------------------

    private static (bool[] Collides, bool[] Spacing) Referenca(IReadOnlyList<PlacedMetal> m, double razmak)
    {
        var collides = new bool[m.Count];
        var parovi = new HashSet<(int, int)>();
        for (var i = 0; i < m.Count; i++)
        {
            for (var j = i + 1; j < m.Count; j++)
            {
                if (m[i].Overlaps(m[j]))
                {
                    collides[i] = true;
                    collides[j] = true;
                    parovi.Add((i, j));
                }
            }
        }

        var spacing = new bool[m.Count];
        if (razmak > Tol)
        {
            var prag = razmak - Tol;
            for (var i = 0; i < m.Count; i++)
            {
                for (var j = i + 1; j < m.Count; j++)
                {
                    if (parovi.Contains((i, j)) || !m[i].Bounds.Intersects(m[j].Bounds, razmak))
                    {
                        continue;
                    }

                    if (m[i].MinimumDistance(m[j], razmak) < prag)
                    {
                        spacing[i] = true;
                        spacing[j] = true;
                    }
                }
            }
        }

        return (collides, spacing);
    }

    private static (bool[] Collides, bool[] Spacing) Novo(PlacementPairCache cache, IReadOnlyList<PlacedMetal> m, double razmak)
        => cache.Analyze(m, razmak > Tol ? razmak : 0.0, razmak - Tol);

    private static void IstoKaoReferenca(PlacementPairCache cache, IReadOnlyList<PlacedMetal> m, double razmak, string kontekst)
    {
        var (rc, rs) = Referenca(m, razmak);
        var (nc, ns) = Novo(cache, m, razmak);
        nc.ShouldBe(rc, $"kolizija: {kontekst}");
        ns.ShouldBe(rs, $"razmak: {kontekst}");
    }

    // ---- scenariji ---------------------------------------------------------------------------------------------

    private sealed class Scena
    {
        public List<Placement> Poz { get; } = [];

        public Dictionary<Guid, IReadOnlyList<Contour>> Geom { get; } = [];

        public PlacedMetalCache Metal { get; } = new();

        public List<PlacedMetal> Metali()
        {
            var r = new List<PlacedMetal>();
            foreach (var p in Poz)
            {
                r.Add(Metal.Get(p, Geom[p.PartId]));
            }

            Metal.Prune();
            return r;
        }
    }

    private static Scena Raspored(int n, double korak)
    {
        var s = new Scena();
        var geoms = new[] { Pravokutnik(100, 60), Rupa(), Prsten(), Konkavni() };
        var ids = new Guid[geoms.Length];
        for (var g = 0; g < geoms.Length; g++)
        {
            ids[g] = Guid.NewGuid();
            s.Geom[ids[g]] = geoms[g];
        }

        for (var i = 0; i < n; i++)
        {
            var pid = ids[i % ids.Length];
            s.Poz.Add(new Placement { PartId = pid, SheetId = Lim, Position = new Point2((i % 4) * korak, (i / 4) * korak) });
        }

        return s;
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(5.0)]
    [InlineData(0.15)]
    public void BezKolizija_IstoKaoReferenca(double razmak)
    {
        var s = Raspored(12, 400);
        var cache = new PlacementPairCache();
        IstoKaoReferenca(cache, s.Metali(), razmak, "prvi");
        var (c, _) = Novo(cache, s.Metali(), razmak);
        c.ShouldAllBe(x => !x);
    }

    [Fact]
    public void Povlacenje_JedanKomad_RacunaSamoNjegoveParove()
    {
        var s = Raspored(12, 150);
        var cache = new PlacementPairCache();
        IstoKaoReferenca(cache, s.Metali(), 5.0, "početno");
        cache.LastOverlapPairsComputed.ShouldBe(12 * 11 / 2);

        for (var k = 0; k < 6; k++)
        {
            s.Poz[3] = s.Poz[3] with { Position = new Point2(s.Poz[3].Position.X + 37.5, s.Poz[3].Position.Y + 11.25) };
            IstoKaoReferenca(cache, s.Metali(), 5.0, $"pomak {k}");
            cache.LastOverlapPairsComputed.ShouldBe(11, "samo parovi pomaknutog komada: n-1");
        }
    }

    [Fact]
    public void NepromijenjenaScena_NemaNovihProracuna()
    {
        var s = Raspored(10, 120);
        var cache = new PlacementPairCache();
        IstoKaoReferenca(cache, s.Metali(), 3.0, "prvi");
        IstoKaoReferenca(cache, s.Metali(), 3.0, "drugi");
        cache.LastOverlapPairsComputed.ShouldBe(0);
        cache.LastSpacingPairsComputed.ShouldBe(0);
    }

    [Fact]
    public void JednaIViseKolizija_IDodir()
    {
        var s = Raspored(8, 400);
        var cache = new PlacementPairCache();
        IstoKaoReferenca(cache, s.Metali(), 0.0, "razmaknuti");

        // Preklop: komad 1 na komad 0.
        s.Poz[1] = s.Poz[1] with { Position = s.Poz[0].Position + new Vector2(30, 20) };
        IstoKaoReferenca(cache, s.Metali(), 0.0, "jedna kolizija");
        Novo(cache, s.Metali(), 0.0).Collides.Count(x => x).ShouldBeGreaterThanOrEqualTo(2);

        // Još jedan komad na isto mjesto → više kolizija.
        s.Poz[2] = s.Poz[2] with { Position = s.Poz[0].Position + new Vector2(40, 10) };
        IstoKaoReferenca(cache, s.Metali(), 0.0, "više kolizija");

        // Točan dodir: komad 4 (pravokutnik 100×60) uz desni rub komada 0 (pravokutnik 100×60).
        s.Poz[1] = s.Poz[1] with { Position = new Point2(900, 900) };
        s.Poz[2] = s.Poz[2] with { Position = new Point2(900, 1200) };
        s.Poz[4] = s.Poz[4] with { Position = s.Poz[0].Position + new Vector2(100, 0) };
        IstoKaoReferenca(cache, s.Metali(), 0.0, "dodir granica");
        Novo(cache, s.Metali(), 0.0).Collides[0].ShouldBeTrue("dodir se računa kao kolizija");

        // Rastavljanje.
        s.Poz[4] = s.Poz[4] with { Position = s.Poz[0].Position + new Vector2(100.5, 0) };
        IstoKaoReferenca(cache, s.Metali(), 0.0, "razdvojeno");
    }

    [Theory]
    [InlineData(2.0)]
    [InlineData(10.0)]
    public void RazmakIPromjenaRazmaka_IstoKaoReferenca(double razmak)
    {
        var s = Raspored(8, 400);
        var cache = new PlacementPairCache();
        IstoKaoReferenca(cache, s.Metali(), razmak, "početno");

        // Komad 4 na razmaku 5 mm od komada 0 (pravokutnici 100 mm).
        s.Poz[4] = s.Poz[4] with { Position = s.Poz[0].Position + new Vector2(105, 0) };
        IstoKaoReferenca(cache, s.Metali(), razmak, "razmak 5");

        s.Poz[4] = s.Poz[4] with { Position = s.Poz[0].Position + new Vector2(101.5, 0) };
        IstoKaoReferenca(cache, s.Metali(), razmak, "razmak 1,5");

        // Promjena razmaka lima uz iste komade: preneseni razmak se NE smije koristiti.
        IstoKaoReferenca(cache, s.Metali(), 0.0, "razmak isključen");
        IstoKaoReferenca(cache, s.Metali(), razmak * 2, "razmak udvostručen");
        IstoKaoReferenca(cache, s.Metali(), razmak, "razmak vraćen");
    }

    [Theory]
    [InlineData(90.0, MirrorMode.None)]
    [InlineData(0.0, MirrorMode.Horizontal)]
    [InlineData(37.5, MirrorMode.Vertical)]
    [InlineData(180.0, MirrorMode.Horizontal)]
    public void RotacijeIZrcaljenja_IstoKaoReferenca(double rot, MirrorMode mirror)
    {
        var s = Raspored(12, 120);
        var cache = new PlacementPairCache();
        IstoKaoReferenca(cache, s.Metali(), 4.0, "početno");

        for (var i = 0; i < s.Poz.Count; i += 3)
        {
            s.Poz[i] = s.Poz[i] with { RotationDegrees = rot, Mirror = mirror };
            IstoKaoReferenca(cache, s.Metali(), 4.0, $"rotacija komada {i}");
        }
    }

    [Fact]
    public void ViseIstodobnoPromijenjenihKomada_IstoKaoReferenca()
    {
        var s = Raspored(12, 140);
        var cache = new PlacementPairCache();
        IstoKaoReferenca(cache, s.Metali(), 6.0, "početno");

        foreach (var idx in new[] { 1, 5, 6 })
        {
            s.Poz[idx] = s.Poz[idx] with { Position = s.Poz[idx].Position + new Vector2(60, 35) };
        }

        IstoKaoReferenca(cache, s.Metali(), 6.0, "tri istodobno");
        cache.LastOverlapPairsComputed.ShouldBeLessThan(12 * 11 / 2);

        for (var i = 0; i < s.Poz.Count; i++)
        {
            s.Poz[i] = s.Poz[i] with { Position = s.Poz[i].Position + new Vector2(3, -2) };
        }

        IstoKaoReferenca(cache, s.Metali(), 6.0, "svi istodobno");
    }

    [Fact]
    public void DodavanjeBrisanjeIPromjenaRedoslijeda_IstoKaoReferenca()
    {
        var s = Raspored(10, 130);
        var cache = new PlacementPairCache();
        IstoKaoReferenca(cache, s.Metali(), 4.0, "početno");

        // Brisanje usred popisa (indeksi se pomiču).
        s.Poz.RemoveAt(4);
        IstoKaoReferenca(cache, s.Metali(), 4.0, "brisanje");

        // Dodavanje na kraj i na sredinu.
        s.Poz.Add(s.Poz[0] with { Id = Guid.NewGuid(), Position = new Point2(10, 10) });
        IstoKaoReferenca(cache, s.Metali(), 4.0, "dodavanje na kraj");
        s.Poz.Insert(2, s.Poz[1] with { Id = Guid.NewGuid(), Position = new Point2(20, 20) });
        IstoKaoReferenca(cache, s.Metali(), 4.0, "umetanje");

        // Promjena redoslijeda (npr. strategija redoslijeda rezanja) — prijenos se mora odbaciti, ne pogriješiti.
        s.Poz.Reverse();
        IstoKaoReferenca(cache, s.Metali(), 4.0, "obrnut redoslijed");
        var (a, b) = (s.Poz[1], s.Poz[5]);
        s.Poz[1] = b;
        s.Poz[5] = a;
        IstoKaoReferenca(cache, s.Metali(), 4.0, "zamjena dvaju");

        // Prazan i jedan komad.
        IstoKaoReferenca(cache, [], 4.0, "prazno");
        IstoKaoReferenca(cache, s.Metali().Take(1).ToList(), 4.0, "jedan");
    }

    [Fact]
    public void Nasumicno_UzastopniPomaci_IstoKaoReferenca()
    {
        foreach (var seed in new[] { 1, 7, 42 })
        {
            var rnd = new Random(seed);
            var s = Raspored(14, 110);
            var cache = new PlacementPairCache();
            var razmak = new[] { 0.0, 2.0, 5.0 }[seed % 3];
            IstoKaoReferenca(cache, s.Metali(), razmak, $"seed {seed} početno");

            for (var korak = 0; korak < 60; korak++)
            {
                var broj = rnd.Next(1, 4);
                for (var k = 0; k < broj; k++)
                {
                    var i = rnd.Next(s.Poz.Count);
                    var p = s.Poz[i];
                    s.Poz[i] = rnd.Next(5) switch
                    {
                        0 => p with { RotationDegrees = new[] { 0.0, 90.0, 180.0, 270.0, 33.3 }[rnd.Next(5)] },
                        1 => p with { Mirror = (MirrorMode)rnd.Next(0, 3) },
                        _ => p with { Position = new Point2(rnd.NextDouble() * 500, rnd.NextDouble() * 400) },
                    };
                }

                IstoKaoReferenca(cache, s.Metali(), razmak, $"seed {seed} korak {korak}");
            }
        }
    }

    // ---- komad u rupi: manji prag razmaka (nestedSpacingThreshold) -----------------------------------------------

    /// <summary>Prsten (vanjski r=50, rupa r=30) i kvadrat 40×40 u sredini rupe: razmak do ruba rupe je ≈ 1,72 mm.</summary>
    private static List<PlacedMetal> PrstenIKomadURupi()
    {
        var s = new Scena();
        var prsten = Guid.NewGuid();
        var kvadrat = Guid.NewGuid();
        s.Geom[prsten] = Prsten();
        s.Geom[kvadrat] = Pravokutnik(40, 40);
        s.Poz.Add(new Placement { PartId = prsten, SheetId = Lim, Position = new Point2(0, 0) });
        s.Poz.Add(new Placement { PartId = kvadrat, SheetId = Lim, Position = new Point2(30, 30) });
        return s.Metali();
    }

    [Fact]
    public void KomadURupi_BezNestedPraga_PunPragOznacavaPovredu()
    {
        var m = PrstenIKomadURupi();
        var (c, sp) = new PlacementPairCache().Analyze(m, 5.0, 4.9);

        c.ShouldAllBe(x => !x);
        sp.ShouldAllBe(x => x);
    }

    [Fact]
    public void KomadURupi_ManjiNestedPrag_NemaPovrede()
    {
        var m = PrstenIKomadURupi();
        var (c, sp) = new PlacementPairCache().Analyze(m, 5.0, 4.9, nestedSpacingThreshold: 1.0);

        c.ShouldAllBe(x => !x);
        sp.ShouldAllBe(x => !x);
    }

    [Fact]
    public void KomadURupi_NestedPragVeciOdPunog_VrijediManji()
    {
        var m = PrstenIKomadURupi();
        var (_, sp) = new PlacementPairCache().Analyze(m, 5.0, 1.0, nestedSpacingThreshold: 10.0);

        sp.ShouldAllBe(x => !x);
    }

    [Fact]
    public void PromjenaNestedPraga_PonovnoRacunaIBezPrijenosaStarogRezultata()
    {
        var m = PrstenIKomadURupi();
        var cache = new PlacementPairCache();

        cache.Analyze(m, 5.0, 4.9).Spacing.ShouldAllBe(x => x);

        var (_, nested) = cache.Analyze(m, 5.0, 4.9, nestedSpacingThreshold: 1.0);
        nested.ShouldAllBe(x => !x);
        cache.LastSpacingPairsComputed.ShouldBe(1, "prag se promijenio: parovi se računaju iznova, ne prenose");

        var (_, natrag) = cache.Analyze(m, 5.0, 4.9);
        natrag.ShouldAllBe(x => x);
    }

    // ---- pomoćno ------------------------------------------------------------------------------------------------

    private static List<Contour> Pravokutnik(double w, double h)
        => [Poligon(ContourKind.Outer, (0, 0), (w, 0), (w, h), (0, h))];

    private static List<Contour> Rupa()
    {
        var rupa = new Contour(
            2,
            new Polyline2(new ISegment[]
            {
                new ArcSeg(new Point2(50, 30), 10, 0.0, Math.PI),
                new ArcSeg(new Point2(50, 30), 10, Math.PI, Math.PI),
            }),
            "TEST",
            ContourKind.Hole,
            closedByTolerance: false);
        return [Poligon(ContourKind.Outer, (0, 0), (100, 0), (100, 60), (0, 60)), rupa];
    }

    private static List<Contour> Prsten()
    {
        var c = new Point2(50, 50);
        Contour Krug(double r, ContourKind k) => new(
            1, new Polyline2(new ISegment[] { new ArcSeg(c, r, 0.0, Math.PI), new ArcSeg(c, r, Math.PI, Math.PI) }), "TEST", k, closedByTolerance: false);
        return [Krug(50, ContourKind.Outer), Krug(30, ContourKind.Hole)];
    }

    private static List<Contour> Konkavni()
        => [Poligon(ContourKind.Outer, (0, 0), (100, 0), (100, 30), (30, 30), (30, 100), (0, 100))];

    private static Contour Poligon(ContourKind kind, params (double X, double Y)[] tocke)
    {
        var segmenti = new List<ISegment>(tocke.Length);
        for (var i = 0; i < tocke.Length; i++)
        {
            var a = tocke[i];
            var b = tocke[(i + 1) % tocke.Length];
            segmenti.Add(new LineSeg(new Point2(a.X, a.Y), new Point2(b.X, b.Y)));
        }

        return new Contour(1, new Polyline2(segmenti), "TEST", kind, closedByTolerance: false);
    }
}
