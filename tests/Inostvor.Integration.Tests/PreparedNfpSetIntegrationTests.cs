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
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>
/// N5.4 korak 3 — producent nad STVARNIM servisima (Clipper). Pravokutnik + prsten pod [0°, 90°]:
/// 4 varijante → 16 NFP-ova. Svaki NFP iz skupa mora biti bitovno isti kao izravan poziv servisa, a
/// svaka varijanta bitovno ista kao izravan <c>FromContours</c>.
/// </summary>
public sealed class PreparedNfpSetIntegrationTests
{
    private static PartGeometryResolver BuildResolver() => new(
        new NetDxfImporter(),
        new ShapeTemplateCatalog(new IShapeTemplate[]
        {
            new RingTemplate(),
            new PlateWith4HolesTemplate(),
            new CircleTemplate(),
            new RectangleTemplate(),
        }));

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
    public void StvarniServisi_SkupJePotpunIBitovnoJednakIzravnomIzracunu()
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

        var options = new NestingGeometryOptions { SpacingBetweenPartsMm = 4.0, TessellationToleranceMm = 0.05 };
        var geometry = new NestingGeometryService(BuildResolver(), BuildPipeline());
        var konture = new Dictionary<Guid, IReadOnlyList<Contour>>
        {
            [pravokutnik.Id] = ContoursOf(pravokutnik),
            [prsten.Id] = ContoursOf(prsten),
        };

        // N5.4 korak 4.1: dvije faze — razrješenje, pa parovi samo nad potpunim razrješenjem.
        var producent = new PreparedNfpSetBuilder(geometry, new NestingCollisionService());
        var razrjesenje = producent.ResolveVariants(
            new NfpPreparationInput
            {
                Parts = [.. konture.Select(k => new NfpPartContours { PartId = k.Key, Contours = k.Value })],
                RotationsDegrees = [0.0, 90.0],
                Options = options,
            },
            CancellationToken.None);

        razrjesenje.IsComplete.ShouldBeTrue();
        razrjesenje.UnresolvedPartIds.ShouldBeEmpty();

        var skup = producent.PreparePairs(razrjesenje, progress: null, CancellationToken.None);

        skup.Variants.Count.ShouldBe(4);
        skup.NfpCount.ShouldBe(16);

        // Svježi servis — bez dijeljenog keša, da usporedba ne bi bila tautologija.
        var izravno = new NestingCollisionService();

        foreach (var v in skup.Variants)
        {
            var ocekivana = geometry.FromContours(v.PartId, konture[v.PartId], v.RotationDegrees, options).Polygon!;
            IstiNizTocaka(skup.Variant(v).Outline, ocekivana.Outline);
            skup.Variant(v).Key.ShouldBe(ocekivana.Key);
        }

        foreach (var s in skup.Variants)
        {
            foreach (var m in skup.Variants)
            {
                var ocekivani = izravno.GetForbiddenTranslations(skup.Variant(s), skup.Variant(m));
                var izSkupa = skup.Get(s, m);

                izSkupa.Stationary.ShouldBe(ocekivani.Stationary);
                izSkupa.Moving.ShouldBe(ocekivani.Moving);
                IstiNizTocaka(izSkupa.Outline, ocekivani.Outline);
            }
        }
    }

    private static void IstiNizTocaka(IReadOnlyList<Inostvor.Kernel.Primitives.Point2> a, IReadOnlyList<Inostvor.Kernel.Primitives.Point2> b)
    {
        a.Count.ShouldBe(b.Count);
        for (var i = 0; i < a.Count; i++)
        {
            a[i].X.ShouldBe(b[i].X);
            a[i].Y.ShouldBe(b[i].Y);
        }
    }
}
