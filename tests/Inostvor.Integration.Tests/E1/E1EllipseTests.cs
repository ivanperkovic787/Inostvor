using System.Globalization;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Geometry.Contours;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;
using Xunit.Abstractions;

namespace Inostvor.Integration.Tests.E1;

/// <summary>
/// E1 (docs/design/E1-ELIPSA-PLAN.md): eliptični lukovi na STVARNIM proizvodnim datotekama. Referenca su SIROVI DXF
/// kodovi (10/20 središte, 11/21 velika os, 40 omjer, 41/42 PARAMETRI), povezani s uvezenim entitetom preko handlea.
/// <list type="bullet">
/// <item>T-E2 — čuvar koji ODBACUJE staru geometriju (u koraku A bio je karakterizacija; obrnut u koraku B).</item>
/// <item>T-E3 / T-E3b — ispravna semantika: krajevi luka na parametru iz DXF-a i nijedan kraj luka bez susjeda
/// (crveni u koraku A, prije ispravka).</item>
/// </list>
/// </summary>
public sealed class E1EllipseTests
{
    private const double PointTolerance = 1e-9;
    private const double NeighbourTolerance = 1e-6;

    private readonly ITestOutputHelper _output;

    public E1EllipseTests(ITestOutputHelper output) => _output = output;

    // ---- T-E2 (korak B: čuvar — B, namjerna inverzija karakterizacije iz koraka A) ----

    /// <summary>
    /// Čuvar: stara pogrešna geometrija („polarni kut korišten kao parametar") se NE smije vratiti. Krajevi svakog luka
    /// moraju biti > 1 mm od stare formule i na ispravnom parametru iz DXF-a. U koraku A ovaj test je bilježio staru
    /// geometriju (krajevi = stara formula); obrnut je u koraku B — pogrešan rezultat nikad nije trajno očekivanje.
    /// </summary>
    [Fact]
    public void T_E2_Cuvar_StaraGeometrijaSeNeVraca()
    {
        var arcs = Arcs("sub_93x51.dxf");
        arcs.Count.ShouldBe(8, "inventura E1: 8 uvezenih eliptičnih lukova izvan osi");
        foreach (var arc in arcs)
        {
            Distance(arc.ActualStart, arc.Raw.PointAt(arc.Raw.PolarAsParameter(arc.Raw.StartParameter))).ShouldBeGreaterThan(1.0, arc.Handle);
            Distance(arc.ActualEnd, arc.Raw.PointAt(arc.Raw.PolarAsParameter(arc.Raw.EndParameter))).ShouldBeGreaterThan(1.0, arc.Handle);
            Distance(arc.ActualStart, arc.Raw.PointAt(arc.Raw.StartParameter)).ShouldBeLessThan(PointTolerance, arc.Handle);
            Distance(arc.ActualEnd, arc.Raw.PointAt(arc.Raw.EndParameter)).ShouldBeLessThan(PointTolerance, arc.Handle);
        }
    }

    // ---- T-E3 / T-E3b (crveno do ispravka) ----

    [Fact]
    public void T_E3_Sub93x51_KrajeviLukaNaParametruIZatvaraju() => AssertCorrectArcs("sub_93x51.dxf");

    /// <summary>Druga proizvodna datoteka — obvezni zaseban slučaj (vlasnik, E1).</summary>
    [Fact]
    public void T_E3b_LubanjaSub_KrajeviLukaNaParametruIZatvaraju() => AssertCorrectArcs("LUBANJA_sub_200x190.dxf");

    private void AssertCorrectArcs(string file)
    {
        var import = IntegrationChain.ImportFile(IntegrationChain.ByVendor(file));
        import.Success.ShouldBeTrue(import.Error);
        var arcs = Arcs(file, import);
        arcs.Count.ShouldBe(8, "inventura E1: 8 uvezenih eliptičnih lukova izvan osi u " + file);

        // Krajevi susjedne geometrije (sve osim elipsa).
        var neighbours = import.Entities
            .Where(e => !string.Equals(e.SourceType, "ELLIPSE", StringComparison.Ordinal))
            .SelectMany(e => e.Segments)
            .SelectMany(s => new[] { s.StartPoint, s.EndPoint })
            .ToList();

        // Izmjereno, ne zadano (hipoteza 16 → 0 se NE pretpostavlja).
        var built = new ContourBuilder().Build(import.Entities, ContourBuildSettings.Default);
        var contours = new ContourClassifier().Classify(built.Contours);
        _output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{file}: kontura {contours.Count}, otvorenih {contours.Count(c => c.Kind == ContourKind.Open)}, rupa {contours.Count(c => c.Kind == ContourKind.Hole)}"));

        var failures = new List<string>();
        foreach (var arc in arcs)
        {
            var start = arc.Raw.PointAt(arc.Raw.StartParameter);
            var end = arc.Raw.PointAt(arc.Raw.EndParameter);
            Check(failures, arc.Handle, "početak na parametru 41", Distance(arc.ActualStart, start), PointTolerance);
            Check(failures, arc.Handle, "kraj na parametru 42", Distance(arc.ActualEnd, end), PointTolerance);
            Check(failures, arc.Handle, "početak ima susjeda", neighbours.Min(p => Distance(arc.ActualStart, p)), NeighbourTolerance);
            Check(failures, arc.Handle, "kraj ima susjeda", neighbours.Min(p => Distance(arc.ActualEnd, p)), NeighbourTolerance);
        }

        failures.ShouldBeEmpty(file + ":\n" + string.Join("\n", failures));
    }

    private static void Check(List<string> failures, string handle, string what, double distance, double tolerance)
    {
        if (distance > tolerance)
        {
            failures.Add(string.Create(CultureInfo.InvariantCulture, $"ELLIPSE {handle}: {what} — odstupanje {distance:0.######} mm"));
        }
    }

    // ---- podaci ----

    private sealed record Arc(string Handle, RawEllipse Raw, Point2 ActualStart, Point2 ActualEnd);

    private static List<Arc> Arcs(string file) => Arcs(file, IntegrationChain.ImportFile(IntegrationChain.ByVendor(file)));

    /// <summary>Uvezeni ELLIPSE entiteti (izravno u modelskom prostoru) uz sirove podatke istog handlea, samo lukovi izvan osi.</summary>
    private static List<Arc> Arcs(string file, ImportResult import)
    {
        import.Success.ShouldBeTrue(import.Error);
        var raw = RawEllipse.ReadAll(IntegrationChain.ByVendor(file), import.UnitScaleToMm);
        return import.Entities
            .Where(e => string.Equals(e.SourceType, "ELLIPSE", StringComparison.Ordinal) && e.Handle is not null)
            .Select(e => new Arc(e.Handle!, raw[e.Handle!], e.Segments[0].StartPoint, e.Segments[^1].EndPoint))
            .Where(a => !a.Raw.IsFull && (!RawEllipse.OnAxis(a.Raw.StartParameter) || !RawEllipse.OnAxis(a.Raw.EndParameter)))
            .ToList();
    }

    private static double Distance(Point2 a, Point2 b) => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));

    /// <summary>Sirova ELLIPSE iz DXF teksta (WCS, normala +Z u ovim datotekama), u mm prema mjerilu uvoza.</summary>
    private sealed record RawEllipse(double Cx, double Cy, double MajorX, double MajorY, double Ratio, double StartParameter, double EndParameter, double Scale)
    {
        private double A => Math.Sqrt((MajorX * MajorX) + (MajorY * MajorY));

        private double B => A * Ratio;

        public bool IsFull => Math.Abs(Math.Abs(EndParameter - StartParameter) - (2 * Math.PI)) < 1e-9 || Math.Abs(EndParameter - StartParameter) < 1e-12;

        /// <summary>Točka elipse za PARAMETAR t (definicija DXF-a), u mm.</summary>
        public Point2 PointAt(double t)
        {
            var rotation = Math.Atan2(MajorY, MajorX);
            var x = A * Math.Cos(t);
            var y = B * Math.Sin(t);
            return new Point2(
                (Cx + (x * Math.Cos(rotation)) - (y * Math.Sin(rotation))) * Scale,
                (Cy + (x * Math.Sin(rotation)) + (y * Math.Cos(rotation))) * Scale);
        }

        /// <summary>Stara (pogrešna) semantika: polarni kut točke t korišten kao da je parametar.</summary>
        public double PolarAsParameter(double t) => Math.Atan2(B * Math.Sin(t), A * Math.Cos(t));

        public static bool OnAxis(double parameter)
        {
            var quarter = parameter / (Math.PI / 2);
            return Math.Abs(quarter - Math.Round(quarter)) < 1e-9;
        }

        public static Dictionary<string, RawEllipse> ReadAll(string path, double scale)
        {
            var lines = File.ReadAllLines(path).Select(l => l.Trim()).ToArray();
            var result = new Dictionary<string, RawEllipse>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i + 1 < lines.Length; i++)
            {
                if (!string.Equals(lines[i], "0", StringComparison.Ordinal) || !string.Equals(lines[i + 1], "ELLIPSE", StringComparison.Ordinal))
                {
                    continue;
                }

                var codes = new Dictionary<string, string>(StringComparer.Ordinal);
                for (var j = i + 2; j + 1 < lines.Length && !string.Equals(lines[j], "0", StringComparison.Ordinal); j += 2)
                {
                    codes.TryAdd(lines[j], lines[j + 1]);
                }

                double D(string code, double fallback) => codes.TryGetValue(code, out var v)
                    ? double.Parse(v, NumberStyles.Float, CultureInfo.InvariantCulture)
                    : fallback;

                result[codes["5"]] = new RawEllipse(D("10", 0), D("20", 0), D("11", 0), D("21", 0), D("40", 1), D("41", 0), D("42", 2 * Math.PI), scale);
            }

            return result;
        }
    }
}
