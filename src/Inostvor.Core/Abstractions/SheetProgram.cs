using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Abstractions;

/// <summary>Agregirana statistika lima — zbroj statistika svih operacija (ne kopija).</summary>
public sealed record SheetStatistics(
    double CutLength,
    double RapidLength,
    double CutTimeSeconds,
    double RapidTimeSeconds,
    double PierceTimeSeconds,
    int PierceCount,
    int OperationCount)
{
    public double TotalTimeSeconds => CutTimeSeconds + RapidTimeSeconds + PierceTimeSeconds;
}

/// <summary>
/// Jedna operacija rezanja na limu (ADR-012) — EXTENSION POINT (kao IReportContributor). Svaka
/// operacija izlaže <see cref="Toolpath"/> koji emitira; postprocesor iterira operacije bez
/// grananja po tipu. RC1: <see cref="PlacementOperation"/>. Buduće: CommonLine/Bridge/Chain/…
/// </summary>
public interface ISheetOperation
{
    ToolpathProgram Toolpath { get; }
}

/// <summary>Rezanje jednog postavljenog dijela — transformirani toolpath na njegovoj poziciji.</summary>
public sealed record PlacementOperation : ISheetOperation
{
    public required Guid PlacementId { get; init; }

    public required ToolpathProgram Toolpath { get; init; }
}

/// <summary>
/// Program jednog lima (ADR-012): NORMALIZIRAN — Placements (raspored za prikaz/upite) +
/// Operations (redoslijed rezanja, otvoren skup <see cref="ISheetOperation"/>) + agregirana
/// <see cref="Statistics"/>. Operacije se NE spajaju; common-line/bridge/chain kasnije UMEĆU
/// nove operacije u listu bez promjene modela.
/// </summary>
public sealed record SheetProgram
{
    public required Guid SheetId { get; init; }

    public IReadOnlyList<Placement> Placements { get; init; } = [];

    public IReadOnlyList<ISheetOperation> Operations { get; init; } = [];

    /// <summary>
    /// C: SNAPSHOT nul-točke lima (<c>NestedSheet.WorkOrigin</c>) — jedini podatak koji post treba da bi
    /// koordinate izrazio u sustavu stroja.
    ///
    /// SAMO ZA EMISIJU. <see cref="Operations"/> i <see cref="Statistics"/> su i ostaju u koordinatama LIMA;
    /// ova točka ih ne dira. Promjena nule mijenja isključivo tekst G-koda.
    /// </summary>
    public Point2 WorkOrigin { get; init; } = Point2.Origin;

    /// <summary>
    /// SNAPSHOT rotacije koordinatnog sustava stroja (<c>NestedSheet.WorkRotationDegrees</c>: 0/90/180/270, kut osi X stroja od osi X lima
    /// suprotno od kazaljke). Kao i <see cref="WorkOrigin"/> — SAMO ZA EMISIJU, operacije ostaju u koordinatama lima.
    /// </summary>
    public int WorkRotationDegrees { get; init; }

    public required SheetStatistics Statistics { get; init; }
}

/// <summary>
/// Transformira toolpath na poziciju placementa (ADR-012): translacija, rotacija, mirror.
/// Mijenja SAMO geometriju (Point, Vector, Arc center, Arc DIRECTION — mirror invertira namotaj
/// CW↔CCW). Ne dira feed, leadove, kerf, MoveKind ni statistiku (transform je izometrija).
/// </summary>
public interface IToolpathTransformService
{
    ToolpathProgram Transform(ToolpathProgram program, Placement placement);
}

/// <summary>
/// Komponira (ne gradi) SheetProgram po limu (ADR-012): za svaki placement uzme toolpath dijela
/// (po PartId — neovisno o redoslijedu), transformira i doda kao operaciju. Deterministički.
/// </summary>
public interface ISheetProgramComposer
{
    IReadOnlyList<SheetProgram> Compose(NestingLayout layout, IReadOnlyList<PartResult> parts);
}
