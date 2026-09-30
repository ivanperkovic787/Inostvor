using System.Diagnostics;
using System.Globalization;
using System.Text;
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
/// N5.6 — MJERENJE prije odluke o rotacijskoj deduplikaciji (nakon C1). Produkcija se NE mijenja.
///
/// <para>Za tri skupa (sub + fi55, K = katalog, D = DXFPAR0101–0105) mjeri se cijeli produkcijski tok
/// (<c>ResolveVariants</c> → <c>PreparePairs</c> → <c>NfpSheetArrangeStrategy.Arrange</c>) i, zasebno, vrijeme
/// svakog para (nova instanca <c>NestingCollisionService</c> po paru — C1, bez keša).</para>
///
/// <para><b>Klasa para po ključu</b> (bez geometrijske usporedbe): (otisak nepomičnog, otisak pomičnog, Δ) gdje je
/// Δ = kut pomičnog − kut nepomičnog, normaliziran u [0°, 360°). Za [0°, 90°] četiri kombinacije po paru dijelova
/// daju tri klase (Δ = 0, 90, 270).</para>
///
/// <para><b><c>PotentialSavedPairTime</c></b> = suma IZMJERENIH vremena parova čija je klasa već viđena ranije u
/// redoslijedu producenta. To je mjerna procjena, NE ostvarena optimizacija: pretpostavlja da bi se duplikat
/// dobio rotacijom već izračunatog NFP-a bez troška, i ne provjerava geometrijsku valjanost takve rotacije.</para>
/// </summary>
public sealed class NfpRotationDedupMeasurementTests
{
    private const double Razmak = 5.0;
    private const double Margina = 10.0;

    private static readonly double[] Kutovi = [0.0, 90.0];

    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void IzmjeriRotacijskuDeduplikaciju()
    {
        var izvjestaj = Path.Combine(ArtifactDir(), "N5-6-ROTACIJA-MJERENJE.md");
        var sb = new StringBuilder();
        void Flush() => File.WriteAllText(izvjestaj, sb.ToString());

        sb.AppendLine("# N5.6 — Rotacijska deduplikacija: mjerenje prije odluke (nakon C1)");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Generirano: {DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} — `NfpRotationDedupMeasurementTests` (trait `Mjerenje`). Produkcija nije mijenjana; NFP parovi se računaju C1 (`MinkowskiDiffBlocks`)."));
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Razmak {Razmak:0} mm, margina {Margina:0} mm, kutovi [0°, 90°], tessellacija {NestingGeometryOptions.DefaultTessellationToleranceMm} mm. Jedno pokretanje (N4: ~2× rasipanje vremena NFP-a između pokretanja)."));
        sb.AppendLine();
        sb.AppendLine("- **klasa para** = (otisak nepomičnog, otisak pomičnog, Δ), Δ = kut pomičnog − kut nepomičnog u [0°, 360°); određuje se iz produkcijskog `NestingGeometryKey`, bez geometrijske usporedbe;");
        sb.AppendLine("- **`PotentialSavedPairTime`** = suma IZMJERENIH vremena parova čija je klasa već viđena ranije u redoslijedu producenta. **Mjerna procjena, ne ostvarena optimizacija**: pretpostavlja besplatnu rotaciju već izračunatog NFP-a i ne provjerava njezinu geometrijsku valjanost;");
        sb.AppendLine("- **ukupno bez duplikata (gornja granica dobitka)** = ukupno − `PotentialSavedPairTime`.");
        sb.AppendLine();
        sb.AppendLine("| skup | komada | varijanti | parova V² | klasa (fpS, fpM, Δ) | duplikata | `ResolveVariants` [ms] | `PreparePairs` [ms] | Σ izmjerenih parova [ms] | **`PotentialSavedPairTime`** [ms] (udio pripreme) | `Arrange` [ms] | **ukupno** [ms] | udio priprema / pretraga | ukupno bez duplikata [ms] | ishod |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|");
        Flush();

        // Redoslijed: od jeftinog prema skupom.
        Skup(sb, "sub + fi55 (baseline)", SubFi55(), new Aabb(Margina, Margina, 2000.0 - Margina, 1000.0 - Margina));
        Flush();
        Skup(sb, "K — katalog, 10 oblika × 4", KatalogKomadi(), new Aabb(Margina, Margina, 800.0 - Margina, 800.0 - Margina));
        Flush();
        Skup(sb, "D — DXFPAR0101 × 1, 0102–0105 × 2", DxfKomadi(), new Aabb(Margina, Margina, 2000.0 - Margina, 500.0 - Margina));
        Flush();

        sb.AppendLine();
        sb.AppendLine("> Mjerenje, ne odluka. `PotentialSavedPairTime` je gornja granica pod pretpostavkom besplatne i valjane rotacije NFP-a; stvarni dobitak može biti samo manji.");
        Flush();
    }

    // ---- Jedan skup ------------------------------------------------------------------------------------------

    private sealed record Dio(Guid Id, IReadOnlyList<Contour> Konture, int Komada);

    private static void Skup(StringBuilder sb, string naziv, List<Dio> dijelovi, Aabb ploha)
    {
        var konture = dijelovi.ToDictionary(d => d.Id, d => d.Konture);
        var lim = Guid.NewGuid();
        var placements = dijelovi
            .SelectMany(d => Enumerable.Repeat(d.Id, d.Komada))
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
            UsableSheetBounds = ploha,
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

        var producent = new PreparedNfpSetBuilder(new NestingGeometryService(Resolver(), Pipeline()), new NestingCollisionService());

        // ---- Produkcijski tok, fazu po fazu -------------------------------------------------------------------
        var sw = Stopwatch.StartNew();
        var razrjesenje = producent.ResolveVariants(
            new NfpPreparationInput
            {
                Parts = [.. dijelovi.Select(d => new NfpPartContours { PartId = d.Id, Contours = d.Konture })],
                RotationsDegrees = Kutovi,
                Options = opcije,
            },
            CancellationToken.None);
        var msVarijante = sw.Elapsed.TotalMilliseconds;
        razrjesenje.IsComplete.ShouldBeTrue(naziv);

        sw.Restart();
        var skup = producent.PreparePairs(razrjesenje, null, CancellationToken.None);
        var msParovi = sw.Elapsed.TotalMilliseconds;

        sw.Restart();
        var rezultat = new NfpSheetArrangeStrategy().Arrange(ulaz, skup);
        var msPretraga = sw.Elapsed.TotalMilliseconds;

        // ---- Svaki par zasebno, redoslijedom producenta (nepomični vanjska petlja) ------------------------------
        var varijante = skup.Variants;
        var vidjeno = new HashSet<(string, string, double)>();
        double sumaParova = 0.0, potencijal = 0.0;
        var duplikata = 0;
        foreach (var s in varijante)
        {
            foreach (var m in varijante)
            {
                var ps = skup.Variant(s);
                var pm = skup.Variant(m);

                sw.Restart();
                _ = new NestingCollisionService().GetForbiddenTranslations(ps, pm);
                var ms = sw.Elapsed.TotalMilliseconds;
                sumaParova += ms;

                var delta = (((pm.Key.RotationDegrees - ps.Key.RotationDegrees) % 360.0) + 360.0) % 360.0;
                if (!vidjeno.Add((ps.Key.Geometry.Value, pm.Key.Geometry.Value, delta)))
                {
                    duplikata++;
                    potencijal += ms;
                }
            }
        }

        var ukupno = msVarijante + msParovi + msPretraga;
        var parova = varijante.Count * varijante.Count;

        sb.AppendLine(FormattableString.Invariant(
            $"| {naziv} | {placements.Count} | {varijante.Count} | {parova} | {vidjeno.Count} | {duplikata} | {msVarijante:0} | {msParovi:0} | {sumaParova:0} | **{potencijal:0}** ({Udio(potencijal, msParovi)}) | {msPretraga:0} | **{ukupno:0}** | {Udio(msVarijante + msParovi, ukupno)} / {Udio(msPretraga, ukupno)} | {ukupno - potencijal:0} ({Udio(ukupno - potencijal, ukupno)} od ukupnog) | {rezultat.Outcome}, {rezultat.Placements.Count}/{placements.Count} |"));
    }

    private static string Udio(double dio, double ukupno)
        => ukupno <= 0.0 ? "—" : FormattableString.Invariant($"{100.0 * dio / ukupno:0.#} %");

    // ---- Skupovi ---------------------------------------------------------------------------------------------

    private static List<Dio> SubFi55() =>
    [
        Dxf("sub_93x51.dxf", 8),
        Dxf("fi55.dxf", 8),
    ];

    private static List<Dio> DxfKomadi() =>
    [
        Dxf("DXF/DXFPAR0101.dxf", 1),
        Dxf("DXF/DXFPAR0102.dxf", 2),
        Dxf("DXF/DXFPAR0103.dxf", 2),
        Dxf("DXF/DXFPAR0104.dxf", 2),
        Dxf("DXF/DXFPAR0105.dxf", 2),
    ];

    /// <summary>Isti 10 oblika kao skup K u <c>NfpPreparationCostTests</c>, po 4 komada.</summary>
    private static List<Dio> KatalogKomadi() =>
    [
        Oblik("std.circle", 4, ("diameter", 50.0)),
        Oblik("std.circle", 4, ("diameter", 80.0)),
        Oblik("inostvor.shape.ring", 4, ("outer", 100.0), ("inner", 60.0)),
        Oblik("std.hexagon", 4, ("acrossFlats", 60.0)),
        Oblik("std.rectangle", 4, ("width", 120.0), ("height", 60.0), ("corner", 0.0)),
        Oblik("std.rectangle", 4, ("width", 80.0), ("height", 40.0), ("corner", 5.0)),
        Oblik("std.rectangle", 4, ("width", 60.0), ("height", 60.0), ("corner", 0.0)),
        Oblik("std.slot", 4, ("length", 100.0), ("width", 20.0)),
        Oblik("std.slot", 4, ("length", 60.0), ("width", 15.0)),
        Oblik("inostvor.shape.plate4holes", 4, ("width", 150.0), ("height", 100.0), ("corner", 10.0), ("hole", 13.0), ("edgeX", 20.0), ("edgeY", 20.0)),
    ];

    private static Dio Oblik(string templateId, int komada, params (string Kljuc, double Vrijednost)[] parametri)
    {
        var part = new Part
        {
            Name = templateId,
            Source = PartSource.FromShape(templateId, parametri.ToDictionary(p => p.Kljuc, p => p.Vrijednost)),
        };

        return new Dio(part.Id, Pipeline().Process(Resolver().Resolve(part.Source, []), ContourBuildSettings.Default).Contours, komada);
    }

    private static Dio Dxf(string relativnaPutanja, int komada)
    {
        var source = ProjectDxfSource.Create(Path.GetFileName(relativnaPutanja), IntegrationChain.ByVendor(relativnaPutanja));
        var part = new Part { Name = Path.GetFileNameWithoutExtension(relativnaPutanja), Source = PartSource.FromDxf(source.Id) };
        return new Dio(part.Id, Pipeline().Process(Resolver().Resolve(part.Source, [source]), ContourBuildSettings.Default).Contours, komada);
    }

    private static PartGeometryResolver Resolver() => new(
        new NetDxfImporter(),
        new ShapeTemplateCatalog(new IShapeTemplate[]
        {
            new CircleTemplate(),
            new RectangleTemplate(),
            new SlotTemplate(),
            new HexagonTemplate(),
            new RingTemplate(),
            new PlateWith4HolesTemplate(),
        }));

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
