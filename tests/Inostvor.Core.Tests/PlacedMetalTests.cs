using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// H2: <see cref="PlacedMetal.Overlaps"/> — preklapanje STVARNOG METALA dvaju postavljenih komada (odluke H1:
/// dodir = kolizija, tolerancija Kernela, rupa = slobodan prostor). Svaka tvrdnja provjerava i simetriju.
/// </summary>
public sealed class PlacedMetalTests
{
    private static readonly Guid Lim = Guid.NewGuid();

    // ---- Preklapanje, razmak, dodir --------------------------------------------------------------------------

    [Fact]
    public void Preklapanje_JeKolizija()
        => Sudar(Komad([Pravokutnik(0, 0, 100, 60)]), Komad([Pravokutnik(0, 0, 100, 60)], 50, 0)).ShouldBeTrue();

    [Fact]
    public void RazmakIzmedju_NijeKolizija()
        => Sudar(Komad([Pravokutnik(0, 0, 100, 60)]), Komad([Pravokutnik(0, 0, 100, 60)], 105, 0)).ShouldBeFalse();

    [Fact]
    public void DodirUKutu_JeKolizija()
        => Sudar(Komad([Pravokutnik(0, 0, 100, 60)]), Komad([Pravokutnik(0, 0, 100, 60)], 100, 60)).ShouldBeTrue();

    /// <summary>Kolinearni zajednički brid cijelom duljinom (poznato ograničenje: kolinearne linije vraćaju 0 presjeka).</summary>
    [Fact]
    public void KolinearniBrid_CijeliBrid_JeKolizija()
        => Sudar(Komad([Pravokutnik(0, 0, 100, 60)]), Komad([Pravokutnik(0, 0, 100, 60)], 100, 0)).ShouldBeTrue();

    /// <summary>Kraći komad priljubljen uz sredinu brida — zajednički brid samo djelomično.</summary>
    [Fact]
    public void KolinearniBrid_Djelomicno_JeKolizija()
        => Sudar(Komad([Pravokutnik(0, 0, 100, 60)]), Komad([Pravokutnik(0, 0, 100, 40)], 100, 10)).ShouldBeTrue();

    /// <summary>Konkavni oblik (L): okviri se sijeku, metal ne — upravo slučaj koji je gabaritna provjera bojila crveno.</summary>
    [Fact]
    public void KonkavniOblik_OkviriSeSijekuMetalNe_NijeKolizija()
    {
        var slovoL = Komad([Poligon((0, 0), (100, 0), (100, 30), (30, 30), (30, 100), (0, 100))]);
        var mali = Komad([Pravokutnik(0, 0, 40, 40)], 50, 50);

        slovoL.Bounds.Intersects(mali.Bounds).ShouldBeTrue("preduvjet: okviri se sijeku");
        Sudar(slovoL, mali).ShouldBeFalse();
    }

    // ---- Sadržavanje, rupa, ugniježđeno ----------------------------------------------------------------------

    [Fact]
    public void ManjiKomadNaMetaluVecega_JeKolizija()
        => Sudar(Komad([Pravokutnik(0, 0, 200, 200)]), Komad([Pravokutnik(0, 0, 20, 20)], 10, 10)).ShouldBeTrue();

    [Fact]
    public void KomadURupiDrugog_NijeKolizija()
    {
        var ploca = Komad([Pravokutnik(0, 0, 200, 200), Pravokutnik(50, 50, 100, 100, ContourKind.Hole)]);
        Sudar(ploca, Komad([Pravokutnik(0, 0, 40, 40)], 80, 80)).ShouldBeFalse();
    }

    [Fact]
    public void KomadKojiPrelaziRubRupe_JeKolizija()
    {
        var ploca = Komad([Pravokutnik(0, 0, 200, 200), Pravokutnik(50, 50, 100, 100, ContourKind.Hole)]);
        Sudar(ploca, Komad([Pravokutnik(0, 0, 40, 40)], 130, 80)).ShouldBeTrue();
    }

    /// <summary>Ugniježđeno: otok (vanjska kontura) unutar rupe. Na otoku je metal, oko njega u rupi nije.</summary>
    [Fact]
    public void Ugnijezdeno_OtokURupi_MetalSamoNaOtoku()
    {
        var ploca = Komad(
        [
            Pravokutnik(0, 0, 300, 300),
            Pravokutnik(50, 50, 200, 200, ContourKind.Hole),
            Pravokutnik(100, 100, 100, 100),
        ]);

        Sudar(ploca, Komad([Pravokutnik(0, 0, 20, 20)], 120, 120)).ShouldBeTrue("na otoku");
        Sudar(ploca, Komad([Pravokutnik(0, 0, 20, 20)], 60, 60)).ShouldBeFalse("u rupi, izvan otoka");
    }

    /// <summary>Lukovi: prsten (vanjski r 50, rupa r 30) i mali krug r 10.</summary>
    [Fact]
    public void Prsten_KrugURupi_NijeKolizija_KrugNaPrstenu_Jest()
    {
        var prsten = Komad([Krug(0, 0, 50), Krug(0, 0, 30, ContourKind.Hole)]);

        Sudar(prsten, Komad([Krug(0, 0, 10)])).ShouldBeFalse("u rupi");
        Sudar(prsten, Komad([Krug(0, 0, 5)], 40, 0)).ShouldBeTrue("na metalu prstena");
        Sudar(prsten, Komad([Krug(0, 0, 10)], 61, 0)).ShouldBeFalse("izvan, 1 mm razmaka");
        Sudar(prsten, Komad([Krug(0, 0, 10)], 60, 0)).ShouldBeTrue("dodir izvana");
    }

    // ---- Paritet: indeksirani presjek granica = stari (svaki sa svakim) ---------------------------------------

    /// <summary>Oblici za paritet: pravokutnik, ploča s rupom i otokom, L, prsten s lukovima, više vanjskih kontura.</summary>
    private static IReadOnlyList<Contour>[] Oblici() =>
    [
        [Pravokutnik(0, 0, 100, 60)],
        [Pravokutnik(0, 0, 40, 40)],
        [Pravokutnik(0, 0, 200, 200), Pravokutnik(50, 50, 100, 100, ContourKind.Hole)],
        [Pravokutnik(0, 0, 300, 300), Pravokutnik(50, 50, 200, 200, ContourKind.Hole), Pravokutnik(100, 100, 100, 100)],
        [Poligon((0, 0), (100, 0), (100, 30), (30, 30), (30, 100), (0, 100))],
        [Krug(0, 0, 50), Krug(0, 0, 30, ContourKind.Hole)],
        [Krug(0, 0, 10)],
        [Pravokutnik(0, 0, 30, 30), Pravokutnik(60, 0, 30, 30), Krug(150, 15, 15)],
    ];

    /// <summary>Isti ishod (u oba smjera) kao stari algoritam.</summary>
    private static void Paritet(PlacedMetal a, PlacedMetal b, string opis)
    {
        a.Overlaps(b).ShouldBe(a.OverlapsReferentno(b), opis);
        b.Overlaps(a).ShouldBe(b.OverlapsReferentno(a), opis);
    }

    /// <summary>Rubni slučajevi: preklop, čisti dodir (kut, kolinearni brid), segment uz rub rupe, sadržavanje, lukovi, više kontura.</summary>
    [Fact]
    public void Paritet_RubniSlucajevi()
    {
        var ploca = Komad([Pravokutnik(0, 0, 200, 200), Pravokutnik(50, 50, 100, 100, ContourKind.Hole)]);
        var prsten = Komad([Krug(0, 0, 50), Krug(0, 0, 30, ContourKind.Hole)]);
        var visestruki = Komad([Pravokutnik(0, 0, 30, 30), Pravokutnik(60, 0, 30, 30), Krug(150, 15, 15)]);

        Paritet(Komad([Pravokutnik(0, 0, 100, 60)]), Komad([Pravokutnik(0, 0, 100, 60)], 50, 0), "preklop");
        Paritet(Komad([Pravokutnik(0, 0, 100, 60)]), Komad([Pravokutnik(0, 0, 100, 60)], 100, 60), "dodir u kutu");
        Paritet(Komad([Pravokutnik(0, 0, 100, 60)]), Komad([Pravokutnik(0, 0, 100, 40)], 100, 10), "kolinearni brid");
        Paritet(Komad([Pravokutnik(0, 0, 100, 60)]), Komad([Pravokutnik(0, 0, 100, 60)], 105, 0), "razmak");
        Paritet(ploca, Komad([Pravokutnik(0, 0, 40, 40)], 50, 80), "segment uz rub rupe (dodir iznutra)");
        Paritet(ploca, Komad([Pravokutnik(0, 0, 40, 40)], 51, 80), "u rupi, 1 mm od ruba");
        Paritet(ploca, Komad([Pravokutnik(0, 0, 40, 40)], 130, 80), "preko ruba rupe");
        Paritet(ploca, Komad([Pravokutnik(0, 0, 20, 20)], 10, 10), "sadržavanje na metalu");
        Paritet(prsten, Komad([Krug(0, 0, 10)]), "luk: krug u rupi prstena");
        Paritet(prsten, Komad([Krug(0, 0, 10)], 60, 0), "luk: dodir izvana");
        Paritet(prsten, Komad([Krug(0, 0, 10)], 61, 0), "luk: razmak");
        Paritet(prsten, Komad([Krug(0, 0, 10)], 40, 0), "luk: preko prstena");
        Paritet(visestruki, Komad([Pravokutnik(0, 0, 20, 20)], 35, 5), "više kontura: između njih");
        Paritet(visestruki, Komad([Pravokutnik(0, 0, 20, 20)], 30, 5), "više kontura: dodir jedne");
        Paritet(visestruki, Komad([Krug(0, 0, 10)], 150, 15), "više kontura: na krugu");
    }

    /// <summary>
    /// Nasumični paritet: 3 000 parova oblika s pomacima (cijeli, polovice i četvrtine milimetra — da se često pogode
    /// i dodiri), stari i novi algoritam moraju dati isti ishod u oba smjera.
    /// </summary>
    [Fact]
    public void Paritet_Nasumicno()
    {
        var oblici = Oblici();
        var rnd = new Random(20261002);
        var sudara = 0;

        for (var i = 0; i < 3000; i++)
        {
            var a = Komad(oblici[rnd.Next(oblici.Length)], rnd.Next(-200, 200), rnd.Next(-200, 200));
            var b = Komad(oblici[rnd.Next(oblici.Length)], rnd.Next(-800, 800) / 4.0, rnd.Next(-800, 800) / 4.0);
            Paritet(a, b, FormattableString.Invariant($"par {i}"));
            if (a.Overlaps(b))
            {
                sudara++;
            }
        }

        // Čuvar protiv praznog dokaza: uzorak mora sadržavati i sudare i nesudare.
        sudara.ShouldBeInRange(100, 2900);
    }

    // ---- Pomoćno ---------------------------------------------------------------------------------------------

    /// <summary>Preklapanje u oba smjera mora dati isti odgovor.</summary>
    private static bool Sudar(PlacedMetal a, PlacedMetal b)
    {
        var ab = a.Overlaps(b);
        b.Overlaps(a).ShouldBe(ab, "Overlaps mora biti simetričan");
        return ab;
    }

    private static PlacedMetal Komad(IReadOnlyList<Contour> konture, double x = 0.0, double y = 0.0)
        => PlacedMetal.From(new Placement { PartId = Guid.NewGuid(), SheetId = Lim, Position = new Point2(x, y) }, konture);

    private static Contour Pravokutnik(double x, double y, double w, double h, ContourKind kind = ContourKind.Outer)
        => Poligon(kind, (x, y), (x + w, y), (x + w, y + h), (x, y + h));

    private static Contour Poligon(params (double X, double Y)[] tocke) => Poligon(ContourKind.Outer, tocke);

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

    private static Contour Krug(double cx, double cy, double r, ContourKind kind = ContourKind.Outer)
    {
        var c = new Point2(cx, cy);
        ISegment[] segmenti = [new ArcSeg(c, r, 0.0, Math.PI), new ArcSeg(c, r, Math.PI, Math.PI)];
        return new Contour(1, new Polyline2(segmenti), "TEST", kind, closedByTolerance: false);
    }
}
