using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Inostvor.Core.Model.Project;
using Inostvor.Import.NetDxf;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests.R0;

/// <summary>
/// R0 — zlatna baza DXF uvoza (ADR-047 §10.4; docs/design/R0-ZLATNA-BAZA-PLAN.md). Bilježi TRENUTAČNO ponašanje
/// (uključujući postojeće greške) nad svim git-praćenim DXF-ovima iz tests/TestData; R1 mora dati identičan izlaz.
/// Svaka razlika = STOP i analiza, NIKAD ponovni blagoslov bez odluke vlasnika.
/// </summary>
public sealed class R0BaselineTests
{
    private const string NoManifest = "<manifest-nedostaje>";

    public static TheoryData<string> Files
    {
        get
        {
            var data = new TheoryData<string>();
            var manifest = R0Baseline.ReadManifest();
            if (manifest.Count == 0)
            {
                data.Add(NoManifest);
                return data;
            }

            foreach (var file in manifest)
            {
                data.Add(file);
            }

            return data;
        }
    }

    // ---- skup ulaza ----

    [Fact]
    public void Manifest_JeIzvorIstine()
    {
        File.Exists(R0Baseline.ManifestPath).ShouldBeTrue("manifest.txt nedostaje — generirati iz git ls-files (plan §4.1)");
        var manifest = R0Baseline.ReadManifest();
        var disk = R0Baseline.ReadDisk();

        var notInManifest = disk.Except(manifest, StringComparer.Ordinal).ToList();
        var missingOnDisk = manifest.Except(disk, StringComparer.Ordinal).ToList();

        (notInManifest.Count + missingOnDisk.Count).ShouldBe(0,
            "Disk i manifest se razlikuju.\nNa disku, nije u manifestu (nepraćeno ili novo): " + string.Join(", ", notInManifest)
            + "\nU manifestu, nema na disku: " + string.Join(", ", missingOnDisk));
    }

    [Fact]
    public void Baza_PokrivaManifest()
    {
        if (R0Baseline.IsBlessMode)
        {
            return; // u načinu blagoslova baza se tek piše
        }

        var manifest = R0Baseline.ReadManifest();
        var baseline = R0Baseline.ReadBaseline();

        var withoutRow = manifest.Where(f => !baseline.ContainsKey(f)).ToList();
        var orphanRows = baseline.Keys.Except(manifest, StringComparer.Ordinal).ToList();
        var withoutRecords = manifest
            .Where(f => !File.Exists(R0Baseline.RecordPath(f, "L1")) || !File.Exists(R0Baseline.RecordPath(f, "L2")))
            .ToList();

        (withoutRow.Count + orphanRows.Count + withoutRecords.Count).ShouldBe(0,
            "Bez retka u sažetku: " + string.Join(", ", withoutRow)
            + "\nRedak bez stavke manifesta: " + string.Join(", ", orphanRows)
            + "\nBez referentnog zapisa L1/L2: " + string.Join(", ", withoutRecords));
    }

    [Fact]
    public void Sazetak_OdgovaraZapisima()
    {
        if (R0Baseline.IsBlessMode)
        {
            return;
        }

        var mismatched = new List<string>();
        foreach (var (path, row) in R0Baseline.ReadBaseline())
        {
            var l1 = R0Baseline.ReadRecord(path, "L1");
            var l2 = R0Baseline.ReadRecord(path, "L2");
            if (l1 is null || l2 is null
                || !string.Equals(R0Baseline.Sha256Hex(l1), row.L1Sha, StringComparison.Ordinal)
                || !string.Equals(R0Baseline.Sha256Hex(l2), row.L2Sha, StringComparison.Ordinal))
            {
                mismatched.Add(path);
            }
        }

        mismatched.ShouldBeEmpty("Sažetak i referentni zapisi se razlikuju — baza je neusklađena");
    }

    // ---- po datoteci ----

    /// <summary>
    /// Ulaz (veličina, SHA-256), L1 (uvoz) i L2 (geometrija) identični referenci — jedan uvoz po datoteci.
    /// Pri razlici: obje strane i strukturirana razlika u <c>bin/…/r0-dijagnostika/&lt;putanja&gt;/</c>.
    /// </summary>
    [Theory]
    [MemberData(nameof(Files))]
    public void Datoteka_IdenticnaBazi(string relative)
    {
        relative.ShouldNotBe(NoManifest, "manifest.txt nedostaje — generirati iz git ls-files (plan §4.1)");
        if (R0Baseline.IsBlessMode)
        {
            return; // blagoslov radi Blagoslov_ZapisujeBazuIPada
        }

        var baseline = R0Baseline.ReadBaseline();
        baseline.TryGetValue(relative, out var expected).ShouldBeTrue("nema retka u baseline.tsv za " + relative);

        var result = R0Canonical.Compute(relative, R0Baseline.AbsolutePath(relative));

        result.Summary.Size.ShouldBe(expected!.Size, "ulaz promijenjen (veličina): " + relative);
        result.Summary.InputSha.ShouldBe(expected.InputSha, "ulaz promijenjen (SHA-256): " + relative);

        var failures = new StringBuilder();
        CompareLevel(relative, "L1", R0Baseline.ReadRecord(relative, "L1"), result.L1, failures);
        CompareLevel(relative, "L2", R0Baseline.ReadRecord(relative, "L2"), result.L2, failures);
        failures.ToString().ShouldBeEmpty();

        result.Summary.ShouldBe(expected, "sažetak se razlikuje iako su zapisi isti: " + relative);
    }

    private static void CompareLevel(string relative, string level, string? expected, string actual, StringBuilder failures)
    {
        if (expected is null)
        {
            failures.Append(level).Append(": referentni zapis nedostaje za ").Append(relative).Append('\n');
            return;
        }

        if (string.Equals(expected, actual, StringComparison.Ordinal))
        {
            return;
        }

        var diff = R0RecordDiff.Compare(expected, actual);
        var dir = Path.Combine(R0Baseline.DiagnosticsRoot, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "expected." + level + ".txt"), expected);
        File.WriteAllText(Path.Combine(dir, "actual." + level + ".txt"), actual);
        File.WriteAllText(Path.Combine(dir, "diff." + level + ".txt"), diff.Report());

        failures.Append(string.Create(CultureInfo.InvariantCulture,
            $"{level} {relative}: {diff.Total} razlika; prve: {string.Join(" | ", diff.Differences.Take(3))}; detalji: {dir}\n"));
    }

    // ---- determinizam i dokaz osjetljivosti ----

    [Fact]
    public void Kanonski_Deterministican()
    {
        var manifest = R0Baseline.ReadManifest();
        manifest.ShouldNotBeEmpty("manifest.txt nedostaje");

        var picks = new[]
        {
            manifest.FirstOrDefault(f => f.StartsWith("Simple/", StringComparison.Ordinal)),
            manifest.FirstOrDefault(f => f.StartsWith("Invalid/", StringComparison.Ordinal)),
            manifest.FirstOrDefault(f => f.StartsWith("LargeFiles/", StringComparison.Ordinal)),
        }.OfType<string>().ToList();
        picks.ShouldNotBeEmpty();

        foreach (var file in picks)
        {
            var path = R0Baseline.AbsolutePath(file);
            var first = R0Canonical.Compute(file, path);
            var second = R0Canonical.Compute(file, path);
            first.L1.ShouldBe(second.L1, "L1 nije deterministički: " + file);
            first.L2.ShouldBe(second.L2, "L2 nije deterministički: " + file);
        }
    }

    /// <summary>
    /// Kontrolni dokaz (plan §6.6): izmijenjena KOPIJA DXF-a (prva LINE u ENTITIES, X početne točke +1) daje točno jednu
    /// razliku u L1 — segment te linije, polje x1, Δ = mjerilo jedinica. Stvarni ulazi se ne diraju.
    /// </summary>
    [Fact]
    public void IzmijenjenaKopija_PadaNaTocnomSegmentuIPolju()
    {
        var manifest = R0Baseline.ReadManifest();
        manifest.ShouldNotBeEmpty("manifest.txt nedostaje");

        var source = manifest
            .Where(f => f.StartsWith("Simple/", StringComparison.Ordinal))
            .Select(f => (File: f, Text: File.ReadAllText(R0Baseline.AbsolutePath(f))))
            .Select(x => (x.File, x.Text, Edited: ShiftFirstLineStartX(x.Text)))
            .FirstOrDefault(x => x.Edited is not null);
        source.File.ShouldNotBeNull("nijedna Simple/ datoteka nema LINE u ENTITIES");

        var dir = Directory.CreateTempSubdirectory("inostvor_r0_").FullName;
        try
        {
            var original = Path.Combine(dir, "original.dxf");
            var edited = Path.Combine(dir, "izmijenjeno.dxf");
            File.WriteAllText(original, source.Text);
            File.WriteAllText(edited, source.Edited!);

            var a = R0Canonical.Compute("kopija.dxf", original);
            var b = R0Canonical.Compute("kopija.dxf", edited);
            a.Summary.Status.ShouldBe("OK");

            var diff = R0RecordDiff.Compare(a.L1, b.L1);
            var only = diff.Differences.ShouldHaveSingleItem(diff.Report());
            only.Key.ShouldStartWith("seg ");
            only.Field.ShouldBe("x1");
            // +1 u jedinicama crteža → Δ u mm = mjerilo jedinica (redak „units" iz L1); tolerancija samo za zaokruživanje +1.
            var scale = double.Parse(
                a.L1.Split('\n').First(l => l.StartsWith("units\t", StringComparison.Ordinal)).Split('\t')[2],
                NumberStyles.Float, CultureInfo.InvariantCulture);
            only.Delta.ShouldNotBeNull();
            only.Delta.GetValueOrDefault().ShouldBe(scale, 1e-9);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>Pomiče X početne točke (kôd 10) prve LINE u sekciji ENTITIES za +1; null ako je nema.</summary>
    private static string? ShiftFirstLineStartX(string text)
    {
        var newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = text.Split(newline);
        var entities = Array.FindIndex(lines, l => string.Equals(l.Trim(), "ENTITIES", StringComparison.Ordinal));
        if (entities < 0)
        {
            return null;
        }

        for (var i = entities; i + 1 < lines.Length; i++)
        {
            if (string.Equals(lines[i].Trim(), "ENDSEC", StringComparison.Ordinal))
            {
                return null;
            }

            if (!string.Equals(lines[i].Trim(), "0", StringComparison.Ordinal)
                || !string.Equals(lines[i + 1].Trim(), "LINE", StringComparison.Ordinal))
            {
                continue;
            }

            for (var k = i + 2; k + 1 < lines.Length; k += 2)
            {
                var code = lines[k].Trim();
                if (string.Equals(code, "0", StringComparison.Ordinal))
                {
                    return null; // LINE bez kôda 10
                }

                if (string.Equals(code, "10", StringComparison.Ordinal))
                {
                    var x = double.Parse(lines[k + 1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture);
                    lines[k + 1] = (x + 1.0).ToString("R", CultureInfo.InvariantCulture);
                    return string.Join(newline, lines);
                }
            }

            return null;
        }

        return null;
    }

    // ---- blagoslov ----

    /// <summary>
    /// Jednokratni blagoslov (tools/bless-r0.ps1, <c>INOSTVOR_R0_BLESS=1</c>). Zapisuje sažetak i SAMO promijenjene zapise,
    /// pa namjerno PADA s pregledom (statusi, svi FAIL/EXCEPTION, veličina) — ne može se slučajno pozeleniti.
    /// Bez varijable ne radi ništa.
    /// </summary>
    [Fact]
    public void Blagoslov_ZapisujeBazuIPada()
    {
        if (!R0Baseline.IsBlessMode)
        {
            return;
        }

        var manifest = R0Baseline.ReadManifest();
        manifest.ShouldNotBeEmpty("manifest.txt nedostaje — generirati iz git ls-files prije blagoslova");

        var rows = new List<R0Summary>();
        var changed = 0;
        foreach (var file in manifest)
        {
            var result = R0Canonical.Compute(file, R0Baseline.AbsolutePath(file));
            rows.Add(result.Summary);
            changed += R0Baseline.WriteRecordIfChanged(file, "L1", result.L1) ? 1 : 0;
            changed += R0Baseline.WriteRecordIfChanged(file, "L2", result.L2) ? 1 : 0;
        }

        var identity = new NetDxfImportIdentityProvider().GetIdentity(ProjectDxfSource.Create("r0.dxf", "r0.dxf"));
        R0Baseline.WriteBaseline(rows,
        [
            "R0 zlatna baza v1 — docs/design/R0-ZLATNA-BAZA-PLAN.md",
            "commit\t" + (Environment.GetEnvironmentVariable(R0Baseline.CommitVariable) ?? "nepoznat"),
            "runtime\t" + RuntimeInformation.FrameworkDescription,
            "netDxf\t" + identity.PackageVersion,
            "ConversionRulesVersion\t" + NetDxfImporter.ConversionRulesVersion.ToString(CultureInfo.InvariantCulture),
            "PipelineVersion\t" + CacheKey.PipelineVersion.ToString(CultureInfo.InvariantCulture) + " (samo kontekst)",
            "iskljuceno\t" + string.Join(" ; ", R0Baseline.ExcludedPrefixes) + " (razlozi: plan §4.1)",
        ]);

        var report = new StringBuilder();
        report.Append("BAZA ZAPISANA — pregledaj prije prihvaćanja (namjerni pad).\n");
        report.Append(string.Create(CultureInfo.InvariantCulture, $"Datoteka: {rows.Count}; promijenjenih zapisa: {changed}\n"));
        foreach (var group in rows.GroupBy(r => r.Status, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            report.Append(string.Create(CultureInfo.InvariantCulture, $"  {group.Key}: {group.Count()}\n"));
        }

        report.Append(string.Create(CultureInfo.InvariantCulture,
            $"Ukupno entiteta: {rows.Sum(r => r.Entities)}; segmenata: {rows.Sum(r => r.Segments)}; vanjskih/rupa/otvorenih: {rows.Sum(r => r.Outer)}/{rows.Sum(r => r.Hole)}/{rows.Sum(r => r.Open)}\n"));
        var bytes = R0Baseline.RecordsTotalBytes();
        report.Append(string.Create(CultureInfo.InvariantCulture, $"Veličina zapisa (gz): {bytes / 1024.0 / 1024.0:0.00} MB{(bytes > 15L * 1024 * 1024 ? "  >>> PREKORAČENO 15 MB — STOP, ne commitati" : "")}\n"));
        report.Append("FAIL / EXCEPTION:\n");
        foreach (var row in rows.Where(r => !string.Equals(r.Status, "OK", StringComparison.Ordinal)))
        {
            var error = R0Baseline.ReadRecord(row.Path, "L1")?.Split('\n')
                .FirstOrDefault(l => l.StartsWith("error\t", StringComparison.Ordinal)) ?? "(bez poruke)";
            report.Append("  ").Append(row.Path).Append(" — ").Append(row.Status).Append(" — ").Append(error).Append('\n');
        }

        var summaryPath = Path.Combine(R0Baseline.DiagnosticsRoot, "blagoslov-sazetak.txt");
        Directory.CreateDirectory(R0Baseline.DiagnosticsRoot);
        File.WriteAllText(summaryPath, report.ToString());
        report.Append("Sažetak spremljen: ").Append(summaryPath).Append('\n');

        Assert.Fail(report.ToString());
    }
}
