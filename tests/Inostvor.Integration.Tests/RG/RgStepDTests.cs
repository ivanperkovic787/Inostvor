using System.Globalization;
using System.Text;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;
using Xunit.Abstractions;

namespace Inostvor.Integration.Tests.RG;

/// <summary>
/// RG korak D (docs/design/RG-REGION-PLAN.md §7): uvoz <c>LUBANJA_sub</c> S REGION-ima prema proročanstvu
/// (<c>…_no_regions.dxf</c>, REGION-i razloženi u AutoCAD-u). Usporedba KONTURA PO KONTURU: uparivanje 1:1 po sloju i
/// gabaritu (0,01 mm), ista klasa, dvosmjerni Hausdorff (0,01 mm; 0,05 mm za konture sa splineom) i površina.
/// RGD3 v3 (B1, artifacts/c6/w1/rgd3-prijedlog.md): za parove sa splineom površina se ne uspoređuje relativnim pragom,
/// nego <see cref="PolygonCertificate"/>: P1 (jednostavnost, egzaktno), P2 (orijentacija), Fréchet δ⁺ ≤ 0,05 mm (glavni
/// osjetnik) i |ΔP| ≤ 2δL + πδ² (+ pogreške izračuna) kao sekundarna provjera; nedokazivo = pad. Parovi bez splinea:
/// relativni prag površine 1e-4 nepromijenjen.
/// Jedina dopuštena dodatna kontura je izmjereni artefakt (CIRCLE r = 0,75). Izvještaj: <c>rg-korak-d-mjerenje.txt</c>.
/// </summary>
public sealed class RgStepDTests
{
    private const double SplineHausdorff = 0.05;
    private const double AreaRelative = 1e-4;
    private const double SplineFrechet = 0.05;

    private readonly ITestOutputHelper _output;

    public RgStepDTests(ITestOutputHelper output) => _output = output;

    private static readonly Lazy<StepD> Measured = new(StepD.Compute);

    [Fact]
    public void RGD3_Prorocanstvo_KonturaPoKonturaHausdorffKlasaPovrsina()
    {
        var d = Report();
        d.Failures.ShouldBeEmpty(string.Join("\n", d.Failures));
        d.Pairs.Count.ShouldBe(d.Oracle.Count, "svaka kontura proročanstva ima točno jedan par");
        d.Rg.Count.ShouldBe(d.Oracle.Count + 1, "jedina dodatna kontura je artefakt");
        d.Rg.Count(c => c.Kind == ContourKind.Open).ShouldBe(0);
        d.Oracle.Count(c => c.Kind == ContourKind.Open).ShouldBe(0);
    }

    [Fact]
    public void RGD3_Upozorenja_KaoProrocanstvoPlusJedanSazetak()
    {
        var m = RgMeasurement.Value;
        var rg = Codes(m.Current.Warnings);
        var expected = Codes(m.Oracle.Warnings);
        expected[ImportWarningCodes.RegionImported] = expected.GetValueOrDefault(ImportWarningCodes.RegionImported) + 1;

        Describe(rg).ShouldBe(Describe(expected));
        m.Current.Warnings.Count(w => w.Code == ImportWarningCodes.RegionUnsupported).ShouldBe(0);
        m.Current.Warnings.Single(w => w.Code == ImportWarningCodes.RegionImported).Message
            .ShouldBe("Uvezeno 14 REGION-a (14 petlji); odbijeno 0.");
    }

    /// <summary>
    /// RG-3b: svaka od 14 petlji (ImportedEntity „REGION") daje TOČNO jednu konturu sa svim svojim segmentima (osim onih
    /// koje ContourBuilder po postojećem pravilu odbacuje kao kraće od 0,01 mm) i ničim drugim.
    /// </summary>
    [Fact]
    public void RGD3b_Sljedivost_PetljaJednaKonturaSvimSegmentima()
    {
        var d = Report();
        var regions = RgMeasurement.Value.Current.Entities.Where(e => e.SourceType == "REGION").ToList();
        regions.Count.ShouldBe(14);
        var index = RgMeasurement.StartPointIndex(d.Rg);
        var byId = d.Rg.ToDictionary(c => c.Id);
        var used = new HashSet<int>();
        var failures = new List<string>();
        foreach (var entity in regions)
        {
            var ids = entity.Segments.SelectMany(s => index.Find(s.StartPoint, RgMeasurement.VertexTolerance)).Select(h => h.ContourId).Distinct().ToList();
            if (ids.Count != 1)
            {
                failures.Add(Inv($"REGION {entity.Handle}: segmenti u {ids.Count} kontura"));
                continue;
            }

            var contour = byId[ids[0]];

            // ContourBuilder odbacuje segmente kraće od MinimumSegmentLength (0,01 mm) — isto i u proročanstvu (korak A:
            // intcurve 61–63). Kontura mora imati TOČNO preostale segmente petlje i ništa tuđe.
            var minimum = ContourBuildSettings.Default.MinimumSegmentLength;
            var kept = entity.Segments.Count(s => s.Length >= minimum);
            var dropped = entity.Segments.Count - kept;
            if (contour.SegmentCount != kept)
            {
                failures.Add(Inv($"REGION {entity.Handle}: kontura {contour.Id} ima {contour.SegmentCount} segmenata, petlja {kept} (+{dropped} kraćih od {minimum} mm)"));
            }

            var own = new RgPointIndex<int>();
            foreach (var s in entity.Segments)
            {
                own.Add(s.StartPoint, 0);
                own.Add(s.EndPoint, 0);
            }

            var foreign = Enumerable.Range(0, contour.SegmentCount).Count(j => own.Find(contour.Polyline[j].StartPoint, RgMeasurement.VertexTolerance).Count == 0);
            if (foreign > 0)
            {
                failures.Add(Inv($"REGION {entity.Handle}: kontura {contour.Id} ima {foreign} segmenata koji ne počinju u točki petlje"));
            }

            _output.WriteLine(Inv($"REGION {entity.Handle}: kontura {contour.Id} ({contour.Kind}), segmenata {contour.SegmentCount}, petlja {entity.Segments.Count}, odbačeno kraćih od {minimum} mm: {dropped}"));

            if (!used.Add(contour.Id))
            {
                failures.Add(Inv($"REGION {entity.Handle}: kontura {contour.Id} već pripada drugoj petlji"));
            }
        }

        failures.ShouldBeEmpty(string.Join("\n", failures));
    }

    /// <summary>RG-4: prsten (konture s ELLIPSE lukovima) je u uvozu S REGION-ima rupa u masci; artefakt se samo ispisuje.</summary>
    [Fact]
    public void RGD4_Prsten_RupaUMasci()
    {
        var d = Report();
        var index = RgMeasurement.StartPointIndex(d.Rg);
        var ring = RgMeasurement.Value.Current.Entities
            .Where(e => e.SourceType == "ELLIPSE")
            .SelectMany(e => e.Segments)
            .SelectMany(s => index.Find(s.StartPoint, RgMeasurement.VertexTolerance))
            .Select(h => h.ContourId)
            .ToHashSet();
        ring.Count.ShouldBeGreaterThan(0);
        d.Rg.Where(c => ring.Contains(c.Id)).ShouldAllBe(c => c.Kind == ContourKind.Hole);
    }

    private StepD Report()
    {
        var d = Measured.Value;
        _output.WriteLine("Izvještaj: " + StepD.ReportPath);
        _output.WriteLine(d.Report);
        return d;
    }

    private static Dictionary<string, int> Codes(IEnumerable<ImportWarning> warnings)
        => warnings.GroupBy(w => w.Code, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

    private static string Describe(Dictionary<string, int> codes)
        => string.Join(", ", codes.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Key + "=" + k.Value.ToString(CultureInfo.InvariantCulture)));

    private static string Inv(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);

    private sealed record DPair(
        Contour Rg, Contour Oracle, double Hausdorff, double Tolerance, double AreaRg, double AreaOracle, PolygonCertificate.Result? Certificate);

    private sealed class StepD
    {
        public IReadOnlyList<Contour> Rg { get; private set; } = [];

        public IReadOnlyList<Contour> Oracle { get; private set; } = [];

        public List<DPair> Pairs { get; } = [];

        public List<string> Failures { get; } = [];

        public Contour? Artifact { get; private set; }

        public string Report { get; private set; } = "";

        public static string ReportPath => Path.Combine(AppContext.BaseDirectory, "rg-korak-d-mjerenje.txt");

        public static StepD Compute()
        {
            var m = RgMeasurement.Value;
            var d = new StepD
            {
                Rg = RgMeasurement.Build(m.Current.Entities),
                Oracle = m.OracleContours,
            };

            // Konture proročanstva koje odgovaraju petljama sa splineom (intcurve) — tolerancija 0,05 mm.
            var splineOracle = m.Traces
                .Where(t => t.Contour is not null && t.Loop.Edges.Any(e => e.CurveType == "intcurve-curve"))
                .Select(t => t.Contour!.Id)
                .ToHashSet();

            var index = RgMeasurement.StartPointIndex(d.Rg);
            var circle = m.Current.Entities.Single(e => e.SourceType == "CIRCLE");
            var artifactIds = index.Find(circle.Segments[0].StartPoint, RgMeasurement.VertexTolerance).Select(h => h.ContourId).Distinct().ToList();
            if (artifactIds.Count == 1)
            {
                d.Artifact = d.Rg.Single(c => c.Id == artifactIds[0]);
            }
            else
            {
                d.Failures.Add(Inv($"artefakt pripada {artifactIds.Count} kontura"));
            }

            var used = new HashSet<int>();
            foreach (var c in d.Rg)
            {
                if (d.Artifact is not null && c.Id == d.Artifact.Id)
                {
                    continue;
                }

                var candidates = d.Oracle
                    .Where(o => string.Equals(o.Layer, c.Layer, StringComparison.Ordinal) && RgMeasurement.BoundsMatch(o.Bounds, c.Bounds, RgMeasurement.PairBoundsTolerance))
                    .ToList();
                if (candidates.Count != 1)
                {
                    d.Failures.Add(Inv($"kontura {c.Id} ({c.Kind}): {candidates.Count} kandidata u proročanstvu"));
                    continue;
                }

                var o = candidates[0];
                if (!used.Add(o.Id))
                {
                    d.Failures.Add(Inv($"kontura proročanstva {o.Id} uparena više puta"));
                    continue;
                }

                var tolerance = splineOracle.Contains(o.Id) ? SplineHausdorff : RgMeasurement.LineArcHausdorff;
                var h = RgMeasurement.Hausdorff(c, o, RgMeasurement.SampleStep);
                var areaRg = Area(c);
                var areaOracle = Area(o);
                var isSpline = splineOracle.Contains(o.Id);
                var certificate = isSpline ? PolygonCertificate.Certify(Samples(c), Samples(o)) : null;
                d.Pairs.Add(new DPair(c, o, h, tolerance, areaRg, areaOracle, certificate));

                if (c.Kind != o.Kind)
                {
                    d.Failures.Add(Inv($"par {c.Id}↔{o.Id}: klasa {c.Kind}, proročanstvo {o.Kind}"));
                }

                if (h > tolerance)
                {
                    d.Failures.Add(Inv($"par {c.Id}↔{o.Id}: Hausdorff {h:0.######} mm > {tolerance}"));
                }

                if (certificate is null)
                {
                    if (Math.Abs(areaRg - areaOracle) > AreaRelative * Math.Max(Math.Abs(areaOracle), 1e-9))
                    {
                        d.Failures.Add(Inv($"par {c.Id}↔{o.Id}: površina {areaRg:0.######} ≠ {areaOracle:0.######}"));
                    }
                }
                else if (!certificate.Provable)
                {
                    d.Failures.Add(Inv($"par {c.Id}↔{o.Id}: nedokazivo — {certificate.Reason}"));
                }
                else
                {
                    if (certificate.AreaA != areaRg || certificate.AreaB != areaOracle)
                    {
                        d.Failures.Add(Inv($"par {c.Id}↔{o.Id}: certifikat ne koristi iste vrhove kao površina"));
                    }

                    if (!(certificate.FrechetUpper <= SplineFrechet))
                    {
                        d.Failures.Add(Inv($"par {c.Id}↔{o.Id}: Fréchet δ⁺ {certificate.FrechetUpper:0.######} mm > {SplineFrechet}"));
                    }

                    if (!(certificate.AreaDifference <= certificate.AreaBound))
                    {
                        d.Failures.Add(Inv($"par {c.Id}↔{o.Id}: |ΔP| {certificate.AreaDifference:0.######} > granica {certificate.AreaBound:0.######} (kršenje pretpostavki)"));
                    }
                }
            }

            foreach (var o in d.Oracle.Where(o => !used.Contains(o.Id)))
            {
                d.Failures.Add(Inv($"kontura proročanstva {o.Id} ({o.Kind}) bez para"));
            }

            d.Report = d.BuildReport();
            File.WriteAllText(ReportPath, d.Report, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            return d;
        }

        /// <summary>RGD3 v3: vrhovi uzorkovanog poligona — isti uzorci i redoslijed kao <see cref="Area"/>.</summary>
        private static List<Point2> Samples(Contour c)
        {
            var points = new List<Point2>();
            for (var i = 0; i < c.SegmentCount; i++)
            {
                var s = c.Polyline[i];
                var n = Math.Max(1, (int)Math.Ceiling(s.Length / RgMeasurement.SampleStep));
                for (var k = 0; k < n; k++)
                {
                    points.Add(s.PointAt(k / (double)n));
                }
            }

            return points;
        }

        /// <summary>Površina (apsolutna) iz uzoraka segmenata, shoelace.</summary>
        private static double Area(Contour c)
        {
            var sum = 0.0;
            Point2? first = null;
            Point2? previous = null;
            for (var i = 0; i < c.SegmentCount; i++)
            {
                var s = c.Polyline[i];
                var n = Math.Max(1, (int)Math.Ceiling(s.Length / RgMeasurement.SampleStep));
                for (var k = 0; k < n; k++)
                {
                    var p = s.PointAt(k / (double)n);
                    if (previous is { } q)
                    {
                        sum += (q.X * p.Y) - (p.X * q.Y);
                    }
                    else
                    {
                        first = p;
                    }

                    previous = p;
                }
            }

            if (first is { } f && previous is { } last)
            {
                sum += (last.X * f.Y) - (f.X * last.Y);
            }

            return Math.Abs(sum) / 2.0;
        }

        private string BuildReport()
        {
            var sb = new StringBuilder();
            sb.Append("RG korak D — uvoz S REGION-ima prema proročanstvu\n");
            sb.Append(Inv($"RG: {Rg.Count} kontura (vanjske {Rg.Count(c => c.Kind == ContourKind.Outer)}, rupe {Rg.Count(c => c.Kind == ContourKind.Hole)}, otvorene {Rg.Count(c => c.Kind == ContourKind.Open)})\n"));
            sb.Append(Inv($"Proročanstvo: {Oracle.Count} kontura (vanjske {Oracle.Count(c => c.Kind == ContourKind.Outer)}, rupe {Oracle.Count(c => c.Kind == ContourKind.Hole)}, otvorene {Oracle.Count(c => c.Kind == ContourKind.Open)})\n"));
            sb.Append(Inv($"Artefakt: kontura {Artifact?.Id.ToString(CultureInfo.InvariantCulture) ?? "-"} ({Artifact?.Kind.ToString() ?? "-"})\n\n"));
            sb.Append("rg\tklasa\tseg\tproročanstvo\tklasa\tseg\tHausdorff\ttolerancija\tpovršina rg\tpovršina proročanstvo\tFréchet δ⁺\t|ΔP|\tgranica |ΔP|\n");
            foreach (var p in Pairs.OrderBy(p => p.Oracle.Id))
            {
                var cert = p.Certificate is null ? "-\t-\t-"
                    : p.Certificate.Provable ? Inv($"{p.Certificate.FrechetUpper:0.000000000}\t{p.Certificate.AreaDifference:0.000000}\t{p.Certificate.AreaBound:0.000000}")
                    : "nedokazivo\t-\t-";
                sb.Append(Inv($"{p.Rg.Id}\t{p.Rg.Kind}\t{p.Rg.SegmentCount}\t{p.Oracle.Id}\t{p.Oracle.Kind}\t{p.Oracle.SegmentCount}\t{p.Hausdorff:0.000000000}\t{p.Tolerance}\t{p.AreaRg:0.000000}\t{p.AreaOracle:0.000000}\t")).Append(cert).Append('\n');
            }

            sb.Append("\nPADOVI\n");
            foreach (var f in Failures)
            {
                sb.Append(f).Append('\n');
            }

            return sb.ToString();
        }
    }
}
