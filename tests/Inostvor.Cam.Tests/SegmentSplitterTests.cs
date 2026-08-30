using System;
using Inostvor.Cam.Rules;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Cam.Tests;

/// <summary>
/// ADR-040 A-7.1: <see cref="SegmentSplitter"/> reže Line/Arc lossless (path-preserving) — konkatenacija
/// pod-segmenata = izvorni segment; zakrivljenost i smjer luka očuvani.
/// </summary>
public sealed class SegmentSplitterTests
{
    private static void SamePoint(Point2 a, Point2 b) => a.AlmostEquals(b, 1e-9).ShouldBeTrue();

    // ---- LineSeg ----

    [Fact]
    public void Line_PodSegment_JeKolinearan_ITockeNaUdaljenosti()
    {
        var line = new LineSeg(new Point2(0, 0), new Point2(100, 0)); // duljina 100
        var mid = SegmentSplitter.SubSegment(line, 0.1, 0.3);          // 10..30 mm

        mid.ShouldBeOfType<LineSeg>();
        SamePoint(mid.StartPoint, new Point2(10, 0));
        SamePoint(mid.EndPoint, new Point2(30, 0));
        mid.Length.ShouldBe(20.0, 1e-9);
    }

    [Fact]
    public void Line_TriKomada_KonkatenacijaJednakaOriginalu()
    {
        var line = new LineSeg(new Point2(2, 3), new Point2(2, 43));   // vertikalna, duljina 40
        var a = SegmentSplitter.SubSegment(line, 0.0, 0.25);
        var b = SegmentSplitter.SubSegment(line, 0.25, 0.75);
        var c = SegmentSplitter.SubSegment(line, 0.75, 1.0);

        SamePoint(a.StartPoint, line.StartPoint);
        SamePoint(a.EndPoint, b.StartPoint);
        SamePoint(b.EndPoint, c.StartPoint);
        SamePoint(c.EndPoint, line.EndPoint);
        (a.Length + b.Length + c.Length).ShouldBe(line.Length, 1e-9);
    }

    // ---- ArcSeg ----

    [Fact]
    public void Arc_PodSegment_CuvaCentarPolumjerSmjer()
    {
        var arc = new ArcSeg(new Point2(0, 0), 10.0, 0.0, Math.PI); // gornja polovica, CCW
        var piece = SegmentSplitter.SubSegment(arc, 0.0, 0.5);      // prva četvrtina kruga

        var sub = piece.ShouldBeOfType<ArcSeg>();
        sub.Center.ShouldBe(arc.Center);
        sub.Radius.ShouldBe(10.0, 1e-9);
        sub.IsCcw.ShouldBeTrue();                                    // smjer očuvan
        sub.Length.ShouldBe(arc.Length / 2.0, 1e-9);                 // pola lučne duljine
        SamePoint(sub.StartPoint, arc.StartPoint);
    }

    [Fact]
    public void Arc_DvaKomada_KonkatenacijaJednakaOriginalu()
    {
        var arc = new ArcSeg(new Point2(5, 5), 8.0, 0.3, -1.4);      // CW luk
        var a = SegmentSplitter.SubSegment(arc, 0.0, 0.4);
        var b = SegmentSplitter.SubSegment(arc, 0.4, 1.0);

        SamePoint(a.StartPoint, arc.StartPoint);
        SamePoint(a.EndPoint, b.StartPoint);                        // spoj bez rupe
        SamePoint(b.EndPoint, arc.EndPoint);
        (a.Length + b.Length).ShouldBe(arc.Length, 1e-9);
        b.ShouldBeOfType<ArcSeg>().IsCcw.ShouldBeFalse();           // CW očuvan
    }

    [Fact]
    public void IsMeaningful_OdbacujeDegeneriraniKomad()
    {
        var line = new LineSeg(new Point2(0, 0), new Point2(100, 0));
        SegmentSplitter.IsMeaningful(line, 0.5, 0.5000000001).ShouldBeFalse(); // < tolerancija
        SegmentSplitter.IsMeaningful(line, 0.0, 0.5).ShouldBeTrue();
    }
}
