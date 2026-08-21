using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Geometry.Contours;
using Inostvor.Geometry.Shapes;
using Shouldly;
using Xunit;

namespace Inostvor.Geometry.Tests;

/// <summary>
/// Parametarski oblici (rezanje bez CAD-a): template generira ImportedEntity, koje PRAVI cjevovod
/// (builder + classifier) pretvara u klasificirane konture — isti put kao DXF. Dokazuje da su oblici
/// parametarski (dimenzija mijenja geometriju) i da se bešavno klasificiraju (vanjska/rupa).
/// </summary>
public sealed class ShapeTemplateTests
{
    private static readonly ShapeParameterSet Empty = ShapeParameterSet.Empty;

    private static ShapeParameterSet Set(params (string Key, double Value)[] pairs)
        => new(pairs.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal));

    private static IReadOnlyList<Contour> Classify(IReadOnlyList<ImportedEntity> entities)
    {
        var built = new ContourBuilder().Build(entities, ContourBuildSettings.Default);
        return new ContourClassifier().Classify(built.Contours);
    }

    private static int Outer(IReadOnlyList<Contour> c) => c.Count(x => x.Kind == ContourKind.Outer);

    private static int Holes(IReadOnlyList<Contour> c) => c.Count(x => x.Kind == ContourKind.Hole);

    // ---- postojeći oblici ----

    [Fact]
    public void Prsten_Defaulti_VanjskaIRupa()
    {
        var contours = Classify(new RingTemplate().Generate(Empty));
        Outer(contours).ShouldBe(1);
        Holes(contours).ShouldBe(1);
    }

    [Fact]
    public void Prsten_BezUnutarnjeg_SamoVanjska()
    {
        var contours = Classify(new RingTemplate().Generate(Set(("inner", 0.0))));
        Outer(contours).ShouldBe(1);
        Holes(contours).ShouldBe(0);
    }

    [Fact]
    public void Prsten_Validacija_UnutarnjiVeciOdVanjskog_Greska()
        => new RingTemplate().Validate(Set(("outer", 40.0), ("inner", 50.0))).ShouldNotBeEmpty();

    [Fact]
    public void Plocica_JednaVanjska_CetiriRupe()
    {
        var contours = Classify(new PlateWith4HolesTemplate().Generate(Empty));
        Outer(contours).ShouldBe(1);
        Holes(contours).ShouldBe(4);
    }

    [Fact]
    public void Plocica_ZaobljeniIOstriKut_ObaZatvaraju()
    {
        var rounded = Classify(new PlateWith4HolesTemplate().Generate(Set(("corner", 20.0))));
        var sharp = Classify(new PlateWith4HolesTemplate().Generate(Set(("corner", 0.0))));

        Outer(rounded).ShouldBe(1);
        Holes(rounded).ShouldBe(4);
        Outer(sharp).ShouldBe(1);
        Holes(sharp).ShouldBe(4);
    }

    [Fact]
    public void Plocica_SirinaJeParametar_MijenjaOkvir()
    {
        var narrow = Classify(new PlateWith4HolesTemplate().Generate(Set(("width", 150.0))))
            .Single(c => c.Kind == ContourKind.Outer);
        var wide = Classify(new PlateWith4HolesTemplate().Generate(Set(("width", 250.0))))
            .Single(c => c.Kind == ContourKind.Outer);

        wide.Bounds.Width.ShouldBeGreaterThan(narrow.Bounds.Width);
    }

    [Fact]
    public void Plocica_Validacija_RupeNeStanu_Greska()
        => new PlateWith4HolesTemplate().Validate(Set(("width", 50.0))).ShouldNotBeEmpty();

    [Fact]
    public void Plocica_RupePozicioniraneOdRuba_CetiriRupe()
    {
        // Rupe se pozicioniraju ODMAKOM od ruba (edgeX/edgeY), ne centriranim rasterom.
        var contours = Classify(new PlateWith4HolesTemplate().Generate(
            Set(("width", 200.0), ("height", 100.0), ("edgeX", 15.0), ("edgeY", 15.0))));
        Outer(contours).ShouldBe(1);
        Holes(contours).ShouldBe(4);
    }

    [Fact]
    public void Plocica_Validacija_OdmakManjiOdPolumjera_Greska()
        => new PlateWith4HolesTemplate().Validate(Set(("hole", 20.0), ("edgeX", 5.0))).ShouldNotBeEmpty();

    [Fact]
    public void Plocica_Validacija_RupaPrelaziZaobljeniKut_Greska()
        // 100×100, kut R20, ⌀13, odmak 10 → rupa upada u odrezani zaobljeni kut (slučaj sa zaslona).
        => new PlateWith4HolesTemplate().Validate(
            Set(("width", 100.0), ("height", 100.0), ("corner", 20.0), ("hole", 13.0), ("edgeX", 10.0), ("edgeY", 10.0)))
            .ShouldContain("Rupa prelazi zaobljeni kut (premali odmak za ovaj radijus kuta).");

    [Fact]
    public void Plocica_Validacija_RupaUnutarKuta_BezGreske()
        // Isti kut, ali veći odmak (18) → rupa staje unutar luka kuta.
        => new PlateWith4HolesTemplate().Validate(
            Set(("width", 100.0), ("height", 100.0), ("corner", 20.0), ("hole", 13.0), ("edgeX", 18.0), ("edgeY", 18.0)))
            .ShouldBeEmpty();

    [Fact]
    public void TestCut_TriOdvojenaOblika()
    {
        var contours = Classify(new TestCutTemplate().Generate(Empty));
        Outer(contours).ShouldBe(3);
        Holes(contours).ShouldBe(0);
    }

    [Fact]
    public void Vrijednost_IzvanRaspona_SeClampira()
    {
        var contours = Classify(new RingTemplate().Generate(Set(("outer", 999999.0), ("inner", 0.0))));
        Outer(contours).ShouldBe(1);
    }

    // ---- novi temeljni oblici (Standard) ----

    [Fact]
    public void Krug_Default_JednaVanjska()
    {
        var contours = Classify(new CircleTemplate().Generate(Empty));
        Outer(contours).ShouldBe(1);
        Holes(contours).ShouldBe(0);
    }

    [Fact]
    public void Krug_PromjerJeParametar_MijenjaOkvir()
    {
        var small = Classify(new CircleTemplate().Generate(Set(("diameter", 50.0)))).Single().Bounds.Width;
        var big = Classify(new CircleTemplate().Generate(Set(("diameter", 200.0)))).Single().Bounds.Width;
        big.ShouldBeGreaterThan(small);
    }

    [Fact]
    public void Pravokutnik_OstriIZaobljeni_JednaVanjska()
    {
        Outer(Classify(new RectangleTemplate().Generate(Set(("corner", 0.0))))).ShouldBe(1);
        Outer(Classify(new RectangleTemplate().Generate(Set(("corner", 15.0))))).ShouldBe(1);
    }

    [Fact]
    public void Slot_Default_JednaVanjska_StadionZatvara()
        => Outer(Classify(new SlotTemplate().Generate(Empty))).ShouldBe(1);

    [Fact]
    public void Slot_Validacija_DuljinaManjaOdSirine_Greska()
        => new SlotTemplate().Validate(Set(("length", 10.0), ("width", 20.0))).ShouldNotBeEmpty();

    [Fact]
    public void Sesterokut_Default_JednaVanjska()
    {
        var contours = Classify(new HexagonTemplate().Generate(Empty));
        Outer(contours).ShouldBe(1);
        Holes(contours).ShouldBe(0);
    }

    [Fact]
    public void Sesterokut_OtvorKljucaJeParametar_MijenjaOkvir()
    {
        var s = Classify(new HexagonTemplate().Generate(Set(("acrossFlats", 30.0)))).Single().Bounds.Width;
        var l = Classify(new HexagonTemplate().Generate(Set(("acrossFlats", 90.0)))).Single().Bounds.Width;
        l.ShouldBeGreaterThan(s);
    }
}
