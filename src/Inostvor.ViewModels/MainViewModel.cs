using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Validation;
using Inostvor.Post;
using Inostvor.Rendering.Scene;
using Inostvor.Sdk.Post;

namespace Inostvor.ViewModels;

/// <summary>
/// Shell ViewModel: status traka, Undo/Redo i otvaranje DXF datoteka (M2).
/// Rezultat importa drži se u <see cref="LastImport"/> — Canvas (M4) i
/// Project Explorer (M3) vezat će se na njega.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly IUndoService _undoService;
    private readonly IDxfImporter _importer;
    private readonly IFilePickerService _filePicker;
    private readonly IGeometryPipeline _pipeline;
    private readonly IToolpathGenerator _toolpathGenerator;
    private readonly IManufacturingReviewer _reviewer;
    private readonly ILeadDiagnostics _leadDiagnostics;
    private readonly IPostProcessorCatalog _postCatalog;
    private readonly IFileSaveService _fileSave;
    private readonly ProjectViewModel _project;
    private readonly JobViewModel _job;
    private readonly ProjectSession _session;
    private readonly ISelectionService _selection;
    private readonly IPartProcessor _partProcessor;
    private readonly ILogger<MainViewModel> _logger;

    /// <summary>Nalazi Manufacturing Reviewa (ADR-007) za aktualnu geometriju + tehnologiju.</summary>
    private IReadOnlyList<ManufacturingFinding> _lastReview = [];

    [ObservableProperty]
    private string _statusText = "Spremno";

    [ObservableProperty]
    private ImportResult? _lastImport;

    [ObservableProperty]
    private GeometryPipelineResult? _lastPipeline;

    [ObservableProperty]
    private ToolpathProgram? _lastToolpath;

    [ObservableProperty]
    private IssueDisplay? _selectedIssue;

    [ObservableProperty]
    private IReadOnlyList<IssueDisplay> _issues = [];

    public ViewportViewModel Viewport { get; } = new();

    public SimulationViewModel Simulation { get; } = new();

    partial void OnLastToolpathChanged(ToolpathProgram? value)
    {
        Simulation.SetProgram(value);
        ExportGCodeCommand.NotifyCanExecuteChanged();
    }

    public ProjectViewModel Project => _project;

    /// <summary>
    /// Aktivni stroj projekta; mijenja se odabirom profila iz biblioteke (UI u V2)
    /// ili učitavanjem projekta. Default: Ivanov stroj — UC300ETH/UCCNC s floating headom.
    /// </summary>
    [ObservableProperty]
    private MachineProfile _activeMachine = BuiltInMachineProfiles.Uc300EthPlasma;

    /// <summary>Aktivna tehnologija projekta (iz biblioteke ili profila).</summary>
    [ObservableProperty]
    private TechnologySettings _activeTechnology = TechnologySettings.Default;

    private ProjectDocument CurrentDocument()
    {
        // REZATI/NE REZATI putuje s projektom kroz Extensions kanal (ADR-005) —
        // bez promjene formata; Contour.Id je deterministički (isti DXF → isti Id).
        _project.SetExtension(CutExclusionsExtensionKey,
            System.Text.Json.JsonSerializer.SerializeToElement(_excludedContourIds.Order().ToArray()));

        var baseDocument = _project.BuildDocument(
            ActiveTechnology, ActiveMachine, Simulation.CurrentTime, Simulation.SpeedMultiplier);

        // Dokument uključuje i dijelove/limove Explorera (JobViewModel) — jedini put persistencije.
        return _job.ToDocument(baseDocument);
    }

    /// <summary>Cache putanje za spremanje (ADR-006) — null ako putanje nema.</summary>
    private ToolpathCache? CurrentCache()
    {
        if (LastToolpath is null || LastToolpath.Sequences.Count == 0)
        {
            return null;
        }

        return new ToolpathCache(
            CacheKey.ComputeInputHash(_project.DxfSources, ActiveTechnology),
            CacheKey.PipelineVersion,
            LastToolpath);
    }

    [RelayCommand]
    private async Task SaveProjectAsync()
    {
        var path = _project.FilePath
            ?? await _fileSave.PickSavePathAsync(_project.Name, ".ino").ConfigureAwait(true);
        if (path is null)
        {
            return;
        }

        // ProjectSession je jedini izvor istine za persistenciju (ADR-013 rev.2): sastavljeni
        // dokument uđe u sesiju, sprema se sesijin dokument, pa se sesija označi „čistom".
        _session.Update(CurrentDocument());
        await _project.SaveAsync(_session.Document, path, CurrentCache()).ConfigureAwait(true);
        _session.MarkClean();
        if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation("Projekt spremljen: {Path}", path);
        }
        StatusText = FormattableString.Invariant($"Projekt spremljen: {Path.GetFileName(path)}");
    }

    [RelayCommand]
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "Korisnička komanda: neispravan .ino ne smije srušiti aplikaciju; logira se i prijavljuje u status.")]
    private async Task OpenProjectFileAsync()
    {
        var path = await _filePicker.PickOpenFileAsync([".ino"]).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            await OpenProjectAsync(path).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Otvaranje projekta nije uspjelo: {Path}", path);
            StatusText = "Otvaranje projekta nije uspjelo.";
        }
    }

    /// <summary>Otvara .ino projekt i regenerira derivirane podatke iz spremljenih DXF izvora.</summary>
    public async Task OpenProjectAsync(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var loaded = await _project.LoadAsync(path).ConfigureAwait(true);
        _project.ApplyLoaded(loaded, path == _project.AutoSavePath ? null : path);
        ActiveMachine = loaded.Document.Machine;
        ActiveTechnology = loaded.Document.Technology;

        // Učitani dokument postaje istina sesije; Explorer (dijelovi/limovi) se hidrira iz njega.
        _session.Update(loaded.Document);
        _job.LoadDocument(loaded.Document);

        // REZATI/NE REZATI: učitaj odluke PRIJE regeneracije (utječu na putanju).
        _excludedContourIds.Clear();
        if (_project.TryGetExtension(CutExclusionsExtensionKey, out var storedExclusions)
            && storedExclusions.ValueKind == System.Text.Json.JsonValueKind.Array)
        {
            foreach (var element in storedExclusions.EnumerateArray())
            {
                if (element.TryGetInt32(out var contourId))
                {
                    _excludedContourIds.Add(contourId);
                }
            }
        }

        // ADR-015: Explorer projekt (ima dijelove) → canvas vodi SELEKCIJA, bez „fly-by"
        // crtanja svih DXF-ova. Legacy jedno-crtežni projekt (samo DXF izvori) → regeneriraj
        // i prikaži kao dosad.
        if (loaded.Document.Parts.Count == 0)
        {
            var useCache = loaded.Cache is not null;
            foreach (var source in loaded.Document.DxfSources)
            {
                _ = await ProcessDxfAsync(source.SourcePath, skipToolpath: useCache).ConfigureAwait(true);
            }

            if (loaded.Cache is not null)
            {
                LastToolpath = loaded.Cache.Program;
                _logger.LogInformation("Putanja učitana iz cachea (hash valjan) — bez ponovnog izračuna.");
            }
        }
        else
        {
            Viewport.SetScene(RenderScene.Empty);
            LastToolpath = null;
        }

        if (loaded.Document.SimulationTimeSeconds is { } time)
        {
            Simulation.SpeedMultiplier = loaded.Document.SimulationSpeed;
            Simulation.CurrentTime = time;
        }

        if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation(
                "Projekt otvoren: {Name} (format v{Version}, {Sources} DXF izvora).",
                loaded.Document.Name, loaded.FormatVersion, loaded.Document.DxfSources.Count);
        }
        StatusText = FormattableString.Invariant($"Projekt otvoren: {loaded.Document.Name}");
        _session.MarkClean();
    }

    /// <summary>
    /// Neuspio oporavak autosavea: logira uzrok i vraća UI u prazno stanje. NE baca —
    /// pozivatelj je async void event handler kojeg bi iznimka srušila.
    /// </summary>
    public void ReportRecoveryFailure(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        _logger.LogError(exception, "Oporavak automatski spremljenog projekta nije uspio — autosave se odbacuje.");
        StatusText = "Oporavak nije uspio — automatski spremljeni projekt je odbačen.";
    }

    /// <summary>Autosave; poziva se periodički iz UI-ja dok postoji uvezena geometrija.</summary>
    public async Task AutoSaveAsync()
    {
        if (_project.DxfSources.Count == 0 && _job.Parts.Count == 0)
        {
            return;
        }

        await _project.AutoSaveAsync(CurrentDocument(), CurrentCache()).ConfigureAwait(true);
    }

    private bool CanExportGCode() => LastToolpath is not null && LastToolpath.Sequences.Count > 0;

    [RelayCommand(CanExecute = nameof(CanExportGCode))]
    private async Task ExportGCodeAsync()
    {
        var plugin = _postCatalog.Find(ActiveMachine.PostProcessorId);
        if (plugin is null)
        {
            _logger.LogError("Postprocesor '{Id}' nije registriran.", ActiveMachine.PostProcessorId);
            return;
        }

        var post = plugin.Create(plugin.DefaultDialect, ActiveMachine);
        var result = post.Generate(LastToolpath!);

        foreach (var warning in result.Warnings)
        {
            _logger.LogWarning("[POST] {Warning}", warning);
        }

        var path = await _fileSave.SaveTextAsync("program", result.FileExtension, result.GCode).ConfigureAwait(true);
        if (path is null)
        {
            return; // korisnik odustao
        }

        if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation(
                "G-kod izvezen: {Path} ({Post} / {Machine}, {Lines} redaka).",
                path, plugin.DisplayName, ActiveMachine.Name, result.GCode.Count(c => c == '\n'));
        }
        StatusText = FormattableString.Invariant($"G-kod spremljen: {Path.GetFileName(path)}");
    }

    /// <summary>
    /// Prijedlozi za validacijske nalaze (RC1: samo prikaz, ADR-007). Otvorena
    /// kontura se u V1 REŽE po središnjici — ako je pomoćna linija (savijanje,
    /// oznaka iz starog CAM-a), operater to mora znati PRIJE stroja i vidjeti
    /// izlaz: isključivanje iz reza (V2 Apply) ili brisanje u CAD-u.
    /// </summary>
    private static IReadOnlyList<SuggestionDisplay> SuggestionsFor(ValidationIssue issue) =>
        issue.Code == "OPEN_CONTOUR"
            ?
            [
                SuggestionDisplay.From(new GeometryRepairSuggestion(
                    RepairKind.ExcludeFromCutting,
                    "Otvorena kontura REZAT ĆE SE po središnjici. Ako je to pomoćna linija (savijanje, oznaka), isključi je iz reza — dolazi u V2; do tada obriši liniju u CAD-u prije učitavanja.")),
            ]
            : [];

    /// <summary>
    /// Vidljivost Properties detalja kao zaseban bool: x:Bind na putanju kroz
    /// null objekt (SelectedIssue.Header) NE osvježava prikaz, pa bi panel
    /// zadržao sadržaj STAROG dokumenta nakon otvaranja novog DXF-a.
    /// </summary>
    [ObservableProperty]
    private bool _hasSelectedIssue;

    partial void OnSelectedIssueChanged(IssueDisplay? value)
    {
        HasSelectedIssue = value is not null;
        RefreshCutExclusionUi();
        if (value is not null)
        {
            Viewport.ZoomToIssue(value.Issue);
        }
    }

    // ===== REZATI / NE REZATI po konturi (RC1 minimalni opseg; V2: puni per-contour override) =====

    private const string CutExclusionsExtensionKey = "inostvor.cutExclusions";

    /// <summary>Konture isključene iz reza — vidljive (prigušene), ali plamen ih preskače.</summary>
    private readonly HashSet<int> _excludedContourIds = [];

    [ObservableProperty]
    private bool _canToggleCutExclusion;

    [ObservableProperty]
    private string _toggleCutExclusionLabel = "";

    private IReadOnlyList<Contour> CutContours(GeometryPipelineResult pipeline)
        => _excludedContourIds.Count == 0
            ? pipeline.Contours
            : pipeline.Contours.Where(c => !_excludedContourIds.Contains(c.Id)).ToList();

    private void RefreshCutExclusionUi()
    {
        var contourId = SelectedIssue?.Issue.ContourId ?? -1;
        CanToggleCutExclusion = contourId >= 0 && LastPipeline is not null;
        ToggleCutExclusionLabel = contourId >= 0 && _excludedContourIds.Contains(contourId)
            ? FormattableString.Invariant($"Vrati konturu #{contourId} u rez")
            : FormattableString.Invariant($"Ne reži konturu #{contourId}");
    }

    /// <summary>Sudbina konture na stolu: REZATI ↔ NE REZATI. Undoable (pravilo #5).</summary>
    [RelayCommand]
    private void ToggleCutExclusion()
    {
        var contourId = SelectedIssue?.Issue.ContourId ?? -1;
        if (contourId < 0 || LastPipeline is null)
        {
            return;
        }

        _undoService.Execute(new CutExclusionCommand(this, contourId, exclude: !_excludedContourIds.Contains(contourId)));
    }

    private void ApplyCutExclusion(int contourId, bool exclude)
    {
        if (exclude)
        {
            _excludedContourIds.Add(contourId);
        }
        else
        {
            _excludedContourIds.Remove(contourId);
        }

        _project.IsDirty = true;
        StatusText = exclude
            ? FormattableString.Invariant($"Kontura #{contourId} isključena iz reza ({_excludedContourIds.Count} isključenih).")
            : FormattableString.Invariant($"Kontura #{contourId} vraćena u rez ({_excludedContourIds.Count} isključenih).");
        CutExclusionRegeneration = RegenerateAfterExclusionChangeAsync();
    }

    /// <summary>Zadnja regeneracija nakon REZATI/NE REZATI — testovi je awaitaju (determinizam bez čekanja).</summary>
    internal Task CutExclusionRegeneration { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// Regeneracija deriviranog stanja nakon REZATI/NE REZATI: review + putanja se
    /// računaju nad preostalim konturama; geometrija (pipeline) se NE mijenja.
    /// Fire-and-forget iz undoable komande — iznimka NIKAD ne smije srušiti proces.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "Fire-and-forget iz IUndoableCommand.Execute/Undo — neuhvaćena iznimka bi tvrdo srušila aplikaciju; greška se logira i prijavljuje u status.")]
    private async Task RegenerateAfterExclusionChangeAsync()
    {
        var pipeline = LastPipeline;
        if (pipeline is null)
        {
            return;
        }

        try
        {
            var technology = ActiveTechnology;
            var cutContours = CutContours(pipeline);
            _lastReview = await Task.Run(() => _reviewer.Review(cutContours, technology)).ConfigureAwait(true);
            RebuildIssuesAndScene(pipeline, preserveSelection: true);

            if (!pipeline.Report.HasErrors)
            {
                var toolpath = cutContours.Count > 0
                    ? await Task.Run(() => _toolpathGenerator.Generate(cutContours, technology)).ConfigureAwait(true)
                    : null;
                LastToolpath = toolpath;
                MergeLeadDiagnostics(pipeline, cutContours, toolpath, preserveSelection: true);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Regeneracija nakon REZATI/NE REZATI nije uspjela.");
            StatusText = "Greška pri regeneraciji putanje — detalji u konzoli.";
        }
    }

    /// <summary>REZATI/NE REZATI kao IUndoableCommand — Ctrl+Z vraća odluku (pravilo #5).</summary>
    private sealed class CutExclusionCommand(MainViewModel owner, int contourId, bool exclude) : IUndoableCommand
    {
        public string Description => exclude
            ? FormattableString.Invariant($"Ne reži konturu #{contourId}")
            : FormattableString.Invariant($"Vrati konturu #{contourId} u rez");

        public void Execute() => owner.ApplyCutExclusion(contourId, exclude);

        public void Undo() => owner.ApplyCutExclusion(contourId, !exclude);
    }

    /// <summary>
    /// Dopunjuje nalaze dijagnostikom leadova (ADR-007) IZVEDENOM iz gotove putanje —
    /// izostavljeni/skraćeni leadovi (otpad preuzak → pierce na rezu). Računa se tek
    /// kad putanja postoji, pa se nadovezuje na topološke nalaze i osvježava panel.
    /// </summary>
    private void MergeLeadDiagnostics(
        GeometryPipelineResult pipeline, IReadOnlyList<Contour> cutContours, ToolpathProgram? toolpath, bool preserveSelection)
    {
        if (toolpath is null)
        {
            return;
        }

        var leadFindings = _leadDiagnostics.Analyze(toolpath, ActiveTechnology, cutContours);
        if (leadFindings.Count == 0)
        {
            return;
        }

        foreach (var finding in leadFindings)
        {
            _logger.LogWarning("[{Code}] {Message}", finding.Code, finding.Message);
        }

        _lastReview = [.. _lastReview, .. leadFindings];
        RebuildIssuesAndScene(pipeline, preserveSelection);
    }

    partial void OnLastPipelineChanged(GeometryPipelineResult? value)
    {
        if (value is null)
        {
            _lastReview = [];
            Issues = [];
            SelectedIssue = null;
            Viewport.SetScene(RenderScene.Empty);
            RefreshCutExclusionUi();
            return;
        }

        RebuildIssuesAndScene(value, preserveSelection: false);
    }

    /// <summary>
    /// Validacijski nalazi + Manufacturing Review (ADR-007) u ISTOM panelu: klik radi
    /// postojeći ZoomToIssue, review nalazi dodatno nose prijedloge. Kod REZATI/NE
    /// REZATI promjene odabir se ČUVA (operater ostaje na nalazu koji je odlučivao).
    /// </summary>
    private void RebuildIssuesAndScene(GeometryPipelineResult pipeline, bool preserveSelection)
    {
        var selectedCode = preserveSelection ? SelectedIssue?.Issue.Code : null;
        var selectedContourId = SelectedIssue?.Issue.ContourId ?? -1;

        var reviewIssues = _lastReview.Select(f => f.ToValidationIssue()).ToList();
        Issues =
        [
            .. pipeline.Report.Issues.Select(i => new IssueDisplay(i, SuggestionsFor(i))),
            .. _lastReview.Select(f => new IssueDisplay(
                f.ToValidationIssue(),
                f.Suggestions.Select(SuggestionDisplay.From).ToList())),
        ];
        SelectedIssue = selectedCode is null
            ? null
            : Issues.FirstOrDefault(i => i.Issue.Code == selectedCode && i.Issue.ContourId == selectedContourId);

        // Scena dobiva SVE nalaze (markeri) + NE REZATI konture (prigušeni prikaz).
        Viewport.SetScene(new RenderScene(
            pipeline.Contours, [.. pipeline.Report.Issues, .. reviewIssues], [.. _excludedContourIds]));
        RefreshCutExclusionUi();
    }

    public MainViewModel(
        IUndoService undoService,
        IDxfImporter importer,
        IFilePickerService filePicker,
        IGeometryPipeline pipeline,
        IToolpathGenerator toolpathGenerator,
        IManufacturingReviewer reviewer,
        ILeadDiagnostics leadDiagnostics,
        IPostProcessorCatalog postCatalog,
        IFileSaveService fileSave,
        ProjectViewModel project,
        JobViewModel job,
        ProjectSession session,
        ISelectionService selection,
        IPartProcessor partProcessor,
        ILogger<MainViewModel> logger)
    {
        ArgumentNullException.ThrowIfNull(undoService);
        ArgumentNullException.ThrowIfNull(importer);
        ArgumentNullException.ThrowIfNull(filePicker);
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(toolpathGenerator);
        ArgumentNullException.ThrowIfNull(reviewer);
        ArgumentNullException.ThrowIfNull(leadDiagnostics);
        ArgumentNullException.ThrowIfNull(postCatalog);
        ArgumentNullException.ThrowIfNull(fileSave);
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentNullException.ThrowIfNull(partProcessor);
        ArgumentNullException.ThrowIfNull(logger);

        _undoService = undoService;
        _importer = importer;
        _filePicker = filePicker;
        _pipeline = pipeline;
        _toolpathGenerator = toolpathGenerator;
        _reviewer = reviewer;
        _leadDiagnostics = leadDiagnostics;
        _postCatalog = postCatalog;
        _fileSave = fileSave;
        _project = project;
        _job = job;
        _session = session;
        _selection = selection;
        _partProcessor = partProcessor;
        _logger = logger;

        _undoService.StateChanged += (_, _) =>
        {
            UndoCommand.NotifyCanExecuteChanged();
            RedoCommand.NotifyCanExecuteChanged();
        };

        // Dodavanje/brisanje dijela u Exploreru → projekt je „prljav" (ADR-013 rev.2 §2).
        _job.Parts.CollectionChanged += (_, _) => _session.MarkDirty();

        // ADR-015: odabir dijela u Exploreru → canvas prikaže baš taj dio (selekcija → scena).
        _selection.Changed += (_, _) => ShowSelectedPart();
    }

    /// <summary>
    /// ADR-015: gradi scenu canvasa iz ODABRANOG dijela. Geometrija/toolpath dolaze iz njegova
    /// (cacheiranog, ADR-014) <see cref="PartResult"/> — bez ponovnog računanja. Prazna/sekcijska
    /// selekcija čisti canvas. Reuse postojećeg <see cref="RenderScene"/>/SceneRenderera.
    /// </summary>
    private void ShowSelectedPart()
    {
        if (_selection.Current is not Part part)
        {
            Viewport.SetScene(RenderScene.Empty);
            LastToolpath = null;
            return;
        }

        var result = _partProcessor.Process(part, _session.Document.DxfSources);

        var issues = new List<ValidationIssue>(result.Validation.Issues);
        foreach (var finding in result.Review)
        {
            issues.Add(finding.ToValidationIssue());
        }

        Viewport.SetScene(new RenderScene(result.Contours, issues));
        LastToolpath = result.Toolpaths.Count > 0 ? result.Toolpaths[0].Program : null;
    }

    [RelayCommand]
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "Korisnička komanda: nijedna greška (npr. WinUI file picker padne pod elevacijom) ne smije srušiti aplikaciju; logira se i prijavljuje u status.")]
    private async Task OpenDxfAsync()
    {
        string? path;
        try
        {
            path = await _filePicker.PickOpenFileAsync([".dxf"]).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            // WinUI FileOpenPicker NE radi u elevated (Administrator) procesu —
            // shell broker padne prije prikaza dijaloga. Ne rušimo aplikaciju.
            _logger.LogError(ex, "Otvaranje dijaloga za odabir datoteke nije uspjelo (pokrenuto kao administrator?).");
            StatusText = "Odabir datoteke nije moguć — ne pokreći aplikaciju kao administrator.";
            return;
        }

        if (path is null)
        {
            return; // korisnik odustao — nije događaj vrijedan loga
        }

        StatusText = FormattableString.Invariant($"Učitavanje: {Path.GetFileName(path)}…");

        // Novi dokument = nove konture s novim Id-jevima — stare odluke ne vrijede.
        _excludedContourIds.Clear();

        // Izvor se u projekt dodaje TEK NAKON uspješnog importa — neuspjeh je ranije
        // ostavljao fantomski DXF izvor u projektu (i markirao projekt dirty), koji bi
        // se potom i spremio u .ino datoteku.
        if (await ProcessDxfAsync(path).ConfigureAwait(true))
        {
            _project.AddDxf(path);
        }
    }

    /// <summary>
    /// Uvoz + geometrijski cjevovod (+ putanja, osim ako je preuzeta iz cachea).
    /// Vraća false ako je import neuspješan (cjevovod se tada ne pokreće).
    /// </summary>
    private async Task<bool> ProcessDxfAsync(string path, bool skipToolpath = false)
    {
        // Import je CPU/IO posao — ne blokira UI thread.
        var result = await Task.Run(() => _importer.Import(path)).ConfigureAwait(true);

        if (!result.Success)
        {
            _logger.LogError("DXF import neuspješan ({Importer}): {Error}", _importer.Name, result.Error);
            StatusText = "Import neuspješan — detalji u konzoli";
            return false;
        }

        LastImport = result;
        if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation(
                "DXF učitan: {Entities} entiteta, {Segments} segmenata, layeri: [{Layers}], jedinice: {Units} (×{Scale}), upozorenja: {WarningCount}.",
                result.Entities.Count,
                result.TotalSegmentCount,
                string.Join(", ", result.Layers),
                result.SourceUnits,
                result.UnitScaleToMm,
                result.Warnings.Count);
        }

        foreach (var w in result.Warnings.Take(20))
        {
            _logger.LogWarning("[{Code}] {Message}", w.Code, w.Message);
        }

        if (result.Warnings.Count > 20)
        {
            _logger.LogWarning("… i još {More} upozorenja (puni popis u log datoteci).", result.Warnings.Count - 20);
        }

        // M3: detekcija kontura + klasifikacija + validacija.
        var pipeline = await Task.Run(() => _pipeline.Process(result.Entities, ContourBuildSettings.Default)).ConfigureAwait(true);

        // Manufacturing Review (ADR-007): topološke promjene kerfa — samo za konture
        // koje se STVARNO režu (REZATI/NE REZATI filtar). Računa se PRIJE dodjele
        // LastPipeline jer OnLastPipelineChanged spaja nalaze u Issues/scenu.
        var technology = ActiveTechnology;
        var cutContours = CutContours(pipeline);
        _lastReview = await Task.Run(() => _reviewer.Review(cutContours, technology)).ConfigureAwait(true);
        foreach (var finding in _lastReview)
        {
            _logger.LogWarning("[{Code}] {Message}", finding.Code, finding.Message);
        }

        LastPipeline = pipeline;

        var outer = pipeline.Contours.Count(c => c.Kind == ContourKind.Outer);
        var holes = pipeline.Contours.Count(c => c.Kind == ContourKind.Hole);
        var open = pipeline.Contours.Count(c => c.Kind == ContourKind.Open);
        if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation(
                "Konture: {Total} ({Outer} vanjskih, {Holes} rupa, {Open} otvorenih); automatskih spojeva: {Joins}. Validacija: {Errors} grešaka, {Warnings} upozorenja, {Infos} informacija.",
                pipeline.Contours.Count, outer, holes, open, pipeline.Joins.Count,
                pipeline.Report.ErrorCount, pipeline.Report.WarningCount, pipeline.Report.InfoCount);
        }

        foreach (var issue in pipeline.Report.Issues.Take(30))
        {
            var level = issue.Severity switch
            {
                ValidationSeverity.Error => LogLevel.Error,
                ValidationSeverity.Warning => LogLevel.Warning,
                _ => LogLevel.Information,
            };
            if (_logger.IsEnabled(level))
            {
                _logger.Log(level, "[{Code}] {Message}", issue.Code, issue.Message);
            }
        }

        if (pipeline.Report.Issues.Count > 30)
        {
            if (_logger.IsEnabled(LogLevel.Information))
            {
                _logger.LogInformation("… i još {More} nalaza validacije.", pipeline.Report.Issues.Count - 30);
            }
        }

        var errorSuffix = pipeline.Report.HasErrors
            ? FormattableString.Invariant($", {pipeline.Report.ErrorCount} GREŠAKA")
            : string.Empty;
        StatusText = FormattableString.Invariant(
            $"Učitano: {Path.GetFileName(path)} — {pipeline.Contours.Count} kontura ({outer} vanjskih, {holes} rupa, {open} otvorenih){errorSuffix}");

        if (skipToolpath)
        {
            return true; // putanja dolazi iz valjanog cachea
        }

        // M5: putanja se generira samo kad validacija nema grešaka.
        if (pipeline.Report.HasErrors)
        {
            LastToolpath = null;
            _logger.LogWarning("Putanja NIJE generirana — validacija ima {Errors} grešaka.", pipeline.Report.ErrorCount);
            return true; // import je USPIO — izvor pripada projektu, samo putanje nema
        }

        var toolpath = await Task.Run(() => _toolpathGenerator.Generate(cutContours, ActiveTechnology)).ConfigureAwait(true);
        LastToolpath = toolpath;
        MergeLeadDiagnostics(pipeline, cutContours, toolpath, preserveSelection: false);
        if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation(
                "Putanja: {Sequences} sekvenci (pierce), rez {CutLength:0.#} mm ({CutTime:0.#} s), brzi hodovi {RapidLength:0.#} mm ({RapidTime:0.#} s), probijanja {PierceTime:0.#} s — ukupno {Total:0.#} s.",
                toolpath.Sequences.Count,
                toolpath.Statistics.CutLength, toolpath.Statistics.CutTimeSeconds,
                toolpath.Statistics.RapidLength, toolpath.Statistics.RapidTimeSeconds,
                toolpath.Statistics.PierceTimeSeconds, toolpath.Statistics.TotalTimeSeconds);
        }

        return true;
    }

    private bool CanUndo() => _undoService.CanUndo;

    private bool CanRedo() => _undoService.CanRedo;

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo()
    {
        _undoService.Undo();
        StatusText = "Poništeno";
    }

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo()
    {
        _undoService.Redo();
        StatusText = "Ponovljeno";
    }
}
