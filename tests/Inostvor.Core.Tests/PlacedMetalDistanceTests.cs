using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// S1: <see cref="PlacedMetal.MinimumDistance"/> — točna udaljenost granica dvaju komada koji se ne dodiruju,
/// zasićena na granicu. Svaka tvrdnja provjerava i simetriju. Paritet indeksa s grubom silom (svaki segment sa
/// svakim, isti <c>SegmentDistance.Between</c>) na nasumičnim parovima.
/// </summary>
public sealed class PlacedMetalDistanceTests
{
    private const double Granica = 5.0;

    private static readonly Guid Lim = Guid.NewGuid();

    [Fact]
    public void PravacPravac_Razmak3()
        => Udaljenost(Komad([Pravokutnik(0, 0, 100, 60)]), Komad([Pravokutnik(0, 0, 100, 60)], 103, 0)).ShouldBe(3.0, 1e-9);

    [Fact]
    public void IznadGranice_VracaGranicu()
        => Udaljenost(Komad([Pravokutnik(0, 0, 100, 60)]), Komad([Pravokutnik(0, 0, 100, 60)], 110, 0)).ShouldBe(Granica);

    /// <summary>Okviri se sijeku, metal je dalji od granice (krug uz kut): zasićenje i kad prefiltar okvira ne odbaci par.</summary>
    [Fact]
    public void OkviriSeSijeku_MetalIznadGranice_VracaGranicu()
    {
        var a = 26.0 / Math.Sqrt(2.0);
        var pravokutnik = Komad([Pravokutnik(0, 0, 100, 60)]);
        var krug = Komad([Krug(100 + a, 60 + a, 20)]);

        pravokutnik.Bounds.Intersects(krug.Bounds).ShouldBeTrue("preduvjet: okviri se sijeku");
        Udaljenost(pravokutnik, krug).ShouldBe(Granica);
    }

    [Fact]
    public void PravacLuk_KrugUzBrid()
        => Udaljenost(Komad([Pravokutnik(0, 0, 100, 60)]), Komad([Krug(124, 30, 20)])).ShouldBe(4.0, 1e-9);

    /// <summary>Krug dijagonalno uz kut pravokutnika: najbliža točka je vrh, ne brid.</summary>
    [Fact]
    public void PravacLuk_KrugUzKut()
    {
        var a = 23.0 / Math.Sqrt(2.0);
        Udaljenost(Komad([Pravokutnik(0, 0, 100, 60)]), Komad([Krug(100 + a, 60 + a, 20)])).ShouldBe(3.0, 1e-9);
    }

    [Fact]
    public void LukLuk_DvaKruga()
        => Udaljenost(Komad([Krug(0, 0, 20)]), Komad([Krug(44, 0, 20)])).ShouldBe(4.0, 1e-9);

    [Fact]
    public void LukLuk_DvaKruga_Dijagonalno()
        => Udaljenost(Komad([Krug(0, 0, 20)]), Komad([Krug(30, 30, 20)])).ShouldBe((30.0 * Math.Sqrt(2.0)) - 40.0, 1e-9);

    /// <summary>Krug u kružnoj rupi prstena (koncentrično): udaljenost do ruba rupe je razlika polumjera; nije kolizija.</summary>
    [Fact]
    public void KrugURupiPrstena_Koncentricno()
    {
        var prsten = Komad([Krug(0, 0, 50), Krug(0, 0, 30, ContourKind.Hole)]);
        var krug = Komad([Krug(0, 0, 26)]);

        prsten.Overlaps(krug).ShouldBeFalse("preduvjet: krug u rupi nije kolizija");
        Udaljenost(prsten, krug).ShouldBe(4.0, 1e-9);
    }

    [Fact]
    public void GranicaNula_VracaNulu()
        => Komad([Pravokutnik(0, 0, 10, 10)]).MinimumDistance(Komad([Pravokutnik(0, 0, 10, 10)], 12, 0), 0.0).ShouldBe(0.0);

    /// <summary>Indeks + rezanje po trenutnom minimumu daju ISTO kao gruba sila nad svim parovima segmenata.</summary>
    [Fact]
    public void Paritet_IndeksProtivGrubeSile_Nasumicno()
    {
        IReadOnlyList<Contour>[] oblici =
        [
            [Pravokutnik(0, 0, 80, 50)],
            [Krug(30, 30, 30)],
            [Pravokutnik(0, 0, 120, 120), Krug(60, 60, 25, ContourKind.Hole)],
            [Poligon((0, 0), (100, 0), (100, 30), (30, 30), (30, 100), (0, 100))],
        ];

        var rnd = new Random(20261003);
        var provjereno = 0;
        for (var n = 0; n < 2000; n++)
        {
            var a = Komad(oblici[rnd.Next(oblici.Length)], rnd.NextDouble() * 50.0, rnd.NextDouble() * 50.0);
            var b = Komad(oblici[rnd.Next(oblici.Length)], rnd.NextDouble() * 200.0, rnd.NextDouble() * 200.0);
            if (a.Overlaps(b))
            {
                continue;
            }

            var granica = 1.0 + (rnd.NextDouble() * 30.0);
            var ocekivano = Math.Min(granica, GrubaSila(a, b));
            a.MinimumDistance(b, granica).ShouldBe(ocekivano, 1e-9, FormattableString.Invariant($"par {n}"));
            b.MinimumDistance(a, granica).ShouldBe(ocekivano, 1e-9, FormattableString.Invariant($"par {n}, obrnuto"));
            provjereno++;
        }

        provjereno.ShouldBeGreaterThan(500);
    }

    private static double Udaljenost(PlacedMetal a, PlacedMetal b)
    {
        var ab = a.MinimumDistance(b, Granica);
        b.MinimumDistance(a, Granica).ShouldBe(ab, 1e-12, "MinimumDistance mora biti simetrična");
        return ab;
    }

    /// <summary>Svaki segment sa svakim — isti točni algoritam, bez indeksa i bez rezanja.</summary>
    private static double GrubaSila(PlacedMetal a, PlacedMetal b)
    {
        var najbolja = double.PositiveInfinity;
        foreach (var sa in Segmenti(a))
        {
            foreach (var sb in Segmenti(b))
            {
                najbolja = Math.Min(najbolja, SegmentDistance.Between(sa, sb));
            }
        }

        return najbolja;
    }

    private static List<ISegment> Segmenti(PlacedMetal komad) => [.. komad.Segments];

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
