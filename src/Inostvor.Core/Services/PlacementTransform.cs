using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Services;

/// <summary>
/// JEDAN izvor istine za placement transformaciju (ADR-011/012): kompozicija mirror → rotacija →
/// translacija. Koriste ga i <see cref="ToolpathTransformService"/> (placed toolpath) i Single Part
/// prikaz (placed contours) — jedna matematika, više potrošača. Izometrija: duljine i statistika
/// ostaju iste; luk se rekonstruira iz transformiranih start/end/center uz invertiran namotaj za mirror.
/// </summary>
public sealed class PlacementTransform
{
    private readonly double _cos;
    private readonly double _sin;
    private readonly int _mirrorX;
    private readonly int _mirrorY;
    private readonly bool _flipWinding;
    private readonly Point2 _translate;

    public PlacementTransform(Placement placement)
    {
        ArgumentNullException.ThrowIfNull(placement);

        var theta = placement.RotationDegrees * Math.PI / 180.0;
        _cos = Math.Cos(theta);
        _sin = Math.Sin(theta);
        _mirrorX = placement.Mirror == MirrorMode.Horizontal ? -1 : 1;  // Horizontal: negira X
        _mirrorY = placement.Mirror == MirrorMode.Vertical ? -1 : 1;    // Vertical: negira Y
        _flipWinding = placement.Mirror != MirrorMode.None;
        _translate = placement.Position;
    }

    public Point2 Apply(Point2 p)
    {
        var mx = _mirrorX * p.X;
        var my = _mirrorY * p.Y;
        var rx = (mx * _cos) - (my * _sin);
        var ry = (mx * _sin) + (my * _cos);
        return new Point2(rx + _translate.X, ry + _translate.Y);
    }

    public ISegment Apply(ISegment segment)
    {
        ArgumentNullException.ThrowIfNull(segment);
        return segment switch
        {
            LineSeg line => new LineSeg(Apply(line.StartPoint), Apply(line.EndPoint)),
            ArcSeg arc => ArcSeg.FromStartEndCenter(
                Apply(arc.StartPoint), Apply(arc.EndPoint), Apply(arc.Center),
                _flipWinding ? !arc.IsCcw : arc.IsCcw),
            _ => throw new NotSupportedException(
                FormattableString.Invariant($"Nepodržan segment za transformaciju: {segment.GetType().Name}")),
        };
    }

    /// <summary>Placed kontura: transformirani segmenti + očuvani Id/Layer/Kind (prikaz dijela na limu).</summary>
    public Contour Apply(Contour contour)
    {
        ArgumentNullException.ThrowIfNull(contour);

        var segments = new ISegment[contour.Polyline.Count];
        for (var i = 0; i < segments.Length; i++)
        {
            segments[i] = Apply(contour.Polyline[i]);
        }

        return new Contour(
            contour.Id,
            new Polyline2(segments, contour.Polyline.JoinTolerance),
            contour.Layer,
            contour.Kind,
            contour.ClosedByTolerance);
    }
}
