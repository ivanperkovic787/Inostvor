// =====================================================================================================
// R3 P-A (docs/design/R3-DWG-PLAN.md §12.3): SAMO mjerenje, bez produkcijskog koda.
// Pitanje: kojim cikličkim pomakom s kontrolnih točaka DWG periodičnog zapisa (n cp, n+1 čvorova, ACadSharp 3.8.0)
// periodično proširenje daje ISTU krivulju kao sirovi DXF istog crteža, u ISTOM parametru?
//
// Proširenje (kandidat s): Q[i] = P[(i+s) mod n], w'[i] = w[(i+s) mod n], i = 0 … n+p−1;
//                          E[j] = t[(j−p) mod n] + floor((j−p)/n)·T, j = 0 … n+2p, T = t[n] − t[0]; domena [E[p], E[n+p]].
// Referenca: sirovi DXF (kodovi 40/41/10/20/30/71), standardni NURBS, domena [K[p], K[m]].
// Usporedba: 10 000 jednoliko raspoređenih u (s krajevima), max |C_s(u) − R(u)|; prag 1e-9 · dijagonala gabarita R.
// P-A (prvi prolaz, kriterij „isti s za sve uzorke") → NEODLUČEN (§12.10).
// P-A2 (ZAMRZNUT prije mjerenja, §12.11): za SVAKI uzorak prolazi točno jedan s i on je jednak (n − p) mod n. Inače NEODLUČEN.
// Vlastiti de Boor ovdje je SAMO mjerni (homogene koordinate), ne produkcijski.
// Izvornici se samo čitaju; SHA-256 prije i poslije.
// =====================================================================================================
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

if (args.Length < 1)
{
    Console.WriteLine("Uporaba: dotnet run --project spikes\\R3PA-PeriodicAlignment -c Release -- <mapa s uzorcima>");
    return 2;
}

var folder = Path.GetFullPath(args[0]);
// Uzorci: argumenti nakon mape; bez njih S1 i S2.
// P-B0: opcija --json=<putanja> zapisuje sirove DWG nizove (ACadSharp) kao fiksturu za .NET testove.
var jsonOut = args.Skip(1).FirstOrDefault(a => a.StartsWith("--json=", StringComparison.Ordinal))?["--json=".Length..];
var sampleArgs = args.Skip(1).Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToArray();
string[] samples = sampleArgs.Length > 0 ? sampleArgs : ["S1_Closed", "S2_rational"];
var dwgFixture = new SortedDictionary<string, object>(StringComparer.Ordinal);
const int SampleCount = 10_000;
const double RelativeTolerance = 1e-9;

var outDir = Path.Combine(AppContext.BaseDirectory, "izlaz", DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
var projectDir = FindProjectDir(AppContext.BaseDirectory);
if (projectDir is not null)
{
    outDir = Path.Combine(projectDir, "izlaz", DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
}

Directory.CreateDirectory(outDir);
var report = new StringBuilder();
report.AppendLine("# R3 P-A2 — poravnanje periodičnog splinea, zamrznuti kriterij s = (n − p) mod n (strojno generirano)");
report.AppendLine();
report.AppendLine($"- ACadSharp: {typeof(CadDocument).Assembly.GetName().Version}");
report.AppendLine($"- Metoda: ciklički pomak s ∈ 0 … n−1, periodično proširenje, {SampleCount} jednoliko raspoređenih u, prag {RelativeTolerance:0E+0} · dijagonala gabarita");
report.AppendLine();

var acceptedPerSample = new Dictionary<string, List<int>>();
var expectedPerSample = new Dictionary<string, int>();
var undecidedReasons = new List<string>();

foreach (var name in samples)
{
    var dwgPath = Path.Combine(folder, name + ".dwg");
    var dxfPath = Path.Combine(folder, name + ".dxf");
    report.AppendLine($"## {name}");
    report.AppendLine();
    if (!File.Exists(dwgPath) || !File.Exists(dxfPath))
    {
        undecidedReasons.Add($"{name}: nedostaje DWG ili DXF");
        report.AppendLine("Nedostaje DWG ili DXF.");
        continue;
    }

    var shaDwg = Sha(dwgPath);
    var shaDxf = Sha(dxfPath);

    var doc = DwgReader.Read(dwgPath, (_, _) => { });
    var dwgSplines = doc.Entities.OfType<Spline>().ToList();
    var raw = RawSplines(dxfPath);
    if (dwgSplines.Count != 1 || raw.Count != 1)
    {
        undecidedReasons.Add($"{name}: očekivan točno jedan SPLINE (DWG {dwgSplines.Count}, DXF {raw.Count})");
        report.AppendLine($"Očekivan točno jedan SPLINE (DWG {dwgSplines.Count}, DXF {raw.Count}).");
        continue;
    }

    var s = dwgSplines[0];
    var p = Convert.ToInt32(s.Degree, CultureInfo.InvariantCulture);
    var P = s.ControlPoints.Select(c => (c.X, c.Y, c.Z)).ToArray();
    var n = P.Length;
    var t = s.Knots.ToArray();
    var w = s.Weights.Count == n ? s.Weights.ToArray() : Enumerable.Repeat(1.0, n).ToArray();

    report.AppendLine("### DWG (ACadSharp, sirovo)");
    report.AppendLine();
    report.AppendLine($"- Handle {s.Handle:X}; Flags={s.Flags}; Flags1={s.Flags1}; IsClosed={s.IsClosed}; IsPeriodic={s.IsPeriodic}; stupanj={p}");
    report.AppendLine($"- cp={n}, čvorova={t.Length}, težina={s.Weights.Count}; raspon parametra t[0] … t[n] = {(t.Length > 0 ? t[0] : double.NaN):R} … {(t.Length > n ? t[n] : double.NaN):R}");
    report.AppendLine($"- čvorovi: {string.Join(" ", t.Select(k => k.ToString("R", CultureInfo.InvariantCulture)))}");
    for (var i = 0; i < n; i++)
    {
        report.AppendLine($"  - P{i} = ({P[i].X:R}, {P[i].Y:R}, {P[i].Z:R}), w = {w[i]:R}");
    }

    dwgFixture[name] = new
    {
        dwg = Path.GetFileName(dwgPath),
        dwgSha256 = shaDwg,
        acadVersion = doc.Header.Version.ToString(),
        handle = s.Handle.ToString("X", CultureInfo.InvariantCulture),
        flags = s.Flags.ToString(),
        isClosed = s.IsClosed,
        isPeriodic = s.IsPeriodic,
        degree = p,
        knots = t,
        controlPoints = P.Select(c => new[] { c.X, c.Y, c.Z }).ToArray(),
        weights = s.Weights.ToArray(),
    };

    var r = raw.Values.Single();
    report.AppendLine();
    report.AppendLine("### DXF (sirovo)");
    report.AppendLine();
    report.AppendLine($"- 70={r.Flags}; stupanj={r.Degree}; cp={r.Points.Length}; čvorova={r.Knots.Length}; težina={r.Weights.Length}; domena K[p] … K[m] = {r.Knots[r.Degree]:R} … {r.Knots[r.Points.Length]:R}");
    report.AppendLine();

    if (t.Length != n + 1 || r.Degree != p || r.Knots.Length != r.Points.Length + r.Degree + 1)
    {
        undecidedReasons.Add($"{name}: oblik podataka nije očekivan (DWG čvorova {t.Length} ≠ n+1={n + 1}, ili DXF nije standardni zapis, ili stupanj različit)");
        report.AppendLine("**Oblik podataka nije očekivan — NEODLUČEN za ovaj uzorak.**");
        report.AppendLine();
        continue;
    }

    var rw = r.Weights.Length == r.Points.Length ? r.Weights : Enumerable.Repeat(1.0, r.Points.Length).ToArray();
    var refStart = r.Knots[p];
    var refEnd = r.Knots[r.Points.Length];
    var T = t[n] - t[0];
    var domainDiff = Math.Max(Math.Abs(refStart - t[0]), Math.Abs(refEnd - t[n]));
    report.AppendLine($"- Domena DWG [{t[0]:R}, {t[n]:R}] prema DXF [{refStart:R}, {refEnd:R}]: max |Δ| = {domainDiff:0.###E+0}");

    var reference = new (double X, double Y, double Z)[SampleCount];
    for (var k = 0; k < SampleCount; k++)
    {
        reference[k] = Evaluate(r.Points, rw, r.Knots, p, refStart + ((refEnd - refStart) * k / (SampleCount - 1)));
    }

    var diag = Math.Sqrt(Sq(reference.Max(q => q.X) - reference.Min(q => q.X)) + Sq(reference.Max(q => q.Y) - reference.Min(q => q.Y)) + Sq(reference.Max(q => q.Z) - reference.Min(q => q.Z)));
    var tolerance = RelativeTolerance * diag;
    report.AppendLine($"- Dijagonala gabarita reference = {diag:R}; prag = {tolerance:0.###E+0}");
    report.AppendLine();
    report.AppendLine("| s | max |C_s(u) − R(u)| | / dijagonala | prolazi |");
    report.AppendLine("|---|---|---|---|");

    // Proširenje čvorova (neovisno o s).
    var E = new double[n + (2 * p) + 1];
    for (var j = 0; j < E.Length; j++)
    {
        var m = j - p;
        var q = (int)Math.Floor((double)m / n);
        E[j] = t[m - (q * n)] + (q * T);
    }

    var accepted = new List<int>();
    var deviations = new List<(int S, double Dev)>();
    for (var shift = 0; shift < n; shift++)
    {
        var Q = new (double X, double Y, double Z)[n + p];
        var W = new double[n + p];
        for (var i = 0; i < n + p; i++)
        {
            Q[i] = P[(i + shift) % n];
            W[i] = w[(i + shift) % n];
        }

        var a = E[p];
        var b = E[n + p];
        var dev = 0.0;
        for (var k = 0; k < SampleCount; k++)
        {
            var c = Evaluate(Q, W, E, p, a + ((b - a) * k / (SampleCount - 1)));
            var rr = reference[k];
            dev = Math.Max(dev, Math.Sqrt(Sq(c.X - rr.X) + Sq(c.Y - rr.Y) + Sq(c.Z - rr.Z)));
        }

        var ok = dev <= tolerance;
        if (ok)
        {
            accepted.Add(shift);
        }

        deviations.Add((shift, dev));
        report.AppendLine($"| {shift} | {dev:0.###E+0} | {dev / diag:0.###E+0} | {(ok ? "DA" : "ne")} |");
    }

    acceptedPerSample[name] = accepted;
    expectedPerSample[name] = ((n - p) % n + n) % n;
    var sorted = deviations.OrderBy(d => d.Dev).ToList();
    report.AppendLine();
    report.AppendLine($"- Ispitano pomaka: {n}; prolaze: {(accepted.Count == 0 ? "nijedan" : string.Join(", ", accepted))}; očekivano (n − p) mod n = {expectedPerSample[name]}");
    report.AppendLine($"- Najbolji s={sorted[0].S}: apsolutno {sorted[0].Dev:0.###E+0}, relativno {sorted[0].Dev / diag:0.###E+0}; sljedeći najbolji s={sorted[1].S}: apsolutno {sorted[1].Dev:0.###E+0}, relativno {sorted[1].Dev / diag:0.###E+0}; omjer {sorted[1].Dev / Math.Max(sorted[0].Dev, double.Epsilon):0.###E+0}");
    report.AppendLine($"- Uzorak prema kriteriju: {(accepted.Count == 1 && accepted[0] == expectedPerSample[name] ? "PROLAZ" : "NE")}");
    report.AppendLine($"- Izvornici nepromijenjeni (SHA-256 prije = poslije): DWG {Sha(dwgPath) == shaDwg}, DXF {Sha(dxfPath) == shaDxf}");
    report.AppendLine();
}

var decided = undecidedReasons.Count == 0
    && acceptedPerSample.Count == samples.Length
    && acceptedPerSample.All(kv => kv.Value.Count == 1 && kv.Value[0] == expectedPerSample[kv.Key]);
report.AppendLine("## Presuda");
report.AppendLine();
report.AppendLine(decided
    ? "**PROLAZ** — za svaki uzorak točno jedan pomak, jednak (n − p) mod n: " + string.Join("; ", acceptedPerSample.Select(kv => $"{kv.Key} s={kv.Value[0]}"))
    : "**NEODLUČEN** — " + string.Join("; ", undecidedReasons.Concat(acceptedPerSample.Select(kv => $"{kv.Key}: prolaze [{string.Join(", ", kv.Value)}], očekivano {expectedPerSample[kv.Key]}"))));
report.AppendLine();
report.AppendLine("Napomena: rezultat vrijedi za ispitane uzorke; potvrđuje konvenciju poravnanja, ne opću ispravnost pretvorbe svih periodičnih splineova.");

if (jsonOut is not null)
{
    var fixture = new
    {
        generator = "spikes/R3PA-PeriodicAlignment (--json)",
        acadSharp = typeof(CadDocument).Assembly.GetName().Version?.ToString(),
        convention = "PeriodicOnePeriod: n control points, n+1 knots t0..tn as returned by ACadSharp; alignment s = (n - p) mod n (P-A2)",
        samples = dwgFixture,
    };
    var json = System.Text.Json.JsonSerializer.Serialize(fixture, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(jsonOut))!);
    File.WriteAllText(jsonOut, json.Replace("\r\n", "\n", StringComparison.Ordinal) + "\n", new UTF8Encoding(false));
    report.AppendLine();
    report.AppendLine("DWG fikstura zapisana: " + Path.GetFullPath(jsonOut));
}

var reportPath = Path.Combine(outDir, "rezultati.md");
File.WriteAllText(reportPath, report.ToString(), new UTF8Encoding(false));
Console.WriteLine(report.ToString());
Console.WriteLine("Rezultati zapisani: " + reportPath);
return decided ? 0 : 1;

// ---------------------------------------------------------------------------------------------------

static (double X, double Y, double Z) Evaluate((double X, double Y, double Z)[] pts, double[] w, double[] knots, int p, double u)
{
    var n = pts.Length;
    var k = p;
    while (k < n - 1 && knots[k + 1] <= u)
    {
        k++;
    }

    var d = new (double X, double Y, double Z, double W)[p + 1];
    for (var j = 0; j <= p; j++)
    {
        var c = pts[j + k - p];
        var ww = w[j + k - p];
        d[j] = (c.X * ww, c.Y * ww, c.Z * ww, ww);
    }

    for (var r = 1; r <= p; r++)
    {
        for (var j = p; j >= r; j--)
        {
            var i = j + k - p;
            var den = knots[i + p - r + 1] - knots[i];
            var alpha = den == 0 ? 0 : (u - knots[i]) / den;
            d[j] = (
                ((1 - alpha) * d[j - 1].X) + (alpha * d[j].X),
                ((1 - alpha) * d[j - 1].Y) + (alpha * d[j].Y),
                ((1 - alpha) * d[j - 1].Z) + (alpha * d[j].Z),
                ((1 - alpha) * d[j - 1].W) + (alpha * d[j].W));
        }
    }

    var h = d[p];
    return (h.X / h.W, h.Y / h.W, h.Z / h.W);
}

static double Sq(double v) => v * v;

static string Sha(string path)
{
    using var stream = File.OpenRead(path);
    return Convert.ToHexString(SHA256.HashData(stream));
}

static string? FindProjectDir(string start)
{
    for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
    {
        if (File.Exists(Path.Combine(dir.FullName, "R3PA-PeriodicAlignment.csproj")))
        {
            return dir.FullName;
        }
    }

    return null;
}

static Dictionary<string, RawSpline> RawSplines(string path)
{
    var lines = File.ReadAllLines(path, Encoding.Latin1);
    var result = new Dictionary<string, RawSpline>(StringComparer.OrdinalIgnoreCase);
    static double D(string v) => double.Parse(v, NumberStyles.Float, CultureInfo.InvariantCulture);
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

        var points = new List<(double X, double Y, double Z)>();
        for (var k = 0; k + 2 < coords.Count; k += 3)
        {
            points.Add((coords[k], coords[k + 1], coords[k + 2]));
        }

        if (handle is not null)
        {
            result.TryAdd(handle, new RawSpline(flags, degree, [.. knots], [.. weights], [.. points]));
        }
    }

    return result;
}

internal sealed record RawSpline(int Flags, int Degree, double[] Knots, double[] Weights, (double X, double Y, double Z)[] Points);
