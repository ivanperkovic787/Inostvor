using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;

namespace Inostvor.Core.Services;

/// <summary>
/// Transformira toolpath na poziciju placementa (ADR-012). Matematika transformacije živi u
/// <see cref="PlacementTransform"/> (jedan izvor istine — dijeli je i Single Part prikaz).
/// Izometrija → duljine i statistika programa ostaju nepromijenjeni (prenose se).
/// </summary>
public sealed class ToolpathTransformService : IToolpathTransformService
{
    public ToolpathProgram Transform(ToolpathProgram program, Placement placement)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(placement);

        var t = new PlacementTransform(placement);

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
}
