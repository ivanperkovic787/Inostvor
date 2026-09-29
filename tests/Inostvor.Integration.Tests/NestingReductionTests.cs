using System.Diagnostics;
using System.Text;
using Inostvor.Cam.Nesting;
using Inostvor.Cam.Offset;
using Inostvor.Core.Abstractions;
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
/// N4.d2 — DVIJE REDUKCIJE ZAJEDNO naspram sadašnjeg stanja.
///
/// <para>Do sada su mjerene odvojeno: DP smanjuje sirovi obris, arc tolerancija smanjuje ono što
/// napuhivanje doda. Pitanje je što daju zajedno — i, izričito, <b>ne zbrajaju li se pogreške</b>.
/// 0.049 + 0.10 je konzervativna gornja ograda, nije rezultat; ovdje se mjeri Hausdorff KONAČNOG
/// izlaza prema sadašnjem izlazu.</para>
///
/// <para><b>Mjerenje, ne test.</b> Iz rezultata se ne izvodi produkcijska politika — samo se utvrđuje
/// koliki obris NFP zapravo mora gutati.</para>
///
/// <para>Vremena su ovaj put zagrijana i uzima se medijan od tri, jer je N4.d pokazao 16× raspon na
/// identičnom ulazu. I dalje su indikativna; egzaktni su stupci geometrije.</para>
/// </summary>
public sealed class NestingReductionTests
{
    private const double SpacingMm = 5.0;
    private const double DeltaMm = SpacingMm / 2.0;
    private const double DpEps = 0.05;
    private const double ArcTol = 0.10;

    private static (PartGeometryResolver Resolver, GeometryPipeline Pipeline) Lanac()
    {
        var resolver = new PartGeometryResolver(
            new NetDxfImporter(),
            new ShapeTemplateCatalog(new IShapeTemplate[] { new RingTemplate(), new PlateWith4HolesTemplate() }));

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

        return (resolver, pipeline);
    }

    private static List<Point2> SiroviObris(string fileName)
    {
        var (resolver, pipeline) = Lanac();
        var service = new NestingGeometryService(resolver, pipeline);

        var source = ProjectDxfSource.Create(fileName, IntegrationChain.ByVendor(fileName));
        var part = new Part { Name = fileName, Source = PartSource.FromDxf(source.Id) };

        var polygon = service.Resolve(part, [source], new NestingGeometryOptions
        {
            SpacingBetweenPartsMm = 0.0,
            TessellationToleranceMm = 0.05,
        });

        polygon.ShouldNotBeNull(fileName);
        return [.. polygon.Outline];
    }

    private static List<Point2> Napuhaj(List<Point2> obris, double arcToleranceMm)
    {
        var rings = ClipperAdapter.InflateClosed(obris, DeltaMm, arcToleranceMm);
        rings.Count.ShouldBeGreaterThan(0);

        var best = rings[0];
        var bestArea = double.NegativeInfinity;
        foreach (var ring in rings)
        {
            var area = Math.Abs(MjernaGeometrija.Povrsina(ring));
            if (area > bestArea)
            {
                bestArea = area;
                best = ring;
            }
        }

        return best;
    }

    [Fact]
    // MJERENJE, ne test ugovora: isključeno iz svakodnevnog prolaza (vidi Inostvor.runsettings).
    [Trait("Kategorija", "Mjerenje")]
    public void IzmjeriKombiniranuRedukciju()
    {
        var izvjestaj = Path.Combine(ArtifactDir(), "N4-REDUKCIJA.md");
        var sb = new StringBuilder();
        void Flush() => File.WriteAllText(izvjestaj, sb.ToString());

        sb.AppendLine("# N4.d2 — DP + arc tolerancija zajedno");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Razmak **{SpacingMm:0.#} mm** (offset {DeltaMm:0.#} mm), tessellacija 0.05 mm, DP ε **{DpEps:0.00} mm**, arc **{ArcTol:0.00} mm**."));
        sb.AppendLine();
        sb.AppendLine("**Baseline** je ono što aplikacija radi danas: sirovi obris → napuhivanje sa zadanom");
        sb.AppendLine("Clipperovom arc tolerancijom. Sve se uspoređuje s njim.");
        sb.AppendLine();
        sb.AppendLine("`Δ` je Hausdorff **konačnog izlaza prema baselineu**, a ne zbroj pojedinačnih");
        sb.AppendLine("tolerancija. Zbroj (0.05 + 0.10) je gornja ograda koja vrijedi samo ako se pogreške");
        sb.AppendLine("akumuliraju u istom smjeru na istom mjestu — mjerenje pokazuje događa li se to.");
        sb.AppendLine();
        Flush();

        var sonda = Sonda(12, 20.0);

        foreach (var file in new[] { "LUBANJA_VW_200x190.dxf", "sub_93x51.dxf" })
        {
            var sirovi = SiroviObris(file);
            var sirovDp = MjernaGeometrija.DouglasPeucker(sirovi, DpEps);

            sb.AppendLine(FormattableString.Invariant($"## {file}"));
            sb.AppendLine();
            sb.AppendLine(FormattableString.Invariant(
                $"Sirovi obris: **{sirovi.Count}** točaka; nakon DP({DpEps:0.00}): **{sirovDp.Count}** točaka."));
            sb.AppendLine();
            sb.AppendLine("| varijanta | točaka | bounds [mm] | površina [mm²] | Δ vs baseline [mm] | NFP ÷ sonda [ms] |");
            sb.AppendLine("|---|---|---|---|---|---|");

            var baseline = Napuhaj(sirovi, 0.0);

            var varijante = new (string Naziv, List<Point2> Ulaz, double Arc)[]
            {
                ("baseline (danas)", sirovi, 0.0),
                ("samo arc 0.10", sirovi, ArcTol),
                ("samo DP 0.05", sirovDp, 0.0),
                ("**DP + arc**", sirovDp, ArcTol),
            };

            foreach (var (naziv, ulaz, arc) in varijante)
            {
                var prsten = Napuhaj(ulaz, arc);
                var bounds = Aabb.FromPoints(prsten);
                var povrsina = Math.Abs(MjernaGeometrija.Povrsina(prsten));
                var delta = MjernaGeometrija.Hausdorff(baseline, prsten);

                var ms = NfpMedijan(prsten, sonda);

                var okvir = FormattableString.Invariant($"{bounds.Width:0.###} × {bounds.Height:0.###}");
                var deltaText = ReferenceEquals(ulaz, sirovi) && arc == 0.0
                    ? "—"
                    : FormattableString.Invariant($"{delta:0.####}");

                sb.AppendLine(FormattableString.Invariant(
                    $"| {naziv} | {prsten.Count} | {okvir} | {povrsina:0.##} | {deltaText} | {ms:0.##} |"));
                Flush();
            }

            sb.AppendLine();
            Flush();
        }

        // ---- Teški par, zadnji namjerno ---------------------------------------------------------------
        //
        // JEDNO mjerenje, bez ponavljanja i bez zagrijavanja. Traži se RED VELIČINE, ne statistika:
        // pitanje je traje li predračun jednog para milisekunde, sekunde ili minute. Stoji zadnje jer je
        // jedini slučaj koji se može ne vratiti — sve prije njega je već u datoteci.
        sb.AppendLine("## Teški par — `LUBANJA ÷ LUBANJA` nakon DP + arc");
        sb.AppendLine();
        sb.AppendLine("Puni obris (886 + 886) nije završio ni nakon **122 s**. Ovdje ide reducirani.");
        sb.AppendLine();
        sb.AppendLine("**Jedno mjerenje, bez zagrijavanja i bez ponavljanja** — traži se red veličine, nije");
        sb.AppendLine("statistički benchmark.");
        sb.AppendLine();
        Flush();

        var teskiUlaz = Napuhaj(MjernaGeometrija.DouglasPeucker(SiroviObris("LUBANJA_VW_200x190.dxf"), DpEps), ArcTol);
        var teskiA = Polygon(teskiUlaz, 1.0);
        var teskiB = Polygon(teskiUlaz, 2.0);

        var teskiSw = Stopwatch.StartNew();
        var teskiNfp = new NestingCollisionService().GetForbiddenTranslations(teskiA, teskiB);
        teskiSw.Stop();

        sb.AppendLine(FormattableString.Invariant(
            $"| ulaz | NFP točaka | vrijeme |"));
        sb.AppendLine("|---|---|---|");
        sb.AppendLine(FormattableString.Invariant(
            $"| {teskiUlaz.Count} + {teskiUlaz.Count} točaka | {teskiNfp.Outline.Count} | **{teskiSw.Elapsed.TotalSeconds:0.00} s** |"));
        sb.AppendLine();
        Flush();

        sb.AppendLine("> Iz ovoga se NE zaključuje produkcijska politika. Utvrđuje se samo je li nesting");
        sb.AppendLine("> geometriji dopušteno imati zasebne, mjerljive redukcijske korake prije NFP-a i");
        sb.AppendLine("> koliki obris tada ostaje. Odluka o `NestingGeometryOptions` dolazi poslije.");

        Flush();
        File.Exists(izvjestaj).ShouldBeTrue();
    }

    /// <summary>
    /// Medijan od tri, uz zagrijavanje. N4.d je bez toga dao 16× raspon na identičnom ulazu —
    /// nije bila stvarna razlika nego JIT i GC.
    /// </summary>
    private static double NfpMedijan(List<Point2> prsten, NestingPolygon sonda)
    {
        var a = Polygon(prsten, 1.0);
        new NestingCollisionService().GetForbiddenTranslations(a, sonda);   // zagrijavanje

        var mjerenja = new double[3];
        for (var i = 0; i < mjerenja.Length; i++)
        {
            var sw = Stopwatch.StartNew();
            new NestingCollisionService().GetForbiddenTranslations(a, sonda);
            sw.Stop();
            mjerenja[i] = sw.Elapsed.TotalMilliseconds;
        }

        Array.Sort(mjerenja);
        return mjerenja[1];
    }

    private static NestingPolygon Sonda(int tocaka, double r)
    {
        var points = new List<Point2>(tocaka);
        for (var i = 0; i < tocaka; i++)
        {
            var a = i * 2.0 * Math.PI / tocaka;
            points.Add(new Point2(r * Math.Cos(a), r * Math.Sin(a)));
        }

        return new NestingPolygon
        {
            PartId = Guid.Empty,
            Outline = points,
            Bounds = Aabb.FromPoints(points),
            Key = new NestingGeometryKey(new NestingGeometryFingerprint(FormattableString.Invariant($"{Guid.Empty}")), RotationDegrees: 0.0, SpacingMm: 0.0, ToleranceMm: -1.0),
        };
    }

    /// <summary>Keš se ionako ne dijeli — svako mjerenje dobiva novu instancu servisa — ali ključ je
    /// svejedno jedinstven po varijanti, da se dvije varijante ne mogu tiho poklopiti.</summary>
    private static NestingPolygon Polygon(List<Point2> obris, double uloga)
    {
        var id = Guid.NewGuid();
        return new NestingPolygon
        {
            PartId = id,
            Outline = obris,
            Bounds = Aabb.FromPoints(obris),
            Key = new NestingGeometryKey(new NestingGeometryFingerprint(FormattableString.Invariant($"{id}")), uloga, obris.Count, 0.0),
        };
    }

    private static string ArtifactDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Inostvor.sln")))
        {
            dir = dir.Parent;
        }

        if (dir is null)
        {
            throw new InvalidOperationException("Korijen repozitorija nije pronađen.");
        }

        var path = Path.Combine(dir.FullName, "artifacts", "nfp-spike");
        Directory.CreateDirectory(path);
        return path;
    }
}
