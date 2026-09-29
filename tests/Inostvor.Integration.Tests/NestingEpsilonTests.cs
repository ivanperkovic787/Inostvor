using System.Text;
using Inostvor.Cam.Nesting;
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
/// N5.1.3 — ε ZA PROVJERU GRANICE NFP-a, izmjeren a ne odabran.
///
/// <para><b>Zamka koju ovaj pokus izbjegava:</b> ne smije se NFP provjeravati NFP-om. Istina je
/// <b>stvarna najmanja udaljenost dvaju SIROVIH obrisa</b> na danoj translaciji. Ako je NFP granica
/// ispravna, ta udaljenost iznosi točno <c>spacing</c> — jer je svaki obris napuhan za
/// <c>spacing/2</c>, pa dodir napuhanih znači <c>spacing</c> između stvarnih.</para>
///
/// <para><b>Što se mjeri:</b></para>
/// <list type="bullet">
///   <item>kandidat NA granici NFP-a → koliko stvarni razmak odstupa od <c>spacing</c>;</item>
///   <item>kandidat malo UNUTRA (po unutrašnjoj normali brida) → razmak mora pasti ispod;</item>
///   <item>kandidat malo VAN → razmak mora narasti iznad.</item>
/// </list>
///
/// <para>Odstupanje na granici JE ε: manji ε odbacivao bi valjane dodire, veći ne bi razlikovao dodir
/// od preklapa. Pretpostavka „ε &lt; svaka redukcijska tolerancija" se NE preuzima — mjerenje pokazuje
/// koliko odstupanje stvarno iznosi.</para>
/// </summary>
public sealed class NestingEpsilonTests
{
    private const double SpacingMm = 5.0;
    private const double DeltaMm = SpacingMm / 2.0;

    /// <summary>Pomaci po unutrašnjoj/vanjskoj normali. Od najmanjeg — tu se traži granica razlučivosti.</summary>
    private static readonly double[] Pomaci = [0.001, 0.01, 0.1, 1.0];

    [Fact]
    // MJERENJE, ne test ugovora: isključeno iz svakodnevnog prolaza (vidi Inostvor.runsettings).
    [Trait("Kategorija", "Mjerenje")]
    public void IzmjeriEpsilonGranice()
    {
        var izvjestaj = Path.Combine(ArtifactDir(), "N5-EPSILON.md");
        var sb = new StringBuilder();
        void Flush() => File.WriteAllText(izvjestaj, sb.ToString());

        sb.AppendLine("# N5.1.3 — ε za provjeru granice NFP-a");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Razmak **{SpacingMm:0.#} mm**, svaki obris napuhan za {DeltaMm:0.#} mm, tessellacija 0.05 mm."));
        sb.AppendLine();
        sb.AppendLine("**Istina nije NFP nego stvarna najmanja udaljenost dvaju SIROVIH obrisa.** Ako je");
        sb.AppendLine("granica NFP-a ispravna, ta udaljenost na njoj iznosi točno `spacing`.");
        sb.AppendLine();
        sb.AppendLine("`razmak − spacing` je dakle **greška NFP granice u milimetrima**, i ona je ε.");
        sb.AppendLine();
        Flush();

        foreach (var (aFile, bFile, korak) in new[]
        {
            ("sub_93x51.dxf", "fi55.dxf", 1),
            ("fi55.dxf", "fi55.dxf", 1),
            ("LUBANJA_VW_200x190.dxf", "sub_93x51.dxf", 10),
        })
        {
            var aSirovi = Sirovi(aFile);
            var bSirovi = Sirovi(bFile);

            var nfp = Granica(aFile, bFile);

            sb.AppendLine(FormattableString.Invariant($"## {aFile} ÷ {bFile}"));
            sb.AppendLine();
            sb.AppendLine(FormattableString.Invariant(
                $"Sirovi obrisi: {aSirovi.Count} i {bSirovi.Count} točaka. NFP: {nfp.Count} točaka, uzorkovan svaki {korak}."));
            sb.AppendLine();

            // ---- (a) NA granici: vrhovi NFP-a -------------------------------------------------------
            var odstupanja = new List<double>();
            for (var i = 0; i < nfp.Count; i += korak)
            {
                var d = MjernaGeometrija.NajmanjaUdaljenost(aSirovi, MjernaGeometrija.Pomak(bSirovi, nfp[i]));
                odstupanja.Add(d - SpacingMm);
            }

            odstupanja.Count.ShouldBeGreaterThan(0);
            var minOdst = odstupanja.Min();
            var maxOdst = odstupanja.Max();
            var maxAbs = Math.Max(Math.Abs(minOdst), Math.Abs(maxOdst));

            sb.AppendLine("### (a) Kandidati NA granici — vrhovi NFP-a");
            sb.AppendLine();
            sb.AppendLine("| uzoraka | min (razmak−spacing) | max | **|max| = ε** |");
            sb.AppendLine("|---|---|---|---|");
            sb.AppendLine(FormattableString.Invariant(
                $"| {odstupanja.Count} | {minOdst:+0.#####;-0.#####;0} | {maxOdst:+0.#####;-0.#####;0} | **{maxAbs:0.#####}** |"));
            sb.AppendLine();
            Flush();

            // ---- (b)/(c) UNUTRA i VAN po normali brida ----------------------------------------------
            //
            // Sredine bridova, ne vrhovi: brid ima jednoznačnu unutrašnju normalu, a vrh je ne mora imati
            // (na udubljenom vrhu „unutra" nije definirano jednim smjerom). Smjer se dakle uzima odande
            // gdje je geometrijski jednoznačan.
            sb.AppendLine("### (b)/(c) Pomak po unutrašnjoj i vanjskoj normali brida");
            sb.AppendLine();
            sb.AppendLine("| pomak [mm] | unutra: razmak < spacing | van: razmak > spacing | najmanji razmak unutra |");
            sb.AppendLine("|---|---|---|---|");

            foreach (var pomak in Pomaci)
            {
                var unutraOk = 0;
                var vanOk = 0;
                var ukupno = 0;
                var najmanjiUnutra = double.PositiveInfinity;

                for (var i = 0; i < nfp.Count; i += korak)
                {
                    var p = nfp[i];
                    var q = nfp[(i + 1) % nfp.Count];

                    var dx = q.X - p.X;
                    var dy = q.Y - p.Y;
                    var len = Math.Sqrt((dx * dx) + (dy * dy));
                    if (len <= 0.0)
                    {
                        continue;
                    }

                    // CCW prsten: unutrašnjost je LIJEVO od smjera obilaska, dakle (−dy, dx).
                    var nx = -dy / len;
                    var ny = dx / len;
                    var sredina = new Point2(p.X + (dx / 2.0), p.Y + (dy / 2.0));

                    var unutra = new Point2(sredina.X + (nx * pomak), sredina.Y + (ny * pomak));
                    var van = new Point2(sredina.X - (nx * pomak), sredina.Y - (ny * pomak));

                    var dUnutra = MjernaGeometrija.NajmanjaUdaljenost(aSirovi, MjernaGeometrija.Pomak(bSirovi, unutra));
                    var dVan = MjernaGeometrija.NajmanjaUdaljenost(aSirovi, MjernaGeometrija.Pomak(bSirovi, van));

                    ukupno++;
                    if (dUnutra < SpacingMm)
                    {
                        unutraOk++;
                    }

                    if (dVan > SpacingMm)
                    {
                        vanOk++;
                    }

                    najmanjiUnutra = Math.Min(najmanjiUnutra, dUnutra);
                }

                sb.AppendLine(FormattableString.Invariant(
                    $"| {pomak:0.###} | {unutraOk}/{ukupno} | {vanOk}/{ukupno} | {najmanjiUnutra:0.####} |"));
                Flush();
            }

            sb.AppendLine();
            Flush();
        }

        sb.AppendLine("## Kako se iz ovoga bira ε");
        sb.AppendLine();
        sb.AppendLine("ε mora biti **veći od izmjerenog odstupanja na granici** (stupac (a)), inače pretraga");
        sb.AppendLine("odbacuje položaje koji su stvarno valjani — a upravo su oni najbolji, jer su komadi");
        sb.AppendLine("točno na razmaku.");
        sb.AppendLine();
        sb.AppendLine("ε mora biti **manji od pomaka pri kojem (b) postaje pouzdan**, inače se stvarno");
        sb.AppendLine("preklapanje čita kao dodir.");
        sb.AppendLine();
        sb.AppendLine("> Pretpostavka `ε < svaka redukcijska tolerancija` NIJE potvrđena unaprijed: odstupanje");
        sb.AppendLine("> granice dolazi iz tessellacije, napuhivanja i zaobljenja spoja zajedno, pa može biti");
        sb.AppendLine("> i veće od pojedine tolerancije. Odlučuje stupac (a), ne pravilo.");

        Flush();
        File.Exists(izvjestaj).ShouldBeTrue();
    }

    // ---- Geometrija ----------------------------------------------------------------------------------

    /// <summary>Sirovi obris (razmak 0) — istina prema kojoj se NFP provjerava.</summary>
    private static List<Point2> Sirovi(string fileName) => Obris(fileName, 0.0);

    /// <summary>Granica NFP-a za par napuhanih obrisa, orijentirana na CCW radi normale brida.</summary>
    private static List<Point2> Granica(string aFile, string bFile)
    {
        var a = Napuhan(aFile);
        var b = Napuhan(bFile);

        var region = new NestingCollisionService().GetForbiddenTranslations(a, b);
        return MjernaGeometrija.NaCcw([.. region.Outline]);
    }

    private static NestingPolygon Napuhan(string fileName)
    {
        var obris = Obris(fileName, SpacingMm);
        return new NestingPolygon
        {
            PartId = Guid.NewGuid(),
            Outline = obris,
            Bounds = Aabb.FromPoints(obris),
            Key = new NestingGeometryKey(new NestingGeometryFingerprint(FormattableString.Invariant($"{Guid.NewGuid()}")), 0.0, SpacingMm, 0.05),
        };
    }

    private static List<Point2> Obris(string fileName, double spacing)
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

        var source = ProjectDxfSource.Create(fileName, IntegrationChain.ByVendor(fileName));
        var part = new Part { Name = fileName, Source = PartSource.FromDxf(source.Id) };

        var polygon = new NestingGeometryService(resolver, pipeline).Resolve(part, [source], new NestingGeometryOptions
        {
            SpacingBetweenPartsMm = spacing,
            TessellationToleranceMm = 0.05,
        });

        polygon.ShouldNotBeNull(fileName);
        return [.. polygon.Outline];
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
