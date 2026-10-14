using System.Diagnostics;
using System.Globalization;
using System.Text;
using Inostvor.Import.NetDxf;
using Inostvor.Kernel.Primitives;
using Inostvor.Kernel.Transforms;
using netDxf;
using netDxf.Entities;
using Shouldly;
using Xunit;
using Xunit.Abstractions;

namespace Inostvor.Import.Common.Tests;

/// <summary>
/// R2 korak C (docs/design/R2-TESELACIJA-PLAN.md §8c, obvezujući pragovi R2-D4): PRODUKCIJSKI uzorkovač splinea
/// (<see cref="NurbsCurve"/> nad podacima koje adapter preda, s oznakom zatvorenosti i pravilom R2-D6) protiv netDxf
/// <c>PolygonalVertexes(n)</c> na ISTOM skupu kao korak A — svi SPLINE-ovi koji se stvarno uvoze iz R0 (po handleu),
/// točno 3078. Obje strane prolaze kroz PRODUKCIJSKU adaptivnu petlju i produkcijsko brojanje segmenata.
/// Pragovi su fiksni; pad = STOP i nalaz vlasniku, nikad ublažavanje.
/// </summary>
public sealed class R2DifferentialTests
{
    private const int ExpectedSplines = 3078;
    private const double PointTolerance = 1e-9;
    private const string ManifestPrefix = "tests/TestData/";

    private static readonly int[] Precisions = [32, 64, 128, 256];
    private static readonly string[] ExcludedPrefixes = ["ByVendor/dwg dopuna/", "ByVendor/examples dwg dxf/"];

    private readonly ITestOutputHelper _output;

    public R2DifferentialTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void R2C_Diferencijalni_3078SplineovaProtivNetDxf()
    {
        var watch = Stopwatch.StartNew();
        var root = AcisRegionReaderTestsRoot();
        var failures = new List<string>();
        var finalN = new SortedDictionary<int, int>();
        var maxDeviation = 0.0;
        var measured = 0;

        foreach (var relative in R0Files(root))
        {
            var path = Path.Combine(root, "tests", "TestData", relative.Replace('/', Path.DirectorySeparatorChar));
            var import = new NetDxfImporter().Import(path);
            var handles = import.Entities
                .Where(e => e.SourceType.EndsWith("SPLINE", StringComparison.Ordinal) && e.Handle is not null)
                .Select(e => e.Handle!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (handles.Count == 0)
            {
                continue;
            }

            var doc = DxfDocument.Load(path);
            var netSplines = NetDxfSplines(doc);
            var cadSplines = CadSplines(NetDxfCadReader.Read(doc));

            foreach (var handle in handles)
            {
                if (!netSplines.TryGetValue(handle, out var net) || !cadSplines.TryGetValue(handle, out var cad))
                {
                    failures.Add(relative + " " + handle + ": uvezeni SPLINE nije pronađen u dokumentu ili modelu adaptera");
                    continue;
                }

                measured++;
                // R3-B: adapter predaje izričitu zatvorenost — nikad Unknown, porijeklo ParserRule, ista vrijednost kao netDxf IsClosed.
                // R3 P-B: i uvijek oblik Standard (DXF nikad ne predaje PeriodicOnePeriod).
                if (cad.Form != CadSplineForm.Standard || cad.Closure == CadClosure.Unknown || cad.ClosureSource != CadClosureSource.ParserRule
                    || (cad.Closure == CadClosure.Closed) != net.IsClosed)
                {
                    failures.Add(Inv($"{relative} {handle}: zatvorenost {cad.Closure}/{cad.ClosureSource} ≠ netDxf IsClosed={net.IsClosed}"));
                    continue;
                }

                var isClosed = cad.Closure == CadClosure.Closed;
                if (!CadConversion.TryCreateCurve(cad, out var curve))
                {
                    failures.Add(relative + " " + handle + ": zajednički evaluator odbija podatke koje netDxf uvozi");
                    continue;
                }

                foreach (var n in Precisions)
                {
                    var ours = curve!.Sample(n, isClosed);
                    var theirs = NetPoints(net, n);
                    if (ours.Count != theirs.Count)
                    {
                        failures.Add(Inv($"{relative} {handle}: n={n} broj točaka {ours.Count} ≠ netDxf {theirs.Count}"));
                        continue;
                    }

                    var deviation = ours.Zip(theirs, (a, b) => a.DistanceTo(b)).Max();
                    maxDeviation = Math.Max(maxDeviation, deviation);
                    if (deviation > PointTolerance)
                    {
                        failures.Add(Inv($"{relative} {handle}: n={n} odstupanje {deviation:0.###E+0} mm > {PointTolerance}"));
                    }
                }

                var ourAdaptive = CadConversion.SampleAdaptive(n => curve!.Sample(n, isClosed));
                var theirAdaptive = CadConversion.SampleAdaptive(n => NetPoints(net, n));
                finalN[theirAdaptive.Count] = finalN.GetValueOrDefault(theirAdaptive.Count) + 1;
                if (ourAdaptive.Count != theirAdaptive.Count)
                {
                    failures.Add(Inv($"{relative} {handle}: završni n {ourAdaptive.Count} ≠ netDxf {theirAdaptive.Count}"));
                }

                var ourSegments = CadConversion.BuildSampledSegments(ourAdaptive, isClosed, Matrix3x2d.Identity).Count;
                var theirSegments = CadConversion.BuildSampledSegments(theirAdaptive, isClosed, Matrix3x2d.Identity).Count;
                if (ourSegments != theirSegments)
                {
                    failures.Add(Inv($"{relative} {handle}: segmenata {ourSegments} ≠ netDxf {theirSegments}"));
                }
            }
        }

        watch.Stop();
        var report = new StringBuilder()
            .Append(Inv($"R2 korak C — diferencijalni test: izmjereno {measured} (očekivano {ExpectedSplines}); najveće odstupanje točke {maxDeviation:0.###E+0} mm (prag {PointTolerance})\n"))
            .Append(Inv($"Završni n (netDxf): {string.Join(", ", finalN.Select(k => Inv($"{k.Key}×{k.Value}")))}\n"))
            .Append(Inv($"Padova: {failures.Count}; vrijeme {watch.Elapsed.TotalSeconds:0.0} s\n"));
        foreach (var f in failures.Take(50))
        {
            report.Append("  ").Append(f).Append('\n');
        }

        var reportPath = Path.Combine(AppContext.BaseDirectory, "r2-korak-c-diferencijal.txt");
        File.WriteAllText(reportPath, report.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        _output.WriteLine(report.ToString());

        failures.ShouldBeEmpty(report.ToString());
        measured.ShouldBe(ExpectedSplines, "skup se promijenio — nema tihog isključivanja");
    }

    // ---- skup i podaci ----

    private static string AcisRegionReaderTestsRoot() => Acis.AcisRegionReaderTests.RepoRoot();

    /// <summary>Skup R0: manifest (git ls-files), samo DXF, bez isključenih mapa — isto kao R0 test.</summary>
    private static List<string> R0Files(string root)
        => File.ReadAllLines(Path.Combine(root, "tests", "Inostvor.Integration.Tests", "Golden", "R0", "manifest.txt"))
            .Select(l => l.Trim().Trim('"').Replace('\\', '/'))
            .Where(l => l.Length > 0)
            .Select(l => l.StartsWith(ManifestPrefix, StringComparison.Ordinal) ? l[ManifestPrefix.Length..] : l)
            .Where(l => l.EndsWith(".dxf", StringComparison.OrdinalIgnoreCase))
            .Where(l => !ExcludedPrefixes.Any(p => l.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

    private static Dictionary<string, Spline> NetDxfSplines(DxfDocument doc)
    {
        var result = new Dictionary<string, Spline>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in doc.Entities.All.OfType<Spline>())
        {
            result.TryAdd(s.Handle, s);
        }

        foreach (var block in doc.Blocks)
        {
            foreach (var s in block.Entities.OfType<Spline>())
            {
                result.TryAdd(s.Handle, s);
            }
        }

        return result;
    }

    /// <summary>CadSpline-ovi koje adapter STVARNO predaje pretvorbi (model + razvijeni blokovi, bez ciklusa).</summary>
    private static Dictionary<string, CadSpline> CadSplines(CadDocument document)
    {
        var result = new Dictionary<string, CadSpline>(StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.Ordinal);

        void Walk(IEnumerable<CadEntity> entities)
        {
            foreach (var entity in entities)
            {
                switch (entity)
                {
                    case CadSpline spline when spline.Handle is not null:
                        result.TryAdd(spline.Handle, spline);
                        break;
                    case CadInsert insert:
                        var block = insert.Block.Value;
                        if (visited.Add(block.Name))
                        {
                            Walk(block.Entities);
                        }

                        break;
                }
            }
        }

        Walk(document.Entities);
        return result;
    }

    private static List<Point2> NetPoints(Spline spline, int n)
        => spline.PolygonalVertexes(n).Select(v => new Point2(v.X, v.Y)).ToList();

    private static string Inv(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);
}
