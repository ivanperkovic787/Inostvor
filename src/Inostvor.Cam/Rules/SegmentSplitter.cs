using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Cam.Rules;

/// <summary>
/// ADR-040 A-7.1: izrezuje POD-SEGMENT segmenta na parametarskom rasponu [t0, t1] ⊂ [0,1] (arc-length param).
/// LOSSLESS/path-preserving: konkatenacija svih uzastopnih pod-segmenata jednaka je izvornom segmentu.
/// - <see cref="LineSeg"/> → nova linija između PointAt(t0) i PointAt(t1) (kolinearno).
/// - <see cref="ArcSeg"/> → luk ISTOG centra/polumjera, pod-raspon kuta (zakrivljenost očuvana, smjer CW/CCW isto).
/// Koristi se ISKLJUČIVO u <see cref="PathRuleProcessor"/> za feed-zone granularnost; <see cref="CutMove"/> ostaje atoman.
/// </summary>
internal static class SegmentSplitter
{
    /// <summary>
    /// Pod-segment na [t0, t1]. Pretpostavka: 0 ≤ t0 &lt; t1 ≤ 1 i (t1−t0)·Length ≥ geometrijska tolerancija
    /// (pozivatelj — <see cref="PathRuleProcessor"/> — jamči kroz dedup pragova, pa degeneriranih komadića nema).
    /// </summary>
    public static ISegment SubSegment(ISegment segment, double t0, double t1) => segment switch
    {
        LineSeg line => new LineSeg(line.PointAt(t0), line.PointAt(t1)),
        ArcSeg arc => new ArcSeg(arc.Center, arc.Radius, arc.StartAngle + (t0 * arc.SweepAngle), (t1 - t0) * arc.SweepAngle),
        _ => throw new System.NotSupportedException($"SegmentSplitter ne podržava tip {segment.GetType().Name}."),
    };

    /// <summary>Je li raspon dovoljno dug da pod-segment nije degeneriran (iznad geometrijske tolerancije).</summary>
    public static bool IsMeaningful(ISegment segment, double t0, double t1)
        => (t1 - t0) * segment.Length >= Tolerance.Geometric;
}
