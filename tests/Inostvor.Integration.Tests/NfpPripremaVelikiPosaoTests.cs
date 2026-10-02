using System.Diagnostics;
using System.Globalization;
using System.Runtime;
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
/// P4 — MJERENJE pripreme NFP skupa na velikom stvarnom poslu (svih 52 DXF-a iz <c>TestData/ByVendor/DXF</c>, po jedan
/// komad, kutovi [0°, 90°] → 104 varijante, 10 816 parova). Produkcija se NE mijenja.
///
/// <para>Varijante iz produkcijskog <c>NestingGeometryService.FromContours</c> (razmak 5, tesselacija 0,05). Par =
/// produkcijski izračun <c>ClipperAdapter.MinkowskiDiffBlocks(pomični, nepomični)</c> — isto što radi
/// <c>NestingCollisionService.Compute</c>, bez keša. Mjeri se SLUČAJNI UZORAK parova (fiksno sjeme) jer svih
/// 10 816 traje desetke minuta; srednja vrijednost uniformnog uzorka × broj parova je nepristrana procjena ukupnog
/// vremena.</para>
/// </summary>
public sealed class NfpPripremaVelikiPosaoTests
{
    private const double Razmak = 5.0;
    private const double Tolerancija = 0.05;
    private const int Uzorak = 600;
    private const int Sjeme = 20261001;

    private static readonly double[] Kutovi = [0.0, 90.0];

    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void P4_PripremaVelikiPosao()
    {
        var izvjestaj = Path.Combine(ArtifactDir(), "P4-PRIPREMA-VELIKI-POSAO.md");
        var sb = new StringBuilder();
        void Flush() => File.WriteAllText(izvjestaj, sb.ToString());

        sb.AppendLine("# P4 — priprema NFP skupa na velikom poslu (mjerenje)");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Generirano: {DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} — `NfpPripremaVelikiPosaoTests` (trait `Mjerenje`). **Produkcija nije mijenjana.** Razmak {Razmak:0} mm, tesselacija {Tolerancija} mm, kutovi [0°, 90°], jezgri: {Environment.ProcessorCount}. Jedno pokretanje."));
        sb.AppendLine();
        Flush();

        // ---- 1. Dijelovi i varijante -------------------------------------------------------------------------------
        var swUcitaj = Stopwatch.StartNew();
        var dijelovi = Directory.GetFiles(IntegrationChain.ByVendor("DXF"), "*.dxf", SearchOption.TopDirectoryOnly)
            .Order(StringComparer.OrdinalIgnoreCase)
            .Select(p => Dxf("DXF/" + Path.GetFileName(p)))
            .ToList();
        var msUcitaj = swUcitaj.Elapsed.TotalMilliseconds;

        var geometrija = new NestingGeometryService(Resolver(), Pipeline());
        var opcije = new NestingGeometryOptions { SpacingBetweenPartsMm = Razmak, TessellationToleranceMm = Tolerancija };

        var swVarijante = Stopwatch.StartNew();
        var varijante = new List<Varijanta>();
        var nerazrijeseno = new List<string>();
        foreach (var d in dijelovi)
        {
            foreach (var kut in Kutovi)
            {
                var ishod = geometrija.FromContours(d.Id, d.Konture, kut, opcije);
                if (ishod.Polygon is not { } poligon)
                {
                    nerazrijeseno.Add(FormattableString.Invariant($"{d.Naziv}@{kut:0}"));
                    continue;
                }

                varijante.Add(new Varijanta(d.Naziv, kut, ishod.Status, poligon));
            }
        }

        var msVarijante = swVarijante.Elapsed.TotalMilliseconds;

        // Sirovi obris (bez napuhivanja) — koliko vrhova dodaje napuhivanje.
        var sirovih = new Dictionary<(string, double), int>();
        foreach (var d in dijelovi)
        {
            foreach (var kut in Kutovi)
            {
                sirovih[(d.Naziv, kut)] = geometrija.FromContours(d.Id, d.Konture, kut, opcije with { SpacingBetweenPartsMm = 0.0 }).Polygon?.Outline.Count ?? 0;
            }
        }

        var v = varijante.Count;
        var ukupnoParova = (long)v * v;
        var razlicitihGeometrija = varijante.Select(x => x.Poligon.Key.Geometry).Distinct().Count();

        sb.AppendLine("## 1. Dijelovi i varijante");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Dijelova {dijelovi.Count}; varijanti {v} (nerazriješeno: {(nerazrijeseno.Count == 0 ? "0" : string.Join(", ", nerazrijeseno))}); okvirnih (više tijela): {varijante.Count(x => x.Status == NestingOutlineStatus.BoundingFrame)}; različitih geometrija (otisak): {razlicitihGeometrija} od {dijelovi.Count}. **Parova v² = {ukupnoParova:N0}.**"));
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Vrijeme: učitavanje i obrada DXF-ova {msUcitaj:0} ms; varijante (`FromContours`, napuhivanje) {msVarijante:0} ms."));
        sb.AppendLine();
        var vrhovi = varijante.Select(x => (double)x.Poligon.Outline.Count).ToList();
        var sirovi = sirovih.Values.Select(x => (double)x).ToList();
        sb.AppendLine("| vrhova obrisa po varijanti | min | median | p95 | max | Σ |");
        sb.AppendLine("|---|---|---|---|---|---|");
        sb.AppendLine(FormattableString.Invariant($"| sirovi (bez napuhivanja), t = {Tolerancija} | {sirovi.Min():0} | {Pc(sirovi, 0.5):0} | {Pc(sirovi, 0.95):0} | {sirovi.Max():0} | {sirovi.Sum():N0} |"));
        sb.AppendLine(FormattableString.Invariant($"| **napuhani (produkcija)**, t = {Tolerancija} | {vrhovi.Min():0} | {Pc(vrhovi, 0.5):0} | {Pc(vrhovi, 0.95):0} | {vrhovi.Max():0} | {vrhovi.Sum():N0} |"));
        sb.AppendLine();
        sb.AppendLine("Najveće varijante (napuhani obris):");
        sb.AppendLine();
        sb.AppendLine("| varijanta | status | vrhova sirovo | vrhova napuhano |");
        sb.AppendLine("|---|---|---|---|");
        foreach (var x in varijante.OrderByDescending(x => x.Poligon.Outline.Count).Take(12))
        {
            sb.AppendLine(FormattableString.Invariant($"| {x.Naziv}@{x.Kut:0} | {x.Status} | {sirovih[(x.Naziv, x.Kut)]} | {x.Poligon.Outline.Count} |"));
        }

        sb.AppendLine();
        Flush();

        // ---- 2. Uzorak parova: slijedno ------------------------------------------------------------------------
        var sviParovi = new List<(int S, int M)>(v * v);
        for (var s = 0; s < v; s++)
        {
            for (var m = 0; m < v; m++)
            {
                sviParovi.Add((s, m));
            }
        }

        var rnd = new Random(Sjeme);
        var uzorak = sviParovi.OrderBy(_ => rnd.Next()).Take(Math.Min(Uzorak, sviParovi.Count)).ToList();

        // Zagrijavanje.
        _ = ClipperAdapter.MinkowskiDiffBlocks(varijante[uzorak[0].M].Poligon.Outline, varijante[uzorak[0].S].Poligon.Outline);

        var mjerenja = new List<(int S, int M, double Ms, long Nm)>(uzorak.Count);
        var proces = Process.GetCurrentProcess();
        var cpuPrije = proces.TotalProcessorTime;
        var swSlijedno = Stopwatch.StartNew();
        foreach (var (s, m) in uzorak)
        {
            var sw = Stopwatch.StartNew();
            var prsteni = ClipperAdapter.MinkowskiDiffBlocks(varijante[m].Poligon.Outline, varijante[s].Poligon.Outline);
            mjerenja.Add((s, m, sw.Elapsed.TotalMilliseconds, (long)varijante[s].Poligon.Outline.Count * varijante[m].Poligon.Outline.Count));
            prsteni.Count.ShouldBeGreaterThan(0);
        }

        var msSlijedno = swSlijedno.Elapsed.TotalMilliseconds;
        proces.Refresh();
        var msCpu = (proces.TotalProcessorTime - cpuPrije).TotalMilliseconds;

        var ms = mjerenja.Select(x => x.Ms).ToList();
        var srednje = ms.Average();
        var std = Math.Sqrt(ms.Sum(x => (x - srednje) * (x - srednje)) / Math.Max(1, ms.Count - 1));
        var procjena = srednje * ukupnoParova / 1000.0;
        var poluInterval = 1.96 * std / Math.Sqrt(ms.Count) * ukupnoParova / 1000.0;

        // Potencija: log t = a + b·log(n·m).
        var lx = mjerenja.Select(x => Math.Log(x.Nm)).ToList();
        var ly = mjerenja.Select(x => Math.Log(Math.Max(x.Ms, 1e-6))).ToList();
        var mx = lx.Average();
        var my = ly.Average();
        var nagib = lx.Zip(ly).Sum(p => (p.First - mx) * (p.Second - my)) / lx.Sum(x => (x - mx) * (x - mx));
        var r = lx.Zip(ly).Sum(p => (p.First - mx) * (p.Second - my))
            / Math.Sqrt(lx.Sum(x => (x - mx) * (x - mx)) * ly.Sum(y => (y - my) * (y - my)));

        sb.AppendLine(FormattableString.Invariant($"## 2. Parovi — slučajni uzorak {mjerenja.Count} od {ukupnoParova:N0} (sjeme {Sjeme}), slijedno"));
        sb.AppendLine();
        sb.AppendLine("| mjera | vrijednost |");
        sb.AppendLine("|---|---|");
        sb.AppendLine(FormattableString.Invariant($"| vrijeme para [ms] min / median / p95 / max | {ms.Min():0.0} / {Pc(ms, 0.5):0.0} / {Pc(ms, 0.95):0.0} / {ms.Max():0.0} |"));
        sb.AppendLine(FormattableString.Invariant($"| srednje vrijeme para [ms] | {srednje:0.0} |"));
        sb.AppendLine(FormattableString.Invariant($"| **procjena ukupne pripreme, slijedno** (srednje × v², 95 % interval) | **{procjena / 60.0:0.0} min** (± {poluInterval / 60.0:0.0} min) |"));
        sb.AppendLine(FormattableString.Invariant($"| ovisnost o n·m (umnožak vrhova): t ∝ (n·m)^b, b / korelacija r (log–log) | {nagib:0.00} / {r:0.00} |"));
        sb.AppendLine(FormattableString.Invariant($"| uzorak, zidno vrijeme [s] | {msSlijedno / 1000.0:0.0} |"));
        sb.AppendLine(FormattableString.Invariant($"| **iskorištenost CPU-a** tijekom uzorka (CPU vrijeme procesa / zidno vrijeme; stroj ima {Environment.ProcessorCount} jezgri) | **{msCpu / msSlijedno:0.00} jezgre** ({100.0 * msCpu / msSlijedno / Environment.ProcessorCount:0} % stroja) |"));
        sb.AppendLine();

        sb.AppendLine("Vrijeme para po kvintilu umnoška vrhova n·m:");
        sb.AppendLine();
        sb.AppendLine("| kvintil | n·m raspon | n | median [ms] | µs po 1 000 (n·m) | udio ukupnog vremena uzorka |");
        sb.AppendLine("|---|---|---|---|---|---|");
        var poNm = mjerenja.OrderBy(x => x.Nm).ToList();
        var ukupnoUzorak = ms.Sum();
        for (var k = 0; k < 5; k++)
        {
            var dio = poNm.Skip(k * poNm.Count / 5).Take(((k + 1) * poNm.Count / 5) - (k * poNm.Count / 5)).ToList();
            if (dio.Count == 0)
            {
                continue;
            }

            var med = Pc([.. dio.Select(x => x.Ms)], 0.5);
            var stopa = Pc([.. dio.Select(x => x.Ms * 1000.0 / (x.Nm / 1000.0))], 0.5);
            sb.AppendLine(FormattableString.Invariant(
                $"| {k + 1} | {dio[0].Nm:N0} – {dio[^1].Nm:N0} | {dio.Count} | {med:0.0} | {stopa:0.0} | {100.0 * dio.Sum(x => x.Ms) / ukupnoUzorak:0} % |"));
        }

        sb.AppendLine();
        sb.AppendLine("Najskuplji parovi u uzorku:");
        sb.AppendLine();
        sb.AppendLine("| nepomični | pomični | n | m | ms |");
        sb.AppendLine("|---|---|---|---|---|");
        foreach (var x in mjerenja.OrderByDescending(x => x.Ms).Take(10))
        {
            sb.AppendLine(FormattableString.Invariant(
                $"| {varijante[x.S].Naziv}@{varijante[x.S].Kut:0} | {varijante[x.M].Naziv}@{varijante[x.M].Kut:0} | {varijante[x.S].Poligon.Outline.Count} | {varijante[x.M].Poligon.Outline.Count} | {x.Ms:0} |"));
        }

        sb.AppendLine();

        // Udio dijelova: Σ n·m preko svih parova u kojima dio sudjeluje (model, ne mjerenje).
        var ukupnoNm = 0.0;
        var poDijelu = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (s, m) in sviParovi)
        {
            var nm = (double)varijante[s].Poligon.Outline.Count * varijante[m].Poligon.Outline.Count;
            ukupnoNm += nm;
            poDijelu[varijante[s].Naziv] = poDijelu.GetValueOrDefault(varijante[s].Naziv) + (nm / 2.0);
            poDijelu[varijante[m].Naziv] = poDijelu.GetValueOrDefault(varijante[m].Naziv) + (nm / 2.0);
        }

        sb.AppendLine("Dijelovi koji nose najviše posla (udio Σ n·m preko svih parova; svaki par se dijeli pola-pola na svoja dva dijela):");
        sb.AppendLine();
        sb.AppendLine("| dio | vrhova @0 / @90 | udio Σ n·m |");
        sb.AppendLine("|---|---|---|");
        foreach (var (naziv, nm) in poDijelu.OrderByDescending(x => x.Value).Take(10))
        {
            var a = varijante.FirstOrDefault(x => x.Naziv == naziv && x.Kut == 0.0)?.Poligon.Outline.Count ?? 0;
            var b = varijante.FirstOrDefault(x => x.Naziv == naziv && x.Kut == 90.0)?.Poligon.Outline.Count ?? 0;
            sb.AppendLine(FormattableString.Invariant($"| {naziv} | {a} / {b} | {100.0 * nm / ukupnoNm:0.0} % |"));
        }

        sb.AppendLine();
        Flush();

        // ---- 3. Strukturna zalihost ----------------------------------------------------------------------------
        var klase = sviParovi
            .Select(p => (varijante[p.S].Naziv, varijante[p.M].Naziv, Delta: ((varijante[p.M].Kut - varijante[p.S].Kut) % 360.0 + 360.0) % 360.0))
            .Distinct()
            .Count();
        sb.AppendLine("## 3. Strukturna zalihost (prebrojano, ne mjereno)");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"- Rotacijske klase (nepomični, pomični, Δ kut): {klase:N0} od {ukupnoParova:N0} parova → redundantno {100.0 * (ukupnoParova - klase) / ukupnoParova:0.0} % (N5.6: uz [0°, 90°] uvijek 25 %; dedup nije uveden)."));
        sb.AppendLine(FormattableString.Invariant(
            $"- Parovi istog dijela sa samim sobom (v): {v} ({100.0 * v / ukupnoParova:0.0} %)."));
        sb.AppendLine(FormattableString.Invariant(
            $"- Ista geometrija pod različitim imenom: {dijelovi.Count - razlicitihGeometrija} dijelova (keš po otisku ih već dijeli)."));
        sb.AppendLine();
        Flush();

        sb.AppendLine("> Samo mjerenje. Produkcija nije mijenjana; nikakva optimizacija nije uvedena. Odluke su zasebni koraci s GO-om.");
        Flush();
    }

    // ---- P4c-1: zašto paralelizam ne skalira (samo mjerenje) ------------------------------------------------------

    private const int UzorakGc = 300;

    private static readonly int[] Stupnjevi = [1, 2, 4, 12];

    /// <summary>
    /// P4c-1 — isti uzorak parova (fiksno sjeme), isti ulazi; slijedno (stupanj 1) i <c>Parallel.For</c> sa stupnjem
    /// 2 / 4 / 12. Po prolazu: zidno i CPU vrijeme, alocirani bajtovi, GC kolekcije po generaciji, ukupna pauza GC-a.
    /// GC način se bira PRIJE pokretanja procesa (varijabla okoline <c>DOTNET_gcServer</c>); izvještaj nosi način u
    /// imenu datoteke. Produkcija se ne mijenja.
    /// </summary>
    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void P4c1_GcIParalelizam()
    {
        var nacin = GCSettings.IsServerGC ? "SERVER" : "WORKSTATION";
        var izvjestaj = Path.Combine(ArtifactDir(), FormattableString.Invariant($"P4C1-GC-{nacin}.md"));
        var sb = new StringBuilder();
        void Flush() => File.WriteAllText(izvjestaj, sb.ToString());

        var (dijelovi, geometrija, opcije) = Ucitaj();
        var varijante = Varijante(dijelovi, geometrija, opcije);
        var uzorak = UzorakParova(varijante.Count, UzorakGc);

        sb.AppendLine(FormattableString.Invariant($"# P4c-1 — paralelizam i GC ({nacin})"));
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Generirano: {DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} — `NfpPripremaVelikiPosaoTests.P4c1_GcIParalelizam` (trait `Mjerenje`). **Produkcija nije mijenjana.** 52 DXF-a, {varijante.Count} varijanti, uzorak {uzorak.Count} parova (sjeme {Sjeme}), izračun para = `ClipperAdapter.MinkowskiDiffBlocks` (produkcijski). Jezgri: {Environment.ProcessorCount}."));
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"**GC:** server = **{GCSettings.IsServerGC}**, latencija = {GCSettings.LatencyMode}. **Pokretanje:** debugger {(Debugger.IsAttached ? "DA" : "ne")}, Cam JIT optimiziran: {Optimiziran(typeof(NestingGeometryService))}."));
        sb.AppendLine();
        sb.AppendLine("| stupanj | zidno [s] | CPU [s] | jezgri u prosjeku | ubrzanje | alocirano [GB] | alocirano po paru [MB] | GC gen0 / gen1 / gen2 | pauza GC [s] | pauza GC / zidno |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|");
        Flush();

        // Zagrijavanje.
        _ = ClipperAdapter.MinkowskiDiffBlocks(varijante[uzorak[0].M].Poligon.Outline, varijante[uzorak[0].S].Poligon.Outline);

        var proces = Process.GetCurrentProcess();
        double? slijedno = null;
        foreach (var stupanj in Stupnjevi)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            var alocirano0 = GC.GetTotalAllocatedBytes(precise: true);
            var g0 = GC.CollectionCount(0);
            var g1 = GC.CollectionCount(1);
            var g2 = GC.CollectionCount(2);
            var pauza0 = GC.GetTotalPauseDuration();
            proces.Refresh();
            var cpu0 = proces.TotalProcessorTime;
            var sw = Stopwatch.StartNew();

            if (stupanj == 1)
            {
                foreach (var (s, m) in uzorak)
                {
                    _ = ClipperAdapter.MinkowskiDiffBlocks(varijante[m].Poligon.Outline, varijante[s].Poligon.Outline);
                }
            }
            else
            {
                Parallel.For(0, uzorak.Count, new ParallelOptions { MaxDegreeOfParallelism = stupanj }, i =>
                {
                    var (s, m) = uzorak[i];
                    _ = ClipperAdapter.MinkowskiDiffBlocks(varijante[m].Poligon.Outline, varijante[s].Poligon.Outline);
                });
            }

            var zidno = sw.Elapsed.TotalSeconds;
            proces.Refresh();
            var cpu = (proces.TotalProcessorTime - cpu0).TotalSeconds;
            var alocirano = GC.GetTotalAllocatedBytes(precise: true) - alocirano0;
            var pauza = (GC.GetTotalPauseDuration() - pauza0).TotalSeconds;
            slijedno ??= zidno;

            sb.AppendLine(FormattableString.Invariant(
                $"| {stupanj} | {zidno:0.0} | {cpu:0.0} | {cpu / zidno:0.00} | {slijedno.Value / zidno:0.00}× | {alocirano / 1e9:0.00} | {alocirano / 1e6 / uzorak.Count:0.0} | {GC.CollectionCount(0) - g0} / {GC.CollectionCount(1) - g1} / {GC.CollectionCount(2) - g2} | {pauza:0.0} | {100.0 * pauza / zidno:0} % |"));
            Flush();
        }

        sb.AppendLine();
        sb.AppendLine("> Samo mjerenje. Pauza GC = `GC.GetTotalPauseDuration` (zaustavljanje svih niti). Zaključak o uzroku tek nakon usporedbe WORKSTATION i SERVER izvještaja.");
        Flush();
    }

    // ---- P4c-2: cijena napuhivanja (samo mjerenje) -----------------------------------------------------------------

    private const int UzorakNapuhivanja = 150;

    /// <summary>Postava obrisa: tolerancija tesselacije sirovog obrisa i tolerancija luka pri napuhivanju (null = produkcija).</summary>
    private static readonly (double Tess, double? Luk, string Oznaka)[] Postave =
    [
        (0.05, null, "produkcija: tess 0,05, luk napuhivanja = Clipperov zadani"),
        (0.05, 0.005, "tess 0,05, luk 0,005"),
        (0.05, 0.01, "tess 0,05, luk 0,01"),
        (0.05, 0.02, "tess 0,05, luk 0,02"),
        (0.05, 0.05, "tess 0,05, luk 0,05"),
        (0.1, 0.05, "tess 0,1, luk 0,05"),
        (0.2, 0.1, "tess 0,2, luk 0,1"),
    ];

    /// <summary>
    /// P4c-2 — za istih 52 DXF-a i nekoliko postava obrisa: vrhovi prije/poslije napuhivanja, vrijeme NFP para na
    /// istom uzorku parova, odnos prema n·m i ODSTUPANJE napuhanog obrisa od referentnog (stvarna vanjska kontura s
    /// lukovima, pomaknuta za S/2). Odstupanje = udaljenost točke napuhanog obrisa (vrhovi i polovišta bridova) do
    /// stvarne konture − S/2: negativno = obris je BLIŽE od S/2 (razmak bi mogao biti manji), pozitivno = dalje (gubitak
    /// materijala). Mjeri se pod 0° (kontura se ne transformira). Produkcijska tolerancija se ne mijenja.
    /// </summary>
    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void P4c2_Napuhivanje()
    {
        var izvjestaj = Path.Combine(ArtifactDir(), "P4C2-NAPUHIVANJE.md");
        var sb = new StringBuilder();
        void Flush() => File.WriteAllText(izvjestaj, sb.ToString());

        var (dijelovi, geometrija, opcije) = Ucitaj();
        var produkcija = Varijante(dijelovi, geometrija, opcije);
        var uzorak = UzorakParova(produkcija.Count, UzorakNapuhivanja);

        sb.AppendLine("# P4c-2 — cijena napuhivanja obrisa (mjerenje)");
        sb.AppendLine();
        sb.AppendLine(FormattableString.Invariant(
            $"Generirano: {DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} — `NfpPripremaVelikiPosaoTests.P4c2_Napuhivanje` (trait `Mjerenje`). **Produkcija nije mijenjana.** 52 DXF-a, razmak {Razmak:0} mm (napuhivanje {Razmak / 2.0:0.0} mm), uzorak {uzorak.Count} parova (sjeme {Sjeme}), isti za sve postave. Debugger {(Debugger.IsAttached ? "DA" : "ne")}, Cam JIT optimiziran: {Optimiziran(typeof(NestingGeometryService))}."));
        sb.AppendLine();
        sb.AppendLine("- **tess** = tolerancija tesselacije lukova sirove konture (produkcija 0,05 mm);");
        sb.AppendLine("- **luk** = tolerancija luka pri napuhivanju (zaobljeni spojevi). Produkcija ga NE zadaje, pa Clipper koristi svoj zadani, vrlo fini korak — to je izvor velikog broja vrhova;");
        sb.AppendLine("- **odstupanje** = d(točka napuhanog obrisa, stvarna kontura) − S/2 na vrhovima i polovištima bridova, pod 0°; min < 0 znači da obris ulazi u razmak.");
        sb.AppendLine();
        Flush();

        // Gate metode: moja reprodukcija produkcijskog napuhivanja mora dati isti obris kao produkcija.
        var nepodudaranja = 0;
        foreach (var x in produkcija)
        {
            var d = dijelovi.First(y => y.Naziv == x.Naziv);
            var moj = Napuhni(geometrija, d, x.Kut, 0.05, null);
            if (moj.Count != x.Poligon.Outline.Count || !new HashSet<Point2>(moj).SetEquals(x.Poligon.Outline))
            {
                nepodudaranja++;
            }
        }

        sb.AppendLine(FormattableString.Invariant(
            $"**Gate metode:** reprodukcija produkcijskog obrisa (tesselacija → `InflateClosed` bez tolerancije luka) prema `FromContours`: {(nepodudaranja == 0 ? "✓ identično za svih " + produkcija.Count + " varijanti" : "✗ različito za " + nepodudaranja)}."));
        sb.AppendLine();
        sb.AppendLine("| postava | Σ vrhova sirovo → napuhano | napuhano median / max | uzorak: zidno [s] | ms po paru median / srednje | µs po 1 000 (n·m) | procjena 2 652 traženih parova [min] | odstupanje min / p5 / max [mm] |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|");
        Flush();

        var poDijeluNajgore = new List<(string Postava, string Dio, double Min)>();
        foreach (var (tess, luk, oznaka) in Postave)
        {
            var obrisi = new List<IReadOnlyList<Point2>>(produkcija.Count);
            var sirovo = 0L;
            foreach (var x in produkcija)
            {
                var d = dijelovi.First(y => y.Naziv == x.Naziv);
                sirovo += geometrija.FromContours(d.Id, d.Konture, x.Kut, opcije with { SpacingBetweenPartsMm = 0.0, TessellationToleranceMm = tess }).Polygon!.Outline.Count;
                obrisi.Add(luk is null && tess.Equals(0.05) ? x.Poligon.Outline : Napuhni(geometrija, d, x.Kut, tess, luk));
            }

            _ = ClipperAdapter.MinkowskiDiffBlocks(obrisi[uzorak[0].M], obrisi[uzorak[0].S]);
            var vremena = new List<double>(uzorak.Count);
            var stope = new List<double>(uzorak.Count);
            var sw = Stopwatch.StartNew();
            foreach (var (s, m) in uzorak)
            {
                var t0 = Stopwatch.GetTimestamp();
                _ = ClipperAdapter.MinkowskiDiffBlocks(obrisi[m], obrisi[s]);
                var ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
                vremena.Add(ms);
                stope.Add(ms * 1000.0 / ((double)obrisi[s].Count * obrisi[m].Count / 1000.0));
            }

            var zidno = sw.Elapsed.TotalSeconds;

            // Odstupanje (samo 0°).
            var odstupanja = new List<double>();
            foreach (var x in produkcija.Where(x => x.Kut == 0.0))
            {
                var d = dijelovi.First(y => y.Naziv == x.Naziv);
                var vanjska = d.Konture.First(c => c.Kind == ContourKind.Outer);
                var obris = obrisi[produkcija.IndexOf(x)];
                var najmanje = double.PositiveInfinity;
                for (var i = 0; i < obris.Count; i++)
                {
                    var a = obris[i];
                    var b = obris[(i + 1) % obris.Count];
                    foreach (var t in new[] { a, new Point2((a.X + b.X) / 2.0, (a.Y + b.Y) / 2.0) })
                    {
                        var dev = UdaljenostDoKonture(vanjska, t) - (Razmak / 2.0);
                        odstupanja.Add(dev);
                        najmanje = Math.Min(najmanje, dev);
                    }
                }

                poDijeluNajgore.Add((oznaka, x.Naziv, najmanje));
            }

            var napuhano = obrisi.Select(o => (double)o.Count).ToList();
            sb.AppendLine(FormattableString.Invariant(
                $"| {oznaka} | {sirovo:N0} → {napuhano.Sum():N0} | {Pc(napuhano, 0.5):0} / {napuhano.Max():0} | {zidno:0.0} | {Pc(vremena, 0.5):0.0} / {vremena.Average():0.0} | {Pc(stope, 0.5):0.0} | {vremena.Average() * 2652 / 60000.0:0.0} | {odstupanja.Min():+0.0000;-0.0000} / {Pc(odstupanja, 0.05):+0.0000;-0.0000} / {odstupanja.Max():+0.0000;-0.0000} |"));
            Flush();
        }

        sb.AppendLine();
        sb.AppendLine("Najveće ulaženje u razmak po postavi (najgori dio, pod 0°):");
        sb.AppendLine();
        sb.AppendLine("| postava | dio | najmanje odstupanje [mm] |");
        sb.AppendLine("|---|---|---|");
        foreach (var g in poDijeluNajgore.GroupBy(p => p.Postava))
        {
            var najgori = g.MinBy(p => p.Min);
            sb.AppendLine(FormattableString.Invariant($"| {g.Key} | {najgori.Dio} | {najgori.Min:+0.0000;-0.0000} |"));
        }

        sb.AppendLine();
        sb.AppendLine("> Samo mjerenje. Za par komada ulaženje se zbraja s obje strane (najviše 2 × |min|); veza sa S1 i stvarnim razmakom je zasebna analiza. Procjena *2 652 traženih* = srednje vrijeme uzorka × 2 652 (uzorak je iz svih v² parova, ne samo traženih).");
        Flush();

        nepodudaranja.ShouldBe(0, "reprodukcija produkcijskog napuhivanja mora biti identična");
    }

    private static (List<Dio> Dijelovi, NestingGeometryService Geometrija, NestingGeometryOptions Opcije) Ucitaj()
    {
        var dijelovi = Directory.GetFiles(IntegrationChain.ByVendor("DXF"), "*.dxf", SearchOption.TopDirectoryOnly)
            .Order(StringComparer.OrdinalIgnoreCase)
            .Select(p => Dxf("DXF/" + Path.GetFileName(p)))
            .ToList();
        return (dijelovi, new NestingGeometryService(Resolver(), Pipeline()),
            new NestingGeometryOptions { SpacingBetweenPartsMm = Razmak, TessellationToleranceMm = Tolerancija });
    }

    private static List<Varijanta> Varijante(List<Dio> dijelovi, NestingGeometryService geometrija, NestingGeometryOptions opcije)
    {
        var varijante = new List<Varijanta>();
        foreach (var d in dijelovi)
        {
            foreach (var kut in Kutovi)
            {
                var ishod = geometrija.FromContours(d.Id, d.Konture, kut, opcije);
                varijante.Add(new Varijanta(d.Naziv, kut, ishod.Status, ishod.Polygon!));
            }
        }

        return varijante;
    }

    private static List<(int S, int M)> UzorakParova(int v, int n)
    {
        var svi = new List<(int S, int M)>(v * v);
        for (var s = 0; s < v; s++)
        {
            for (var m = 0; m < v; m++)
            {
                svi.Add((s, m));
            }
        }

        var rnd = new Random(Sjeme);
        return [.. svi.OrderBy(_ => rnd.Next()).Take(Math.Min(n, svi.Count))];
    }

    /// <summary>Kao produkcija: sirovi tesselirani obris (iz <c>FromContours</c> s razmakom 0) napuhan za S/2; više prstena → najveći.</summary>
    private static List<Point2> Napuhni(NestingGeometryService geometrija, Dio d, double kut, double tess, double? luk)
    {
        var opcije = new NestingGeometryOptions { SpacingBetweenPartsMm = 0.0, TessellationToleranceMm = tess };
        var sirovi = geometrija.FromContours(d.Id, d.Konture, kut, opcije).Polygon!.Outline;
        var prsteni = ClipperAdapter.InflateClosed(sirovi, Razmak / 2.0, luk ?? 0.0);
        return prsteni.MaxBy(r => Math.Abs(Povrsina(r)))!;
    }

    private static double Povrsina(List<Point2> r)
    {
        var zbroj = 0.0;
        for (var i = 0; i < r.Count; i++)
        {
            var p = r[i];
            var q = r[(i + 1) % r.Count];
            zbroj += (p.X * q.Y) - (q.X * p.Y);
        }

        return zbroj / 2.0;
    }

    private static double UdaljenostDoKonture(Contour kontura, Point2 t)
    {
        var najmanja = double.PositiveInfinity;
        foreach (var segment in kontura.Polyline)
        {
            najmanja = Math.Min(najmanja, t.DistanceTo(segment.ClosestPoint(t)));
        }

        return najmanja;
    }

    private static bool Optimiziran(Type tip)
        => !(tip.Assembly.GetCustomAttributes(typeof(DebuggableAttribute), false)
            .OfType<DebuggableAttribute>().FirstOrDefault()?.IsJITOptimizerDisabled ?? false);

    private sealed record Varijanta(string Naziv, double Kut, NestingOutlineStatus Status, NestingPolygon Poligon);

    private sealed record Dio(Guid Id, string Naziv, IReadOnlyList<Contour> Konture);

    private static double Pc(List<double> v, double p)
    {
        if (v.Count == 0)
        {
            return 0.0;
        }

        var s = v.Order().ToList();
        return s[Math.Clamp((int)Math.Ceiling(p * s.Count) - 1, 0, s.Count - 1)];
    }

    private static Dio Dxf(string relativnaPutanja)
    {
        var source = ProjectDxfSource.Create(Path.GetFileName(relativnaPutanja), IntegrationChain.ByVendor(relativnaPutanja));
        var naziv = Path.GetFileNameWithoutExtension(relativnaPutanja);
        var part = new Part { Name = naziv, Source = PartSource.FromDxf(source.Id) };
        return new Dio(part.Id, naziv, Pipeline().Process(Resolver().Resolve(part.Source, [source]), ContourBuildSettings.Default).Contours);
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
