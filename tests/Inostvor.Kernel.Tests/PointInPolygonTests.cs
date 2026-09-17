using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Kernel.Tests;

/// <summary>
/// Even-odd nad STVARNOM geometrijom, ne nad tetivama.
///
/// NALAZ KOJI JE OVO IZNJEDRIO (Ivan, Xbox logo): hit-test u nestingu radio je ray casting nad krajnjim
/// točkama segmenata. Luk je time postajao tetiva (odstupanje do 8.95 mm na dijelu od 64.8 mm), a puni krug
/// točka koju zraka nikad ne presijeca — takav krug za hit-test nije postojao.
///
/// Testovi zato idu po vrstama segmenata: LINE mora ostati kakav je bio, ARC i CIRCLE moraju proraditi.
/// </summary>
public sealed class PointInPolygonTests
{
    private static Polyline2 Square(double side)
        => new(
        [
            new LineSeg(new Point2(0, 0), new Point2(side, 0)),
            new LineSeg(new Point2(side, 0), new Point2(side, side)),
            new LineSeg(new Point2(side, side), new Point2(0, side)),
            new LineSeg(new Point2(0, side), new Point2(0, 0)),
        ]);

    /// <summary>Puni krug kao JEDAN luk od 360° — upravo oblik koji je prije bio nevidljiv.</summary>
    private static Polyline2 Circle(double cx, double cy, double r)
        => new([new ArcSeg(new Point2(cx, cy), r, 0.0, 2.0 * Math.PI)]);

    // ---- LINE: ponašanje se NE SMIJE promijeniti ----------------------------------------------------

    [Fact]
    public void Kvadrat_TockaUnutra_JeUnutra()
        => PointInPolygon.Contains(Square(100), new Point2(50, 50)).ShouldBeTrue();

    [Fact]
    public void Kvadrat_TockaIzvana_NijeUnutra()
        => PointInPolygon.Contains(Square(100), new Point2(150, 50)).ShouldBeFalse();

    [Fact]
    public void Kvadrat_TockaLijevoIznadIspod_NijeUnutra()
    {
        PointInPolygon.Contains(Square(100), new Point2(-10, 50)).ShouldBeFalse();
        PointInPolygon.Contains(Square(100), new Point2(50, 150)).ShouldBeFalse();
        PointInPolygon.Contains(Square(100), new Point2(50, -10)).ShouldBeFalse();
    }

    // ---- CIRCLE: prije NEVIDLJIV ---------------------------------------------------------------------

    /// <summary>
    /// JEZGRA nalaza. Puni krug ima <c>StartPoint == EndPoint</c>; ray casting nad krajevima segmenata dao bi
    /// tetivu duljine nula, koja zraku ne presijeca nikad — pa bi središte kruga ispalo IZVAN njega.
    /// </summary>
    [Fact]
    public void PuniKrug_Srediste_JeUnutra()
        => PointInPolygon.Contains(Circle(100, 100, 32.38), new Point2(100, 100)).ShouldBeTrue();

    [Fact]
    public void PuniKrug_TockaTikUnutarRuba_JeUnutra()
        => PointInPolygon.Contains(Circle(0, 0, 50), new Point2(49.5, 0)).ShouldBeTrue();

    [Fact]
    public void PuniKrug_TockaTikIzvanRuba_NijeUnutra()
        => PointInPolygon.Contains(Circle(0, 0, 50), new Point2(50.5, 0)).ShouldBeFalse();

    /// <summary>Dijagonalni smjer: tetivna aproksimacija ovdje najviše griješi.</summary>
    [Fact]
    public void PuniKrug_Dijagonalno_PoluprecnikPostovan()
    {
        var d = 50.0 / Math.Sqrt(2.0);
        PointInPolygon.Contains(Circle(0, 0, 50), new Point2(d * 0.95, d * 0.95)).ShouldBeTrue();
        PointInPolygon.Contains(Circle(0, 0, 50), new Point2(d * 1.05, d * 1.05)).ShouldBeFalse();
    }

    // ---- ARC: tetiva vs. luk -------------------------------------------------------------------------

    /// <summary>
    /// Polukrug zatvoren promjerom. Točka je u „trbuhu" luka — unutar pravog polukruga, ali IZVAN trokuta
    /// koji bi nastao tetivom. Ovo je doslovno mjera greške koja je rušila Xbox.
    /// </summary>
    [Fact]
    public void Polukrug_TockaUTrbuhuLuka_JeUnutra()
    {
        var poly = new Polyline2(
        [
            new ArcSeg(new Point2(0, 0), 50.0, 0.0, Math.PI),      // gornja polovica, (50,0) → (−50,0)
            new LineSeg(new Point2(-50, 0), new Point2(50, 0)),    // promjer natrag
        ]);

        // (0, 40): unutar polukruga (r = 50), ali daleko iznad tetive koja spaja krajeve luka.
        PointInPolygon.Contains(poly, new Point2(0, 40)).ShouldBeTrue();
        PointInPolygon.Contains(poly, new Point2(0, 60)).ShouldBeFalse();
    }

    // ---- Even-odd s rupom ----------------------------------------------------------------------------

    /// <summary>
    /// Kružna rupa u kružnom dijelu: prsten je metal, sredina nije. Tester ih mora razlikovati, jer upravo to
    /// nesting koristi za „ima li ovdje metala".
    /// </summary>
    [Fact]
    public void Prsten_MetalDa_RupaNe()
    {
        var vanjski = Circle(0, 0, 50);
        var rupa = Circle(0, 0, 20);

        // Na prstenu: unutar vanjskog, izvan rupe.
        PointInPolygon.Contains(vanjski, new Point2(35, 0)).ShouldBeTrue();
        PointInPolygon.Contains(rupa, new Point2(35, 0)).ShouldBeFalse();

        // U rupi: unutar OBA → even-odd daje „nema metala".
        PointInPolygon.Contains(vanjski, new Point2(5, 0)).ShouldBeTrue();
        PointInPolygon.Contains(rupa, new Point2(5, 0)).ShouldBeTrue();
    }

    // ---- Tolerancija ---------------------------------------------------------------------------------

    [Fact]
    public void Tolerancija_JeFiksna_INeOvisiOZoomu()
        => PointInPolygon.HitTestChordTolerance.ShouldBe(0.05);

    [Fact]
    public void Tolerancija_NepozitivnaOdbijena()
        => Should.Throw<ArgumentOutOfRangeException>(
            () => PointInPolygon.Contains(Circle(0, 0, 10), Point2.Origin, 0.0));
}
