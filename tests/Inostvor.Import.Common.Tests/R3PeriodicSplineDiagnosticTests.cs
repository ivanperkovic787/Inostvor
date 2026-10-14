using System.Globalization;
using System.Text;
using Inostvor.Import.NetDxf;
using netDxf;
using netDxf.Entities;
using Xunit;
using Xunit.Abstractions;

namespace Inostvor.Import.Common.Tests;

/// <summary>
/// R3 dijagnostika (GO 2026-10-14, točka 1; docs/design/R3-DWG-PLAN.md §11): SAMO mjerenje, bez produkcijskih izmjena.
/// Pitanje: odbija li R2 put (vlastiti <see cref="NurbsCurve"/>) periodične DXF splineove koje je stari put
/// (netDxf <c>PolygonalVertexes</c>) uzorkovao? Za svaki SPLINE iz tri uzorka ispisuje:
/// <list type="number">
/// <item>sirove DXF podatke (kodovi 70/71/40/41/10–30) — što je u datoteci;</item>
/// <item>što netDxf vrati nakon učitavanja (stupanj, cp, čvorovi, težine, IsClosed, IsClosedPeriodic);</item>
/// <item>što adapter preda pretvorbi i odluku <see cref="NurbsCurve"/> s razlogom odbijanja;</item>
/// <item>netDxf <c>PolygonalVertexes(n)</c> (ponašanje STAROG evaluatora, ne izravna usporedba sa starom verzijom INOSTVOR-a);</item>
/// <item>produkcijski uvoz (entiteti, upozorenja);</item>
/// <item>kontrolno: <see cref="NurbsCurve"/> nad SIROVIM DXF podacima prema netDxf poligonu (Hausdorff).</item>
/// </list>
/// Nema tvrdnji o ispravnosti — test pada samo ako uzorak nedostaje.
/// </summary>
public sealed class R3PeriodicSplineDiagnosticTests
{
    private static readonly string[] Samples = ["S1_Closed.dxf", "S1_Coincident_open.dxf", "S2_rational.dxf", "S3_periodic_deg2.dxf"];
    private static readonly int[] Precisions = [32, 256];

    private readonly ITestOutputHelper _output;

    public R3PeriodicSplineDiagnosticTests(ITestOutputHelper output) => _output = output;

    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void R3_PeriodicniSplineovi_DijagnostikaR2Puta()
    {
        var folder = Path.Combine(Acis.AcisRegionReaderTests.RepoRoot(), "tests", "TestData", "ByVendor", "dwg dopuna");
        var report = new StringBuilder();
        report.Append("R3 dijagnostika periodičnih splineova (samo mjerenje)\n");

        foreach (var name in Samples)
        {
            var path = Path.Combine(folder, name);
            Assert.True(File.Exists(path), "Uzorak nedostaje: " + path);
            report.Append(Inv($"\n=== {name}\n"));

            // 1) sirovi DXF
            var raw = RawSplines(path);
            foreach (var (handle, r) in raw)
            {
                report.Append(Inv($"[DXF sirovo] {handle}: 70={r.Flags} (zatvoren={(r.Flags & 1) != 0}, periodičan={(r.Flags & 2) != 0}, racionalan={(r.Flags & 4) != 0}), stupanj={r.Degree}, cp={r.Points.Count}, čvorova={r.Knots.Count}, težina={r.Weights.Count}, n+p+1={r.Points.Count + r.Degree + 1}\n"));
            }

            // 2) netDxf nakon učitavanja
            var doc = DxfDocument.Load(path);
            var splines = doc.Entities.All.OfType<Spline>().ToList();
            foreach (var s in splines)
            {
                var n = s.ControlPoints.Length;
                report.Append(Inv($"[netDxf] {s.Handle}: stupanj={s.Degree}, cp={n}, čvorova={s.Knots.Length}, težina={s.Weights.Length} (≠1: {s.Weights.Count(w => w != 1.0)}), fit={s.FitPoints.Count}, IsClosed={s.IsClosed}, IsClosedPeriodic={s.IsClosedPeriodic}, CreationMethod={s.CreationMethod}, n+p+1={n + s.Degree + 1}, n+2p+1={n + (2 * s.Degree) + 1}\n"));
                report.Append(Inv($"          čvorovi: {string.Join(" ", s.Knots.Select(k => k.ToString("0.######", CultureInfo.InvariantCulture)))}\n"));

                // 4) stari evaluator
                foreach (var p in Precisions)
                {
                    try
                    {
                        var pts = s.PolygonalVertexes(p);
                        var gap = pts.Count > 1 ? Dist(pts[0].X, pts[0].Y, pts[^1].X, pts[^1].Y) : double.NaN;
                        report.Append(Inv($"          PolygonalVertexes({p}): {pts.Count} točaka, |prva−zadnja|={gap:0.###E+0}\n"));
                    }
                    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IndexOutOfRangeException)
                    {
                        report.Append(Inv($"          PolygonalVertexes({p}): iznimka {ex.GetType().Name}: {ex.Message}\n"));
                    }
                }

                // 6) kontrola: NurbsCurve nad sirovim DXF podacima prema netDxf poligonu
                if (raw.TryGetValue(s.Handle, out var rr))
                {
                    var ok = NurbsCurve.TryCreate(rr.Degree, rr.Knots, rr.Points, rr.Weights, out var rawCurve, out var rawProblem);
                    if (!ok)
                    {
                        report.Append(Inv($"          NurbsCurve(sirovi DXF): ODBIJENO — {rawProblem}\n"));
                    }
                    else
                    {
                        var closedRaw = (rr.Flags & 1) != 0;
                        var ours = rawCurve!.Sample(2048, closedRaw);
                        List<Vector3>? theirs = null;
                        try
                        {
                            theirs = s.PolygonalVertexes(2048);
                        }
                        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IndexOutOfRangeException)
                        {
                            report.Append(Inv($"          NurbsCurve(sirovi DXF): prihvaćeno; netDxf poligon za usporedbu: iznimka {ex.GetType().Name}\n"));
                        }

                        if (theirs is not null)
                        {
                            var a = ours.Select(q => (q.X, q.Y)).ToList();
                            var b = theirs.Select(q => (q.X, q.Y)).ToList();
                            report.Append(Inv($"          NurbsCurve(sirovi DXF, zatvoren={closedRaw}): prihvaćeno; Hausdorff prema netDxf PolygonalVertexes(2048) = {Math.Max(Directed(a, b, closedRaw), Directed(b, a, closedRaw)):0.###E+0} (crtež. jedinice)\n"));
                        }
                    }
                }
            }

            // 3) adapter + NurbsCurve (R2 put)
            foreach (var cad in CadSplines(NetDxfCadReader.Read(doc)))
            {
                var ok = NurbsCurve.TryCreate(cad.Degree, cad.Knots, cad.ControlPoints, cad.Weights, out _, out var problem);
                report.Append(Inv($"[adapter→NurbsCurve] {cad.Handle}: Closure={cad.Closure}/{cad.ClosureSource}, cp={cad.ControlPoints.Count}, čvorova={cad.Knots.Count}, težina={cad.Weights.Count} → {(ok ? "PRIHVAĆENO" : "ODBIJENO: " + problem)}\n"));
            }

            // 5) produkcijski uvoz
            var import = new NetDxfImporter().Import(path);
            report.Append(Inv($"[uvoz] uspio={import.Success}, entiteta={import.Entities.Count}, segmenata={import.Entities.Sum(e => e.Segments.Count)}, upozorenja: {string.Join("; ", import.Warnings.Select(w => w.Code + " " + w.Message))}\n"));
        }

        var reportPath = Path.Combine(AppContext.BaseDirectory, "r3-periodicni-splineovi.txt");
        File.WriteAllText(reportPath, report.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        _output.WriteLine(report.ToString());
        _output.WriteLine("Izvještaj: " + reportPath);
    }

    private sealed record RawSpline(int Flags, int Degree, List<double> Knots, List<double> Weights, List<CadPoint3> Points);

    /// <summary>SPLINE iz sirovog DXF teksta po handleu (kodovi 5, 70, 71, 40, 41, 10/20/30).</summary>
    private static Dictionary<string, RawSpline> RawSplines(string path)
    {
        var lines = File.ReadAllLines(path, Encoding.Latin1);
        var result = new Dictionary<string, RawSpline>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i + 1 < lines.Length; i += 2)
        {
            if (lines[i].Trim() != "0" || lines[i + 1].Trim() != "SPLINE")
            {
                continue;
            }

            string? handle = null;
            int flags = 0, degree = 0;
            var knots = new List<double>();
            var weights = new List<double>();
            var coords = new List<double>();
            for (var j = i + 2; j + 1 < lines.Length && lines[j].Trim() != "0"; j += 2)
            {
                var v = lines[j + 1].Trim();
                switch (lines[j].Trim())
                {
                    case "5": handle ??= v; break;
                    case "70": flags = int.Parse(v, CultureInfo.InvariantCulture); break;
                    case "71": degree = int.Parse(v, CultureInfo.InvariantCulture); break;
                    case "40": knots.Add(D(v)); break;
                    case "41": weights.Add(D(v)); break;
                    case "10": case "20": case "30": coords.Add(D(v)); break;
                }
            }

            var points = new List<CadPoint3>();
            for (var k = 0; k + 2 < coords.Count; k += 3)
            {
                points.Add(new CadPoint3(coords[k], coords[k + 1], coords[k + 2]));
            }

            if (handle is not null)
            {
                result.TryAdd(handle, new RawSpline(flags, degree, knots, weights, points));
            }
        }

        return result;
    }

    private static List<CadSpline> CadSplines(CadDocument document) => document.Entities.OfType<CadSpline>().ToList();

    private static double D(string v) => double.Parse(v, NumberStyles.Float, CultureInfo.InvariantCulture);

    private static double Dist(double ax, double ay, double bx, double by) => Math.Sqrt(((ax - bx) * (ax - bx)) + ((ay - by) * (ay - by)));

    /// <summary>Usmjerena udaljenost: najveća udaljenost točke iz <paramref name="from"/> do poligona <paramref name="to"/>.</summary>
    private static double Directed(List<(double X, double Y)> from, List<(double X, double Y)> to, bool closed)
    {
        var worst = 0.0;
        var segments = closed ? to.Count : to.Count - 1;
        foreach (var (px, py) in from)
        {
            var best = double.MaxValue;
            for (var i = 0; i < segments; i++)
            {
                var (ax, ay) = to[i];
                var (bx, by) = to[(i + 1) % to.Count];
                var dx = bx - ax;
                var dy = by - ay;
                var len2 = (dx * dx) + (dy * dy);
                var t = len2 == 0 ? 0 : Math.Clamp((((px - ax) * dx) + ((py - ay) * dy)) / len2, 0, 1);
                best = Math.Min(best, Dist(px, py, ax + (t * dx), ay + (t * dy)));
            }

            worst = Math.Max(worst, best);
        }

        return worst;
    }

    private static string Inv(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);
}
