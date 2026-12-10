using Inostvor.Core.Model.Geometry;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Površina konture za mjerilo gustoće ("odgoda rijetkih"): lukovi i puni krugovi moraju se računati egzaktno,
/// a ne kao tetive (puni krug = jedan segment start == end → prije je davao 0).
/// </summary>
public sealed class ShoelaceArcAreaTests
{
    private static Contour C(params ISegment[] segs)
        => new(1, new Polyline2(segs), "0", ContourKind.Outer, false);

    [Theory]
    [InlineData(0, 0, 10)]
    [InlineData(37, -12, 28)]
    public void PuniKrug_JePiRKvadrat(double cx, double cy, double r)
    {
        var a = Math.Abs(NestingViewModel.Shoelace(C(new ArcSeg(new Point2(cx, cy), r, 0.3, Math.Tau))));
        a.ShouldBe(Math.PI * r * r, 1e-6);
    }

    [Fact]
    public void PuniKrug_CW_IstaPovrsinaPoApsolutnom()
    {
        var a = Math.Abs(NestingViewModel.Shoelace(C(new ArcSeg(new Point2(5, 5), 10, 1.0, -Math.Tau))));
        a.ShouldBe(Math.PI * 100, 1e-6);
    }

    [Fact]
    public void Polukrug_SaTetivom_JePolaKruga()
    {
        var arc = new ArcSeg(new Point2(100, 50), 20, 0.0, Math.PI);
        var chord = new LineSeg(arc.EndPoint, arc.StartPoint);
        var a = Math.Abs(NestingViewModel.Shoelace(C(arc, chord)));
        a.ShouldBe(Math.PI * 400 / 2.0, 1e-6);
    }

    [Fact]
    public void Pravokutnik_SaPolukruznimKapama_ZbrojPravokutnikaIKruga()
    {
        // Utor: pravokutnik 40x20 + dvije polukružne kape polumjera 10 (lijevo i desno).
        var r = 10.0;
        var p1 = new Point2(0, 0);
        var p2 = new Point2(40, 0);
        var p3 = new Point2(40, 20);
        var p4 = new Point2(0, 20);
        var segs = new ISegment[]
        {
            new LineSeg(p1, p2),
            new ArcSeg(new Point2(40, 10), r, -Math.PI / 2, Math.PI),
            new LineSeg(p3, p4),
            new ArcSeg(new Point2(0, 10), r, Math.PI / 2, Math.PI),
        };
        var a = Math.Abs(NestingViewModel.Shoelace(C(segs)));
        a.ShouldBe((40 * 20) + (Math.PI * r * r), 1e-6);
    }

    [Fact]
    public void Prsten_VanjskiMinusRupa()
    {
        var vanjski = C(new ArcSeg(new Point2(0, 0), 50, 0, Math.Tau));
        var rupa = new Contour(2, new Polyline2([new ArcSeg(new Point2(0, 0), 30, 0, -Math.Tau)]), "0", ContourKind.Hole, false);
        var neto = Math.Abs(NestingViewModel.Shoelace(vanjski)) - Math.Abs(NestingViewModel.Shoelace(rupa));
        neto.ShouldBe(Math.PI * ((50 * 50) - (30 * 30)), 1e-6);
    }

    [Fact]
    public void SamoPraveLinije_Nepromijenjeno()
    {
        var a = Math.Abs(NestingViewModel.Shoelace(C(
            new LineSeg(new Point2(0, 0), new Point2(30, 0)),
            new LineSeg(new Point2(30, 0), new Point2(30, 20)),
            new LineSeg(new Point2(30, 20), new Point2(0, 20)),
            new LineSeg(new Point2(0, 20), new Point2(0, 0)))));
        a.ShouldBe(600.0, 1e-9);
    }
}
