using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// Nalaz 7.4, odluka (A): u Single Partu BEZ stvarnog lima nula DIJELA je nula PROGRAMA.
///
/// Dokaz da je prije bilo krivo (tri izvoza istog dijela, mijenjana samo nul-točka):
/// <code>
/// izvorna       X 3.415 .. 66.17    Y 25.377 .. 66.209    prvi probod X32.827 Y30.087
/// centar        X 3.413 .. 66.17    Y 25.378 .. 66.209    prvi probod X32.828 Y30.087
/// gornji desni  X 3.414 .. 66.169   Y 25.376 .. 66.209    prvi probod X49.488 Y33.243
/// </code>
/// Koordinatni okvir identičan u sva tri — ali probod se pomicao. Uzrok:
/// <c>position = margina − rotatedBounds.Min</c> normalizirao je dio po BBOXU i poništio
/// <c>PartProcessor.TranslateToOrigin</c>. Nula je utjecala samo na udaljenosti (redoslijed reza i izbor
/// proboda) PRIJE nego bi je placement izbrisao — dakle skriveni ulaz u heuristiku, a ne referenca.
///
/// Nakon popravka: geometrija koja ulazi već je izražena u odnosu na odabranu nulu, pa je placement ne dira.
/// </summary>
public sealed class SinglePartOriginIsProgramZeroTests
{
    private static readonly Guid PartId = Guid.NewGuid();

    private static Placement PlacementOf(NestingLayout layout) => layout.Sheets[0].Placements[0];

    // ---- Jezgra: placement više ne pomiče geometriju ----

    /// <summary>Nula u donjem lijevom kutu dijela → geometrija je (0..100, 0..50), placement je ne translatira.</summary>
    [Fact]
    public void NulaUKutu_PlacementNePomice()
    {
        var boundsFromCornerOrigin = new Aabb(0, 0, 100, 50);

        var layout = SinglePartLayoutFactory.Create(PartId, boundsFromCornerOrigin, 0, marginMm: 10, sheet: null);

        PlacementOf(layout).Position.ShouldBe(Point2.Origin);
    }

    /// <summary>Nula u sredini dijela → granice su simetrične i NEGATIVNE; placement ih mora ostaviti takvima.</summary>
    [Fact]
    public void NulaUCentru_ZadrzavaNegativneKoordinate()
    {
        var boundsFromCenterOrigin = new Aabb(-50, -25, 50, 25);

        var layout = SinglePartLayoutFactory.Create(PartId, boundsFromCenterOrigin, 0, marginMm: 10, sheet: null);

        var placement = PlacementOf(layout);
        placement.Position.ShouldBe(Point2.Origin);           // bez „normalizacije" u pozitivni kvadrant
        placement.BoundingBox.MinX.ShouldBe(-50.0, 1e-9);
        placement.BoundingBox.MinY.ShouldBe(-25.0, 1e-9);
    }

    /// <summary>
    /// Ključna invarijanta koju je bug kršio: pomak nule za δ mora se PRENIJETI u izlaz. Prije je placement
    /// oduzimao točno taj δ natrag, pa su sva tri izvoza imala isti koordinatni okvir.
    /// </summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(-32.4, 32.4)]   // pomak iz mjerenja (izvorna → centar)
    [InlineData(100, -250)]
    public void PomakNule_SePrenosiUPlacement(double dx, double dy)
    {
        var shifted = new Aabb(0 + dx, 0 + dy, 100 + dx, 50 + dy);

        var placement = PlacementOf(SinglePartLayoutFactory.Create(PartId, shifted, 0, 10, sheet: null));

        placement.Position.ShouldBe(Point2.Origin);                 // placement ne kompenzira
        placement.BoundingBox.MinX.ShouldBe(dx, 1e-9);              // pomak preživi
        placement.BoundingBox.MinY.ShouldBe(dy, 1e-9);
    }

    // ---- Što se NIJE smjelo promijeniti ----

    /// <summary>Dimenzije okvira i dalje dolaze iz bboxa — nula određuje POLOŽAJ, ne veličinu (točka 3 plana).</summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(-50, -25)]
    [InlineData(500, 1900)]
    public void DimenzijeOkvira_NeOviseONuli(double dx, double dy)
    {
        var bounds = new Aabb(dx, dy, dx + 100, dy + 50);

        var sheet = SinglePartLayoutFactory.Create(PartId, bounds, 0, marginMm: 10, sheet: null).Sheets[0];

        sheet.Width.ShouldBe(120.0, 1e-9);  // 100 + 2×10
        sheet.Height.ShouldBe(70.0, 1e-9);  // 50 + 2×10
    }

    /// <summary>
    /// G4 na virtualnom okviru ne smije pasti: okvir je po konstrukciji dimenzioniran oko dijela. Bez ovoga bi
    /// dio s nulom daleko od geometrije (čest slučaj u DXF-u) lažno javio „ne stane na lim".
    /// </summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(-50, -25)]
    [InlineData(529.7, 1961.4)] // stvarna nul-točka iz DXF-a na kojem je bug nađen
    public void VirtualniOkvir_UvijekStane(double dx, double dy)
    {
        var bounds = new Aabb(dx, dy, dx + 100, dy + 50);

        SinglePartLayoutFactory.FitsOnSheet(
            SinglePartLayoutFactory.Create(PartId, bounds, 0, 10, sheet: null)).ShouldBeTrue();
    }

    /// <summary>Rotacija se i dalje pamti u placementu (PlacementTransform je primjenjuje nizvodno).</summary>
    [Fact]
    public void Rotacija_OstajeSacuvana()
    {
        var rotated = new Aabb(-50, 0, 0, 100); // (0,0,100,50) rotiran za 90°

        var placement = PlacementOf(SinglePartLayoutFactory.Create(PartId, rotated, 90, 10, sheet: null));

        placement.RotationDegrees.ShouldBe(90);
        placement.Position.ShouldBe(Point2.Origin); // rotacija se vrti OKO NULE, bez naknadne translacije
    }

    // ---- Stvarni lim: odluka (A) ga NAMJERNO ne dira ----

    /// <summary>
    /// Uz <see cref="SheetStock"/> pozicija ostaje odluka smještaja (dio u kut lima). Gdje je nula kad na limu
    /// ima više dijelova je zasebno pitanje nesting domene i nije dio ovog incrementa.
    /// </summary>
    [Fact]
    public void SaStvarnimLimom_PonasanjeNepromijenjeno()
    {
        var bounds = new Aabb(0, 0, 100, 50);
        var stock = new SheetStock { Width = 1000, Height = 2000 };

        var placement = PlacementOf(SinglePartLayoutFactory.Create(PartId, bounds, 0, marginMm: 10, sheet: stock));

        placement.Position.ShouldBe(new Point2(10, 10));
        placement.BoundingBox.MinX.ShouldBe(10.0, 1e-9);
    }

    [Fact]
    public void SaStvarnimLimom_PremaliLim_IDaljeNeStane()
    {
        var bounds = new Aabb(0, 0, 100, 50);
        var small = new SheetStock { Width = 80, Height = 40 };

        var layout = SinglePartLayoutFactory.Create(PartId, bounds, 0, 10, small);

        SinglePartLayoutFactory.FitsOnSheet(layout).ShouldBeFalse();
        layout.Unplaced.ShouldHaveSingleItem().PartId.ShouldBe(PartId);
    }
}
