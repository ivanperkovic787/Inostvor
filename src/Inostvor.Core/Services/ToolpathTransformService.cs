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

        // T2: `with` i na SEKVENCI, ne samo na potezu. Prije je ovdje stajao POZICIJSKI konstruktor, pa bi
        // svako novo init-svojstvo (PierceTime i sva buduća) nestalo TIHO — kod se uredno kompajlira, a podatak
        // se izgubi. `with` kopira sve što nije izrijekom navedeno, pa ta klasa kvara ovdje više ne postoji.
        var sequences = program.Sequences
            .Select(seq => seq with
            {
                PiercePoint = t.Apply(seq.PiercePoint),
                // `with` čuva i ADITIVNI PathRuleTag (ADR-040 A-6) — izometrija ne dira pravila, samo geometriju.
                Moves = seq.Moves.Select(m => m with { Geometry = t.Apply(m.Geometry) }).ToList(),
            })
            .ToList();

        var rapids = program.Rapids
            .Select(r => new RapidMove(t.Apply(r.From), t.Apply(r.To)))
            .ToList();

        return new ToolpathProgram(sequences, rapids, program.Technology, program.Statistics);
    }
}
