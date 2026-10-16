using System.Globalization;
using Inostvor.Import.NetDxf;
using Inostvor.Integration.Tests.R0;
using netDxf;
using Shouldly;
using Xunit;
using Xunit.Abstractions;

namespace Inostvor.Integration.Tests.R3;

/// <summary>
/// R3 P-C (docs/design/R3-DWG-PLAN.md §12.16a A): na svim R0 crtežima i stvarnim uzorcima S1, S2, S3, S1_Coincident
/// svaki netDxf SPLINE povezuje se s TOČNO JEDNIM sirovim zapisom (P1) i to kao neperiodičan (P2) ili periodičan s istim
/// stupnjem i slojem (P3); P4–P7 = 0. R0: sve neperiodično (broj se ispisuje).
/// </summary>
public sealed class R3PeriodicAssociationTests
{
    private static readonly string[] Samples = ["S1_Closed", "S1_Coincident_open", "S2_rational", "S3_periodic_deg2"];
    private readonly ITestOutputHelper _output;

    public R3PeriodicAssociationTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void R3PC_Povezivanje_R0IUzorci_JednoznacnoBezOdbijanja()
    {
        var files = R0Baseline.ReadManifest().Select(R0Baseline.AbsolutePath)
            .Concat(Samples.Select(s => Path.Combine(R0Baseline.TestDataRoot, "ByVendor", "dwg dopuna", s + ".dxf")))
            .ToList();
        int r0Splines = 0, nonPeriodic = 0, periodic = 0;
        var problems = new List<string>();

        foreach (var path in files)
        {
            if (!IntegrationChain.ImportFile(path).Success)
            {
                continue; // nečitljive datoteke (Invalid/) nemaju što povezati
            }

            var doc = DxfDocument.Load(path);
            var splines = PeriodicSplineResolver.CollectSplines(doc);
            if (splines.Count == 0)
            {
                continue;
            }

            var index = DxfPeriodicSplineReader.Read(path);
            index.IsAvailable.ShouldBeTrue(path);
            var isR0 = !path.Contains("dwg dopuna", StringComparison.Ordinal);
            foreach (var s in splines)
            {
                if (isR0)
                {
                    r0Splines++;
                }

                if (s.Handle is null || !index.ByHandle.TryGetValue(s.Handle, out var matches) || matches.Count != 1)
                {
                    problems.Add(path + " " + s.Handle + ": nema jednoznačnog para (P1)");
                    continue;
                }

                var raw = matches[0];
                if (!raw.Periodic)
                {
                    nonPeriodic++;
                    continue;
                }

                periodic++;
                if (isR0 || raw.Degree != s.Degree || !string.Equals(raw.Layer ?? "0", s.Layer?.Name ?? "0", StringComparison.OrdinalIgnoreCase) || raw.Problem is not null)
                {
                    problems.Add(path + " " + s.Handle + ": periodičan izvan P3 (R0 ili stupanj/sloj/problem)");
                }
            }

            var unpaired = index.Records.Count(r => r.Periodic && (r.Handle is null || !splines.Any(s => string.Equals(s.Handle, r.Handle, StringComparison.OrdinalIgnoreCase))));
            if (unpaired > 0)
            {
                problems.Add(path + ": nepovezanih periodičnih zapisa " + unpaired);
            }
        }

        _output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"R0 splineova (netDxf, crtež + blokovi) {r0Splines}; neperiodičnih povezanih {nonPeriodic}; periodičnih povezanih {periodic}; problema {problems.Count}"));
        foreach (var p in problems.Take(20))
        {
            _output.WriteLine(p);
        }

        problems.ShouldBeEmpty();
        r0Splines.ShouldBeGreaterThan(0);
        periodic.ShouldBe(3); // S1, S2, S3
    }
}
