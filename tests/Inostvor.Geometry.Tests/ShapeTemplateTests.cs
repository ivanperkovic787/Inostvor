using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Geometry.Contours;
using Inostvor.Geometry.Shapes;
using Shouldly;
using Xunit;

namespace Inostvor.Geometry.Tests;

/// <summary>
/// Parametarski oblici (rezanje bez CAD-a): template generira ImportedEntity, koje
/// PRAVI cjevovod (builder + classifier) pretvara u klasificirane konture — isti put
/// kao DXF. Dokazuje da su oblici parametarski (dimenzija mijenja geometriju) i da se
/// bešavno klasificiraju (vanjska/rupa) bez posebnih slučajeva.
/// </summary>
public sealed class ShapeTemplateTests
{
    private static readonly Dictionary<string, double> Defaults = new();

    private static IReadOnlyList<Contour> Classify(IReadOnlyList<ImportedEntity> entities)
    {
        var built = new ContourBuilder().Build(entities, ContourBuildSettings.Default);
        return new ContourClassifier().Classify(built.Contours);
    }

    private static int Outer(IReadOnlyList<Contour> c) => c.Count(x => x.Kind == ContourKind.Outer);

    private static int Holes(IReadOnlyList<Contour> c) => c.Count(x => x.Kind == ContourKind.Hole);

    [Fact]
    public void Prsten_Defaulti_VanjskaIRupa()
    {
        var contours = Classify(new RingTemplate().Generate(Defaults));
        Outer(contours).ShouldBe(1);
        Holes(contours).ShouldBe(1);
    }

    [Fact]
    public void Prsten_BezUnutarnjeg_SamoVanjska()
    {
        var contours = Classify(new RingTemplate().Generate(new Dictionary<string, double> { ["inner"] = 0.0 }));
        Outer(contours).ShouldBe(1);
        Holes(contours).ShouldBe(0);
    }

    [Fact]
    public void Prsten_Validacija_UnutarnjiVeciOdVanjskog_Greska()
    {
        var errors = new RingTemplate().Validate(new Dictionary<string, double> { ["outer"] = 40.0, ["inner"] = 50.0 });
        errors.ShouldNotBeEmpty();
    }

    [Fact]
    public void Plocica_JednaVanjska_CetiriRupe()
    {
        var contours = Classify(new PlateWith4HolesTemplate().Generate(Defaults));
        Outer(contours).ShouldBe(1);
        Holes(contours).ShouldBe(4);
    }

    [Fact]
    public void Plocica_ZaobljeniIOstriKut_ObaZatvaraju()
    {
        // Zaobljeni kut = 8 segmenata (4 linije + 4 luka); oštri = 4 linije. Oba se
        // moraju zatvoriti u JEDNU vanjsku konturu (dokaz da lukovi tangentno sjedaju).
        var rounded = Classify(new PlateWith4HolesTemplate().Generate(new Dictionary<string, double> { ["corner"] = 20.0 }));
        var sharp = Classify(new PlateWith4HolesTemplate().Generate(new Dictionary<string, double> { ["corner"] = 0.0 }));

        Outer(rounded).ShouldBe(1);
        Holes(rounded).ShouldBe(4);
        Outer(sharp).ShouldBe(1);
        Holes(sharp).ShouldBe(4);
    }

    [Fact]
    public void Plocica_SirinaJeParametar_MijenjaOkvir()
    {
        var narrow = Classify(new PlateWith4HolesTemplate().Generate(new Dictionary<string, double> { ["width"] = 150.0 }))
            .Single(c => c.Kind == ContourKind.Outer);
        var wide = Classify(new PlateWith4HolesTemplate().Generate(new Dictionary<string, double> { ["width"] = 250.0 }))
            .Single(c => c.Kind == ContourKind.Outer);

        wide.Bounds.Width.ShouldBeGreaterThan(narrow.Bounds.Width);
    }

    [Fact]
    public void Plocica_Validacija_RupeNeStanu_Greska()
    {
        // Razmak rupa (90) + promjer (13) ne stane u širinu 50.
        var errors = new PlateWith4HolesTemplate().Validate(new Dictionary<string, double> { ["width"] = 50.0 });
        errors.ShouldNotBeEmpty();
    }

    [Fact]
    public void TestCut_TriOdvojenaOblika()
    {
        var contours = Classify(new TestCutTemplate().Generate(Defaults));
        Outer(contours).ShouldBe(3);
        Holes(contours).ShouldBe(0);
    }

    [Fact]
    public void Vrijednost_IzvanRaspona_SeClampira()
    {
        // outer ima Max 5000; 999999 se clampira → i dalje valjan krug, ne baca.
        var contours = Classify(new RingTemplate().Generate(new Dictionary<string, double> { ["outer"] = 999999.0, ["inner"] = 0.0 }));
        Outer(contours).ShouldBe(1);
    }
}
