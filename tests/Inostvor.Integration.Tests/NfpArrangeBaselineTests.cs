using System.Diagnostics;
using System.Globalization;
using System.Text;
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
/// N5.4 4.4e — PRODUKCIJSKI BASELINE cijelog PRESLOŽI toka NFP raspoređivača: stvarne DXF konture →
/// <c>ResolveVariants</c> → <c>PreparePairs</c> → <c>NfpSheetArrangeStrategy.Arrange</c>.
///
/// <para>MJERENJE, ne test ugovora (trait <c>Kategorija=Mjerenje</c>). Tri faze se mjere ODVOJENO. Ništa se
/// ne optimizira prije ovih brojeva.</para>
/// </summary>
public sealed class NfpArrangeBaselineTests
{
    private const double Razmak = 5.0;
    private const double Margina = 10.0;
    private const double SirinaLima = 2000.0;
    private const double VisinaLima = 1000.0;

    private static readonly double[] Kutovi = [0.0, 90.0];

    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void Baseline_SubIFi55_Po8_Rotacije0i90()
    {
        var sub = Ucitaj("sub_93x51.dxf");
        var fi55 = Ucitaj("fi55.dxf");
        var konture = new Dictionary<Guid, IReadOnlyList<Contour>> { [sub.Id] = sub.Konture, [fi55.Id] = fi55.Konture };

        var lim = Guid.NewGuid();
        var placements = Enumerable.Repeat(sub.Id, 8).Concat(Enumerable.Repeat(fi55.Id, 8))
            .Select(id => new Placement { PartId = id, SheetId = lim })
            .ToList();

        var okviri = new Dictionary<SheetArrangeOrientationKey, Aabb>();
        foreach (var p in placements)
        {
            foreach (var kut in Kutovi)
            {
                okviri[new SheetArrangeOrientationKey(p.Id, kut)] =
                    PlacementOrientation.Bounds(p with { Position = Point2.Origin, RotationDegrees = kut }, konture[p.PartId])!.Value;
            }
        }

        var ulaz = new SheetArrangeInput
        {
            UsableSheetBounds = new Aabb(Margina, Margina, SirinaLima - Margina, VisinaLima - Margina),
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

        var geometrija = new NestingGeometryService(Resolver(), Pipeline());
        var producent = new PreparedNfpSetBuilder(geometrija, new NestingCollisionService());

        // ---- 1. Faza varijanti --------------------------------------------------------------------------
        var sw = Stopwatch.StartNew();
        var razrjesenje = producent.ResolveVariants(
            new NfpPreparationInput
            {
                Parts = [.. konture.Select(k => new NfpPartContours { PartId = k.Key, Contours = k.Value })],
                RotationsDegrees = Kutovi,
                Options = opcije,
            },
            CancellationToken.None);
        var msVarijante = sw.Elapsed.TotalMilliseconds;
        razrjesenje.IsComplete.ShouldBeTrue();

        // ---- 2. Faza parova ----------------------------------------------------------------------------
        sw.Restart();
        var skup = producent.PreparePairs(razrjesenje, null, CancellationToken.None);
        var msParovi = sw.Elapsed.TotalMilliseconds;

        // ---- 3. Pretraga -------------------------------------------------------------------------------
        sw.Restart();
        var rezultat = new NfpSheetArrangeStrategy().Arrange(ulaz, skup);
        var msPretraga = sw.Elapsed.TotalMilliseconds;

        rezultat.Outcome.ShouldBe(SheetArrangeOutcome.Success);
        rezultat.Placements.Count.ShouldBe(16);

        // ---- Provjera, NEOVISNA o pretrazi -------------------------------------------------------------
        var bezRazmaka = opcije with { SpacingBetweenPartsMm = 0.0 };
        var obrisi = rezultat.Placements
            .Select(p => MjernaGeometrija.Pomak(
                [.. geometrija.FromContours(p.PartId, konture[p.PartId], p.RotationDegrees, bezRazmaka).Polygon!.Outline],
                p.Position))
            .ToList();

        var najmanjiRazmak = double.PositiveInfinity;
        var najvecePreklapanje = 0.0;
        for (var i = 0; i < obrisi.Count; i++)
        {
            for (var j = i + 1; j < obrisi.Count; j++)
            {
                najvecePreklapanje = Math.Max(najvecePreklapanje, ClipperAdapter.IntersectionArea(obrisi[i], obrisi[j]));
                najmanjiRazmak = Math.Min(najmanjiRazmak, MjernaGeometrija.NajmanjaUdaljenost(obrisi[i], obrisi[j]));
            }
        }

        var okvirRasporeda = obrisi.Select(Aabb.FromPoints).Aggregate(Aabb.Union);

        var sb = new StringBuilder();
        sb.AppendLine("# N5.5 — C1 BASELINE NFP raspoređivača");
        sb.AppendLine();
        sb.AppendLine("> **C1 baseline** — NFP parovi se računaju blok-unijom (`ClipperAdapter.MinkowskiDiffBlocks`,");
        sb.AppendLine("> `docs/design/N5-5-ODLUKA-C1.md`). Povijesni baseline prije C1 (jedna Clipperova unija) ostaje");
        sb.AppendLine("> nepromijenjen u `N5-4-BASELINE.md` i NIJE dobiven C1-om.");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Generirano: {DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} — `NfpArrangeBaselineTests` (trait `Mjerenje`)."));
        sb.AppendLine();
        sb.AppendLine("## Slučaj: `sub_93x51` × 8 + `fi55` × 8");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Lim {SirinaLima:0} × {VisinaLima:0} mm, margina {Margina:0} mm, razmak {Razmak:0} mm, `AllowedRotations = [0, 90]`, tolerancija tessellacije {NestingGeometryOptions.DefaultTessellationToleranceMm} mm. Produkcijski lanac, **bez redukcije obrisa**."));
        sb.AppendLine();
        sb.AppendLine("| faza | vrijednost |");
        sb.AppendLine("|---|---|");
        sb.AppendLine(FormattableString.Invariant($"| varijante (`ResolveVariants`) | {razrjesenje.Variants.Count} varijanti, **{msVarijante:0} ms** |"));
        sb.AppendLine(FormattableString.Invariant($"| parovi (`PreparePairs`) | {skup.NfpCount} NFP-ova, **{msParovi:0} ms** ({msParovi / Math.Max(1, skup.NfpCount):0.0} ms/par) |"));
        sb.AppendLine(FormattableString.Invariant($"| pretraga (`Arrange`) | 16 komada, **{msPretraga:0} ms** |"));
        sb.AppendLine(FormattableString.Invariant($"| **ukupno** | **{msVarijante + msParovi + msPretraga:0} ms** |"));
        sb.AppendLine();
        sb.AppendLine("Provjera rezultata (stvarni, nenapuhani obrisi — neovisno o pretrazi):");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant($"- ishod `{rezultat.Outcome}`, postavljeno {rezultat.Placements.Count} / 16;"));
        sb.AppendLine(FormattableString.Invariant($"- najveća površina preklapanja: {najvecePreklapanje:0.######} mm²;"));
        sb.AppendLine(FormattableString.Invariant($"- najmanji razmak među komadima: {najmanjiRazmak:0.###} mm (zadano {Razmak:0});"));
        sb.AppendLine(FormattableString.Invariant($"- okvir rasporeda: {okvirRasporeda.Width:0.#} × {okvirRasporeda.Height:0.#} mm."));
        sb.AppendLine();
        sb.AppendLine("## Doseg");
        sb.AppendLine();
        sb.AppendLine("- Jedno pokretanje; N4 je izmjerio ~2× rasipanje vremena NFP-a između pokretanja.");
        sb.AppendLine("- LUBANJA-klasa **namjerno nije** u ovom baselineu (odluka 4.4e): par LUBANJA × LUBANJA bez redukcije");
        sb.AppendLine("  nije završio ni nakon 122 s u N4, pa bi rezultat mjerio trošak Clippera/predračuna, a ne pretragu.");
        sb.AppendLine("  Redukcija obrisa i LUBANJA su zasebna sljedeća tema.");
        sb.AppendLine("- Nijedna optimizacija nije uvedena prije ovog broja.");

        File.WriteAllText(Path.Combine(ArtifactDir(), "N5-5-BASELINE-C1.md"), sb.ToString());

        najvecePreklapanje.ShouldBeLessThan(1e-3);
        najmanjiRazmak.ShouldBeGreaterThanOrEqualTo(Razmak - 0.1);
    }

    // ---- Pomoćno ---------------------------------------------------------------------------------------

    private sealed record Dio(Guid Id, IReadOnlyList<Contour> Konture);

    /// <summary>Stvarne konture iz DXF-a istim lancem kao aplikacija (resolver → cjevovod).</summary>
    private static Dio Ucitaj(string fileName)
    {
        var source = ProjectDxfSource.Create(fileName, IntegrationChain.ByVendor(fileName));
        var part = new Part { Name = fileName, Source = PartSource.FromDxf(source.Id) };
        var entities = Resolver().Resolve(part.Source, [source]);
        return new Dio(part.Id, Pipeline().Process(entities, ContourBuildSettings.Default).Contours);
    }

    private static PartGeometryResolver Resolver() => new(
        new NetDxfImporter(),
        new ShapeTemplateCatalog(new IShapeTemplate[] { new RingTemplate(), new PlateWith4HolesTemplate() }));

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

    private static string ArtifactDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Inostvor.sln")))
        {
            dir = dir.Parent;
        }

        dir.ShouldNotBeNull("korijen repozitorija nije pronađen");
        var path = Path.Combine(dir.FullName, "artifacts", "nfp-spike");
        Directory.CreateDirectory(path);
        return path;
    }
}
