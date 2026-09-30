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
/// N5.5 — DIJAGNOSTIKA anomalije iz <c>N5-5-TROSAK-PRIPREME.md</c>: <c>krug50@0</c> i <c>krug50@90</c> nisu
/// geometrijski spojeni, a <c>krug80@0</c>/<c>@90</c> jesu. <c>krug80</c> je kontrola.
///
/// <para>Mjerenje, ne test. Ne mijenja produkciju ni <c>NfpPreparationCostTests</c>: kriterij ekvivalencije
/// je ovdje PREPISAN (bounds-predfiltar + Hausdorff nakon translacije min-okvira u ishodište), da se
/// izmjereni rezultat ne može tiho promijeniti.</para>
///
/// <para>Uz postojeće poravnanje (min okvira) mjeri se i poravnanje po težištu površine — samo kao
/// dijagnostika, ne kao novi kriterij.</para>
/// </summary>
public sealed class NfpCircleEquivalenceDiagnosticTests
{
    private const double Razmak = 5.0;
    private const double Tessellacija = NestingGeometryOptions.DefaultTessellationToleranceMm;
    private const double EkvivalencijaMm = 2.0 * Tessellacija;

    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void Krug50_0i90_ZastoNisuEkvivalentni()
    {
        var sb = new StringBuilder();
        sb.AppendLine("# N5.5 — Dijagnostika: krug50@0 vs krug50@90");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Generirano: {DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} — `NfpCircleEquivalenceDiagnosticTests` (trait `Mjerenje`)."));
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Razmak {Razmak:0} mm, tessellacija {Tessellacija:0.00} mm, kriterij ekvivalencije Hausdorff ≤ {EkvivalencijaMm:0.00} mm. `krug80` je kontrola (u mjerenju spojen)."));
        sb.AppendLine();

        foreach (var promjer in new[] { 50.0, 80.0 })
        {
            Krug(sb, promjer);
        }

        File.WriteAllText(Path.Combine(ArtifactDir(), "N5-5-KRUG50.md"), sb.ToString());
    }

    private static void Krug(StringBuilder sb, double promjer)
    {
        var part = new Part
        {
            Name = FormattableString.Invariant($"krug{promjer:0}"),
            Source = PartSource.FromShape("std.circle", new Dictionary<string, double> { ["diameter"] = promjer }),
        };
        var konture = Pipeline().Process(Resolver().Resolve(part.Source, []), ContourBuildSettings.Default).Contours;
        var outer = konture.Single(c => c.Kind == ContourKind.Outer);

        var geometrija = new NestingGeometryService(Resolver(), Pipeline());
        var opcije = new NestingGeometryOptions { SpacingBetweenPartsMm = Razmak, TessellationToleranceMm = Tessellacija };
        var bezRazmaka = opcije with { SpacingBetweenPartsMm = 0.0 };

        sb.AppendLine(FormattableString.Invariant($"## {part.Name}"));
        sb.AppendLine();

        // ---- Kontura i tessellacija po kutu -------------------------------------------------------------------
        sb.AppendLine("| kut | segmenti konture (orijentirane) | vrhova sirovo | vrhova napuhano | okvir napuhanog [mm] | prvi vrh | zadnji vrh | faza prvog vrha [°] |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|");

        var napuhani = new List<List<Point2>>();
        foreach (var kut in new[] { 0.0, 90.0 })
        {
            var orijentirana = NestingGeometryService.Orient(outer, NestingGeometryService.NormalizeDegrees(kut));
            var opisi = new List<string>();
            foreach (var s in orijentirana.Polyline)
            {
                opisi.Add(s is ArcSeg a
                    ? FormattableString.Invariant($"luk r={a.Radius:0.###} start={a.StartAngle * 180.0 / Math.PI:0.###}° sweep={a.SweepAngle * 180.0 / Math.PI:0.###}°")
                    : s.GetType().Name);
            }

            var segmenti = string.Join(", ", opisi);

            List<Point2> sirovi = [.. geometrija.FromContours(part.Id, konture, kut, bezRazmaka).Polygon!.Outline];
            List<Point2> obris = [.. geometrija.FromContours(part.Id, konture, kut, opcije).Polygon!.Outline];
            napuhani.Add(obris);

            var b = Aabb.FromPoints(obris);
            var c = Teziste(obris);
            var faza = Math.Atan2(obris[0].Y - c.Y, obris[0].X - c.X) * 180.0 / Math.PI;

            sb.AppendLine(FormattableString.Invariant(
                $"| {kut:0} | {segmenti} | {sirovi.Count} | {obris.Count} | {b.Width:0.####} × {b.Height:0.####} (min {b.MinX:0.####}, {b.MinY:0.####}) | ({obris[0].X:0.####}, {obris[0].Y:0.####}) | ({obris[^1].X:0.####}, {obris[^1].Y:0.####}) | {faza:0.###} |"));
        }

        sb.AppendLine();

        // ---- Kriterij, korak po korak -------------------------------------------------------------------------
        var a0 = napuhani[0];
        var a90 = napuhani[1];
        var b0 = Aabb.FromPoints(a0);
        var b90 = Aabb.FromPoints(a90);
        var dW = Math.Abs(b0.Width - b90.Width);
        var dH = Math.Abs(b0.Height - b90.Height);
        var predfiltar = dW <= 2.0 * EkvivalencijaMm && dH <= 2.0 * EkvivalencijaMm;

        var hMin = MjernaGeometrija.Hausdorff(PoMinOkviru(a0), PoMinOkviru(a90));
        var hTeziste = MjernaGeometrija.Hausdorff(PoTezistu(a0), PoTezistu(a90));
        var (tocka, udaljenost) = NajdaljaTocka(PoMinOkviru(a0), PoMinOkviru(a90));

        var c0 = Teziste(a0);
        var c90 = Teziste(a90);
        var pomakMin = new Point2(b0.MinX - b90.MinX, b0.MinY - b90.MinY);
        var pomakTeziste = new Point2(c0.X - c90.X, c0.Y - c90.Y);

        sb.AppendLine("| korak | vrijednost |");
        sb.AppendLine("|---|---|");
        sb.AppendLine(FormattableString.Invariant($"| razlika okvira ΔW / ΔH | {dW:0.####} / {dH:0.####} mm |"));
        sb.AppendLine(FormattableString.Invariant($"| predfiltar (≤ {2.0 * EkvivalencijaMm:0.00} mm) | {(predfiltar ? "prošao" : "PAO")} |"));
        sb.AppendLine(FormattableString.Invariant($"| Hausdorff, poravnanje po min okviru (POSTOJEĆI kriterij) | **{hMin:0.####} mm** → {(predfiltar && hMin <= EkvivalencijaMm ? "ekvivalentni" : "NISU ekvivalentni")} |"));
        sb.AppendLine(FormattableString.Invariant($"| Hausdorff, poravnanje po težištu (samo dijagnostika) | **{hTeziste:0.####} mm** |"));
        sb.AppendLine(FormattableString.Invariant($"| najdalja točka (min okvir) | ({tocka.X:0.####}, {tocka.Y:0.####}), {udaljenost:0.####} mm |"));
        sb.AppendLine(FormattableString.Invariant($"| pomak koji uvodi poravnanje po min okviru (0° − 90°) | ({pomakMin.X:0.####}, {pomakMin.Y:0.####}) |"));
        sb.AppendLine(FormattableString.Invariant($"| pomak koji uvodi poravnanje po težištu (0° − 90°) | ({pomakTeziste.X:0.####}, {pomakTeziste.Y:0.####}) |"));
        sb.AppendLine(FormattableString.Invariant($"| razlika tih dvaju pomaka | {pomakMin.DistanceTo(pomakTeziste):0.####} mm |"));
        sb.AppendLine();
    }

    // ---- Pomoćno (prepisano, ne dijeli se s mjerenjem) -----------------------------------------------------------

    private static List<Point2> PoMinOkviru(List<Point2> prsten)
    {
        var b = Aabb.FromPoints(prsten);
        return [.. prsten.Select(p => new Point2(p.X - b.MinX, p.Y - b.MinY))];
    }

    private static List<Point2> PoTezistu(List<Point2> prsten)
    {
        var c = Teziste(prsten);
        return [.. prsten.Select(p => new Point2(p.X - c.X, p.Y - c.Y))];
    }

    /// <summary>Težište površine poligona (shoelace).</summary>
    private static Point2 Teziste(List<Point2> prsten)
    {
        double a = 0.0, cx = 0.0, cy = 0.0;
        for (var i = 0; i < prsten.Count; i++)
        {
            var p = prsten[i];
            var q = prsten[(i + 1) % prsten.Count];
            var k = (p.X * q.Y) - (q.X * p.Y);
            a += k;
            cx += (p.X + q.X) * k;
            cy += (p.Y + q.Y) * k;
        }

        a *= 0.5;
        return new Point2(cx / (6.0 * a), cy / (6.0 * a));
    }

    /// <summary>Vrh koji određuje Hausdorff (obostrano) i njegova udaljenost.</summary>
    private static (Point2 Tocka, double Udaljenost) NajdaljaTocka(List<Point2> a, List<Point2> b)
    {
        var najbolja = (Tocka: a[0], Udaljenost: 0.0);
        foreach (var (izvor, cilj) in new[] { (a, b), (b, a) })
        {
            foreach (var p in izvor)
            {
                var d = MjernaGeometrija.DoPrstena(cilj, p);
                if (d > najbolja.Udaljenost)
                {
                    najbolja = (p, d);
                }
            }
        }

        return najbolja;
    }

    private static PartGeometryResolver Resolver() => new(
        new NetDxfImporter(),
        new ShapeTemplateCatalog(new IShapeTemplate[] { new CircleTemplate() }));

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
