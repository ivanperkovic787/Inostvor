using Inostvor.Core.Model.Geometry;
using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>
/// REGRESIJA nad stvarnim DXF-om (`DXFPAR0104` — Xbox logo, ⌀ 64.8 mm, geometrija ISKLJUČIVO lukovi i
/// krugovi, nijedna ravna linija u samom logotipu).
///
/// NALAZ (Ivan): „ova se pozicija ne da micati, klik hvata na više mjesta, nema pravila."
///
/// UZROK: hit-test je radio ray casting nad krajnjim točkama segmenata. Izmjereno na ovoj datoteci:
/// tetiva odstupa od luka do <b>8.95 mm</b> (14 % veličine dijela), a puni krug r = 32.38 ima
/// <c>StartPoint == EndPoint</c>, pa je njegova „tetiva" točka koju zraka nikad ne presijeca — vanjski obris
/// za hit-test uopće nije postojao. Otud dojam nasumičnosti: ponegdje se tetiva i luk slučajno poklope.
///
/// Test bi prije popravka PAO. Čuva ga da ne oživi.
/// </summary>
public sealed class XboxHitTestRegressionTests
{
    /// <summary>Središte logotipa i polumjer, očitani iz same datoteke.</summary>
    private const double CenterX = 497.281;
    private const double CenterY = 1993.778;
    private const double OuterRadius = 32.378;

    /// <summary>
    /// SVE zatvorene konture dijela — točno onaj skup nad kojim radi i nesting hit-test.
    ///
    /// Raniji oblik ovog testa dodatno je filtrirao konture po gabaritu (±100 mm oko logotipa), da izbaci
    /// sitan CAD artefakt kraj ishodišta. To je bila invencija testa koju aplikacija nema — a test koji mjeri
    /// drukčiji skup od onoga koji se koristi u praksi mjeri krivu stvar. Artefakt je 2000 mm daleko i
    /// njegove konture ionako ne sadrže nijednu točku u logotipu, pa na even-odd ne utječu.
    /// </summary>
    private static IReadOnlyList<Contour> Logo()
    {
        var r = IntegrationChain.RunFull(IntegrationChain.ByVendor(Path.Combine("DXF", "DXFPAR0104.dxf")));
        return [.. r.Contours.Where(c => c.Kind is ContourKind.Outer or ContourKind.Hole)];
    }

    /// <summary>Even-odd preko svih zatvorenih kontura — isto pravilo koje koristi nesting hit-test.</summary>
    private static bool IsMetal(IReadOnlyList<Contour> contours, Point2 p)
    {
        var inside = false;
        foreach (var c in contours)
        {
            if (PointInPolygon.Contains(c.Polyline, p))
            {
                inside = !inside;
            }
        }

        return inside;
    }

    [Fact]
    public void Logo_ImaZatvoreneKonture()
        => Logo().Count.ShouldBeGreaterThan(0);

    /// <summary>
    /// JEZGRA: prije popravka je vanjski krug bio potpuno nevidljiv hit-testu, pa nijedna od ovih točaka nije
    /// mogla pogoditi metal. Uzimaju se sve strane prstena, jer je nasumičnost pogotka bila baš u tome što je
    /// ovisila o smjeru.
    /// </summary>
    [Theory]
    [InlineData(0.0)]
    [InlineData(45.0)]
    [InlineData(90.0)]
    [InlineData(135.0)]
    [InlineData(180.0)]
    [InlineData(270.0)]
    public void Prsten_PogodenNaSvakojStrani(double kut)
    {
        var contours = Logo();
        var rad = kut * Math.PI / 180.0;

        // Tik unutar vanjskog ruba — ondje je materijal prstena.
        var r = OuterRadius - 1.0;
        var p = new Point2(CenterX + (r * Math.Cos(rad)), CenterY + (r * Math.Sin(rad)));

        IsMetal(contours, p).ShouldBeTrue();
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(90.0)]
    [InlineData(180.0)]
    [InlineData(270.0)]
    public void IzvanLogotipa_NijeMetal(double kut)
    {
        var contours = Logo();
        var rad = kut * Math.PI / 180.0;

        var r = OuterRadius + 5.0;
        var p = new Point2(CenterX + (r * Math.Cos(rad)), CenterY + (r * Math.Sin(rad)));

        IsMetal(contours, p).ShouldBeFalse();
    }

    // SREDIŠTE LOGOTIPA — OTVOREN NALAZ, namjerno bez testa.
    //
    // Stanje: na ekranu je ondje BOJA (Ivan potvrdio), a even-odd nad konturama iz `IntegrationChain` kaže
    // prazno. Isti odgovor daje i neovisan izračun nad sirovim DXF entitetima (4 presjeka zrake, parno).
    //
    // Zašto ovdje NEMA testa: nije utvrđeno mjeri li ovaj razred isti skup kontura koji koristi nesting
    // hit-test. `HitsMetal` radi nad `PartItemViewModel.PreviewScene.Contours`, a ovaj test nad rezultatom
    // `IntegrationChain`-a; to nije nužno ista lista. Pinati očekivanje prije nego što se to razriješi značilo
    // bi fiksirati ili pogrešnu pretpostavku ili pogrešan skup — a upravo je takav komentar („odstupanje je
    // ispod praga primjetnog") i doveo do cijelog ovog nalaza.
    //
    // Sljedeći korak je mjerenje u aplikaciji: hvata li klik u sredinu slova X.

    /// <summary>
    /// Obrana od suprotne greške: „popravak" ne smije početi prijavljivati metal ondje gdje ga nema.
    /// </summary>
    [Fact]
    public void DalekoIzvanGabarita_NikadNijeMetal()
    {
        var contours = Logo();

        IsMetal(contours, new Point2(CenterX + 500, CenterY)).ShouldBeFalse();
        IsMetal(contours, new Point2(CenterX, CenterY - 500)).ShouldBeFalse();
        IsMetal(contours, Point2.Origin).ShouldBeFalse();
    }
}
