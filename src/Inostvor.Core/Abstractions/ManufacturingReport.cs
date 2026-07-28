using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Review;

namespace Inostvor.Core.Abstractions;

/// <summary>Opseg izvještaja (ADR-010): ista infrastruktura gradi sve razine.</summary>
public enum ReportScope
{
    Part = 0,
    Job = 1,
    Sheet = 2,
    Factory = 3,
}

/// <summary>Spremnost za rezanje — izvedeno iz najteže severity nalaza.</summary>
public enum ReadinessStatus
{
    Ready = 0,
    ReadyWithWarnings = 1,
    NotReady = 2,
}

/// <summary>Jedan redak izvještaja: oznaka + vrijednost (+ jedinica). Vrijednost je već formatirana.</summary>
public sealed record ReportLine(string Label, string Value, string Unit = "");

/// <summary>Naslovljena sekcija izvještaja s retcima.</summary>
public sealed record ReportSection
{
    public required string Title { get; init; }

    public IReadOnlyList<ReportLine> Lines { get; init; } = [];
}

/// <summary>
/// Manufacturing Report (ADR-010): operaterski sažetak — što stvarno čeka na stroju. Odvojen
/// od Validation (geometrija ispravna?) i Review (što je proizvodno sporno?). Sastoji ga
/// <see cref="IManufacturingReportBuilder"/> iz doprinosa (<see cref="IReportContributor"/>).
/// </summary>
public sealed record ManufacturingReport
{
    public required ReportScope Scope { get; init; }

    public IReadOnlyList<ReportSection> Sections { get; init; } = [];

    /// <summary>Agregirana proizvodna upozorenja (skraćeni/izostavljeni leadovi, uski kanali…).</summary>
    public IReadOnlyList<ManufacturingFinding> Warnings { get; init; } = [];

    public ReadinessStatus Status { get; init; } = ReadinessStatus.Ready;
}

/// <summary>Ulaz za gradnju izvještaja — opseg + dostupni podaci (proširivo za Sheet/Factory).</summary>
public sealed record ReportContext
{
    public required ReportScope Scope { get; init; }

    public ProjectDocument? Project { get; init; }

    public JobResult? Job { get; init; }

    /// <summary>Nesting raspored (za iskorištenost lima u izvještaju). Null ako posao nije nestan.</summary>
    public NestingLayout? Nesting { get; init; }
}

/// <summary>Doprinos jednog contributor-a: sekcije + upozorenja koja builder agregira.</summary>
public sealed record ReportContribution
{
    public IReadOnlyList<ReportSection> Sections { get; init; } = [];

    public IReadOnlyList<ManufacturingFinding> Warnings { get; init; } = [];
}

/// <summary>
/// Doprinosi izvještaju (ADR-010): otvoren skup. Svaki dodaje svoje sekcije/upozorenja; novi
/// (iskorištenost lima, common-cuts, bridge-cuts, potrošni dijelovi…) se dodaju bez refaktora.
/// Contributor sam odlučuje na koje opsege reagira.
/// </summary>
public interface IReportContributor
{
    ReportContribution Contribute(ReportContext context);
}

/// <summary>Sastavlja <see cref="ManufacturingReport"/> iz svih <see cref="IReportContributor"/> za zadani opseg.</summary>
public interface IManufacturingReportBuilder
{
    ManufacturingReport Build(ReportContext context);
}
