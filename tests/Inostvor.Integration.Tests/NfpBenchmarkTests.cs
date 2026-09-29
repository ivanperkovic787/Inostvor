using System.Diagnostics;
using System.Globalization;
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
/// N4.3 — MJERENJE TROŠKA NFP-a nad stvarnim DXF oblicima.
///
/// <para><b>Ovo nije test nego mjerenje.</b> Nema praga koji bi pao ni tvrdnje o brzini — pragovi u
/// testovima su lažni ugovori: padaju na tuđem računalu, a ne govore ništa o tome je li pristup
/// upotrebljiv. Tvrdi se samo ono što je logički nužno (keš doista pogađa, rezultat je isti).</para>
///
/// <para>Brojke idu u <c>artifacts/nfp-spike/N4-BENCHMARK.md</c>. Pitanje na koje odgovaraju:
/// <b>koliko NFP izračuna stane u sekundu</b> — jer o tome ovisi smije li N5 računati NFP tijekom
/// pretrage ili ga mora unaprijed izračunati.</para>
/// </summary>
public sealed class NfpBenchmarkTests
{
    private static NestingGeometryService Geometry()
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

        return new NestingGeometryService(resolver, pipeline);
    }

    /// <summary>Stvarni dio kroz N1 put. Rotacija se simulira zakretanjem obrisa (N1 je ne zna).</summary>
    private static NestingPolygon Real(string fileName, double spacing = 5.0, double rotationDeg = 0.0)
    {
        var path = IntegrationChain.ByVendor(fileName);
        var source = ProjectDxfSource.Create(fileName, path);
        var part = new Part { Name = fileName, Source = PartSource.FromDxf(source.Id) };

        var polygon = Geometry().Resolve(part, [source], new NestingGeometryOptions
        {
            SpacingBetweenPartsMm = spacing,
            TessellationToleranceMm = 0.05,
        });

        polygon.ShouldNotBeNull(fileName);

        if (rotationDeg == 0.0)
        {
            return polygon;
        }

        // N5 će rotaciju raditi kroz PlacementTransform; ovdje je dovoljno zakrenuti točke, jer se mjeri
        // TROŠAK NFP-a nad drukčijim oblikom, a ne ispravnost rotacije.
        var rad = rotationDeg * Math.PI / 180.0;
        var cos = Math.Cos(rad);
        var sin = Math.Sin(rad);

        var rotated = new List<Point2>(polygon.Outline.Count);
        foreach (var p in polygon.Outline)
        {
            rotated.Add(new Point2((p.X * cos) - (p.Y * sin), (p.X * sin) + (p.Y * cos)));
        }

        return polygon with
        {
            Outline = rotated,
            Bounds = Aabb.FromPoints(rotated),
            Key = polygon.Key with { RotationDegrees = rotationDeg },
        };
    }

    // ---- Logičke tvrdnje (bez pragova) ---------------------------------------------------------------

    /// <summary>Keš mora pogađati za isti par ključeva — inače mjerenje ponovljenog poziva nema smisla.</summary>
    [Fact]
    public void Kes_PogadjaZaIstiParKljuceva()
    {
        var service = new NestingCollisionService();
        var a = Real("sub_93x51.dxf");
        var b = Real("fi55.dxf");

        var prvi = service.GetForbiddenTranslations(a, b);
        var drugi = service.GetForbiddenTranslations(a, b);

        service.CacheMisses.ShouldBe(1);
        service.CacheHits.ShouldBe(1);
        ReferenceEquals(prvi, drugi).ShouldBeTrue();
    }

    /// <summary>Druga rotacija je druga geometrija — keš je NE smije pomiješati s prvom.</summary>
    [Fact]
    public void DrugaRotacija_JeDrugiKljuc()
    {
        var service = new NestingCollisionService();
        var a = Real("sub_93x51.dxf");

        service.GetForbiddenTranslations(a, Real("fi55.dxf", rotationDeg: 0.0));
        service.GetForbiddenTranslations(a, Real("fi55.dxf", rotationDeg: 90.0));

        service.CacheMisses.ShouldBe(2);
        service.CacheHits.ShouldBe(0);
    }

    /// <summary>Poredak nije simetričan — zamjena mjesta daje drugi ključ i drugo područje.</summary>
    [Fact]
    public void ZamjenaMjesta_DajeDrugoPodrucje()
    {
        var service = new NestingCollisionService();
        var a = Real("sub_93x51.dxf");
        var b = Real("fi55.dxf");

        var ab = service.GetForbiddenTranslations(a, b);
        var ba = service.GetForbiddenTranslations(b, a);

        service.CacheMisses.ShouldBe(2);
        ab.Bounds.ShouldNotBe(ba.Bounds);
    }

    // ---- Mjerenje ------------------------------------------------------------------------------------

    /// <summary>
    /// Krug s KONTROLIRANIM brojem točaka — za krivulju skaliranja.
    ///
    /// <para>Ne ide kroz N1 jer N1 broj točaka izvodi iz tolerancije, a ovdje je broj točaka upravo
    /// ono što se mijenja. Ključ se slaže ručno, s <c>RotationDegrees</c> kao nosiocem broja točaka,
    /// da dva različita kruga ne dijele isti unos u kešu.</para>
    /// </summary>
    private static NestingPolygon Krug(int tocaka, double r)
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
            Key = new NestingGeometryKey(new NestingGeometryFingerprint(FormattableString.Invariant($"{Guid.Empty}")), RotationDegrees: tocaka, SpacingMm: r, ToleranceMm: 0.0),
        };
    }

    [Fact]
    // MJERENJE, ne test ugovora: isključeno iz svakodnevnog prolaza (vidi Inostvor.runsettings).
    [Trait("Kategorija", "Mjerenje")]
    public void IzmjeriTrosak()
    {
        // INKREMENTALNO PISANJE. Prvi pokušaj ovog mjerenja se objesio i nije ostavio NIŠTA — pa se nije
        // moglo reći ni gdje je stao. Datoteka se sada prepisuje nakon svakog retka mjerenja, tako da
        // vješanje samo po sebi postaje nalaz: zadnji redak u datoteci je zadnji par koji je prošao.
        var izvjestaj = Path.Combine(ArtifactDir(), "N4-BENCHMARK.md");

        var sb = new StringBuilder();
        void Flush() => File.WriteAllText(izvjestaj, sb.ToString());

        sb.AppendLine("# N4.3 — trošak NFP-a");
        sb.AppendLine();
        sb.AppendLine("Generirano iz `NfpBenchmarkTests`. **Mjerenje, ne test** — nema pragova.");
        sb.AppendLine();
        var debugger = Debugger.IsAttached ? "DEBUGGER PRIKVAČEN" : "bez debuggera";
        sb.AppendLine(FormattableString.Invariant(
            $"Konfiguracija: {debugger}, {Environment.ProcessorCount} jezgri, .NET {Environment.Version}."));
        sb.AppendLine();
        sb.AppendLine("> Brojke su iz **Debug** builda ako je tako pokrenuto — Release je osjetno brži.");
        sb.AppendLine("> Relativni odnosi (prvi poziv ÷ keš, jednostavan ÷ složen oblik) su pouzdaniji od apsolutnih.");
        sb.AppendLine();

        // 1. Generiranje nesting geometrije
        sb.AppendLine("## 1. Generiranje nesting geometrije (N1)");
        sb.AppendLine();
        sb.AppendLine("| dio | točaka | vrijeme [ms] |");
        sb.AppendLine("|---|---|---|");

        foreach (var file in new[] { "1.dxf", "sub_93x51.dxf", "fi55.dxf", "LUBANJA_VW_200x190.dxf" })
        {
            Real(file);   // zagrijavanje
            var sw = Stopwatch.StartNew();
            var polygon = Real(file);
            sw.Stop();

            sb.AppendLine(FormattableString.Invariant(
                $"| {file} | {polygon.Outline.Count} | {sw.Elapsed.TotalMilliseconds:0.##} |"));
            Flush();
        }

        // 2-5. NFP po paru
        sb.AppendLine();
        sb.AppendLine("## 2. NFP po paru");
        sb.AppendLine();
        sb.AppendLine("| par | A+B točaka | NFP točaka | prvi [ms] | iz keša [µs] | NFP/s | Forbids [µs] |");
        sb.AppendLine("|---|---|---|---|---|---|---|");

        // Poredak je od NAJJEFTINIJEG prema najskupljem, namjerno: ako se objesi, u datoteci već stoje
        // svi jeftiniji parovi, pa se vidi DOKLE se stiglo. `LUBANJA ÷ LUBANJA` (720 × 720) je izbačen
        // jer nije završio ni nakon 122 s — njegovo mjesto preuzima krivulja skaliranja u odjeljku 3.
        var parovi = new[]
        {
            ("1.dxf", "1.dxf"),
            ("sub_93x51.dxf", "fi55.dxf"),
            ("fi55.dxf", "fi55.dxf"),
            ("LUBANJA_VW_200x190.dxf", "sub_93x51.dxf"),
        };

        foreach (var (aFile, bFile) in parovi)
        {
            var a = Real(aFile);
            var b = Real(bFile);

            // Zagrijavanje na zasebnoj instanci, da mjereni prvi poziv doista bude prvi.
            new NestingCollisionService().GetForbiddenTranslations(a, b);

            var service = new NestingCollisionService();
            var sw = Stopwatch.StartNew();
            var region = service.GetForbiddenTranslations(a, b);
            sw.Stop();
            var prviMs = sw.Elapsed.TotalMilliseconds;

            // Ponovljeni isti par — mjeri se sam keš.
            const int hits = 2_000;
            sw.Restart();
            for (var i = 0; i < hits; i++)
            {
                service.GetForbiddenTranslations(a, b);
            }

            sw.Stop();
            var kesUs = sw.Elapsed.TotalMilliseconds * 1000.0 / hits;

            // Koliko SVJEŽIH izračuna stane u sekundu — svaki put nova instanca, dakle bez keša.
            var nfpPerSec = prviMs > 0.0 ? 1000.0 / prviMs : double.PositiveInfinity;

            // Upit nad već izračunatim područjem.
            var tocke = Upiti(region);
            const int queries = 20_000;
            sw.Restart();
            var pogodaka = 0;
            for (var i = 0; i < queries; i++)
            {
                if (region.Forbids(tocke[i % tocke.Count]))
                {
                    pogodaka++;
                }
            }

            sw.Stop();
            var upitUs = sw.Elapsed.TotalMilliseconds * 1000.0 / queries;

            var tocaka = FormattableString.Invariant($"{a.Outline.Count}+{b.Outline.Count}");
            sb.AppendLine(FormattableString.Invariant(
                $"| {aFile} ÷ {bFile} | {tocaka} | {region.Outline.Count} | {prviMs:0.##} | {kesUs:0.###} | {nfpPerSec:0} | {upitUs:0.###} |"));
            Flush();

            pogodaka.ShouldBeGreaterThan(0);   // da optimizator ne izbaci petlju
        }

        // KRIVULJA SKALIRANJA umjesto jednog teškog para.
        //
        // NALAZ (mjeren, ne pretpostavljen): par `LUBANJA ÷ LUBANJA` (886 × 886 točaka) nije završio ni
        // nakon 122 s i mjerenje je prekinuto. „Objesilo se" nije brojka, pa se umjesto toga mjeri kako
        // trošak raste s brojem točaka — time se dobiva GRANICA, a ne zastoj.
        //
        // Krivulja koju je ovaj odjeljak izmjerio demantirala je moju procjenu O(n·m): udvostručenje
        // broja točaka poskupljuje izračun ~8×, dakle trošak ide po ~(n·m)^1.5, ne po n·m. Razlika nije
        // akademska — po n·m bi 886 točaka bilo podnošljivo, po izmjerenom nije.
        sb.AppendLine();
        sb.AppendLine("## 3. Krivulja skaliranja — trošak po broju točaka");
        sb.AppendLine();
        sb.AppendLine("Krugovi tesselirani na kontrolirani broj točaka, par jednake složenosti.");
        sb.AppendLine("`MinkowskiDiff` je O(n·m), pa je ovo krivulja koja odlučuje smije li N5 računati NFP");
        sb.AppendLine("tijekom pretrage ili obris prvo treba pojednostaviti.");
        sb.AppendLine();
        sb.AppendLine("| točaka po obrisu | parova/s | jedan NFP [ms] | NFP točaka |");
        sb.AppendLine("|---|---|---|---|");

        foreach (var n in new[] { 16, 32, 64, 128, 256 })
        {
            var a = Krug(n, 40.0);
            var b = Krug(n, 25.0);

            new NestingCollisionService().GetForbiddenTranslations(a, b);   // zagrijavanje

            var sw2 = Stopwatch.StartNew();
            var r = new NestingCollisionService().GetForbiddenTranslations(a, b);
            sw2.Stop();

            var ms = sw2.Elapsed.TotalMilliseconds;
            sb.AppendLine(FormattableString.Invariant(
                $"| {n} | {(ms > 0 ? 1000.0 / ms : double.PositiveInfinity):0} | {ms:0.##} | {r.Outline.Count} |"));
            Flush();
        }

        sb.AppendLine();
        sb.AppendLine("**Mjereno i prekinuto:** `LUBANJA ÷ LUBANJA` (886 + 886 točaka) nije završio ni nakon");
        sb.AppendLine("**122 sekunde**. Pri toleranciji 0.05 mm taj dio daje 886 točaka obrisa — dakle stvarni");
        sb.AppendLine("dijelovi sami po sebi padaju izvan upotrebljivog područja.");
        sb.AppendLine();
        sb.AppendLine("Udvostručenje broja točaka poskupljuje izračun **~8×**, dakle trošak ide po približno");
        sb.AppendLine("**(n·m)^1.5**, a ne po n·m. Ekstrapolacija s 256 na 886 točaka daje ~50 s po jednom NFP-u,");
        sb.AppendLine("što je u skladu s prekinutim mjerenjem.");
        Flush();

        // 4. Rotacije
        sb.AppendLine();
        sb.AppendLine("## 4. Rotacije (svaki kut = vlastiti NFP)");
        sb.AppendLine();
        sb.AppendLine("| kutova | NFP izračuna | ukupno [ms] |");
        sb.AppendLine("|---|---|---|");

        foreach (var kutova in new[] { 2, 4, 8 })
        {
            var a = Real("sub_93x51.dxf");
            var rotacije = new List<NestingPolygon>();
            for (var i = 0; i < kutova; i++)
            {
                rotacije.Add(Real("fi55.dxf", rotationDeg: i * 360.0 / kutova));
            }

            var service = new NestingCollisionService();
            var sw = Stopwatch.StartNew();
            foreach (var b in rotacije)
            {
                service.GetForbiddenTranslations(a, b);
            }

            sw.Stop();

            sb.AppendLine(FormattableString.Invariant(
                $"| {kutova} | {service.CacheMisses} | {sw.Elapsed.TotalMilliseconds:0.##} |"));
            Flush();
        }

        // 5. Simulacija lima
        sb.AppendLine();
        sb.AppendLine("## 5. Simulacija lima — N parova bez keša naspram s kešem");
        sb.AppendLine();
        sb.AppendLine("Novi dio protiv svih već postavljenih: **N-ti dio traži N−1 NFP-a**, pa cijeli lim");
        sb.AppendLine("od N dijelova traži N(N−1)/2 izračuna ako su svi različiti. Kad se ISTI dio ponavlja,");
        sb.AppendLine("keš po ključu svodi to na broj RAZLIČITIH parova geometrija.");
        sb.AppendLine();
        sb.AppendLine("| dijelova | različitih oblika | izračuna bez keša | izračuna s kešem | vrijeme [ms] |");
        sb.AppendLine("|---|---|---|---|---|");

        foreach (var n in new[] { 10, 50, 100 })
        {
            var oblici = new[] { Real("1.dxf"), Real("sub_93x51.dxf"), Real("fi55.dxf") };
            var lim = new List<NestingPolygon>();
            for (var i = 0; i < n; i++)
            {
                lim.Add(oblici[i % oblici.Length]);
            }

            var service = new NestingCollisionService();
            var sw = Stopwatch.StartNew();
            for (var i = 1; i < lim.Count; i++)
            {
                for (var j = 0; j < i; j++)
                {
                    service.GetForbiddenTranslations(lim[j], lim[i]);
                }
            }

            sw.Stop();

            sb.AppendLine(FormattableString.Invariant(
                $"| {n} | {oblici.Length} | {n * (n - 1) / 2} | {service.CacheMisses} | {sw.Elapsed.TotalMilliseconds:0.##} |"));
        }

        Flush();
        File.Exists(izvjestaj).ShouldBeTrue();
    }

    /// <summary>Mješavina točaka unutar i izvan područja — da upit ne mjeri samo brzi izlaz po okviru.</summary>
    private static List<Point2> Upiti(NfpRegion region)
    {
        var box = region.Bounds;
        var list = new List<Point2>();
        for (var i = 0; i < 10; i++)
        {
            for (var j = 0; j < 10; j++)
            {
                list.Add(new Point2(
                    box.MinX - (box.Width / 2.0) + (i * box.Width * 2.0 / 10.0),
                    box.MinY - (box.Height / 2.0) + (j * box.Height * 2.0 / 10.0)));
            }
        }

        return list;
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
