using Inostvor.Cam.Nesting;
using Inostvor.Cam.Offset;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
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
/// N5.4 4.4d — NFP raspoređivač nad STVARNOM geometrijom (Clipper): pravokutnik i prsten pod [0°, 90°].
///
/// <para>Provjera je NEOVISNA o pretrazi: stvarni (nenapuhani) obrisi postavljenih komada ne smiju se
/// preklapati (površina presjeka iz Clippera), a najmanja udaljenost mora biti zadani razmak — uz toleranciju
/// ε dodira i tetive tessellacije.</para>
/// </summary>
public sealed class NfpSheetArrangeIntegrationTests
{
    private const double Razmak = 4.0;

    private static PartGeometryResolver BuildResolver() => new(
        new NetDxfImporter(),
        new ShapeTemplateCatalog(new IShapeTemplate[] { new RingTemplate(), new RectangleTemplate() }));

    private static GeometryPipeline BuildPipeline() => new(
        new ContourBuilder(),
        new ContourClassifier(),
        new ToolpathValidator(
        [
            new OpenContourRule(),
            new JoinedGapsRule(),
            new SelfIntersectionRule(),
            new DuplicateGeometryRule(),
        ]));

    private static IReadOnlyList<Contour> ContoursOf(Part part)
        => BuildPipeline().Process(BuildResolver().Resolve(part.Source, []), ContourBuildSettings.Default).Contours;

    [Fact]
    public void StvarnaGeometrija_BezPreklapanjaIUzZadaniRazmak()
    {
        var pravokutnik = new Part
        {
            Name = "Pravokutnik",
            Source = PartSource.FromShape("std.rectangle", new Dictionary<string, double>
            {
                ["width"] = 100.0,
                ["height"] = 60.0,
                ["corner"] = 0.0,
            }),
        };
        var prsten = new Part
        {
            Name = "Prsten",
            Source = PartSource.FromShape("inostvor.shape.ring", new Dictionary<string, double>
            {
                ["outer"] = 80.0,
                ["inner"] = 40.0,
            }),
        };

        var konture = new Dictionary<Guid, IReadOnlyList<Contour>>
        {
            [pravokutnik.Id] = ContoursOf(pravokutnik),
            [prsten.Id] = ContoursOf(prsten),
        };

        var lim = Guid.NewGuid();
        double[] kutovi = [0.0, 90.0];
        var placements = new[] { pravokutnik.Id, pravokutnik.Id, pravokutnik.Id, prsten.Id, prsten.Id }
            .Select(id => new Placement { PartId = id, SheetId = lim })
            .ToList();

        var okviri = new Dictionary<SheetArrangeOrientationKey, Aabb>();
        foreach (var p in placements)
        {
            foreach (var kut in kutovi)
            {
                okviri[new SheetArrangeOrientationKey(p.Id, kut)] =
                    PlacementOrientation.Bounds(p with { Position = Point2.Origin, RotationDegrees = kut }, konture[p.PartId])!.Value;
            }
        }

        var ulaz = new SheetArrangeInput
        {
            UsableSheetBounds = new Aabb(10.0, 10.0, 410.0, 310.0),
            SpacingBetweenPartsMm = Razmak,
            AllowedRotationsDegrees = kutovi,
            Placements = placements,
            OrientedBounds = okviri,
        };

        var opcije = new NestingGeometryOptions
        {
            SpacingBetweenPartsMm = Razmak,
            TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
        };
        var geometrija = new NestingGeometryService(BuildResolver(), BuildPipeline());
        var producent = new PreparedNfpSetBuilder(geometrija, new NestingCollisionService());
        var razrjesenje = producent.ResolveVariants(
            new NfpPreparationInput
            {
                Parts = [.. konture.Select(k => new NfpPartContours { PartId = k.Key, Contours = k.Value })],
                RotationsDegrees = kutovi,
                Options = opcije,
            },
            CancellationToken.None);
        var skup = producent.PreparePairs(razrjesenje, null, CancellationToken.None);

        var rezultat = new NfpSheetArrangeStrategy().Arrange(ulaz, skup);

        rezultat.Outcome.ShouldBe(SheetArrangeOutcome.Success);

        // Stvarni obrisi (razmak 0 = bez napuhivanja), postavljeni na lim.
        var bezRazmaka = opcije with { SpacingBetweenPartsMm = 0.0 };
        var obrisi = rezultat.Placements
            .Select(p => MjernaGeometrija.Pomak(
                [.. geometrija.FromContours(p.PartId, konture[p.PartId], p.RotationDegrees, bezRazmaka).Polygon!.Outline],
                p.Position))
            .ToList();

        for (var i = 0; i < obrisi.Count; i++)
        {
            // Unutar korisne plohe.
            Aabb.FromPoints(obrisi[i]).MinX.ShouldBeGreaterThanOrEqualTo(10.0 - 0.02);
            Aabb.FromPoints(obrisi[i]).MinY.ShouldBeGreaterThanOrEqualTo(10.0 - 0.02);

            for (var j = i + 1; j < obrisi.Count; j++)
            {
                ClipperAdapter.IntersectionArea(obrisi[i], obrisi[j]).ShouldBeLessThan(1e-3);
                MjernaGeometrija.NajmanjaUdaljenost(obrisi[i], obrisi[j]).ShouldBeGreaterThanOrEqualTo(Razmak - 0.1);
            }
        }
    }
}
