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
/// N4.d — KONTROLIRANI POKUS nad `JoinType.Round` tolerancijom u `spacing/2` offsetu.
///
/// <para>Povod: usporedba dvaju prethodnih artefakata pokazala je da `1.dxf` ide sa <b>4</b> točke
/// (razmak 0) na <b>56</b> (razmak 5 mm). Nijedna od tih točaka ne dolazi iz CAD-a ni iz tessellacije
/// lukova — sve ih stvara Clipperovo zaobljenje spoja, sa zadanom arc tolerancijom koju nikad nismo
/// postavili. Ovdje se to potvrđuje ili obara izravnim mjerenjem, a ne usporedbom dvaju izvještaja.</para>
///
/// <para><b>Mjerenje, ne test.</b> Jedina tvrdnja je da datoteka nastane. Nema pragova.</para>
///
/// <para>Offset se poziva izravno na <c>ClipperAdapter</c>, a ne kroz <c>NestingGeometryOptions</c>:
/// nova opcija u produkcijskom modelu ne uvodi se prije nego mjerenje pokaže da je potrebna.</para>
/// </summary>
public sealed class NestingInflateTests
{
    private const double SpacingMm = 5.0;
    private const double DeltaMm = SpacingMm / 2.0;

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

    /// <summary>Obris PRIJE napuhivanja (razmak 0), da je napuhivanje jedina promjenljiva.</summary>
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

        // Najveća apsolutna površina = vanjski prsten (isti kriterij kao NestingGeometryService).
        var best = rings[0];
        var bestArea = double.NegativeInfinity;
        foreach (var ring in rings)
        {
            var area = Math.Abs(Povrsina(ring));
            if (area > bestArea)
            {
                bestArea = area;
                best = ring;
            }
        }

        return best;
    }

    private static readonly string[] Datoteke =
    [
        "1.dxf",
        "fi55.dxf",
        "sub_93x51.dxf",
        "LUBANJA_VW_200x190.dxf",
    ];

    /// <summary>
    /// Arc tolerancije od NAJGRUBLJE prema zadanoj.
    ///
    /// <para>0 je zadana Clipperova vrijednost i stoji ZADNJA namjerno: ona daje najviše točaka, pa je
    /// i najskuplja za NFP. Ako se mjerenje objesi, grublji slučajevi su već zapisani.</para>
    /// </summary>
    private static readonly double[] Tolerancije = [0.50, 0.25, 0.10, 0.0];

    [Fact]
    // MJERENJE, ne test ugovora: isključeno iz svakodnevnog prolaza (vidi Inostvor.runsettings).
    [Trait("Kategorija", "Mjerenje")]
    public void IzmjeriZaobljenjeSpoja()
    {
        var izvjestaj = Path.Combine(ArtifactDir(), "N4-INFLATE.md");
        var sb = new StringBuilder();
        void Flush() => File.WriteAllText(izvjestaj, sb.ToString());

        sb.AppendLine("# N4.d — arc tolerancija zaobljenog spoja u `spacing/2` offsetu");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Razmak **{SpacingMm:0.#} mm**, dakle offset **{DeltaMm:0.#} mm**, `JoinType.Round`, tessellacija 0.05 mm."));
        sb.AppendLine();
        sb.AppendLine("`arc = default` je Clipperova zadana vrijednost — ono što aplikacija radi danas.");
        sb.AppendLine("Ostali redovi postavljaju odstupanje zaobljenja eksplicitno.");
        sb.AppendLine();
        sb.AppendLine("Razlika se mjeri **obostrano** (Hausdorff): najveća udaljenost točke jednog prstena");
        sb.AppendLine("do granice drugog, u oba smjera. Jednosmjerna mjera bi propustila slučaj u kojem");
        sb.AppendLine("grublji prsten preskoči detalj.");
        sb.AppendLine();
        Flush();

        // Fiksna 12-kutna sonda: NE ovisi o arc toleranciji, pa je NFP vrijeme usporedivo između redova
        // — mijenja se samo broj točaka mjerenog dijela, što je upravo ono što se ispituje.
        var sonda = Sonda(12, 20.0);

        foreach (var file in Datoteke)
        {
            var sirovi = SiroviObris(file);

            sb.AppendLine(FormattableString.Invariant($"## {file} — sirovi obris {sirovi.Count} točaka"));
            sb.AppendLine();
            sb.AppendLine("| arc [mm] | točaka | bounds [mm] | površina [mm²] | Δ od default [mm] | NFP ÷ sonda [ms] | NFP ÷ sebe [ms] |");
            sb.AppendLine("|---|---|---|---|---|---|---|");

            // Default se računa prvi jer je referenca za stupac razlike, ali se ISPISUJE po redoslijedu
            // iz `Tolerancije` — dakle zadnji. Referenca i redoslijed ispisa su dvije različite stvari.
            var referenca = Napuhaj(sirovi, 0.0);

            foreach (var arc in Tolerancije)
            {
                var prsten = arc > 0.0 ? Napuhaj(sirovi, arc) : referenca;
                var bounds = Aabb.FromPoints(prsten);
                var povrsina = Math.Abs(Povrsina(prsten));
                var razlika = arc > 0.0 ? Hausdorff(referenca, prsten) : 0.0;

                var a = Polygon(prsten, arc, 1.0);

                var sw = Stopwatch.StartNew();
                new NestingCollisionService().GetForbiddenTranslations(a, sonda);
                sw.Stop();
                var msSonda = sw.Elapsed.TotalMilliseconds;

                // `÷ sebe` je skupi slučaj i raste po ~(n·m)^1.5. Iznad 300 točaka se preskače:
                // puni obris LUBANJE (886) nije završio ni nakon 122 s, i to je već zabilježeno.
                string msSebe;
                if (prsten.Count <= 300)
                {
                    var b = Polygon(prsten, arc, 2.0);
                    sw.Restart();
                    new NestingCollisionService().GetForbiddenTranslations(a, b);
                    sw.Stop();
                    msSebe = FormattableString.Invariant($"{sw.Elapsed.TotalMilliseconds:0.##}");
                }
                else
                {
                    msSebe = "preskočeno";
                }

                var oznaka = arc > 0.0 ? FormattableString.Invariant($"{arc:0.00}") : "**default**";
                var okvir = FormattableString.Invariant($"{bounds.Width:0.##} × {bounds.Height:0.##}");
                var deltaText = arc > 0.0 ? FormattableString.Invariant($"{razlika:0.####}") : "—";

                sb.AppendLine(FormattableString.Invariant(
                    $"| {oznaka} | {prsten.Count} | {okvir} | {povrsina:0.##} | {deltaText} | {msSonda:0.##} | {msSebe} |"));
                Flush();
            }

            sb.AppendLine();
            Flush();
        }

        sb.AppendLine("> **Što ovo NE dokazuje.** Manji broj točaka nije sam po sebi dobar: ako grublje");
        sb.AppendLine("> zaobljenje pomakne granicu prema van, komadi se smiju postaviti bliže nego što");
        sb.AppendLine("> razmak dopušta. Stupac `Δ od default` je zato jednako obvezan kao stupac vremena,");
        sb.AppendLine("> i ulazi u razmak istim jedinicama kao ε iz Douglas-Peuckera.");

        Flush();
        File.Exists(izvjestaj).ShouldBeTrue();
    }

    // ---- Mjere (namjerna kopija iz NestingToleranceTests) --------------------------------------------

    private static double DoDuzine(Point2 p, Point2 a, Point2 b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var kvadrat = (dx * dx) + (dy * dy);
        if (kvadrat <= 0.0)
        {
            return p.DistanceTo(a);
        }

        var t = (((p.X - a.X) * dx) + ((p.Y - a.Y) * dy)) / kvadrat;
        t = Math.Clamp(t, 0.0, 1.0);
        return p.DistanceTo(new Point2(a.X + (t * dx), a.Y + (t * dy)));
    }

    private static double DoPrstena(List<Point2> prsten, Point2 p)
    {
        var najmanja = double.PositiveInfinity;
        for (var i = 0; i < prsten.Count; i++)
        {
            var d = DoDuzine(p, prsten[i], prsten[(i + 1) % prsten.Count]);
            if (d < najmanja)
            {
                najmanja = d;
            }
        }

        return najmanja;
    }

    /// <summary>Obostrana najveća udaljenost vrhova do suprotne granice.</summary>
    private static double Hausdorff(List<Point2> a, List<Point2> b)
    {
        var max = 0.0;
        foreach (var p in a)
        {
            max = Math.Max(max, DoPrstena(b, p));
        }

        foreach (var p in b)
        {
            max = Math.Max(max, DoPrstena(a, p));
        }

        return max;
    }

    private static double Povrsina(List<Point2> prsten)
    {
        var suma = 0.0;
        for (var i = 0; i < prsten.Count; i++)
        {
            var a = prsten[i];
            var b = prsten[(i + 1) % prsten.Count];
            suma += (a.X * b.Y) - (b.X * a.Y);
        }

        return suma / 2.0;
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

    private static NestingPolygon Polygon(List<Point2> obris, double arc, double uloga)
        => new()
        {
            PartId = Guid.Empty,
            Outline = obris,
            Bounds = Aabb.FromPoints(obris),
            Key = new NestingGeometryKey(new NestingGeometryFingerprint(FormattableString.Invariant($"{Guid.Empty}")), RotationDegrees: uloga, SpacingMm: obris.Count, ToleranceMm: arc),
        };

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
