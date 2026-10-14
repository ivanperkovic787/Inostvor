using System.Globalization;
using System.Text;
using Inostvor.Integration.Tests.R0;
using netDxf;
using netDxf.Entities;
using Shouldly;
using Xunit;
using Xunit.Abstractions;

namespace Inostvor.Integration.Tests.R3;

/// <summary>
/// R3-A (docs/design/R3-DWG-PLAN.md, R3-D3): SAMO mjerenje. Kako netDxf određuje <c>IsClosed</c> (o čemu ovisi pravilo
/// R2-D6), mjereno na svih 3078 stvarno uvezenih SPLINE-ova iz R0: netDxf <c>IsClosed</c> prema DXF zastavici 70
/// (bit 1 = zatvoren, bit 2 = periodičan) i prema udaljenosti prve i zadnje kontrolne točke. Cilj: može li se ista
/// odluka donijeti format-neutralno (ACadSharp nema <c>IsClosed</c>). Ništa se ne mijenja; kategorija „Mjerenje".
/// </summary>
public sealed class R3SplineClosureMeasurementTests
{
    private readonly ITestOutputHelper _output;

    public R3SplineClosureMeasurementTests(ITestOutputHelper output) => _output = output;

    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void R3A_ZatvorenostSplinea_NetDxfProtivZastaviceIGeometrije()
    {
        var rows = new List<(string File, string Handle, bool NetClosed, int Flags, double Gap)>();
        foreach (var relative in R0Baseline.ReadManifest())
        {
            var path = R0Baseline.AbsolutePath(relative);
            var import = IntegrationChain.ImportFile(path);
            var handles = import.Entities
                .Where(e => e.SourceType.EndsWith("SPLINE", StringComparison.Ordinal) && e.Handle is not null)
                .Select(e => e.Handle!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (handles.Count == 0)
            {
                continue;
            }

            var flags = RawFlags(path);
            var doc = DxfDocument.Load(path);
            var splines = doc.Entities.All.OfType<Spline>()
                .Concat(doc.Blocks.SelectMany(b => b.Entities.OfType<Spline>()))
                .Where(s => handles.Contains(s.Handle))
                .GroupBy(s => s.Handle, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First());
            foreach (var s in splines)
            {
                var cps = (s.ControlPoints ?? []).ToArray();
                var gap = cps.Length < 2 ? double.NaN : Distance(cps[0], cps[^1]);
                rows.Add((relative, s.Handle, s.IsClosed, flags.GetValueOrDefault(s.Handle, -1), gap));
            }
        }

        var report = new StringBuilder();
        report.Append(Inv($"R3-A — zatvorenost splinea: izmjereno {rows.Count} (očekivano 3078)\n\n"));
        report.Append("netDxf IsClosed | DXF 70 bit1 | DXF 70 bit2 | broj | najmanji |P0−Pn| | najveći |P0−Pn|\n");
        foreach (var g in rows.GroupBy(r => (r.NetClosed, Closed: r.Flags >= 0 && (r.Flags & 1) != 0, Periodic: r.Flags >= 0 && (r.Flags & 2) != 0))
                     .OrderBy(g => g.Key.NetClosed).ThenBy(g => g.Key.Closed).ThenBy(g => g.Key.Periodic))
        {
            report.Append(Inv($"{g.Key.NetClosed} | {g.Key.Closed} | {g.Key.Periodic} | {g.Count()} | {g.Min(r => r.Gap):0.###E+0} | {g.Max(r => r.Gap):0.###E+0}\n"));
        }

        var closedGaps = rows.Where(r => r.NetClosed).Select(r => r.Gap).ToList();
        var openGaps = rows.Where(r => !r.NetClosed).Select(r => r.Gap).ToList();
        report.Append(Inv($"\nNajveći |P0−Pn| među IsClosed=true: {(closedGaps.Count > 0 ? closedGaps.Max() : double.NaN):0.###E+0}\n"));
        report.Append(Inv($"Najmanji |P0−Pn| među IsClosed=false: {(openGaps.Count > 0 ? openGaps.Min() : double.NaN):0.###E+0}\n"));
        report.Append("Splineovi s IsClosed=true ili zastavicom zatvoren/periodičan:\n");
        foreach (var r in rows.Where(r => r.NetClosed || (r.Flags >= 0 && (r.Flags & 3) != 0)).Take(50))
        {
            report.Append(Inv($"  {r.File} {r.Handle}: IsClosed={r.NetClosed}, 70={r.Flags}, |P0−Pn|={r.Gap:0.###E+0}\n"));
        }

        var reportPath = Path.Combine(AppContext.BaseDirectory, "r3a-zatvorenost-splinea.txt");
        File.WriteAllText(reportPath, report.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        _output.WriteLine(report.ToString());
        rows.Count.ShouldBe(3078);
    }

    /// <summary>Kod 70 svakog SPLINE-a po handleu (sirovi DXF tekst; netDxf zastavice ne izlaže).</summary>
    private static Dictionary<string, int> RawFlags(string path)
    {
        var lines = File.ReadAllLines(path, Encoding.Latin1);
        var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i + 1 < lines.Length; i += 2)
        {
            if (lines[i].Trim() != "0" || lines[i + 1].Trim() != "SPLINE")
            {
                continue;
            }

            string? handle = null;
            int? flags = null;
            for (var j = i + 2; j + 1 < lines.Length && lines[j].Trim() != "0"; j += 2)
            {
                var code = lines[j].Trim();
                if (code == "5" && handle is null)
                {
                    handle = lines[j + 1].Trim();
                }
                else if (code == "70" && flags is null && int.TryParse(lines[j + 1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var f))
                {
                    flags = f;
                }
            }

            if (handle is not null)
            {
                result.TryAdd(handle, flags ?? 0);
            }
        }

        return result;
    }

    private static double Distance(Vector3 a, Vector3 b)
        => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)) + ((a.Z - b.Z) * (a.Z - b.Z)));

    private static string Inv(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);
}
