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
/// N5.11 M2 GATE — JEDAN transformacijski lanac za fiksni komad: ono što korisnik vidi na limu
/// (<see cref="PlacementTransform"/>), obris za NFP (varijanta fiksnog iz <c>ResolveVariants</c>) i gabarit
/// (<see cref="PlacementOrientation.Bounds"/>) moraju se slagati — posebno za zrcaljenje + 90°, gdje redoslijed
/// transformacija mijenja rezultat. Stvarna geometrija (<c>NestingGeometryService</c>), asimetričan L bez lukova, pa se
/// skup vrhova uspoređuje egzaktno.
/// </summary>
public sealed class NfpFiksnaVarijantaLanacTests
{
    private const double Tol = 1e-9;

    [Theory]
    [InlineData(90.0, MirrorMode.Horizontal)]
    [InlineData(270.0, MirrorMode.Horizontal)]
    [InlineData(90.0, MirrorMode.Vertical)]
    [InlineData(180.0, MirrorMode.None)]
    public void VarijantaFiksnog_JeIstiLanacKaoPrikazIGabarit(double kut, MirrorMode zrcaljenje)
    {
        var konture = LOblik();
        var dio = Guid.NewGuid();
        var placement = new Placement { PartId = dio, SheetId = Guid.Empty, Position = Point2.Origin, RotationDegrees = kut, Mirror = zrcaljenje };

        var poligon = VarijantaFiksnog(dio, konture, kut, zrcaljenje, razmak: 0.0);

        // 1. Prikaz: isti skup vrhova kao PlacementTransform nad vanjskom konturom.
        var prikaz = new PlacementTransform(placement).Apply(konture.Single(c => c.Kind == ContourKind.Outer));
        Skup(poligon.Outline).SetEquals(Skup(prikaz.Polyline.Select(s => s.StartPoint))).ShouldBeTrue("NFP obris = ono što se crta");

        // 2. Gabarit: isti kao PlacementOrientation.Bounds (izvor OrientedBounds).
        var gabarit = PlacementOrientation.Bounds(placement, konture)!.Value;
        poligon.Bounds.MinX.ShouldBe(gabarit.MinX, Tol);
        poligon.Bounds.MinY.ShouldBe(gabarit.MinY, Tol);
        poligon.Bounds.MaxX.ShouldBe(gabarit.MaxX, Tol);
        poligon.Bounds.MaxY.ShouldBe(gabarit.MaxY, Tol);

        // 3. Napuhivanje razmaka ide PREMA VAN i za zrcaljeni obris (zrcaljenje obrne namotaj).
        var napuhan = VarijantaFiksnog(dio, konture, kut, zrcaljenje, razmak: 5.0);
        napuhan.Bounds.MinX.ShouldBe(gabarit.MinX - 2.5, 1e-3);
        napuhan.Bounds.MaxX.ShouldBe(gabarit.MaxX + 2.5, 1e-3);
        napuhan.Bounds.MinY.ShouldBe(gabarit.MinY - 2.5, 1e-3);
        napuhan.Bounds.MaxY.ShouldBe(gabarit.MaxY + 2.5, 1e-3);
    }

    /// <summary>
    /// ČUVAR protiv praznog dokaza: za zrcaljenje + 90° redoslijed transformacija STVARNO mijenja rezultat, pa test iznad
    /// ne bi prošao varijanti koja rotira pa zrcali.
    /// </summary>
    [Fact]
    public void ZrcaljenjePlus90_RedoslijedMijenjaRezultat()
    {
        var vanjska = LOblik().Single(c => c.Kind == ContourKind.Outer);
        var tocke = vanjska.Polyline.Select(s => s.StartPoint).ToList();

        var zrcaliPaRotiraj = Skup(tocke.Select(p => new Point2(-p.Y, -p.X)));   // M_H, pa R(90): (−x, y) → (−y, −x)
        var rotirajPaZrcali = Skup(tocke.Select(p => new Point2(p.Y, p.X)));     // R(90), pa M_H: (−y, x) → (y, x)

        zrcaliPaRotiraj.SetEquals(rotirajPaZrcali).ShouldBeFalse();

        var transform = new PlacementTransform(new Placement
        {
            PartId = Guid.Empty, SheetId = Guid.Empty, Position = Point2.Origin, RotationDegrees = 90.0, Mirror = MirrorMode.Horizontal,
        });
        Skup(tocke.Select(p => transform.Apply(p))).SetEquals(zrcaliPaRotiraj).ShouldBeTrue("PlacementTransform: zrcaljenje → rotacija");
    }

    private static NestingPolygon VarijantaFiksnog(Guid dio, IReadOnlyList<Contour> konture, double kut, MirrorMode zrcaljenje, double razmak)
    {
        var producent = new PreparedNfpSetBuilder(new NestingGeometryService(Resolver(), Pipeline()), new NestingCollisionService());
        var razrjesenje = producent.ResolveVariants(
            new NfpPreparationInput
            {
                Parts = [new NfpPartContours { PartId = dio, Contours = konture }],
                RotationsDegrees = [0.0],
                Options = new NestingGeometryOptions
                {
                    SpacingBetweenPartsMm = razmak,
                    TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
                },
                AdditionalVariants = [new NfpVariantKey(dio, kut) { Mirror = zrcaljenje }],
            },
            CancellationToken.None);

        razrjesenje.IsComplete.ShouldBeTrue();
        var kljuc = new NfpVariantKey(dio, kut) { Mirror = zrcaljenje };
        razrjesenje.Polygons[kljuc].Key.Mirror.ShouldBe(zrcaljenje);
        return razrjesenje.Polygons[kljuc];
    }

    /// <summary>Asimetričan L (bez lukova), ishodište izvan obrisa — da pomak ishodišta ne može ostati nezamijećen.</summary>
    private static IReadOnlyList<Contour> LOblik()
    {
        (double X, double Y)[] t = [(10, 5), (110, 5), (110, 35), (40, 35), (40, 85), (10, 85)];
        var bridovi = new LineSeg[t.Length];
        for (var i = 0; i < t.Length; i++)
        {
            var a = t[i];
            var b = t[(i + 1) % t.Length];
            bridovi[i] = new LineSeg(new Point2(a.X, a.Y), new Point2(b.X, b.Y));
        }

        var entiteti = new[] { new ImportedEntity(bridovi, "0", "TEST", null) };
        return new ContourClassifier().Classify(new ContourBuilder().Build(entiteti, ContourBuildSettings.Default).Contours);
    }

    private static HashSet<(long, long)> Skup(IEnumerable<Point2> tocke)
        => [.. tocke.Select(p => ((long)Math.Round(p.X * 1e6), (long)Math.Round(p.Y * 1e6)))];

    private static PartGeometryResolver Resolver() => new(
        new NetDxfImporter(),
        new ShapeTemplateCatalog(new IShapeTemplate[] { new RingTemplate() }));

    private static GeometryPipeline Pipeline() => new(
        new ContourBuilder(),
        new ContourClassifier(),
        new ToolpathValidator(
        [
            new OpenContourRule(),
            new JoinedGapsRule(),
            new SelfIntersectionRule(),
            new DuplicateGeometryRule(),
        ]));
}
