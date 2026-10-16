using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Inostvor.Integration.Tests.R0;
using Shouldly;
using Xunit;
using Xunit.Abstractions;

namespace Inostvor.Integration.Tests.R3;

/// <summary>
/// R3 P-C0 (docs/design/R3-DWG-PLAN.md §12.16a B): SAMO mjerenje — osnovica vremena uvoza svih R0 crteža PRIJE P-C,
/// da se dodatni prolaz čitača periodičnih SPLINE-ova izmjeri, a ne procijeni. 1 zagrijavanje + 5 ponavljanja; medijan i
/// najgori ukupni zid; broj datoteka koje sadrže SPLINE (netDxf, crtež + blokovi) = datoteke koje bi aktivirale čitač.
/// Ništa se ne mijenja; kategorija „Mjerenje" (nije u gateu).
/// </summary>
public sealed class R3PcR0TimingTests
{
    private const int Repetitions = 5;
    private readonly ITestOutputHelper _output;

    public R3PcR0TimingTests(ITestOutputHelper output) => _output = output;

    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void R3PC0_VrijemeUvozaR0_Osnovica()
    {
        var files = R0Baseline.ReadManifest().Select(R0Baseline.AbsolutePath).ToList();
        files.Count.ShouldBe(153);

        // Datoteke sa SPLINE zapisom (par kodova 0 / SPLINE u tekstu, izvan mjerenja vremena) — kandidati za čitač.
        var withSpline = files.Count(HasSplineRecord);

        _ = ImportAll(files); // zagrijavanje
        var runs = new List<double>();
        for (var i = 0; i < Repetitions; i++)
        {
            runs.Add(ImportAll(files));
        }

        var sorted = runs.Order().ToList();
        var median = sorted[sorted.Count / 2];
        var worst = sorted[^1];

        var report = new StringBuilder();
        report.Append("R3 P-C0 — osnovica vremena uvoza R0 (prije P-C)\n");
        report.Append(Inv($"datoteka: {files.Count}; sa SPLINE zapisom u tekstu (kandidati za čitač): {withSpline}\n"));
        report.Append(Inv($"ponavljanja: {Repetitions} (+1 zagrijavanje); po ponavljanju [ms]: {string.Join(" ", runs.Select(r => r.ToString("0.0", CultureInfo.InvariantCulture)))}\n"));
        report.Append(Inv($"medijan: {median:0.0} ms; najgore: {worst:0.0} ms; najbolje: {sorted[0]:0.0} ms\n"));
        report.Append(Inv($"stroj: {Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER") ?? "nepoznat"}; jezgri: {Environment.ProcessorCount}; arhitektura: {RuntimeInformation.ProcessArchitecture}\n"));
        report.Append(Inv($"OS: {RuntimeInformation.OSDescription}; runtime: {RuntimeInformation.FrameworkDescription}; konfiguracija: {Configuration}\n"));

        var path = Path.Combine(AppContext.BaseDirectory, "r3-pc0-r0-vrijeme.txt");
        File.WriteAllText(path, report.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        _output.WriteLine(report.ToString());
    }

    /// <summary>
    /// R3 P-C (§12.17, odluka vlasnika): PRIMARNO — izravno vrijeme <c>DxfPeriodicSplineReader.Read</c> nad SVIH 153 R0
    /// crteža (čitanje datoteke, dekodiranje, indeks; i datoteke bez SPLINE-a — gornja granica troška), 1 zagrijavanje + 5
    /// ponavljanja, medijan ≤ 117,6 ms (5 % osnovice 2351,1 ms iz P-C0). INFORMATIVNO — ukupni uvoz R0, 15 ponavljanja.
    /// </summary>
    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void R3PC_VrijemeCitacaIUvozaR0_NakonPC()
    {
        const double BaselineMedianMs = 2351.1;
        const double ReaderLimitMs = 117.6;
        var files = R0Baseline.ReadManifest().Select(R0Baseline.AbsolutePath).ToList();
        files.Count.ShouldBe(153);

        double ReadAll()
        {
            var watch = Stopwatch.StartNew();
            foreach (var f in files)
            {
                _ = Inostvor.Import.NetDxf.DxfPeriodicSplineReader.Read(f);
            }

            watch.Stop();
            return watch.Elapsed.TotalMilliseconds;
        }

        _ = ReadAll();
        var reader = Enumerable.Range(0, Repetitions).Select(_ => ReadAll()).Order().ToList();
        _ = ImportAll(files);
        var total = Enumerable.Range(0, 15).Select(_ => ImportAll(files)).Order().ToList();
        var readerMedian = reader[reader.Count / 2];
        var totalMedian = total[total.Count / 2];

        var report = new StringBuilder();
        report.Append("R3 P-C — vrijeme čitača i uvoza R0 (nakon P-C)\n");
        report.Append(Inv($"čitač (153 datoteke) po ponavljanju [ms]: {string.Join(" ", reader.Select(r => r.ToString("0.0", CultureInfo.InvariantCulture)))}\n"));
        report.Append(Inv($"čitač medijan: {readerMedian:0.0} ms = {readerMedian / BaselineMedianMs * 100:0.00} % osnovice; granica {ReaderLimitMs} ms\n"));
        report.Append(Inv($"ukupni uvoz (informativno, 15 ponavljanja) medijan: {totalMedian:0.0} ms; najbolje {total[0]:0.0}; najgore {total[^1]:0.0}; osnovica P-C0 medijan {BaselineMedianMs} ms\n"));
        report.Append(Inv($"stroj: {Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER") ?? "nepoznat"}; jezgri: {Environment.ProcessorCount}; OS: {RuntimeInformation.OSDescription}; runtime: {RuntimeInformation.FrameworkDescription}; konfiguracija: {Configuration}\n"));
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "r3-pc-citac-vrijeme.txt"), report.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        _output.WriteLine(report.ToString());

        readerMedian.ShouldBeLessThanOrEqualTo(ReaderLimitMs);
    }

    private static bool HasSplineRecord(string path)
    {
        var lines = File.ReadAllLines(path, Encoding.Latin1);
        for (var i = 0; i + 1 < lines.Length; i++)
        {
            if (lines[i].Trim() == "0" && lines[i + 1].Trim() == "SPLINE")
            {
                return true;
            }
        }

        return false;
    }

    private static double ImportAll(IReadOnlyList<string> files)
    {
        var watch = Stopwatch.StartNew();
        foreach (var f in files)
        {
            _ = IntegrationChain.ImportFile(f);
        }

        watch.Stop();
        return watch.Elapsed.TotalMilliseconds;
    }

#if DEBUG
    private const string Configuration = "Debug";
#else
    private const string Configuration = "Release";
#endif

    private static string Inv(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);
}
