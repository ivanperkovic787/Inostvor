using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Services;

/// <summary>
/// Transformira toolpath na poziciju placementa (ADR-012). Kompozicija: mirror → rotacija →
/// translacija. Luk se rekonstruira iz transformiranih start/end/center točaka uz invertiran
/// namotaj za mirror (CW↔CCW) — jedna staza, bez ručnog računanja kutova. Izometrija →
/// duljine i statistika programa ostaju nepromijenjeni (prenose se).
/// </summary>
public sealed class ToolpathTransformService : IToolpathTransformService
{
    public ToolpathProgram Transform(ToolpathProgram program, Placement placement)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(placement);

        var t = new Transform2D(placement);

        var sequences = program.Sequences
            .Select(seq => new CutSequence(
                seq.SourceContourId,
                t.Apply(seq.PiercePoint),
                seq.Moves.Select(m => new CutMove(t.Apply(m.Geometry), m.Kind, m.FeedRate)).ToList()))
            .ToList();

        var rapids = program.Rapids
            .Select(r => new RapidMove(t.Apply(r.From), t.Apply(r.To)))
            .ToList();

        return new ToolpathProgram(sequences, rapids, program.Technology, program.Statistics);
    }

    private readonly struct Transform2D
    {
        private readonly double _cos;
        private readonly double _sin;
        private readonly int _mirrorX;
        private readonly int _mirrorY;
        private readonly bool _flipWinding;
        private readonly Point2 _translate;

        public Transform2D(Placement placement)
        {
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
            => segment switch
            {
                LineSeg line => new LineSeg(Apply(line.StartPoint), Apply(line.EndPoint)),
                ArcSeg arc => ArcSeg.FromStartEndCenter(
                    Apply(arc.StartPoint), Apply(arc.EndPoint), Apply(arc.Center),
                    _flipWinding ? !arc.IsCcw : arc.IsCcw),
                _ => throw new NotSupportedException(
                    FormattableString.Invariant($"Nepodržan segment za transformaciju: {segment.GetType().Name}")),
            };
    }
}
