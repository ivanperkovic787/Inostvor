using Inostvor.Core.Model.Project;

namespace Inostvor.Core.Abstractions;

/// <summary>
/// Faza životnog ciklusa dijela (ADR-016) — IZVEDENA iz (<see cref="Part"/>, <see cref="PartResult"/>),
/// nikad pohranjena ni mutirana. Sadrži SAMO trenutno dosežne faze; buduće (Nested, ReadyForGCode…)
/// dodaju se tek kad te domene stvarno postoje (bez mrtvih vrijednosti).
/// </summary>
public enum PartStage
{
    /// <summary>Rezultat još nije izračunat (dio tek dodan).</summary>
    Draft = 0,

    /// <summary>Geometrija OK, tehnologija nije dodijeljena — ispunjeni dio, čeka proizvodnu odluku.</summary>
    GeometryReady = 1,

    /// <summary>Tehnologija dodijeljena, ali putanja još nije spremna (prijelazno / neuspjeh CAM-a).</summary>
    AwaitingToolpath = 2,

    /// <summary>Tehnologija dodijeljena i putanja reza generirana.</summary>
    ToolpathReady = 3,

    /// <summary>Geometrija/validacija javlja grešku — rez blokiran.</summary>
    Error = 4,
}

/// <summary>
/// Deterministički izvodi <see cref="PartStage"/> iz definicije dijela i njegova rezultata (ADR-016).
/// Jedan izvor istine: nema pohranjenog statusa. Odluka se temelji na EKSPLICITNOM
/// <see cref="PartResult.HasToolpath"/> (ne na <c>Toolpaths.Count</c>).
/// </summary>
public interface IPartStageResolver
{
    /// <param name="part">Definicija dijela (nosi tehnologiju ili null).</param>
    /// <param name="result">Izvedeni rezultat obrade, ili <c>null</c> ako još nije izračunat.</param>
    PartStage Resolve(Part part, PartResult? result);
}
