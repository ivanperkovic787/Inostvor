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
