using System.Diagnostics;
using System.Globalization;
using System.Text;
using Inostvor.Integration.Tests.R0;
using netDxf;
using netDxf.Entities;
using Shouldly;
using Xunit;
using Xunit.Abstractions;

namespace Inostvor.Integration.Tests.R2;

/// <summary>
/// R2 korak A (docs/design/R2-TESELACIJA-PLAN.md §6): SAMO mjerenje, bez produkcijskih promjena.
/// Za svaki SPLINE koji se STVARNO uvozi iz R0 (izvor istine: entiteti uvoza s tipom …SPLINE i handleom) uspoređuje
/// NEOVISNI referentni evaluator (definicija Cox–de Boor baznih funkcija, racionalni oblik; ne dijeli kod ni algoritam
/// s produkcijskim <c>AcisBSpline</c> de Boorom) s netDxf <c>PolygonalVertexes(n)</c> za n = 32, 64, 128, 256 te
/// ponavlja postojeću adaptivnu petlju s oba izvora točaka. Izvještaj: <c>r2-korak-a-mjerenje.txt</c>.
/// Kategorija „Mjerenje" — ne ulazi u svakodnevni gate.
/// </summary>
public sealed class R2SplineMeasurementTests
{
    private static readonly int[] Precisions = [32, 64, 128, 256];

    private readonly ITestOutputHelper _output;

    public R2SplineMeasurementTests(ITestOutputHelper output) => _output = output;

    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void R2A_Mjerenje_SplineReferencaProtivNetDxf()
    {
        var watch = Stopwatch.StartNew();
        var report = new StringBuilder();
        var totals = new Totals();
        report.Append("R2 korak A — referentni Cox–de Boor protiv netDxf PolygonalVertexes(n)\n\n");

        foreach (var file in R0Baseline.ReadManifest())
        {
            MeasureFile(file, report, totals);
        }

        watch.Stop();
        var summary = Inv($"UKUPNO: datoteka sa SPLINE {totals.Files}; SPLINE u tekstu {totals.Raw}; u netDxf dokumentu {totals.InDocument}; uvezenih izvornih {totals.Imported}; izmjereno {totals.Measured}; neočekivani podaci {totals.Unexpected}; neizmjereno {totals.NotMeasured}\n")
            + Inv($"Najveće odstupanje točke po n: {string.Join(", ", Precisions.Select(p => Inv($"n={p}: {totals.MaxDeviation[p]:0.###E+0} mm")))}\n")
            + Inv($"Najveći Hausdorff (završni n): {totals.MaxHausdorff:0.###E+0} mm\n")
            + Inv($"Različit završni n adaptivne petlje: {totals.FinalNMismatch}; različit broj segmenata: {totals.SegmentMismatch}; blizu praga 1e-3 (faktor 2): {totals.NearThreshold}\n")
            + Inv($"Zatvorenih po netDxf-u (IsClosed): {totals.Closed}; najveće odstupanje uz pravilo koraka (b−a)/n: {totals.MaxClosedRuleDeviation:0.###E+0} mm\n")
            + Inv($"Vrijeme mjerenja: {watch.Elapsed.TotalSeconds:0.0} s\n\n");
        report.Insert(0, summary);

        var path = Path.Combine(AppContext.BaseDirectory, "r2-korak-a-mjerenje.txt");
        File.WriteAllText(path, report.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        _output.WriteLine("Izvještaj: " + path);
        _output.WriteLine(report.ToString());

        totals.Files.ShouldBeGreaterThan(0);
        totals.NotMeasured.ShouldBe(0, "svaki uvezeni SPLINE mora biti izmjeren ili zasebno prijavljen");
    }

    // ---- po datoteci ----

    private static void MeasureFile(string relative, StringBuilder report, Totals totals)
    {
        var absolute = R0Baseline.AbsolutePath(relative);
        var raw = RawSplineCount(absolute);
        if (raw.Total == 0)
        {
            return;
        }

        totals.Files++;
        totals.Raw += raw.Total;

        var import = IntegrationChain.ImportFile(absolute);
        var doc = DxfDocument.Load(absolute);

        // Svi SPLINE-ovi u dokumentu: modelski prostor + definicije svih blokova (handle → spline, mjesto).
        var all = new Dictionary<string, (Spline Spline, string Where)>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in doc.Entities.All.OfType<Spline>())
        {
            all.TryAdd(s.Handle, (s, "model"));
        }

        foreach (var block in doc.Blocks)
        {
            foreach (var s in block.Entities.OfType<Spline>())
            {
                all.TryAdd(s.Handle, (s, "blok " + block.Name));
            }
        }

        totals.InDocument += all.Count;

        // Izvor istine za „stvarno uvezeno": entiteti uvoza tipa …SPLINE (broj uvoza po handleu).
        var importedCounts = import.Entities
            .Where(e => e.SourceType.EndsWith("SPLINE", StringComparison.Ordinal) && e.Handle is not null)
            .GroupBy(e => e.Handle!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        var degenerate = import.Warnings
            .Where(w => w.Code == "DEGENERATE_ENTITY" && w.Handle is not null && all.ContainsKey(w.Handle))
            .Select(w => w.Handle!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        report.Append(Inv($"== {relative}\n"));
        report.Append(Inv($"  SPLINE u tekstu: {raw.Total} (ENTITIES {raw.Entities}, BLOCKS {raw.Blocks}); u netDxf dokumentu: {all.Count}; uvezenih izvornih: {importedCounts.Count} (ukupno uvoza s INSERT-ima: {importedCounts.Values.Sum()})\n"));

        var excluded = all.Where(kv => !importedCounts.ContainsKey(kv.Key)).ToList();
        foreach (var group in excluded.GroupBy(kv => Reason(kv.Value, degenerate.Contains(kv.Key))).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            report.Append(Inv($"  isključeno ({group.Key}): {group.Count()}\n"));
        }

        var missingInDoc = importedCounts.Keys.Where(h => !all.ContainsKey(h)).ToList();
        if (missingInDoc.Count > 0)
        {
            totals.NotMeasured += missingInDoc.Count;
            report.Append(Inv($"  NEIZMJERENO — uvezeni handle nije SPLINE u dokumentu: {string.Join(", ", missingInDoc)}\n"));
        }

        var fileStats = new Totals();
        var details = new List<string>();
        foreach (var handle in importedCounts.Keys.Where(all.ContainsKey).Order(StringComparer.OrdinalIgnoreCase))
        {
            var spline = all[handle].Spline;
            totals.Imported++;
            var data = SplineData.From(spline);
            if (data.Problems.Count > 0)
            {
                totals.Unexpected++;
                fileStats.Unexpected++;
                details.Add(Inv($"    NEOČEKIVANO {handle}: {string.Join("; ", data.Problems)}"));
            }

            if (!data.Evaluable)
            {
                totals.NotMeasured++;
                details.Add(Inv($"    NEIZMJERENO {handle}: podaci se ne mogu evaluirati"));
                continue;
            }

            Measure(handle, spline, data, totals, fileStats, details);
        }

        report.Append(Inv($"  izmjereno: {fileStats.Measured}; najveće odstupanje točke: {string.Join(", ", Precisions.Select(p => Inv($"n={p}: {fileStats.MaxDeviation[p]:0.###E+0}")))} mm\n"));
        report.Append(Inv($"  najveći Hausdorff (završni n): {fileStats.MaxHausdorff:0.###E+0} mm; različit završni n: {fileStats.FinalNMismatch}; različit broj segmenata: {fileStats.SegmentMismatch}; blizu praga: {fileStats.NearThreshold}; neočekivani podaci: {fileStats.Unexpected}\n"));
        report.Append(Inv($"  završni n (netDxf): {string.Join(", ", fileStats.FinalN.OrderBy(k => k.Key).Select(k => Inv($"{k.Key}×{k.Value}")))}\n"));
        foreach (var line in details.Take(40))
        {
            report.Append(line).Append('\n');
        }

        if (details.Count > 40)
        {
            report.Append(Inv($"    … još {details.Count - 40} redaka\n"));
        }

        report.Append('\n');
    }

    private static string Reason((Spline Spline, string Where) entry, bool degenerate)
    {
        if (degenerate)
        {
            return "DEGENERATE_ENTITY pri uvozu";
        }

        var layer = entry.Spline.Layer;
        if (layer is not null && (layer.IsFrozen || !layer.IsVisible))
        {
            return "skriven/zamrznut sloj";
        }

        return entry.Where == "model" ? "model, nije uvezen (razlog nepoznat — provjeriti)" : "u bloku koji se ne razvija (" + entry.Where + ")";
    }

    // ---- mjerenje jednog splinea ----

    private static void Measure(string handle, Spline spline, SplineData data, Totals totals, Totals fileStats, List<string> details)
    {
        totals.Measured++;
        fileStats.Measured++;
        var worstHere = 0.0;
        foreach (var n in Precisions)
        {
            var net = NetDxf(spline, n);
            var reference = data.Sample(n);
            var deviation = net.Count == reference.Count
                ? net.Zip(reference, Distance).Max()
                : double.PositiveInfinity;
            if (net.Count != reference.Count)
            {
                details.Add(Inv($"    {handle}: n={n} netDxf daje {net.Count} točaka, referenca {reference.Count}"));
            }

            totals.MaxDeviation[n] = Math.Max(totals.MaxDeviation[n], deviation);
            fileStats.MaxDeviation[n] = Math.Max(fileStats.MaxDeviation[n], deviation);
            worstHere = Math.Max(worstHere, deviation);
        }

        var (netPoints, netN, netMargin) = Adaptive(n => NetDxf(spline, n));
        var (refPoints, refN, refMargin) = Adaptive(data.Sample);
        fileStats.FinalN[netN] = fileStats.FinalN.GetValueOrDefault(netN) + 1;

        var hausdorff = Hausdorff(netPoints, refPoints);
        totals.MaxHausdorff = Math.Max(totals.MaxHausdorff, hausdorff);
        fileStats.MaxHausdorff = Math.Max(fileStats.MaxHausdorff, hausdorff);

        var netSegments = Segments(netPoints, spline.IsClosed);
        var refSegments = Segments(refPoints, spline.IsClosed);
        if (netN != refN)
        {
            totals.FinalNMismatch++;
            fileStats.FinalNMismatch++;
            details.Add(Inv($"    RAZLIČIT ZAVRŠNI n {handle}: netDxf {netN}, referenca {refN}"));
        }

        if (netSegments != refSegments)
        {
            totals.SegmentMismatch++;
            fileStats.SegmentMismatch++;
            details.Add(Inv($"    RAZLIČIT BROJ SEGMENATA {handle}: netDxf {netSegments}, referenca {refSegments}"));
        }

        var margin = Math.Min(netMargin, refMargin);
        if (margin < 2.0)
        {
            totals.NearThreshold++;
            fileStats.NearThreshold++;
            details.Add(Inv($"    BLIZU PRAGA {handle}: omjer promjene duljine / 1e-3 najbliži 1 je faktor {margin:0.###} (netDxf n={netN}, referenca n={refN})"));
        }

        if (worstHere > 1e-9 || hausdorff > 1e-9)
        {
            details.Add(Inv($"    ODSTUPANJE {handle}: najveće po točki {worstHere:0.###E+0} mm, Hausdorff {hausdorff:0.###E+0} mm"));
        }

        // Dopuna A (hipoteza za jedini odstupajući spline): netDxf IsClosed (geometrijski: prva = zadnja kontrolna
        // točka) uzorkuje n točaka korakom (b − a)/n BEZ ponovljene krajnje točke. Provjera iste reference s tim pravilom.
        if (spline.IsClosed)
        {
            totals.Closed++;
            fileStats.Closed++;
            var closedWorst = Precisions.Max(n =>
            {
                var net = NetDxf(spline, n);
                var reference = data.Sample(n, closedRule: true);
                return net.Count == reference.Count ? net.Zip(reference, Distance).Max() : double.PositiveInfinity;
            });
            var (closedPoints, closedN, _) = Adaptive(n => data.Sample(n, closedRule: true));
            var closedSegments = Segments(closedPoints, closed: true);
            totals.MaxClosedRuleDeviation = Math.Max(totals.MaxClosedRuleDeviation, closedWorst);
            details.Add(Inv($"    ZATVOREN (netDxf IsClosed) {handle}: uz pravilo koraka (b−a)/n najveće po točki {closedWorst:0.###E+0} mm; završni n {closedN} (netDxf {netN}); segmenata {closedSegments} (netDxf {netSegments}); Hausdorff prema netDxf {Hausdorff(netPoints, closedPoints):0.###E+0} mm"));
        }
    }

    /// <summary>
    /// Postojeća adaptivna petlja (CadConversion.SampleAdaptive) prepisana radi mjerenja. Vraća točke, završni n i
    /// najmanji faktor udaljenosti od praga (|log| omjera relativne promjene duljine i 1e-3, izražen kao faktor ≥ 1).
    /// </summary>
    private static (List<(double X, double Y)> Points, int N, double Margin) Adaptive(Func<int, List<(double X, double Y)>> sample)
    {
        var precision = 32;
        var points = sample(precision);
        var length = Length(points);
        var margin = double.PositiveInfinity;
        while (precision < 256)
        {
            precision *= 2;
            var refined = sample(precision);
            var refinedLength = Length(refined);
            var relative = Math.Abs(refinedLength - length) / Math.Max(refinedLength, 1.0);
            var factor = relative <= 0 ? double.PositiveInfinity : Math.Max(relative / 1e-3, 1e-3 / relative);
            margin = Math.Min(margin, factor);
            var converged = Math.Abs(refinedLength - length) <= Math.Max(refinedLength, 1.0) * 1e-3;
            points = refined;
            length = refinedLength;
            if (converged)
            {
                break;
            }
        }

        return (points, precision, margin);
    }

    private static List<(double X, double Y)> NetDxf(Spline spline, int n)
        => spline.PolygonalVertexes(n).Select(v => (v.X, v.Y)).ToList();

    private static double Length(List<(double X, double Y)> points)
    {
        var length = 0.0;
        for (var i = 1; i < points.Count; i++)
        {
            length += Distance(points[i - 1], points[i]);
        }

        return length;
    }

    /// <summary>Broj segmenata kao u CadConversion.MapSampledCurve (preskok točaka bližih od 1e-6, zatvaranje).</summary>
    private static int Segments(List<(double X, double Y)> points, bool closed)
    {
        if (points.Count < 2)
        {
            return 0;
        }

        var count = 0;
        var previous = points[0];
        for (var i = 1; i < points.Count; i++)
        {
            if (Distance(previous, points[i]) >= 1e-6)
            {
                count++;
                previous = points[i];
            }
        }

        if (closed && Distance(previous, points[0]) >= 1e-6)
        {
            count++;
        }

        return count;
    }

    private static double Hausdorff(List<(double X, double Y)> a, List<(double X, double Y)> b)
        => Math.Max(Directed(a, b), Directed(b, a));

    private static double Directed(List<(double X, double Y)> from, List<(double X, double Y)> to)
    {
        var worst = 0.0;
        foreach (var p in from)
        {
            var best = double.MaxValue;
            for (var i = 1; i < to.Count && best > worst; i++)
            {
                best = Math.Min(best, SegmentDistance(p, to[i - 1], to[i]));
            }

            if (to.Count == 1)
            {
                best = Distance(p, to[0]);
            }

            worst = Math.Max(worst, best);
        }

        return worst;
    }

    private static double SegmentDistance((double X, double Y) p, (double X, double Y) a, (double X, double Y) b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var len2 = (dx * dx) + (dy * dy);
        var t = len2 <= 0 ? 0 : Math.Clamp((((p.X - a.X) * dx) + ((p.Y - a.Y) * dy)) / len2, 0, 1);
        return Distance(p, (a.X + (t * dx), a.Y + (t * dy)));
    }

    private static double Distance((double X, double Y) a, (double X, double Y) b)
        => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));

    /// <summary>Broj „0 / SPLINE" zapisa u sirovom tekstu, po sekciji (ENTITIES / BLOCKS).</summary>
    private static (int Total, int Entities, int Blocks) RawSplineCount(string path)
    {
        var lines = File.ReadAllLines(path, Encoding.Latin1);
        string? section = null;
        int entities = 0, blocks = 0;
        for (var i = 0; i + 1 < lines.Length; i += 2)
        {
            if (!string.Equals(lines[i].Trim(), "0", StringComparison.Ordinal))
            {
                continue;
            }

            var value = lines[i + 1].Trim();
            if (value == "SECTION" && i + 3 < lines.Length)
            {
                section = lines[i + 3].Trim();
            }
            else if (value == "SPLINE")
            {
                if (section == "ENTITIES")
                {
                    entities++;
                }
                else if (section == "BLOCKS")
                {
                    blocks++;
                }
            }
        }

        return (entities + blocks, entities, blocks);
    }

    private static string Inv(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);

    private sealed class Totals
    {
        public int Files { get; set; }

        public int Raw { get; set; }

        public int InDocument { get; set; }

        public int Imported { get; set; }

        public int Measured { get; set; }

        public int Unexpected { get; set; }

        public int NotMeasured { get; set; }

        public int FinalNMismatch { get; set; }

        public int SegmentMismatch { get; set; }

        public int NearThreshold { get; set; }

        public double MaxHausdorff { get; set; }

        public int Closed { get; set; }

        public double MaxClosedRuleDeviation { get; set; }

        public Dictionary<int, double> MaxDeviation { get; } = Precisions.ToDictionary(p => p, _ => 0.0);

        public Dictionary<int, int> FinalN { get; } = new();
    }

    /// <summary>
    /// NEOVISNA referenca: racionalni B-spline iz DEFINICIJE (Cox–de Boor rekurzija baznih funkcija),
    /// C(u) = Σ Nᵢ,ₚ(u)·wᵢ·Pᵢ / Σ Nᵢ,ₚ(u)·wᵢ, domena [k_p, k_m], jednoliki parametar. Ne koristi produkcijski kod.
    /// </summary>
    private sealed class SplineData
    {
        private double[] _knots = [];
        private (double X, double Y)[] _points = [];
        private double[] _weights = [];
        private int _degree;

        public List<string> Problems { get; } = [];

        public bool Evaluable { get; private set; }

        public static SplineData From(Spline spline)
        {
            var d = new SplineData { _degree = spline.Degree };
            d._knots = (spline.Knots ?? []).ToArray();
            d._points = (spline.ControlPoints ?? []).Select(v => (v.X, v.Y)).ToArray();
            var weights = (spline.Weights ?? []).ToArray();
            d._weights = weights.Length == 0 ? Enumerable.Repeat(1.0, d._points.Length).ToArray() : weights;

            if (d._degree < 1)
            {
                d.Problems.Add(Inv($"stupanj {d._degree}"));
            }

            if (d._knots.Length != d._points.Length + d._degree + 1)
            {
                d.Problems.Add(Inv($"čvorova {d._knots.Length}, očekivano {d._points.Length + d._degree + 1}"));
            }

            if (d._weights.Length != d._points.Length)
            {
                d.Problems.Add(Inv($"težina {d._weights.Length}, kontrolnih točaka {d._points.Length}"));
            }

            if (d._weights.Any(w => !(w > 0)))
            {
                d.Problems.Add("težina ≤ 0");
            }

            if (weights.Length > 0 && weights.Any(w => Math.Abs(w - 1.0) > 1e-12))
            {
                d.Problems.Add("racionalni (težine ≠ 1)");
            }

            if (spline.IsClosedPeriodic)
            {
                d.Problems.Add("periodični");
            }

            var fitCount = (spline.FitPoints ?? []).ToArray().Length;
            if (fitCount > 0)
            {
                d.Problems.Add(Inv($"ima fit točke ({fitCount})"));
            }

            if (spline.ControlPoints is { } cps && cps.Any(v => Math.Abs(v.Z) > 1e-9))
            {
                d.Problems.Add("kontrolne točke izvan z = 0");
            }

            var monotone = true;
            for (var i = 1; i < d._knots.Length; i++)
            {
                monotone &= d._knots[i] >= d._knots[i - 1];
            }

            if (!monotone)
            {
                d.Problems.Add("čvorovi nisu neopadajući");
            }

            d.Evaluable = d._degree >= 1 && d._knots.Length == d._points.Length + d._degree + 1
                && d._weights.Length == d._points.Length && d._weights.All(w => w > 0) && monotone
                && d._knots[d._points.Length] > d._knots[d._degree];
            return d;
        }

        public List<(double X, double Y)> Sample(int n) => Sample(n, closedRule: false);

        /// <summary><paramref name="closedRule"/>: korak (b − a)/n, n točaka bez ponovljene krajnje (hipoteza za netDxf IsClosed).</summary>
        public List<(double X, double Y)> Sample(int n, bool closedRule)
        {
            var a = _knots[_degree];
            var b = _knots[_points.Length];
            var result = new List<(double X, double Y)>(n);
            for (var j = 0; j < n; j++)
            {
                var u = closedRule ? a + ((b - a) * j / n) : n == 1 ? a : a + ((b - a) * j / (n - 1));
                double x = 0, y = 0, w = 0;
                for (var i = 0; i < _points.Length; i++)
                {
                    var basis = Basis(i, _degree, u, b) * _weights[i];
                    x += basis * _points[i].X;
                    y += basis * _points[i].Y;
                    w += basis;
                }

                result.Add((x / w, y / w));
            }

            return result;
        }

        private double Basis(int i, int p, double u, double end)
        {
            if (p == 0)
            {
                if (u >= end)
                {
                    // Desni kraj domene pripada zadnjem nepraznom rasponu.
                    return _knots[i] < end && _knots[i + 1] >= end ? 1.0 : 0.0;
                }

                return _knots[i] <= u && u < _knots[i + 1] ? 1.0 : 0.0;
            }

            var left = _knots[i + p] - _knots[i];
            var right = _knots[i + p + 1] - _knots[i + 1];
            var l = left > 0 ? (u - _knots[i]) / left * Basis(i, p - 1, u, end) : 0.0;
            var r = right > 0 ? (_knots[i + p + 1] - u) / right * Basis(i + 1, p - 1, u, end) : 0.0;
            return l + r;
        }
    }
}
