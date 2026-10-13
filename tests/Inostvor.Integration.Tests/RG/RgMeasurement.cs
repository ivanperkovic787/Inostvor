using System.Globalization;
using System.Text;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Geometry.Contours;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Integration.Tests.RG;

/// <summary>
/// RG korak A: mjerenje na proročanstvu (docs/design/RG-REGION-PLAN.md §7). Bez RG-a u produkciji:
/// <list type="bullet">
/// <item><c>LUBANJA_sub</c> se uvozi kakav je danas (REGION-i se gube) — „trenutno";</item>
/// <item><c>dwg dopuna/LUBANJA_sub_200x190_no_regions.dxf</c> (vlasnik je REGION-e razložio u AutoCAD-u) — „proročanstvo".</item>
/// </list>
/// Usporedba je KONTURA PO KONTURU (uparivanje 1:1 po sloju i gabaritu, Hausdorff po paru), a petlje SAT-a se
/// prate do nizvodnih kontura ContourBuildera (RG-3b). Brojevi kontura se NE zadaju — mjere se i ispisuju.
/// Računa se jednom i dijeli među testovima.
/// </summary>
internal sealed class RgMeasurement
{
    public const string SubFile = "LUBANJA_sub_200x190.dxf";
    public const string OracleFile = "dwg dopuna/LUBANJA_sub_200x190_no_regions.dxf";

    /// <summary>Gabarit uparenih kontura (plan §7).</summary>
    public const double PairBoundsTolerance = 0.01;

    /// <summary>Hausdorff za konture bez splinea (plan §7).</summary>
    public const double LineArcHausdorff = 0.01;

    /// <summary>Podudaranje vrha SAT-a i kraja segmenta (izmjerena odstupanja su reda 1e-11).</summary>
    public const double VertexTolerance = 1e-6;

    /// <summary>Korak uzorkovanja segmenata za Hausdorff [mm].</summary>
    public const double SampleStep = 0.05;

    /// <summary>Artefakt koji postoji samo u LUBANJA_sub (vlasnik: višak geometrije) — izmjereno u inventuri.</summary>
    public static readonly Point2 ArtifactCenter = new(-9.013327659668675, -57.59847871261673);

    public const double ArtifactRadius = 0.75;

    private static readonly Lazy<RgMeasurement> Instance = new(Compute);

    private RgMeasurement()
    {
    }

    public static RgMeasurement Value => Instance.Value;

    public ImportResult Current { get; private set; } = null!;

    public ImportResult Oracle { get; private set; } = null!;

    public IReadOnlyList<Contour> CurrentContours { get; private set; } = [];

    public IReadOnlyList<Contour> OracleContours { get; private set; } = [];

    public List<RgLoop> Loops { get; } = [];

    public Contour? ArtifactContour { get; private set; }

    public int ArtifactCandidates { get; private set; }

    public List<string> ArtifactFailures { get; } = [];

    public List<RgPair> Pairs { get; } = [];

    public List<string> PairFailures { get; } = [];

    public List<RgLoopTrace> Traces { get; } = [];

    public List<string> TraceFailures { get; } = [];

    public List<Contour> RingContours { get; } = [];

    public List<string> RingFailures { get; } = [];

    public string Report { get; private set; } = "";

    public static string ReportPath => Path.Combine(AppContext.BaseDirectory, "rg-korak-a-mjerenje.txt");

    private static RgMeasurement Compute()
    {
        var m = new RgMeasurement();
        m.Current = IntegrationChain.ImportFile(IntegrationChain.ByVendor(SubFile));
        m.Oracle = IntegrationChain.ImportFile(IntegrationChain.ByVendor(OracleFile));
        if (!m.Current.Success || !m.Oracle.Success)
        {
            throw new InvalidOperationException("Uvoz nije uspio: " + m.Current.Error + " / " + m.Oracle.Error);
        }

        // RG-D (izmjena B, namjerna): od koraka D uvoz sadrži i petlje REGION-a (na kraju). Mjerenje koraka A ostaje
        // mjerenje stanja BEZ REGION-a — njihovi entiteti se izuzimaju; ostali entiteti su bajt-identični (RgScannerTests).
        m.CurrentContours = Build(m.Current.Entities.Where(e => !string.Equals(e.SourceType, "REGION", StringComparison.Ordinal)).ToList());
        m.OracleContours = Build(m.Oracle.Entities);

        foreach (var region in RgSatReference.ReadRegions(IntegrationChain.ByVendor(SubFile)))
        {
            m.Loops.Add(RgSatBody.Parse(region.DecodedLines()).ReadLoop(region.Handle, region.Layer, m.Current.UnitScaleToMm));
        }

        m.FindArtifact();
        m.PairContours();
        m.TraceLoops();
        m.FindRing();
        m.Report = m.BuildReport();
        File.WriteAllText(ReportPath, m.Report, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return m;
    }

    internal static IReadOnlyList<Contour> Build(IReadOnlyList<ImportedEntity> entities)
    {
        var built = new ContourBuilder().Build(entities, ContourBuildSettings.Default);
        return new ContourClassifier().Classify(built.Contours);
    }

    // ---- artefakt ----

    private void FindArtifact()
    {
        var circles = Current.Entities.Where(e => string.Equals(e.SourceType, "CIRCLE", StringComparison.Ordinal)).ToList();
        if (circles.Count != 1)
        {
            ArtifactFailures.Add(Inv($"očekivan točno 1 CIRCLE u {SubFile}, nađeno {circles.Count}"));
            return;
        }

        if (circles[0].Segments[0] is not ArcSeg arc
            || arc.Center.DistanceTo(ArtifactCenter) > 1e-6
            || Math.Abs(arc.Radius - ArtifactRadius) > 1e-9)
        {
            ArtifactFailures.Add("CIRCLE nije izmjereni artefakt (središte/polumjer).");
            return;
        }

        var index = StartPointIndex(CurrentContours);
        var ids = index.Find(arc.StartPoint, VertexTolerance).Select(h => h.ContourId).Distinct().ToList();
        if (ids.Count != 1)
        {
            ArtifactFailures.Add(Inv($"artefakt pripada {ids.Count} kontura (očekivano 1)"));
            return;
        }

        ArtifactContour = CurrentContours.Single(c => c.Id == ids[0]);
        ArtifactCandidates = Candidates(ArtifactContour).Count;
        if (ArtifactCandidates != 0)
        {
            ArtifactFailures.Add(Inv($"artefakt ima {ArtifactCandidates} kandidata u proročanstvu (očekivano 0)"));
        }
    }

    // ---- uparivanje kontura (RG-3) ----

    private List<Contour> Candidates(Contour c)
        => OracleContours
            .Where(o => string.Equals(o.Layer, c.Layer, StringComparison.Ordinal) && BoundsMatch(o.Bounds, c.Bounds, PairBoundsTolerance))
            .ToList();

    private void PairContours()
    {
        var used = new HashSet<int>();
        foreach (var c in CurrentContours)
        {
            if (ArtifactContour is not null && c.Id == ArtifactContour.Id)
            {
                continue;
            }

            var candidates = Candidates(c);
            if (candidates.Count != 1)
            {
                PairFailures.Add(Inv($"trenutna kontura {c.Id} ({c.Kind}, sloj {c.Layer}): {candidates.Count} kandidata (očekivano 1)"));
                continue;
            }

            var o = candidates[0];
            if (!used.Add(o.Id))
            {
                PairFailures.Add(Inv($"kontura proročanstva {o.Id} uparena više puta"));
                continue;
            }

            var h = Hausdorff(c, o, SampleStep);
            Pairs.Add(new RgPair(c, o, h));
            if (h > LineArcHausdorff)
            {
                PairFailures.Add(Inv($"par {c.Id}↔{o.Id}: Hausdorff {h:0.######} mm > {LineArcHausdorff}"));
            }
        }
    }

    // ---- sljedivost petlji (RG-3b) ----

    private void TraceLoops()
    {
        var index = StartPointIndex(OracleContours);
        var byId = OracleContours.ToDictionary(c => c.Id);
        var owner = new Dictionary<int, string>();

        foreach (var loop in Loops)
        {
            var label = "REGION " + loop.Handle;
            var contourIds = new HashSet<int>();
            var missing = 0;
            foreach (var e in loop.Edges)
            {
                var hits = index.Find(e.Start, VertexTolerance);
                if (hits.Count == 0)
                {
                    missing++;
                }

                foreach (var hit in hits)
                {
                    contourIds.Add(hit.ContourId);
                }
            }

            if (missing > 0 || contourIds.Count != 1)
            {
                TraceFailures.Add(Inv($"{label}: vrhova bez konture {missing}, kontura {contourIds.Count} (očekivano 0 i 1)"));
                Traces.Add(RgLoopTrace.Failed(loop));
                continue;
            }

            var contour = byId[contourIds.Single()];
            if (!owner.TryAdd(contour.Id, loop.Handle))
            {
                TraceFailures.Add(Inv($"{label}: kontura {contour.Id} već pripada REGION-u {owner[contour.Id]}"));
            }

            Traces.Add(Trace(loop, contour, label));
        }

        // Konture proročanstva koje nisu uparene s trenutnima moraju biti TOČNO konture petlji.
        var paired = Pairs.Select(p => p.Oracle.Id).ToHashSet();
        var regionContours = OracleContours.Where(o => !paired.Contains(o.Id)).Select(o => o.Id).ToHashSet();
        var traced = owner.Keys.ToHashSet();
        foreach (var extra in regionContours.Except(traced).Order())
        {
            TraceFailures.Add(Inv($"kontura proročanstva {extra} ({byId[extra].Kind}) nije ni uparena ni petlja REGION-a"));
        }

        foreach (var extra in traced.Except(regionContours).Order())
        {
            TraceFailures.Add(Inv($"kontura proročanstva {extra} je i uparena s trenutnom i petlja REGION-a"));
        }
    }

    private RgLoopTrace Trace(RgLoop loop, Contour contour, string label)
    {
        var n = loop.Edges.Count;
        var m = contour.SegmentCount;
        var vertexIndex = new RgPointIndex<int>();
        foreach (var e in loop.Edges)
        {
            vertexIndex.Add(e.Start, e.StartVertex);
        }

        var sequence = new List<(int Vertex, int Segment)>();
        for (var j = 0; j < m; j++)
        {
            var vertices = vertexIndex.Find(contour.Polyline[j].StartPoint, VertexTolerance).Distinct().ToList();
            if (vertices.Count > 1)
            {
                TraceFailures.Add(Inv($"{label}: dvosmislen vrh na segmentu {j}"));
                return RgLoopTrace.Failed(loop, contour);
            }

            if (vertices.Count == 1)
            {
                sequence.Add((vertices[0], j));
            }
        }

        if (sequence.Count != n)
        {
            TraceFailures.Add(Inv($"{label}: kontura {contour.Id} prolazi kroz {sequence.Count} vrhova, petlja ima {n}"));
            return RgLoopTrace.Failed(loop, contour);
        }

        var cycle = loop.Edges.Select(e => e.StartVertex).ToList();
        var p = cycle.IndexOf(sequence[0].Vertex);
        var forward = Enumerable.Range(0, n).All(k => sequence[k].Vertex == cycle[(p + k) % n]);
        var backward = Enumerable.Range(0, n).All(k => sequence[k].Vertex == cycle[((p - k) % n + n) % n]);
        if (!forward && !backward)
        {
            TraceFailures.Add(Inv($"{label}: redoslijed vrhova u konturi {contour.Id} nije redoslijed petlje"));
            return RgLoopTrace.Failed(loop, contour);
        }

        int straight = 0, ellipse = 0, intcurve = 0, intMin = int.MaxValue, intMax = 0;
        for (var k = 0; k < n; k++)
        {
            var from = sequence[k].Segment;
            var to = sequence[(k + 1) % n].Segment;
            var count = n == 1 ? m : ((to - from) % m + m) % m;
            var edge = forward ? loop.Edges[(p + k) % n] : loop.Edges[((p - k - 1) % n + n) % n];
            var first = contour.Polyline[from];
            switch (edge.CurveType)
            {
                case "straight-curve" when count == 1 && first is LineSeg:
                    straight++;
                    break;
                case "ellipse-curve" when count == 1 && first is ArcSeg:
                    ellipse++;
                    break;
                case "intcurve-curve" when count >= 1:
                    intcurve++;
                    intMin = Math.Min(intMin, count);
                    intMax = Math.Max(intMax, count);
                    break;
                default:
                    TraceFailures.Add(Inv($"{label}: rub {edge.CurveType} dao {count} segment(a) tipa {first.GetType().Name}"));
                    break;
            }
        }

        return new RgLoopTrace(loop, contour, forward, straight, ellipse, intcurve, intcurve == 0 ? 0 : intMin, intMax, true);
    }

    // ---- prsten (RG-4) ----

    private void FindRing()
    {
        var index = StartPointIndex(OracleContours);
        var ids = Oracle.Entities
            .Where(e => string.Equals(e.SourceType, "ELLIPSE", StringComparison.Ordinal))
            .SelectMany(e => e.Segments)
            .SelectMany(s => index.Find(s.StartPoint, VertexTolerance))
            .Select(h => h.ContourId)
            .ToHashSet();
        RingContours.AddRange(OracleContours.Where(c => ids.Contains(c.Id)));
        if (RingContours.Count == 0)
        {
            RingFailures.Add("u proročanstvu nije nađena nijedna kontura prstena (ELLIPSE)");
        }

        foreach (var c in RingContours.Where(c => c.Kind != ContourKind.Hole))
        {
            RingFailures.Add(Inv($"kontura prstena {c.Id} u proročanstvu je {c.Kind}, očekivano Hole (rupa u masci)"));
        }
    }

    // ---- izvještaj ----

    private string BuildReport()
    {
        var sb = new StringBuilder();
        sb.Append("RG korak A — mjerenje (docs/design/RG-REGION-PLAN.md §7)\n\n");
        Counts(sb, "TRENUTNO (" + SubFile + ", bez REGION entiteta)", CurrentContours);
        Counts(sb, "PROROČANSTVO (" + OracleFile + ")", OracleContours);

        sb.Append(Inv($"Artefakt: kontura {ArtifactContour?.Id.ToString(CultureInfo.InvariantCulture) ?? "-"}, kandidata u proročanstvu {ArtifactCandidates}\n\n"));

        sb.Append("UPARENI PAROVI (trenutna ↔ proročanstvo), Hausdorff [mm]\n");
        sb.Append("trenutna\tklasa\tseg\tproročanstvo\tklasa\tseg\tsloj\tHausdorff\n");
        foreach (var p in Pairs)
        {
            sb.Append(Inv($"{p.Current.Id}\t{p.Current.Kind}\t{p.Current.SegmentCount}\t{p.Oracle.Id}\t{p.Oracle.Kind}\t{p.Oracle.SegmentCount}\t{p.Current.Layer}\t{p.Hausdorff:0.000000000}\n"));
        }

        sb.Append("\nRG-3b PETLJE → KONTURE PROROČANSTVA\n");
        sb.Append("REGION\tsloj\tnz\trubova(S/E/I)\tkontura\tklasa\tseg\tsmjer\tseg po intcurve (min-max)\tstatus\n");
        foreach (var t in Traces)
        {
            var edges = t.Loop.Edges;
            var s = edges.Count(e => e.CurveType == "straight-curve");
            var el = edges.Count(e => e.CurveType == "ellipse-curve");
            var ic = edges.Count(e => e.CurveType == "intcurve-curve");
            sb.Append(Inv($"{t.Loop.Handle}\t{t.Loop.Layer}\t{t.Loop.NormalZ}\t{edges.Count}({s}/{el}/{ic})\t{t.Contour?.Id.ToString(CultureInfo.InvariantCulture) ?? "-"}\t{t.Contour?.Kind.ToString() ?? "-"}\t{t.Contour?.SegmentCount ?? 0}\t{(t.Forward ? "isti" : "obrnut")}\t{t.IntcurveMin}-{t.IntcurveMax}\t{(t.Ok ? "OK" : "PAD")}\n"));
        }

        sb.Append("\nRG-4 PRSTEN U PROROČANSTVU\n");
        var pairByOracle = Pairs.ToDictionary(p => p.Oracle.Id);
        foreach (var c in RingContours)
        {
            var before = pairByOracle.TryGetValue(c.Id, out var pair) ? pair.Current.Kind.ToString() : "-";
            sb.Append(Inv($"kontura {c.Id}: proročanstvo {c.Kind}, trenutno {before}, seg {c.SegmentCount}\n"));
        }

        sb.Append("\nPADOVI\n");
        foreach (var f in ArtifactFailures.Concat(PairFailures).Concat(TraceFailures).Concat(RingFailures))
        {
            sb.Append(f).Append('\n');
        }

        return sb.ToString();
    }

    private static void Counts(StringBuilder sb, string title, IReadOnlyList<Contour> contours)
    {
        sb.Append(title).Append('\n');
        sb.Append(Inv($"ukupno {contours.Count}: vanjske {contours.Count(c => c.Kind == ContourKind.Outer)}, rupe {contours.Count(c => c.Kind == ContourKind.Hole)}, otvorene {contours.Count(c => c.Kind == ContourKind.Open)}\n"));
        foreach (var g in contours.GroupBy(c => (c.Layer, c.Kind)).OrderBy(g => g.Key.Layer, StringComparer.Ordinal).ThenBy(g => g.Key.Kind))
        {
            sb.Append(Inv($"  sloj {g.Key.Layer}\t{g.Key.Kind}\t{g.Count()}\n"));
        }

        sb.Append('\n');
    }

    // ---- geometrija ----

    internal static RgPointIndex<(int ContourId, int Segment)> StartPointIndex(IReadOnlyList<Contour> contours)
    {
        var index = new RgPointIndex<(int ContourId, int Segment)>();
        foreach (var c in contours)
        {
            for (var j = 0; j < c.SegmentCount; j++)
            {
                index.Add(c.Polyline[j].StartPoint, (c.Id, j));
            }
        }

        return index;
    }

    public static bool BoundsMatch(Aabb a, Aabb b, double tolerance)
        => Math.Abs(a.MinX - b.MinX) <= tolerance && Math.Abs(a.MinY - b.MinY) <= tolerance
            && Math.Abs(a.MaxX - b.MaxX) <= tolerance && Math.Abs(a.MaxY - b.MaxY) <= tolerance;

    /// <summary>Dvosmjerni Hausdorff na uzorcima segmenata (korak ≤ <paramref name="step"/>), udaljenost do segmenata druge konture.</summary>
    public static double Hausdorff(Contour a, Contour b, double step) => Math.Max(Directed(a, b, step), Directed(b, a, step));

    private static double Directed(Contour from, Contour to, double step)
    {
        var worst = 0.0;
        for (var i = 0; i < from.SegmentCount; i++)
        {
            var segment = from.Polyline[i];
            var samples = Math.Max(1, (int)Math.Ceiling(segment.Length / step));
            for (var k = 0; k <= samples; k++)
            {
                var point = segment.PointAt(k / (double)samples);
                var best = double.MaxValue;
                for (var j = 0; j < to.SegmentCount && best > worst; j++)
                {
                    best = Math.Min(best, to.Polyline[j].ClosestPoint(point).DistanceTo(point));
                }

                worst = Math.Max(worst, best);
            }
        }

        return worst;
    }

    private static string Inv(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);
}

internal sealed record RgPair(Contour Current, Contour Oracle, double Hausdorff);

internal sealed record RgLoopTrace(RgLoop Loop, Contour? Contour, bool Forward, int Straight, int Ellipse, int Intcurve, int IntcurveMin, int IntcurveMax, bool Ok)
{
    public static RgLoopTrace Failed(RgLoop loop, Contour? contour = null) => new(loop, contour, true, 0, 0, 0, 0, 0, false);
}

/// <summary>Jednostavan prostorni indeks točaka (ćelija 1e-3 mm, pretraga 3×3) za podudaranje unutar male tolerancije.</summary>
internal sealed class RgPointIndex<T>
{
    private const double Cell = 1e-3;
    private readonly Dictionary<(long, long), List<(Point2 Point, T Value)>> _cells = new();

    public void Add(Point2 point, T value)
    {
        var key = Key(point);
        if (!_cells.TryGetValue(key, out var list))
        {
            list = [];
            _cells[key] = list;
        }

        list.Add((point, value));
    }

    public List<T> Find(Point2 point, double tolerance)
    {
        var (cx, cy) = Key(point);
        var result = new List<T>();
        for (var dx = -1L; dx <= 1; dx++)
        {
            for (var dy = -1L; dy <= 1; dy++)
            {
                if (_cells.TryGetValue((cx + dx, cy + dy), out var list))
                {
                    result.AddRange(list.Where(e => e.Point.DistanceTo(point) <= tolerance).Select(e => e.Value));
                }
            }
        }

        return result;
    }

    private static (long, long) Key(Point2 p) => ((long)Math.Floor(p.X / Cell), (long)Math.Floor(p.Y / Cell));
}
