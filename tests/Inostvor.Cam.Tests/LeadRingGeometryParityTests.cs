using Inostvor.Cam.Leads;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Cam.Tests;

/// <summary>
/// PARITY (garda 1 i 4): indeksirana geometrija prstena (<see cref="IndexedRingGeometry"/>) mora
/// dati BIT-IDENTIČAN rezultat kao referentna brute-force (<see cref="BruteRingGeometry"/>) za SVE
/// tri primitive — <c>CrossesAnyRing</c>, <c>DistanceToRings</c>, <c>EvenOddInside</c> — na običnim,
/// gusto teseliranim, konkavnim i višeprstenim konturama, UKLJUČUJUĆI rubne slučajeve PNPOLY
/// (zraka kroz vrh / kolinearno s bridom). Indeks je samo pred-filter; aritmetika je ista, pa je
/// očekivana jednakost egzaktna (ne aproksimativna).
/// </summary>
public sealed class LeadRingGeometryParityTests
{
    private static IReadOnlyList<Point2> Square(double x0, double y0, double x1, double y1)
        => [new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1)];

    private static List<Point2> Circle(Point2 center, double r, int n)
    {
        var pts = new List<Point2>(n);
        for (var i = 0; i < n; i++)
        {
            var a = 2.0 * Math.PI * i / n;
            pts.Add(new Point2(center.X + (r * Math.Cos(a)), center.Y + (r * Math.Sin(a))));
        }

        return pts;
    }

    private static List<Point2> Star(Point2 center, double outer, double inner, int spikes)
    {
        var pts = new List<Point2>(spikes * 2);
        for (var i = 0; i < spikes * 2; i++)
        {
            var r = (i % 2 == 0) ? outer : inner;
            var a = Math.PI * i / spikes;
            pts.Add(new Point2(center.X + (r * Math.Cos(a)), center.Y + (r * Math.Sin(a))));
        }

        return pts;
    }

    public static IEnumerable<object[]> RingSets()
    {
        // 1) Cjelobrojni kvadrat — zrake PNPOLY prolaze točno kroz vrhove i bridove.
        yield return [new List<IReadOnlyList<Point2>> { Square(0, 0, 10, 10) }];

        // 2) Gusto teselirana kružnica (kao offset spline-a) — glavni realni slučaj.
        yield return [new List<IReadOnlyList<Point2>> { Circle(new Point2(0, 0), 25, 240) }];

        // 3) Konkavna zvijezda — uvale/šiljci, višestruka sjecišta zrake.
        yield return [new List<IReadOnlyList<Point2>> { Star(new Point2(5, 5), 6, 2.5, 7) }];

        // 4) Više prstenova (vanjski + unutarnji "otok") — XOR sadržanosti.
        yield return
        [
            new List<IReadOnlyList<Point2>>
            {
                Square(0, 0, 20, 20),
                Square(6, 6, 14, 14),
            },
        ];
    }

    private static IEnumerable<Point2> Probe(double lo, double hi, double step)
    {
        for (var x = lo; x <= hi; x += step)
        {
            for (var y = lo; y <= hi; y += step)
            {
                yield return new Point2(x, y);
            }
        }
    }

    [Theory]
    [MemberData(nameof(RingSets))]
    public void EvenOddInside_IdenticalToBrute(List<IReadOnlyList<Point2>> rings)
    {
        var brute = new BruteRingGeometry(rings);
        var indexed = new IndexedRingGeometry(rings);

        // Korak 0.5 na cjelobrojnoj mreži: mnoge točke padaju TOČNO na vrhove/y-razine bridova.
        foreach (var p in Probe(-3.0, 23.0, 0.5))
        {
            indexed.EvenOddInside(p).ShouldBe(brute.EvenOddInside(p), $"inside @ {p.X},{p.Y}");
        }
    }

    [Theory]
    [MemberData(nameof(RingSets))]
    public void DistanceToRings_IdenticalToBrute(List<IReadOnlyList<Point2>> rings)
    {
        var brute = new BruteRingGeometry(rings);
        var indexed = new IndexedRingGeometry(rings);

        foreach (var p in Probe(-3.0, 23.0, 0.7))
        {
            indexed.DistanceToRings(p).ShouldBe(brute.DistanceToRings(p), $"dist @ {p.X},{p.Y}");
        }
    }

    [Theory]
    [MemberData(nameof(RingSets))]
    public void CrossesAnyRing_IdenticalToBrute(List<IReadOnlyList<Point2>> rings)
    {
        var brute = new BruteRingGeometry(rings);
        var indexed = new IndexedRingGeometry(rings);

        // Kratki segmenti leada (2 uzorka) po mreži smjerova — neki sijeku, neki ne.
        foreach (var a in Probe(-2.0, 22.0, 1.3))
        {
            foreach (var d in new[] { new Point2(3, 0), new Point2(0, 3), new Point2(2.5, 2.5), new Point2(-2, 3) })
            {
                var b = new Point2(a.X + d.X, a.Y + d.Y);
                var samples = new List<Point2> { a, b };
                var attach = new Point2(-999, -999); // izvan svega → ne preskače nijedan segment
                indexed.CrossesAnyRing(samples, attach)
                    .ShouldBe(brute.CrossesAnyRing(samples, attach), $"cross @ {a.X},{a.Y}->{b.X},{b.Y}");
            }
        }
    }

    [Fact]
    public void Evaluate_EndToEnd_IdenticalReasonAndScore()
    {
        // End-to-end: isti kandidati kroz brute i indexed evaluator → identičan Reason i Score.
        var rings = new List<IReadOnlyList<Point2>> { Circle(new Point2(0, 0), 25, 240) };
        var brute = new BruteRingGeometry(rings);
        var indexed = new IndexedRingGeometry(rings);
        const double kerf = 1.5;
        const double reqLen = 4.0;

        foreach (var candidate in SampleCandidates())
        {
            var eb = LeadEvaluator.Evaluate(candidate, ContourKind.Outer, brute, kerf, reqLen);
            var ei = LeadEvaluator.Evaluate(candidate, ContourKind.Outer, indexed, kerf, reqLen);

            ei.Reason.ShouldBe(eb.Reason);
            ei.Score.ShouldBe(eb.Score);
            ei.MinClearance.ShouldBe(eb.MinClearance);
        }
    }

    private static IEnumerable<LeadCandidate> SampleCandidates()
    {
        // Lead-in kandidati na više točaka prianjanja oko kružnice (mix prihvaćenih/odbijenih).
        for (var i = 0; i < 24; i++)
        {
            var a = 2.0 * Math.PI * i / 24;
            var attach = new Point2(25 * Math.Cos(a), 25 * Math.Sin(a));
            var tangent = new Vector2(-Math.Sin(a), Math.Cos(a));
            var inward = new Vector2(-Math.Cos(a), -Math.Sin(a)); // prema van od materijala (Outer)
            var pose = new LeadPose(attach, tangent, inward);

            foreach (var len in new[] { 4.0, 2.0, 1.0 })
            {
                yield return new LeadCandidate(
                    LeadStyle.Line, len, 0, pose, -1,
                    [LeadShapes.LineIn(pose, len, 1000.0)]);
                yield return new LeadCandidate(
                    LeadStyle.Arc, len, +1, pose, -1,
                    [LeadShapes.ArcIn(pose, len, +1, 1000.0)]);
            }
        }
    }
}
