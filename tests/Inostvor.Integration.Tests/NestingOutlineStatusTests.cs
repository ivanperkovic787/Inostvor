using Inostvor.Cam.Nesting;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Geometry.Contours;
using Inostvor.Geometry.Rules;
using Inostvor.Geometry.Shapes;
using Inostvor.Geometry.Validation;
using Inostvor.Import.NetDxf;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>
/// N5.4 korak 4.4a — <c>FromContours</c> vraća rezultat S RAZLOGOM (S7, I1, I2, I3).
///
/// <code>
/// točno 1 Outer, valjan  → Outline
/// &gt; 1 Outer             → BoundingFrame   (okvir = OrientedBounds ± razmak/2, vlastiti otisak)
/// 0 Outer                → Unresolved
/// degeneriran obris      → Unresolved
/// </code>
/// </summary>
public sealed class NestingOutlineStatusTests
{
    private const double Razmak = 4.0;

    private static NestingGeometryService BuildService() => new(
        new PartGeometryResolver(
            new NetDxfImporter(),
            new ShapeTemplateCatalog(new IShapeTemplate[] { new RectangleTemplate() })),
        new GeometryPipeline(
            new ContourBuilder(),
            new ContourClassifier(),
            new ToolpathValidator(
            [
                new OpenContourRule(),
                new JoinedGapsRule(),
                new SelfIntersectionRule(),
                new DuplicateGeometryRule(),
            ])));

    private static NestingGeometryOptions Opcije()
        => new() { SpacingBetweenPartsMm = Razmak, TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm };

    private static ImportedEntity Pravokutnik(double x, double y, double w, double h) => new(
    [
        new LineSeg(new Point2(x, y), new Point2(x + w, y)),
        new LineSeg(new Point2(x + w, y), new Point2(x + w, y + h)),
        new LineSeg(new Point2(x + w, y + h), new Point2(x, y + h)),
        new LineSeg(new Point2(x, y + h), new Point2(x, y)),
    ], "0", "TEST", null);

    /// <summary>Dva odvojena tijela: 100×60 u ishodištu i 40×40 desno od njega.</summary>
    private static IReadOnlyList<Contour> DvaTijela()
    {
        var konture = new ContourClassifier().Classify(new ContourBuilder().Build(
            [Pravokutnik(0.0, 0.0, 100.0, 60.0), Pravokutnik(130.0, 10.0, 40.0, 40.0)],
            ContourBuildSettings.Default).Contours);

        konture.Count(c => c.Kind == ContourKind.Outer).ShouldBe(2, "preduvjet: dva tijela");
        return konture;
    }

    private static Aabb OrijentiraniOkvir(IReadOnlyList<Contour> konture, double kut)
        => PlacementOrientation.Bounds(
            new Placement { PartId = Guid.Empty, SheetId = Guid.Empty, Position = Point2.Origin, RotationDegrees = kut },
            konture)!.Value;

    /// <summary>
    /// Okvir je IST izvor kao IFP: <c>PlacementOrientation.Bounds</c> pod θ, napuhan za razmak/2.
    /// 37° dokazuje da se okvir računa iz zakrenutih kontura, a ne zakretanjem okvira od 0°.
    /// </summary>
    [Theory]
    [InlineData(0.0)]
    [InlineData(90.0)]
    [InlineData(37.0)]
    public void ViseTijela_OkvirJeOrijentiraniOkvirPlusPolaRazmaka(double kut)
    {
        var konture = DvaTijela();

        var rezultat = BuildService().FromContours(Guid.NewGuid(), konture, kut, Opcije());

        rezultat.Status.ShouldBe(NestingOutlineStatus.BoundingFrame);
        var okvir = OrijentiraniOkvir(konture, kut);
        var b = rezultat.Polygon!.Bounds;
        b.MinX.ShouldBe(okvir.MinX - (Razmak / 2.0), 0.01);
        b.MinY.ShouldBe(okvir.MinY - (Razmak / 2.0), 0.01);
        b.MaxX.ShouldBe(okvir.MaxX + (Razmak / 2.0), 0.01);
        b.MaxY.ShouldBe(okvir.MaxY + (Razmak / 2.0), 0.01);
    }

    /// <summary>
    /// Otisak okvira se NE poklapa s otiskom obrisa nijednog od tijela — inače bi isti ključ keša nosio
    /// dva različita poligona (okvir naspram obrisa) i singleton keš bi vratio pogrešan NFP.
    /// </summary>
    [Fact]
    public void OtisakOkvira_RazlicitOdOtiskaObrisaSvakogTijela()
    {
        var konture = DvaTijela();
        var servis = BuildService();

        var okvir = servis.FromContours(Guid.NewGuid(), konture, 0.0, Opcije()).Polygon!.Key.Geometry;

        foreach (var tijelo in konture.Where(c => c.Kind == ContourKind.Outer))
        {
            var obris = servis.FromContours(Guid.NewGuid(), [tijelo], 0.0, Opcije());
            obris.Status.ShouldBe(NestingOutlineStatus.Outline);
            obris.Polygon!.Key.Geometry.ShouldNotBe(okvir);
        }
    }

    /// <summary>Determinizam, i rotacija ostaje zasebno polje ključa — otisak okvira isti pod svim kutovima.</summary>
    [Fact]
    public void Okvir_DeterministicanIRotacijaUKljucu()
    {
        var konture = DvaTijela();
        var servis = BuildService();

        var a = servis.FromContours(Guid.NewGuid(), konture, 90.0, Opcije()).Polygon!;
        var b = servis.FromContours(Guid.NewGuid(), konture, 90.0, Opcije()).Polygon!;
        var nula = servis.FromContours(Guid.NewGuid(), konture, 0.0, Opcije()).Polygon!;

        b.Key.ShouldBe(a.Key);
        nula.Key.Geometry.ShouldBe(a.Key.Geometry);
        nula.Key.RotationDegrees.ShouldBe(0.0);
        a.Key.RotationDegrees.ShouldBe(90.0);
    }

    /// <summary>Degeneriran obris (manje od 3 točke) je <c>Unresolved</c> — okvir se namjerno ne koristi.</summary>
    [Fact]
    public void DegeneriranObris_JeUnresolved()
    {
        var a = new Point2(0.0, 0.0);
        var b = new Point2(50.0, 0.0);
        var degenerirana = new Contour(
            1, new Polyline2([new LineSeg(a, b), new LineSeg(b, a)]), "0", ContourKind.Outer, closedByTolerance: false);

        var rezultat = BuildService().FromContours(Guid.NewGuid(), [degenerirana], 0.0, Opcije());

        rezultat.Status.ShouldBe(NestingOutlineStatus.Unresolved);
        rezultat.Polygon.ShouldBeNull();
    }

    /// <summary>Rezultat se ne može sastaviti s nemogućom kombinacijom — tvornice to jamče.</summary>
    [Fact]
    public void Rezultat_InvarijantaPoligona()
    {
        NestingOutlineResult.Unresolved.Polygon.ShouldBeNull();
        Should.Throw<ArgumentNullException>(() => NestingOutlineResult.Outline(null!));
        Should.Throw<ArgumentNullException>(() => NestingOutlineResult.BoundingFrame(null!));
    }
}
