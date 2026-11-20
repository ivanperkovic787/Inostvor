using Inostvor.Cam.Nesting;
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
/// Regresija: zaobljeni kutovi NFP-a (razmak) dopuštaju položaj u zarezu između dva susjeda nekoliko µm ISPOD reda
/// (npr. y = 114,986 umjesto 115), pa je čisto (Y, X) pravilo birao taj položaj ispred početka reda i ostavljalo rupu
/// veličine komada. Unutar uskog Y-pojasa mora pobijediti najmanji X.
/// </summary>
public sealed class NfpRowStartTests
{
    private const double Razmak = 10.0;
    private const double Margina = 5.0;
    private const double Lim = 600.0;
    private static readonly double[] Kutovi = [0.0, 90.0];

    [Fact]
    public void Sesti_kvadrat_pocinje_drugi_red_uz_lijevi_rub()
    {
        var r = Slozi(6);

        r.Count(p => p.Position.Y < 50.0).ShouldBe(5);
        var sesti = r.Single(p => p.Position.Y > 50.0);
        sesti.Position.X.ShouldBe(Margina, 1e-3);
        sesti.Position.Y.ShouldBe(Margina + 100.0 + Razmak, 0.1);
    }

    [Fact]
    public void Dvadeset_pet_kvadrata_stane_na_jedan_lim()
    {
        // 5 x 100 + 4 x 10 = 540 <= 590 u obje osi.
        var r = Slozi(25);

        r.Count.ShouldBe(25);
        r.Max(p => p.BoundingBox.MaxX).ShouldBeLessThanOrEqualTo(Lim - Margina + 1e-3);
        r.Max(p => p.BoundingBox.MaxY).ShouldBeLessThanOrEqualTo(Lim - Margina + 1e-3);
    }

    private static List<Placement> Slozi(int komada)
    {
        var part = new Part
        {
            Name = "std.rectangle",
            Source = PartSource.FromShape(
                "std.rectangle",
                new Dictionary<string, double> { ["width"] = 100.0, ["height"] = 100.0, ["corner"] = 0.0 }),
        };
        var resolver = new PartGeometryResolver(
            new NetDxfImporter(),
            new ShapeTemplateCatalog(new IShapeTemplate[] { new RectangleTemplate() }));
        var pipeline = new GeometryPipeline(
            new ContourBuilder(),
            new ContourClassifier(),
            new ToolpathValidator(
            [
                new OpenContourRule(),
                new JoinedGapsRule(),
                new SelfIntersectionRule(),
                new DuplicateGeometryRule(),
            ]));
        var konture = pipeline.Process(resolver.Resolve(part.Source, []), ContourBuildSettings.Default).Contours;

        var lim = Guid.NewGuid();
        var placements = Enumerable.Range(0, komada).Select(_ => new Placement { PartId = part.Id, SheetId = lim }).ToList();
        var okviri = new Dictionary<SheetArrangeOrientationKey, Aabb>();
        foreach (var p in placements)
        {
            foreach (var kut in Kutovi)
            {
                okviri[new SheetArrangeOrientationKey(p.Id, kut)] =
                    PlacementOrientation.Bounds(p with { Position = Point2.Origin, RotationDegrees = kut }, konture)!.Value;
            }
        }

        var ulaz = new SheetArrangeInput
        {
            UsableSheetBounds = new Aabb(Margina, Margina, Lim - Margina, Lim - Margina),
            SpacingBetweenPartsMm = Razmak,
            AllowedRotationsDegrees = Kutovi,
            Placements = placements,
            OrientedBounds = okviri,
        };
        var opcije = new NestingGeometryOptions
        {
            SpacingBetweenPartsMm = Razmak,
            TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
        };
        var producent = new PreparedNfpSetBuilder(new NestingGeometryService(resolver, pipeline), new NestingCollisionService());
        var razrjesenje = producent.ResolveVariants(
            new NfpPreparationInput
            {
                Parts = [new NfpPartContours { PartId = part.Id, Contours = konture }],
                RotationsDegrees = Kutovi,
                Options = opcije,
            },
            CancellationToken.None);
        var rezultat = new NfpSheetArrangeStrategy().Arrange(ulaz, producent.PreparePairs(razrjesenje, null, CancellationToken.None));
        rezultat.Outcome.ShouldBe(SheetArrangeOutcome.Success);
        return [.. rezultat.Placements];
    }
}
