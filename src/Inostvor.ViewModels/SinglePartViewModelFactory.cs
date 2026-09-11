using Microsoft.Extensions.Logging;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Project;
using Inostvor.Kernel.Primitives;
using Inostvor.Sdk.Post;

namespace Inostvor.ViewModels;

/// <summary>
/// ADR-032: tvornica Single Part orkestratora. Drži STABILNE workflow servise (procesor, otisak,
/// composer, katalog postprocesora, spremanje) i sastavlja <see cref="SinglePartViewModel"/> za
/// zadanu poziciju + kontekst posla (izvori, profili, stroj, naziv). Konstrukcija je IZVAN XAML-a
/// i testabilna; Single Part panel je zove na svaki odabir dijela. Ovime nova domenska logika ne
/// curi u UI — panel samo bira Part, tvornica spaja servise.
/// </summary>
public sealed class SinglePartViewModelFactory
{
    private readonly IPartProcessor _processor;
    private readonly IPartFingerprintService _fingerprints;
    private readonly ISheetProgramComposer _composer;
    private readonly IPostProcessorCatalog _postCatalog;
    private readonly IFileSaveService _fileSave;

    // Nalaz 10.6: preglednik i logger su STABILNI servisi, pa žive ovdje kao i ostali — Single Part panel
    // ih ne mora poznavati, a VM ostaje bez izravne ovisnosti o loggeru (dobiva samo Action<string>).
    private readonly IGCodeViewer? _gcodeViewer;
    private readonly ILogger<SinglePartViewModel>? _logger;

    public SinglePartViewModelFactory(
        IPartProcessor processor,
        IPartFingerprintService fingerprints,
        ISheetProgramComposer composer,
        IPostProcessorCatalog postCatalog,
        IFileSaveService fileSave,
        IGCodeViewer? gcodeViewer = null,
        ILogger<SinglePartViewModel>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(processor);
        ArgumentNullException.ThrowIfNull(fingerprints);
        ArgumentNullException.ThrowIfNull(composer);
        ArgumentNullException.ThrowIfNull(postCatalog);
        ArgumentNullException.ThrowIfNull(fileSave);

        _processor = processor;
        _fingerprints = fingerprints;
        _composer = composer;
        _postCatalog = postCatalog;
        _fileSave = fileSave;
        _gcodeViewer = gcodeViewer;
        _logger = logger;
    }

    public SinglePartViewModel Create(
        Part part,
        IReadOnlyList<ProjectDxfSource> dxfSources,
        Func<IReadOnlyList<TechnologyEntry>> profiles,
        string jobName,
        double marginMm = 10.0,
        Func<PausePolicy>? pausePolicy = null,
        Action<TechnologyEntry>? persistApply = null,
        Func<Guid, string, PartToolpathEntry?>? findValidToolpath = null,
        Action<PartToolpathEntry>? storeToolpath = null,
        Action<double>? persistRotation = null,
        Action<Point2>? persistOrigin = null,
        Action? persistRemove = null,
        Action<string?>? persistAcknowledgement = null,
        Action<string>? persistMaterial = null,
        Action<double>? persistThickness = null,
        Func<IReadOnlyList<string>>? materials = null)
        => new(part, dxfSources, _processor, _fingerprints, _composer, profiles, _postCatalog, _fileSave, jobName, marginMm, pausePolicy, persistApply, findValidToolpath, storeToolpath, persistRotation, persistOrigin, persistRemove, persistAcknowledgement, persistMaterial, persistThickness, materials,
            _gcodeViewer,
            // 10.6: postprocesorska upozorenja više se ne gube tiho — isti format kao u Job modu.
            _logger is null ? null : w => _logger.LogWarning("[POST] {Warning}", w));
}
