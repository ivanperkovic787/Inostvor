using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;

namespace Inostvor.Core.Abstractions;

/// <summary>
/// Jedan toolpath dijela s pripadnim procesom/operacijom. RC1 koristi jedan (rez); marking,
/// drilling, milling i drugi procesi dodaju nove unose bez promjene modela (ADR-010).
/// </summary>
public sealed record PartToolpath
{
    public CutProcess Process { get; init; } = CutProcess.Plasma;

    public required ToolpathProgram Program { get; init; }
}

/// <summary>
/// Izvedeni rezultat obrade JEDNOG Part-a (ADR-010): NIJE izvor istine — deterministički se
/// računa iz definicije dijela i može se cacheirati (hash + verzija pipelinea). Nosi konture,
/// validaciju, proizvodne nalaze i KOLEKCIJU toolpathova.
/// </summary>
public sealed record PartResult
{
    /// <summary>Trajni Id dijela iz kojeg je rezultat izveden (ADR-006).</summary>
    public required Guid PartId { get; init; }

    public required ValidationReport Validation { get; init; }

    public IReadOnlyList<Contour> Contours { get; init; } = [];

    /// <summary>Proizvodni nalazi (Manufacturing Review): kerf topologija, lead dijagnostika.</summary>
    public IReadOnlyList<ManufacturingFinding> Review { get; init; } = [];

    /// <summary>Toolpathovi po procesu/operaciji (kolekcija od početka; RC1 = jedan rez).</summary>
    public IReadOnlyList<PartToolpath> Toolpaths { get; init; } = [];

    /// <summary>
    /// EKSPLICITNO stanje: je li generirana putanja reza (ADR-016). Faza dijela odlučuje se po
    /// ovom polju, a NE po <c>Toolpaths.Count</c> — tako CAM izlaz može imati buduće oblike
    /// (više programa, prazan program) bez promjene <see cref="IPartStageResolver"/>-a.
    /// </summary>
    public bool HasToolpath { get; init; }
}

/// <summary>
/// Razrješava geometriju dijela iz njegova izvora — DXF (importer) ILI oblik (katalog) — u
/// ISTI tip (<see cref="ImportedEntity"/>), pa oboje teče kroz istu <see cref="IGeometryPipeline"/>.
/// ADR-010: nema posebne CAM grane za template; Template → Contours == DXF → Contours.
/// </summary>
public interface IPartGeometryResolver
{
    /// <summary>
    /// Za oblik: generira iz kataloga. Za DXF: pronalazi izvor po Id-u u <paramref name="dxfSources"/>
    /// i uvozi. Baca ako oblik nije u katalogu, DXF izvor nije nađen ili import ne uspije.
    /// </summary>
    IReadOnlyList<ImportedEntity> Resolve(PartSource source, IReadOnlyList<ProjectDxfSource> dxfSources);
}

/// <summary>
/// Orkestrira obradu JEDNOG dijela (ADR-010): razrješavanje geometrije (DXF/oblik) →
/// IGeometryPipeline → CAM (IToolpathGenerator s tehnologijom DIJELA) → Manufacturing Review
/// → <see cref="PartResult"/>. UI-neovisan; nesting kasnije poziva isti servis po dijelu.
/// Deterministički: isti Part → isti PartResult.
/// </summary>
public interface IPartProcessor
{
    PartResult Process(Part part, IReadOnlyList<ProjectDxfSource> dxfSources);
}

/// <summary>Definicija dijela uparena s njegovim izvedenim rezultatom (za posao i izvještaje).</summary>
public sealed record JobPartResult
{
    public required Part Part { get; init; }

    public required PartResult Result { get; init; }
}

/// <summary>
/// Rezultat obrade posla (ADR-010): po jedan <see cref="JobPartResult"/> po DEFINICIJI dijela
/// (količina ostaje na dijelu — toolpath je isti za sve komade). Agregacija (statistika,
/// izvještaj) je posao zasebnog ReportBuildera, ne ovoga.
/// </summary>
public sealed record JobResult
{
    public IReadOnlyList<JobPartResult> Parts { get; init; } = [];
}

/// <summary>
/// Obrađuje cijeli posao (ADR-010): poziva <see cref="IPartProcessor"/> za svaki dio projekta,
/// prosljeđujući DXF izvore projekta. Nesting kasnije koristi isti servis po dijelu.
/// </summary>
public interface IJobProcessor
{
    JobResult Process(ProjectDocument project);
}
