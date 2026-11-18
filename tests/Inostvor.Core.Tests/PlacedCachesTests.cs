using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// Korak 1+2 optimizacije povlačenja: <see cref="PlacedContourCache"/> (stabilne instance kontura po poziciji) i
/// <see cref="PlacedMetalCache"/> (metal pozicije + dijeljeni LOKALNI indeks). Predmemorije nisu izvor istine, pa je svaka
/// tvrdnja ili o identitetu/invalidaciji, ili o ISTOM ishodu kao nepredmemorirani put i referentna dvostruka petlja.
/// </summary>
public sealed class PlacedCachesTests
{
    private static readonly Guid Lim = Guid.NewGuid();

    // ---- PlacedContourCache --------------------------------------------------------------------------------------

    [Fact]
    public void Konture_NepromijenjenaPozicija_IsteInstancePoSvakojObnovi()
    {
        var cache = new PlacedContourCache();
        var geom = Geometrija();
        var p = Poz(geom.Id, 10, 20);

        var prvi = cache.Get(p, geom.Konture);
        cache.Prune();
        var drugi = cache.Get(p, geom.Konture);
        cache.Prune();
        var treci = cache.Get(p with { BoundingBox = new Aabb(0, 0, 1, 1), LockedByUser = true }, geom.Konture);

        drugi.ShouldBeSameAs(prvi);
        treci.ShouldBeSameAs(prvi, "BoundingBox/zaključanost ne ulaze u transformirane konture");
        for (var i = 0; i < prvi.Count; i++)
        {
            drugi[i].ShouldBeSameAs(prvi[i]);
        }

        cache.ConstructedContourCount.ShouldBe(geom.Konture.Count);
    }

    [Fact]
    public void Konture_PomakJednogKomada_NeDirajOstale()
    {
        var cache = new PlacedContourCache();
        var geom = Geometrija();
        var pozicije = Enumerable.Range(0, 6).Select(i => Poz(geom.Id, i * 150, 0)).ToList();

        var prije = pozicije.Select(p => cache.Get(p, geom.Konture)).ToList();
        cache.Prune();
        var izgradjenoPrije = cache.ConstructedContourCount;

        pozicije[3] = pozicije[3] with { Position = new Point2(463.5, 12.25) };
        var poslije = pozicije.Select(p => cache.Get(p, geom.Konture)).ToList();
        cache.Prune();

        for (var i = 0; i < pozicije.Count; i++)
        {
            if (i == 3)
            {
                poslije[i].ShouldNotBeSameAs(prije[i]);
            }
            else
            {
                poslije[i].ShouldBeSameAs(prije[i]);
            }
        }

        (cache.ConstructedContourCount - izgradjenoPrije).ShouldBe(geom.Konture.Count, "samo kontura pomaknutog komada");
    }

    [Theory]
    [InlineData(0.0, MirrorMode.None, 90.0, MirrorMode.None)]
    [InlineData(0.0, MirrorMode.None, 0.0, MirrorMode.Horizontal)]
    [InlineData(90.0, MirrorMode.None, 37.5, MirrorMode.Vertical)]
    public void Konture_RotacijaIZrcaljenje_InvalidirajISuIstoKaoReferenca(double rotA, MirrorMode mA, double rotB, MirrorMode mB)
    {
        var cache = new PlacedContourCache();
        var geom = Geometrija();
        var a = Poz(geom.Id, 30, 40) with { RotationDegrees = rotA, Mirror = mA };
        var b = a with { RotationDegrees = rotB, Mirror = mB };

        var ra = cache.Get(a, geom.Konture);
        var rb = cache.Get(b, geom.Konture);

        rb.ShouldNotBeSameAs(ra);
        IstoKaoReferenca(ra, a, geom.Konture);
        IstoKaoReferenca(rb, b, geom.Konture);
    }

    [Fact]
    public void Konture_NovaGeometrijaDijela_Invalidira()
    {
        var cache = new PlacedContourCache();
        var stara = Geometrija();
        var p = Poz(stara.Id, 5, 5);
        var prije = cache.Get(p, stara.Konture);

        var nova = Geometrija(sirina: 130);   // nova lista kontura = ponovno obrađen dio
        var poslije = cache.Get(p, nova.Konture);

        poslije.ShouldNotBeSameAs(prije);
        IstoKaoReferenca(poslije, p, nova.Konture);
    }

    [Fact]
    public void Konture_ObrisanaPozicija_NijeZadrzana()
    {
        var cache = new PlacedContourCache();
        var geom = Geometrija();
        var a = Poz(geom.Id, 0, 0);
        var b = Poz(geom.Id, 200, 0);

        cache.Get(a, geom.Konture);
        cache.Get(b, geom.Konture);
        cache.Prune();
        cache.Count.ShouldBe(2);

        cache.Get(a, geom.Konture);   // b je obrisana
        cache.Prune();
        cache.Count.ShouldBe(1);

        cache.Clear();
        cache.Count.ShouldBe(0);
    }

    // ---- PlacedMetalCache: identitet i invalidacija ----------------------------------------------------------------

    [Fact]
    public void Metal_NepromijenjenaPozicija_IstaInstancaIBezNoveIzgradnje()
    {
        var cache = new PlacedMetalCache();
        var geom = Geometrija();
        var p = Poz(geom.Id, 10, 10);

        var prvi = cache.Get(p, geom.Konture);
        cache.Prune();
        var drugi = cache.Get(p with { LockedByUser = true }, geom.Konture);
        cache.Prune();

        drugi.ShouldBeSameAs(prvi);
        cache.MetalBuiltCount.ShouldBe(1);
    }

    [Fact]
    public void Metal_PomakJednogKomada_NeGradiOstale_ILokalnoStabloSeDijeli()
    {
        var cache = new PlacedMetalCache();
        var geom = Geometrija();
        var pozicije = Enumerable.Range(0, 5).Select(i => Poz(geom.Id, i * 60, 0)).ToList();   // bliski komadi: sudari

        var metali = pozicije.Select(p => cache.Get(p, geom.Konture)).ToList();
        cache.Prune();
        SviParovi(metali);
        cache.MetalBuiltCount.ShouldBe(5);
        cache.IndexCount.ShouldBe(1, "isti dio, ista rotacija i zrcaljenje → jedan lokalni indeks");
        cache.TotalTreesBuilt.ShouldBe(1);
        metali.ShouldAllBe(m => m.KoristiLokalniIndeks);

        // Gesta: jedan komad se pomiče kroz više položaja; ostali ostaju ISTE instance, stablo se ne gradi ponovno.
        var ostali = metali.ToList();
        for (var korak = 1; korak <= 12; korak++)
        {
            pozicije[2] = pozicije[2] with { Position = new Point2(120 + (korak * 7.3), korak * 3.1) };
            var obnovljeno = pozicije.Select(p => cache.Get(p, geom.Konture)).ToList();
            cache.Prune();

            for (var i = 0; i < obnovljeno.Count; i++)
            {
                if (i != 2)
                {
                    obnovljeno[i].ShouldBeSameAs(ostali[i]);
                }
            }

            SviParovi(obnovljeno);
        }

        cache.MetalBuiltCount.ShouldBe(5 + 12, "po koraku samo pomaknuti komad");
        cache.TotalTreesBuilt.ShouldBe(1, "pomak ne gradi novo stablo");
    }

    [Fact]
    public void Metal_PromjenaRotacije_NoviMetalINovoStablo_IstiRezultatKaoReferenca()
    {
        var cache = new PlacedMetalCache();
        var geom = Geometrija();
        var drugi = Poz(geom.Id, 80, 10);
        var susjed = cache.Get(drugi, geom.Konture);

        var p = Poz(geom.Id, 0, 0);
        var m0 = cache.Get(p, geom.Konture);
        var m90 = cache.Get(p with { RotationDegrees = 90 }, geom.Konture);

        m90.ShouldNotBeSameAs(m0);
        cache.IndexCount.ShouldBe(2, "rotacija je dio ključa lokalnog indeksa");

        foreach (var rot in new[] { 0.0, 90.0 })
        {
            var pr = p with { RotationDegrees = rot };
            var vrijednosti = (cache.Get(pr, geom.Konture), PlacedMetal.From(pr, geom.Konture));
            Paritet(vrijednosti.Item1, susjed, PlacedMetal.From(drugi, geom.Konture), vrijednosti.Item2);
        }
    }

    [Fact]
    public void Metal_NovaGeometrijaDijela_InvalidiraIPrunaStaroStablo()
    {
        var cache = new PlacedMetalCache();
        var stara = Geometrija();
        var p = Poz(stara.Id, 0, 0);
        var prije = cache.Get(p, stara.Konture);
        cache.Prune();

        var nova = Geometrija(sirina: 260);
        var poslije = cache.Get(p, nova.Konture);
        cache.Prune();

        poslije.ShouldNotBeSameAs(prije);
        poslije.Bounds.Width.ShouldBeGreaterThan(prije.Bounds.Width);
        cache.IndexCount.ShouldBe(1, "indeks stare geometrije nije zadržan");
        cache.MetalCount.ShouldBe(1);
    }

    [Fact]
    public void Metal_ObrisanaPozicija_NijeZadrzana()
    {
        var cache = new PlacedMetalCache();
        var geom = Geometrija();
        var a = Poz(geom.Id, 0, 0);
        var b = Poz(geom.Id, 300, 0);

        cache.Get(a, geom.Konture);
        cache.Get(b, geom.Konture);
        cache.Prune();
        cache.MetalCount.ShouldBe(2);

        cache.Get(a, geom.Konture);
        cache.Prune();
        cache.MetalCount.ShouldBe(1);

        cache.Get(a, geom.Konture);
        cache.Prune();
        cache.Clear();
        cache.MetalCount.ShouldBe(0);
        cache.IndexCount.ShouldBe(0);
    }

    // ---- Paritet: lokalni indeks ≡ nepredmemorirani put ≡ referentna dvostruka petlja -----------------------------

    [Theory]
    [InlineData(0.0, MirrorMode.None)]
    [InlineData(90.0, MirrorMode.None)]
    [InlineData(37.5, MirrorMode.None)]
    [InlineData(0.0, MirrorMode.Horizontal)]
    [InlineData(90.0, MirrorMode.Vertical)]
    [InlineData(211.0, MirrorMode.Horizontal)]
    public void Paritet_PredstavnickiOblici_IshodIsti(double rotacija, MirrorMode zrcalo)
    {
        var cache = new PlacedMetalCache();
        var oblici = new[] { Geometrija(), Prsten(), Konkavni(), Geometrija(sirina: 90) };
        var rnd = new Random(20260514);

        for (var korak = 0; korak < 160; korak++)
        {
            var a = oblici[rnd.Next(oblici.Length)];
            var b = oblici[rnd.Next(oblici.Length)];
            var pa = Poz(a.Id, rnd.NextDouble() * 300, rnd.NextDouble() * 300) with { RotationDegrees = rotacija, Mirror = zrcalo };
            var pb = Poz(b.Id, rnd.NextDouble() * 300, rnd.NextDouble() * 300) with { RotationDegrees = (rotacija + 90.0) % 360.0, Mirror = MirrorMode.None };

            Paritet(cache.Get(pa, a.Konture), cache.Get(pb, b.Konture), PlacedMetal.From(pb, b.Konture), PlacedMetal.From(pa, a.Konture));
            cache.Prune();
        }
    }

    [Fact]
    public void Paritet_Dodir_KolinearniBrid_ILukoviURupi_IshodIsti()
    {
        var cache = new PlacedMetalCache();
        var kvadrat = Geometrija(sirina: 100, visina: 100);
        var prsten = Prsten();

        var parovi = new (Placement A, GeometrijaDijela GA, Placement B, GeometrijaDijela GB)[]
        {
            (Poz(kvadrat.Id, 0, 0), kvadrat, Poz(kvadrat.Id, 100, 0), kvadrat),          // zajednički brid
            (Poz(kvadrat.Id, 0, 0), kvadrat, Poz(kvadrat.Id, 100, 100), kvadrat),        // dodir u kutu
            (Poz(kvadrat.Id, 0, 0), kvadrat, Poz(kvadrat.Id, 100.0000005, 0), kvadrat),  // unutar tolerancije
            (Poz(kvadrat.Id, 0, 0), kvadrat, Poz(kvadrat.Id, 100.00001, 0), kvadrat),    // tik izvan tolerancije
            (Poz(prsten.Id, 0, 0), prsten, Poz(kvadrat.Id, 20, 20), kvadrat),            // komad na prstenu
            (Poz(prsten.Id, 0, 0), prsten, Poz(prsten.Id, 120, 0), prsten),              // lukovi, razmak
        };

        foreach (var (a, ga, b, gb) in parovi)
        {
            Paritet(cache.Get(a, ga.Konture), cache.Get(b, gb.Konture), PlacedMetal.From(b, gb.Konture), PlacedMetal.From(a, ga.Konture));
        }
    }

    [Fact]
    public void Paritet_ViseUzastopnihPomaka_KrajGeste_IRotacija_IshodIstiUSvakomKoraku()
    {
        var cache = new PlacedMetalCache();
        var geom = Konkavni();
        var pozicije = new List<Placement>
        {
            Poz(geom.Id, 0, 0), Poz(geom.Id, 90, 0), Poz(geom.Id, 0, 90), Poz(geom.Id, 90, 90),
        };
        var rnd = new Random(77);

        for (var korak = 0; korak < 40; korak++)
        {
            // pomak ILI rotacija (zadnji korak = „kraj geste": ista pozicija ponovno obnovljena)
            if (korak % 10 == 9)
            {
                pozicije[1] = pozicije[1] with { RotationDegrees = (pozicije[1].RotationDegrees + 90.0) % 360.0 };
            }
            else if (korak < 39)
            {
                pozicije[1] = pozicije[1] with { Position = new Point2(rnd.NextDouble() * 140, rnd.NextDouble() * 140) };
            }

            var metali = pozicije.Select(p => cache.Get(p, geom.Konture)).ToList();
            var svjeze = pozicije.Select(p => PlacedMetal.From(p, geom.Konture)).ToList();
            cache.Prune();

            for (var i = 0; i < metali.Count; i++)
            {
                for (var j = i + 1; j < metali.Count; j++)
                {
                    Paritet(metali[i], metali[j], svjeze[j], svjeze[i]);
                }
            }
        }
    }

    // ---- pomoćno ------------------------------------------------------------------------------------------------------

    private static void SviParovi(List<PlacedMetal> metali)
    {
        for (var i = 0; i < metali.Count; i++)
        {
            for (var j = i + 1; j < metali.Count; j++)
            {
                metali[i].Overlaps(metali[j]).ShouldBe(metali[i].OverlapsReferentno(metali[j]));
            }
        }
    }

    /// <summary>
    /// <paramref name="a"/> i <paramref name="b"/> iz predmemorije (lokalni indeks); <paramref name="svjezB"/>/<paramref name="svjezA"/>
    /// su ISTI komadi izgrađeni bez predmemorije (stari put). Ishodi moraju biti jednaki, uključujući TOČNU udaljenost.
    /// </summary>
    private static void Paritet(PlacedMetal a, PlacedMetal b, PlacedMetal svjezB, PlacedMetal svjezA)
    {
        var referenca = a.OverlapsReferentno(b);
        a.Overlaps(b).ShouldBe(referenca, "lokalni indeks ≠ referentna petlja");
        b.Overlaps(a).ShouldBe(referenca, "simetrija");
        svjezA.Overlaps(svjezB).ShouldBe(referenca, "nepredmemorirani put ≠ referenca");

        if (!referenca)
        {
            foreach (var limit in new[] { 2.0, 12.5, 400.0 })
            {
                var d = a.MinimumDistance(b, limit);
                d.ShouldBe(svjezA.MinimumDistance(svjezB, limit), "MinimumDistance: lokalni indeks ≠ stari put");
                b.MinimumDistance(a, limit).ShouldBe(svjezB.MinimumDistance(svjezA, limit));
            }
        }
    }

    private static void IstoKaoReferenca(IReadOnlyList<Contour> rezultat, Placement p, IReadOnlyList<Contour> izvor)
    {
        var t = new PlacementTransform(p);
        rezultat.Count.ShouldBe(izvor.Count);
        for (var i = 0; i < izvor.Count; i++)
        {
            var ocekivana = t.Apply(izvor[i]);
            rezultat[i].Id.ShouldBe(ocekivana.Id);
            rezultat[i].Kind.ShouldBe(ocekivana.Kind);
            rezultat[i].Polyline.Count.ShouldBe(ocekivana.Polyline.Count);
            for (var s = 0; s < ocekivana.Polyline.Count; s++)
            {
                rezultat[i].Polyline[s].StartPoint.ShouldBe(ocekivana.Polyline[s].StartPoint);
                rezultat[i].Polyline[s].EndPoint.ShouldBe(ocekivana.Polyline[s].EndPoint);
            }
        }
    }

    private static Placement Poz(Guid partId, double x, double y)
        => new() { PartId = partId, SheetId = Lim, Position = new Point2(x, y) };

    private sealed record GeometrijaDijela(Guid Id, IReadOnlyList<Contour> Konture);

    /// <summary>Pravokutnik s okruglom rupom (lukovi) — svaka poziva gradi NOVU listu (= ponovno obrađena geometrija).</summary>
    private static GeometrijaDijela Geometrija(double sirina = 100, double visina = 60)
    {
        var rupa = new Contour(
            2,
            new Polyline2(new ISegment[]
            {
                new ArcSeg(new Point2(sirina / 2, visina / 2), 10, 0.0, Math.PI),
                new ArcSeg(new Point2(sirina / 2, visina / 2), 10, Math.PI, Math.PI),
            }),
            "TEST",
            ContourKind.Hole,
            closedByTolerance: false);
        return new GeometrijaDijela(Guid.NewGuid(), [Poligon(ContourKind.Outer, (0, 0), (sirina, 0), (sirina, visina), (0, visina)), rupa]);
    }

    private static GeometrijaDijela Prsten()
    {
        var c = new Point2(50, 50);
        Contour Krug(double r, ContourKind k) => new(
            1, new Polyline2(new ISegment[] { new ArcSeg(c, r, 0.0, Math.PI), new ArcSeg(c, r, Math.PI, Math.PI) }), "TEST", k, closedByTolerance: false);
        return new GeometrijaDijela(Guid.NewGuid(), [Krug(50, ContourKind.Outer), Krug(30, ContourKind.Hole)]);
    }

    private static GeometrijaDijela Konkavni()
        => new(Guid.NewGuid(), [Poligon(ContourKind.Outer, (0, 0), (100, 0), (100, 30), (30, 30), (30, 100), (0, 100))]);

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
