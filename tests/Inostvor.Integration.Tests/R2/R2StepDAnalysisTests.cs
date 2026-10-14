using System.Globalization;
using System.IO.Compression;
using System.Text;
using Inostvor.Integration.Tests.R0;
using Shouldly;
using Xunit;
using Xunit.Abstractions;

namespace Inostvor.Integration.Tests.R2;

/// <summary>
/// R2 korak D (vlasnik, uvjeti 1 i 2): PRIJE blagoslova — potpuna analiza R0 razlike u šest odobrenih datoteka i
/// procjena veličine baze istim kompresorom kao blagoslov. Ne zapisuje ništa u bazu. Kategorija „Mjerenje".
/// <list type="bullet">
/// <item>Dopuštene su SAMO promjene koordinata linijskih segmenata (<c>seg</c>/<c>cseg</c> x1, y1, x2, y2) i iz njih
/// izvedenih brojeva (<c>finding</c>/<c>join</c> x, y, procjep; brojevi u poruci nalaza), svaka |Δ| ≤ 1e-9 mm.</item>
/// <item>Sve ostalo (višak/manjak zapisa, poredak, tip segmenta, entitet, upozorenje, kontura/klasa, kod nalaza,
/// nebrojčani dio poruke, redak sažetka osim SHA) = STOP.</item>
/// </list>
/// </summary>
public sealed class R2StepDAnalysisTests
{
    private static readonly string[] Approved =
    [
        "ByVendor/grunf_boljenesto_700x850.dxf",
        "ByVendor/grunf_hajduk_800x1000.dxf",
        "ByVendor/hajduk_210x210_plasma.dxf",
        "ByVendor/sub_93x51.dxf",
        "Decorative/spline_closed.dxf",
        "Decorative/spline_wave.dxf",
    ];

    private const double MaxDelta = 1e-9;
    private const long SizeLimit = 15L * 1024 * 1024;

    private static readonly HashSet<string> NumericAllowed = new(StringComparer.Ordinal)
    {
        "seg.x1", "seg.y1", "seg.x2", "seg.y2",
        "cseg.x1", "cseg.y1", "cseg.x2", "cseg.y2",
        "finding.x", "finding.y",
        "join.x", "join.y", "join.procjep",
    };

    private readonly ITestOutputHelper _output;

    public R2StepDAnalysisTests(ITestOutputHelper output) => _output = output;

    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void R2D_AnalizaRazlikeIVelicina_PrijeBlagoslova()
    {
        var report = new StringBuilder();
        var violations = new List<string>();
        var baseline = R0Baseline.ReadBaseline();
        var newRecords = new Dictionary<string, (string L1, string L2)>(StringComparer.Ordinal);
        var worst = 0.0;

        report.Append("R2 korak D — analiza R0 razlike (6 odobrenih datoteka) i veličina baze\n\n");
        foreach (var relative in Approved)
        {
            var result = R0Canonical.Compute(relative, R0Baseline.AbsolutePath(relative));
            newRecords[relative] = (result.L1, result.L2);

            // Sažetak: sve osim SHA mora biti isto (entiteti, segmenti, upozorenja, vanjske/rupe/otvorene, status, ulaz).
            var before = baseline[relative];
            var after = result.Summary;
            var same = before.Size == after.Size && before.InputSha == after.InputSha && before.Status == after.Status
                && before.Entities == after.Entities && before.Segments == after.Segments && before.Warnings == after.Warnings
                && before.Outer == after.Outer && before.Hole == after.Hole && before.Open == after.Open;
            if (!same)
            {
                violations.Add(Inv($"{relative}: sažetak se razlikuje: {before} → {after}"));
            }

            report.Append(Inv($"== {relative}\n  sažetak: entiteti {after.Entities}, segmenti {after.Segments}, upozorenja {after.Warnings}, vanjske/rupe/otvorene {after.Outer}/{after.Hole}/{after.Open} — {(same ? "ISTO" : "RAZLIKUJE SE")}\n"));
            foreach (var (level, actual) in new[] { ("L1", result.L1), ("L2", result.L2) })
            {
                var stored = R0Baseline.ReadRecord(relative, level) ?? "";
                var diff = R0RecordDiff.Compare(stored, actual);
                var levelWorst = 0.0;
                foreach (var d in diff.Differences)
                {
                    if (NumericAllowed.Contains(d.Kind) && d.Delta is { } delta)
                    {
                        levelWorst = Math.Max(levelWorst, Math.Abs(delta));
                        if (Math.Abs(delta) > MaxDelta)
                        {
                            violations.Add(Inv($"{relative} {level} {d}: |Δ| > {MaxDelta}"));
                        }

                        continue;
                    }

                    if (d.Kind == "finding.poruka" && OnlyNumbersDiffer(d.Expected, d.Actual, out var messageDelta))
                    {
                        levelWorst = Math.Max(levelWorst, messageDelta);
                        if (messageDelta > MaxDelta)
                        {
                            violations.Add(Inv($"{relative} {level} {d}: broj u poruci |Δ| > {MaxDelta}"));
                        }

                        continue;
                    }

                    violations.Add(Inv($"{relative} {level} NEDOPUŠTENO {d.Kind}: {d}"));
                }

                worst = Math.Max(worst, levelWorst);
                report.Append(Inv($"  {level}: razlika {diff.Total}; vrste: {string.Join(", ", diff.CountByKind.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Key + "×" + k.Value.ToString(CultureInfo.InvariantCulture)))}; najveće |Δ| {levelWorst:0.###E+0} mm\n"));
            }
        }

        // Veličina: nova gz veličina za 6 datoteka + postojeći zapisi ostalih, ISTI kompresor kao WriteRecordIfChanged.
        long total = 0;
        long current = 0;
        foreach (var relative in R0Baseline.ReadManifest())
        {
            foreach (var level in new[] { "L1", "L2" })
            {
                var existing = new FileInfo(R0Baseline.RecordPath(relative, level)).Length;
                current += existing;
                total += newRecords.TryGetValue(relative, out var rec) ? GzipSize(level == "L1" ? rec.L1 : rec.L2) : existing;
            }
        }

        report.Append(Inv($"\nVeličina zapisa (gz): sada {current / 1024.0 / 1024.0:0.000} MB → nakon blagoslova {total / 1024.0 / 1024.0:0.000} MB (granica 15 MB)\n"));
        report.Append(Inv($"Najveće |Δ| ukupno: {worst:0.###E+0} mm; nedopuštenih razlika: {violations.Count}\n"));
        foreach (var v in violations.Take(50))
        {
            report.Append("  ").Append(v).Append('\n');
        }

        var path = Path.Combine(AppContext.BaseDirectory, "r2-korak-d-analiza.txt");
        File.WriteAllText(path, report.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        _output.WriteLine(report.ToString());

        violations.ShouldBeEmpty("STOP — razlika nije samo pomak koordinata ≤ 1e-9 mm");
        total.ShouldBeLessThanOrEqualTo(SizeLimit, "STOP — baza bi prešla 15 MB; odluka vlasnika (R2-D5)");
    }

    private static long GzipSize(string content)
    {
        using var buffer = new MemoryStream();
        using (var gzip = new GZipStream(buffer, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            var bytes = Encoding.UTF8.GetBytes(content);
            gzip.Write(bytes, 0, bytes.Length);
        }

        return buffer.Length;
    }

    /// <summary>Poruke se smiju razlikovati SAMO u brojevima; vraća najveći |Δ| tih brojeva.</summary>
    private static bool OnlyNumbersDiffer(string? expected, string? actual, out double maxDelta)
    {
        maxDelta = 0;
        if (expected is null || actual is null)
        {
            return false;
        }

        var a = Tokens(expected);
        var b = Tokens(actual);
        if (a.Count != b.Count)
        {
            return false;
        }

        for (var i = 0; i < a.Count; i++)
        {
            if (string.Equals(a[i], b[i], StringComparison.Ordinal))
            {
                continue;
            }

            if (!double.TryParse(a[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                || !double.TryParse(b[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
            {
                return false;
            }

            maxDelta = Math.Max(maxDelta, Math.Abs(y - x));
        }

        return true;
    }

    private static List<string> Tokens(string text)
        => text.Split(TokenSeparators, StringSplitOptions.RemoveEmptyEntries).ToList();

    private static readonly char[] TokenSeparators = [' ', '(', ')', ',', ';', '='];

    private static string Inv(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);
}
