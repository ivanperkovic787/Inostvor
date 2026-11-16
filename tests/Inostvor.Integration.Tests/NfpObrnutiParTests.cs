using Inostvor.Cam.Nesting;
using Inostvor.Cam.Offset;
using Inostvor.Core.Abstractions;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>
/// Obrnuti NFP par: NFP(B,A) = −NFP(A,B). Servis par dobiven refleksijom mora biti geometrijski jednak izravnom izračunu
/// (simetrična razlika ≈ 0), orijentacija CCW sačuvana, okvir odgovara refleksiji, a samoobrnuti par (A,A) računa se izravno.
/// </summary>
public sealed class NfpObrnutiParTests
{
    private static readonly Point2[] LOblik =
    [
        new(0, 0), new(60, 0), new(60, 20), new(20, 20), new(20, 70), new(0, 70),
    ];

    private static readonly Point2[] Trokut = [new(0, 0), new(40, 5), new(10, 35)];

    private static readonly Point2[] Zub =
    [
        new(0, 0), new(50, 0), new(50, 30), new(35, 30), new(35, 10), new(15, 10), new(15, 30), new(0, 30),
    ];

    public static TheoryData<int, int> Parovi => new()
    {
        { 0, 1 }, { 1, 0 }, { 0, 2 }, { 2, 1 }, { 1, 2 }, { 2, 0 },
    };

    private static readonly Point2[][] Oblici = [LOblik, Trokut, Zub];

    private static NestingPolygon Poligon(int indeks, double kut = 0.0)
    {
        var outline = Oblici[indeks];
        var key = new NestingGeometryKey(new NestingGeometryFingerprint("oblik-" + indeks), kut, 2.0, 0.1);
        return new NestingPolygon
        {
            PartId = Guid.NewGuid(),
            Key = key,
            Outline = outline,
            Bounds = Aabb.FromPoints(outline),
        };
    }

    [Theory]
    [MemberData(nameof(Parovi))]
    public void Refleksija_JeGeometrijskiJednakaIzravnomIzracunu(int a, int b)
    {
        var pa = Poligon(a);
        var pb = Poligon(b);

        // Servis 1: prvo (A,B), zatim (B,A) → refleksija.
        var servis = new NestingCollisionService();
        var izravanAb = servis.GetForbiddenTranslations(pa, pb);
        var reflektirani = servis.GetForbiddenTranslations(pb, pa);

        // Servis 2: (B,A) izravno, bez ikakvog obrnutog para u kešu.
        var izravanBa = new NestingCollisionService().GetForbiddenTranslations(pb, pa);

        var razlika = ClipperAdapter.SymmetricDifferenceAreaMm2(reflektirani.Outline, izravanBa.Outline);
        razlika.ShouldBeLessThan(1e-6, "refleksija mora dati isto zabranjeno područje kao izravni izračun");

        reflektirani.Stationary.ShouldBe(pb.Key);
        reflektirani.Moving.ShouldBe(pa.Key);

        // Točna točkasta refleksija obrisa para (A,B), istim redoslijedom vrhova.
        reflektirani.Outline.Count.ShouldBe(izravanAb.Outline.Count);
        for (var i = 0; i < izravanAb.Outline.Count; i++)
        {
            reflektirani.Outline[i].X.ShouldBe(0.0 - izravanAb.Outline[i].X);
            reflektirani.Outline[i].Y.ShouldBe(0.0 - izravanAb.Outline[i].Y);
        }

        // Orijentacija i okvir.
        Povrsina(reflektirani.Outline).ShouldBeGreaterThan(0.0, "CCW mora ostati CCW");
        var okvir = Aabb.FromPoints(reflektirani.Outline);
        reflektirani.Bounds.ShouldBe(okvir);

        // Ponašanje: ista odluka o koliziji na gustoj mreži translacija.
        for (var x = -120.0; x <= 120.0; x += 7.3)
        {
            for (var y = -120.0; y <= 120.0; y += 7.3)
            {
                var t = new Point2(x, y);
                reflektirani.Forbids(t).ShouldBe(izravanBa.Forbids(t), $"translacija {x};{y}");
            }
        }
    }

    [Fact]
    public void SamoobrnutiPar_RacunaSeIzravno_BezRefleksije()
    {
        var p = Poligon(0);
        var servis = new NestingCollisionService();
        var prvi = servis.GetForbiddenTranslations(p, p);
        var drugi = servis.GetForbiddenTranslations(p, p);   // keš pogodak, ne refleksija

        drugi.ShouldBeSameAs(prvi);
        servis.CachedPairs.ShouldBe(1);
    }

    [Fact]
    public void Refleksija_SeUpisujeUKes()
    {
        var a = Poligon(0);
        var b = Poligon(1);
        var servis = new NestingCollisionService();
        servis.GetForbiddenTranslations(a, b);
        var prvi = servis.GetForbiddenTranslations(b, a);   // refleksija
        var drugi = servis.GetForbiddenTranslations(b, a);  // keš

        drugi.ShouldBeSameAs(prvi);
        servis.CachedPairs.ShouldBe(2);
    }

    [Fact]
    public void RazliciteRotacije_NisuObrnutiPar()
    {
        // (A@0, B@0) i (B@0, A@90) nisu obrnuti parovi — ključ nosi rotaciju.
        var a0 = Poligon(0);
        var a90 = Poligon(0, 90.0);
        var b = Poligon(1);
        var servis = new NestingCollisionService();
        servis.GetForbiddenTranslations(a0, b);
        var par = servis.GetForbiddenTranslations(b, a90);
        var izravno = new NestingCollisionService().GetForbiddenTranslations(b, a90);

        ClipperAdapter.SymmetricDifferenceAreaMm2(par.Outline, izravno.Outline).ShouldBeLessThan(1e-6);
    }

    private static double Povrsina(IReadOnlyList<Point2> ring)
    {
        var s = 0.0;
        for (var i = 0; i < ring.Count; i++)
        {
            var p = ring[i];
            var q = ring[(i + 1) % ring.Count];
            s += (p.X * q.Y) - (q.X * p.Y);
        }

        return s / 2.0;
    }
}
