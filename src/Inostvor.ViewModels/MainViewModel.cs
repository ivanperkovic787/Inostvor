using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Inostvor.Post;
using Inostvor.Rendering.Scene;
using Inostvor.Sdk.Post;

namespace Inostvor.ViewModels;

/// <summary>
/// Shell ViewModel: status traka, Undo/Redo i otvaranje DXF datoteka (M2).
/// Rezultat importa drži se u <see cref="LastImport"/> — Canvas (M4) i
/// Project Explorer (M3) vezat će se na njega.
/// </summary>
public sealed partial class MainViewModel : ObservableObject, IOperatorPauseState, ICanvasHost, IImportStatusSink
{
    private readonly IUndoService _undoService;
    private readonly IDxfImporter _importer;
    private readonly IFilePickerService _filePicker;
    private readonly IPostProcessorCatalog _postCatalog;
    private readonly IFileSaveService _fileSave;
    private readonly ProjectViewModel _project;
    private readonly JobViewModel _job;
    private readonly ProjectSession _session;
    private readonly ISelectionService _selection;
    private readonly IPartProcessor _partProcessor;
    private readonly IMessageService _messages;
    private readonly Cad.CadViewerViewModel _cadViewer;
    private readonly IImportClassificationDialog? _importDialog; // ADR-033 korak 4
    private readonly IImportIdentityProvider? _importIdentities; // F0: ključ projektnog cachea (ADR-006)
    private readonly IBaseToolpathCache? _baseToolpaths;         // ADR-035 Inc 1 (6b-1): Layer-1 cache
    private readonly ISinglePartPicker? _singlePartPicker;       // ADR-037 §5: birač pozicije (0 ili >1 označeno)
    private readonly IMarkerDxfExporter _markerExporter;
    private readonly ILogger<MainViewModel> _logger;
    private readonly UndoCoordinator _undoCoordinator;               // 10.2a: snimanje i vraćanje snapshota dokumenta
    private readonly IGCodeViewer? _gcodeViewer;                     // 10.6: pregled G-koda u vanjskom editoru

    [ObservableProperty]
    private string _statusText = "Spremno";

    /// <summary>
    /// Nalaz 6.4: naziv projekta za prikaz — ime DATOTEKE („ino1.ino"), ne <c>ProjectDocument.Name</c>
    /// (koji je najčešće „Bez naziva"). Postavlja se na Novi / Spremi / Otvori; jedini konzument su
    /// <see cref="WindowTitle"/> i <see cref="ProjectStateText"/>.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    [NotifyPropertyChangedFor(nameof(ProjectStateText))]
    private string _projectDisplayName = UntitledProject;

    /// <summary>
    /// Nalaz 6.4: ČISTO zrcalo <c>ProjectSession.IsDirty</c> za binding — MainViewModel ovdje ne odlučuje
    /// ništa, samo projicira. Održava se pretplatom na <c>ProjectSession.DirtyChanged</c> u konstruktoru.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    [NotifyPropertyChangedFor(nameof(ProjectStateText))]
    private bool _hasUnsavedChanges;

    private const string UntitledProject = "Bez naziva";

    /// <summary>Nalaz 6.4: naslov prozora — „Inostvor — ino1.ino *". Window.Title nije bindable, postavlja ga MainWindow.</summary>
    public string WindowTitle
        => HasUnsavedChanges
            ? FormattableString.Invariant($"Inostvor — {ProjectDisplayName} *")
            : FormattableString.Invariant($"Inostvor — {ProjectDisplayName}");

    /// <summary>
    /// Nalaz 6.4: desni segment statusne trake. NAMJERNO odvojen od <see cref="StatusText"/>: ono je zadnja
    /// PORUKA (prepisuje se na svaku radnju), ovo je trajno STANJE projekta. Lijepljenje jednog na drugo
    /// značilo bi da „Poništeno" izbriše indikator iako projekt i dalje ima nespremljene promjene.
    /// </summary>
    public string ProjectStateText
        => HasUnsavedChanges
            ? FormattableString.Invariant($"{ProjectDisplayName} — nespremljene promjene")
            : ProjectDisplayName;

    [ObservableProperty]
    private ImportResult? _lastImport;

    [ObservableProperty]
    private ToolpathProgram? _lastToolpath;

    /// <summary>ADR-045 A-8.3.8: sva deklarirana pravila + broj pogođenih kontura (prati LastToolpath).</summary>
    [ObservableProperty]
    private IReadOnlyList<RuleLegendItem> _ruleLegend = [];

    /// <summary>
    /// Nalaz 7.3b: zašto je izvoz G-koda blokiran (prazno = nije). Zasivljen gumb bez objašnjenja samo premješta
    /// problem — prije je gumb bio AKTIVAN i opasan, poslije bi bio siv i neobjašnjen. Isti obrazac kao
    /// <c>SaveBlockedReason</c> (nalaz 3.1) i <c>ApplyProfileBlockedReason</c> (7.2).
    /// </summary>
    [ObservableProperty]
    private string _exportGCodeBlockedReason = "";

    /// <summary>ADR-040 A-6: ima li legenda stavki (vidljivost HUD sekcije).</summary>
    public bool HasRuleLegend => RuleLegend.Count > 0;

    partial void OnRuleLegendChanged(IReadOnlyList<RuleLegendItem> value) => OnPropertyChanged(nameof(HasRuleLegend));

    [ObservableProperty]
    private IssueDisplay? _selectedIssue;

    [ObservableProperty]
    private IReadOnlyList<IssueDisplay> _issues = [];

    public ViewportViewModel Viewport { get; } = new();

    public SimulationViewModel Simulation { get; } = new();

    /// <summary>
    /// Nesting N1: prikaz posla grupiranog po `Stroj · Materijal · Debljina`. Gradi se u ctoru (treba
    /// <see cref="JobViewModel"/>), ne ovdje.
    /// </summary>
    public NestingViewModel Nesting { get; }

    // Status-HUD (ADR-022): CAD-stil traka u kutu canvasa — aktivni dio + mjerilo. Ne Properties.
    [ObservableProperty]
    private string _hudName = string.Empty;

    [ObservableProperty]
    private string _hudFootprint = string.Empty;

    [ObservableProperty]
    private string _hudStage = string.Empty;

    /// <summary>Oznaka mjerne trake (okrugla mm/m vrijednost) — CAD scale bar umjesto „px/mm".</summary>
    [ObservableProperty]
    private string _hudScale = string.Empty;

    /// <summary>Duljina mjerne trake u PIKSELIMA koja odgovara <see cref="HudScale"/> vrijednosti.</summary>
    [ObservableProperty]
    private double _hudScaleBarPixels;

    /// <summary>Ima li HUD što prikazati (aktivni dio odabran).</summary>
    public bool HasHud => !string.IsNullOrEmpty(HudName);

    /// <summary>ADR-035 (2·C-3b1b): Job koristi DEFAULT referencu (granice scene + (0,0)) — bez overridea.</summary>
    public Rendering.Scene.ReferenceFrame? Reference => null;

    partial void OnHudNameChanged(string value) => OnPropertyChanged(nameof(HasHud));

    // ADR-035 Inc 2·C-2: radni način glavnog prozora. Prijelaz je SAMO promjena moda — Job state
    // (selekcija/ActivePart, tehnologija, toolpath, nesting, session) ostaje netaknut; ništa se ne
    // reloada ni pregrađuje. SinglePart tijelo je u 2·C-2 placeholder; stvarni workspace = 2·C-3.
    [ObservableProperty]
    private WorkspaceMode _workspaceMode = WorkspaceMode.Job;

    public bool IsJobMode => WorkspaceMode == WorkspaceMode.Job;

    public bool IsSinglePartMode => WorkspaceMode == WorkspaceMode.SinglePart;

    /// <summary>Nesting N1: treći radni način — slaganje na limove.</summary>
    public bool IsNestingMode => WorkspaceMode == WorkspaceMode.Nesting;

    /// <summary>C1 izrez 2: CAD pregled (samo citanje). JOB je u ovom modu zamrznut — Undo/Redo ne djeluju.</summary>
    public bool IsCadMode => WorkspaceMode == WorkspaceMode.Cad;

    private WorkspaceMode _previousWorkspaceMode = WorkspaceMode.Job;

    /// <summary>
    /// C1 izrez 9c: podignut kad se NAPUSTI CAD mod (bilo kojim putem). Pretplatnik (MainWindow) tada zatvara CAD
    /// pregled, cime se poništava eventualno asinkrono ucitavanje koje jos traje.
    /// </summary>
    public event EventHandler? CadModeExited;

    partial void OnWorkspaceModeChanged(WorkspaceMode value)
    {
        var left = _previousWorkspaceMode;
        _previousWorkspaceMode = value;
        if (left == WorkspaceMode.Cad && value != WorkspaceMode.Cad)
        {
            CadModeExited?.Invoke(this, EventArgs.Empty);
        }

        OnPropertyChanged(nameof(IsJobMode));
        OnPropertyChanged(nameof(IsSinglePartMode));
        OnPropertyChanged(nameof(IsNestingMode));
        OnPropertyChanged(nameof(IsCadMode));

        // Zaštita JOB-a: CanExecute ovisi o modu, pa ga treba ponovno pitati pri svakom prijelazu.
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
        EditSelectedPartInCadCommand.NotifyCanExecuteChanged();
    }

    /// <summary>C1 izrez 2: ulazak u CAD pregled — samo promjena moda, JOB state se ne dira.</summary>
    [RelayCommand]
    private void EnterCadMode() => WorkspaceMode = WorkspaceMode.Cad;

    /// <summary>Prelazak iz CAD-a u JOB bez gašenja CAD-a.</summary>
    /// <remarks>
    /// CAD se samo „parkira": otvoreni crtež(i), odabir, povijest, pogled i nespremljene izmjene ostaju kakvi jesu, pa povratak u CAD
    /// zatiče ostavljeno stanje. Zato se ništa ne pita ni ne odbacuje; nespremljene izmjene štiti <see cref="ConfirmCloseAsync"/>
    /// pri zatvaranju prozora i zaštite pri otvaranju drugog crteža u CAD-u. Naziv ostaje zbog postojećeg ugovora naredbe.
    /// </remarks>
    [RelayCommand]
    private async Task BackFromCadAsync()
    {
        // Crteži koji uređuju JOB poziciju: pitanje „spremiti promjene u JOB?" (Ne = JOB ostaje s izvornikom, crtež ostaje parkiran).
        if (!await _cadViewer.OfferSaveEditSessionsAsync().ConfigureAwait(true))
        {
            return;
        }

        WorkspaceMode = WorkspaceMode.Job;
    }

    private bool _closeDecisionPending;

    /// <summary>
    /// Smije li se prozor zatvoriti: najprije CAD (ako ima nespremljenih izmjena), pa JOB. Single-flight: ponovljeni poziv dok je
    /// odluka u tijeku vraća <c>false</c> (zatvaranje ostaje otkazano) i ne otvara drugi dijalog; zastavica se postavlja PRIJE prvog čekanja.
    /// </summary>
    public async Task<bool> ConfirmCloseAsync()
    {
        if (_closeDecisionPending)
        {
            return false;
        }

        _closeDecisionPending = true;
        try
        {
            if (!await _cadViewer.ConfirmDiscardAsync().ConfigureAwait(true))
            {
                return false;
            }

            return await ConfirmDiscardUnsavedAsync().ConfigureAwait(true);
        }
        finally
        {
            _closeDecisionPending = false;
        }
    }

    /// <summary>
    /// Nesting N1: ulazak u Nesting mode. Za razliku od Single Parta, NE traži odabranu poziciju — nesting
    /// je operacija nad CIJELIM poslom, pa nema pickera ni pravila po broju označenih.
    /// </summary>
    /// <summary>
    /// Ima li posao ijednu poziciju. Gejta ulaz u Nesting i Single Part: oba moda nad praznim poslom nemaju
    /// što pokazati — Nesting bi bio prazan popis grupa, Single Part picker bez ijedne ponuđene pozicije.
    /// Zasivljen gumb je istina o stanju; omogućen gumb koji ne napravi ništa je obećanje koje ne vrijedi.
    /// </summary>
    public bool HasParts => _job.Parts.Count > 0;

    [RelayCommand(CanExecute = nameof(HasParts))]
    private void EnterNestingMode()
    {
        if (IsCadMode)
        {
            return; // CAD se napušta samo kroz BackFromCadAsync (zaštita nespremljenih izmjena)
        }

        // N2b-1: ulazak uvijek počinje na popisu grupa, ne na limu iz prošlog posjeta. N6.1 §14: istim putem kao
        // „← Natrag" — puno zatvaranje lima pa obnova grupa nad trenutnim stanjem.
        Nesting.BackToGroups();
        WorkspaceMode = WorkspaceMode.Nesting;
    }

    [RelayCommand]
    private void EnterSinglePart()
    {
        if (IsCadMode)
        {
            return;
        }

        // Povratak vodi tamo odakle se došlo: iz Nestinga (Limovi) natrag u Nesting, ne u Job.
        SetReturnToNestingSheet(WorkspaceMode == WorkspaceMode.Nesting);
        WorkspaceMode = WorkspaceMode.SinglePart;
    }

    // ADR-037 §5: GLAVNI ulaz u Single Part mode (izbornik/toolbar). Pravilo po broju OZNAČENIH pozicija
    // (Selection; izvor — stablo ili traka — nebitan, ADR-036):
    //  • točno 1 → ODMAH otvori tu poziciju (bez pickera i potvrde — najčešći slučaj, mora biti brz),
    //  • 0 ili >1 → picker VEĆ OTVORENIH pozicija; kod >1 poruka „odaberi jednu" i NIKAD auto-prva.
    // Desni klik na poziciju ostaje zaseban brzi shortcut (EnterSinglePart nad Current).
    [RelayCommand(CanExecute = nameof(HasParts))]
    private async Task EnterSinglePartModeAsync()
    {
        if (IsCadMode)
        {
            return;
        }

        var selected = _selection.SelectedItems.OfType<Part>().ToList();

        Part? target;
        if (selected.Count == 1)
        {
            target = selected[0]; // jednoznačno → direktno, bez pickera
        }
        else
        {
            var open = _job.Parts.Select(p => p.Part).ToList();
            if (open.Count == 0 || _singlePartPicker is null)
            {
                return; // nema otvorenih pozicija (ili pickera) → ostani u Jobu
            }

            var prompt = selected.Count > 1
                ? "Odabrano je više pozicija — odaberi jednu za Single Part mode."
                : "Odaberi poziciju za Single Part mode.";
            target = await _singlePartPicker.PickAsync(open, prompt);
            if (target is null)
            {
                return; // Odustani → ostani u Jobu
            }
        }

        _selection.SetActive(target); // ADR-037 O2: Current=target; SelectedItems nepromijenjeni
        SetReturnToNestingSheet(WorkspaceMode == WorkspaceMode.Nesting); // povratak tamo odakle se došlo (Limovi)
        WorkspaceMode = WorkspaceMode.SinglePart;
    }

    [RelayCommand]
    private void BackToJob()
    {
        if (IsCadMode)
        {
            return;
        }

        WorkspaceMode = WorkspaceMode.Job;
    }

    // ---- Single Part s nesting lima ----------------------------------------------------------------------
    //
    // Ulaz s lima pamti povratak: „← Natrag" iz Single Parta tada vodi na ISTI otvoreni lim (bez BackToGroups),
    // inače u Job kao i dosad. Izmjene dijela u Single Partu (izostavljanje, nul-točka, tehnologija…) idu na Part,
    // pa ih lim vidi; rotacija Single Parta je orijentacija pripreme (ADR-035 P2) i ne pomiče komad na limu.

    private bool _returnToNestingSheet;

    /// <summary>Tooltip gumba „← Natrag" u Single Partu — kamo vodi.</summary>
    public string SinglePartBackTooltip => _returnToNestingSheet ? "Natrag na lim" : "Natrag na Job";

    private bool CanOpenSinglePartFromSheet() => Nesting.SelectedPlacementPart is not null;

    /// <summary>Izbornik lima: otvori dio JEDINOG odabranog komada u Single Partu.</summary>
    [RelayCommand(CanExecute = nameof(CanOpenSinglePartFromSheet))]
    private void OpenSinglePartFromSheet()
    {
        if (Nesting.SelectedPlacementPart is { } part)
        {
            OpenSinglePartFor(part, fromSheet: true);
        }
    }

    /// <summary>Ulaz u Single Part za zadani dio; <paramref name="fromSheet"/> = povratak na otvoreni lim.</summary>
    internal void OpenSinglePartFor(Part part, bool fromSheet)
    {
        ArgumentNullException.ThrowIfNull(part);
        if (IsCadMode)
        {
            return;
        }

        _selection.SetActive(part); // ADR-037 O2: Current = dio; SelectedItems nepromijenjeni
        SetReturnToNestingSheet(fromSheet);
        WorkspaceMode = WorkspaceMode.SinglePart;
    }

    /// <summary>„← Natrag" iz Single Parta: na lim ako se s njega ušlo, inače u Job.</summary>
    [RelayCommand]
    private void BackFromSinglePart()
    {
        if (IsCadMode)
        {
            return;
        }

        var toSheet = _returnToNestingSheet;
        SetReturnToNestingSheet(false);
        WorkspaceMode = toSheet ? WorkspaceMode.Nesting : WorkspaceMode.Job;
    }

    private void SetReturnToNestingSheet(bool value)
    {
        if (_returnToNestingSheet != value)
        {
            _returnToNestingSheet = value;
            OnPropertyChanged(nameof(SinglePartBackTooltip));
        }
    }

    private void UpdateHudScale()
    {
        // Jedan izvor istine za mjernu traku — dijeli ga i Single Part HUD (ADR-035 2·C-3).
        (HudScale, HudScaleBarPixels) = ScaleBar.Compute(Viewport.Camera.Scale);
    }

    partial void OnLastToolpathChanged(ToolpathProgram? value)
    {
        Simulation.SetProgram(value);
        // A-8.3.8: SVA deklarirana pravila + broj pogođenih kontura (uklj. ona s nulom). Zamjenjuje Build(),
        // koji se izvodio samo iz pogođenih poteza pa nulu nije mogao ni prikazati.
        RuleLegend = PathRuleLegendText.BuildUsage(value);
        ExportGCodeCommand.NotifyCanExecuteChanged();

        // 10.6: pregled dijeli gate s izvozom, pa mora dijeliti i obavijest. Bez ovoga je gumb ostajao
        // trajno zasivljen — CanExecute je bio točan, ali ga nitko nije ponovno pitao.
        PreviewGCodeCommand.NotifyCanExecuteChanged();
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

    /// <summary>ADR-027: uključena automatska operaterska pauza (Job/Project razina).</summary>
    [ObservableProperty]
    private bool _pauseEnabled;

    /// <summary>ADR-027: interval automatske pauze u minutama RADA (rapid + pierce + cut).</summary>
    [ObservableProperty]
    private double _pauseIntervalMinutes = 5.0;

    /// <summary>Trenutna politika pauze sastavljena iz UI stanja (ADR-027).</summary>
    private PausePolicy CurrentPausePolicy => new()
    {
        Enabled = PauseEnabled,
        IntervalMinutes = PauseIntervalMinutes,
    };

    /// <summary>
    /// ADR-027: pretpostavljeni najdulji SIGURAN niz rezanja između pauza (koliko kompresor/tank
    /// izdrži). Iznad toga nudimo pauzu prije G-koda, a prijedlog intervala je clamp(ukupno/2, 1, ovo). [min]
    /// </summary>
    private const double RecommendedMaxStretchMinutes = 5.0;

    private ProjectDocument CurrentDocument()
    {
        // ADR-024: REZATI/NE REZATI je per-part (Part.ExcludedContourIds) i putuje kroz dijelove
        // (_job.ToDocument). Legacy projektni „inostvor.cutExclusions" ekstenzija se više NE piše.
        // ADR-027: politika pauze je Job/Project razina — sprema se na dokument.
        var baseDocument = _project.BuildDocument(
            ActiveTechnology, ActiveMachine, Simulation.CurrentTime, Simulation.SpeedMultiplier)
            with { Pause = CurrentPausePolicy };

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

        // F0: bez identiteta importera ključ za DXF izvore ne postoji → ne spremati (nikad ključ bez importera).
        if (_project.DxfSources.Count > 0 && _importIdentities is null)
        {
            return null;
        }

        return new ToolpathCache(
            CacheKey.ComputeInputHash(_project.DxfSources, ActiveTechnology, _importIdentities),
            CacheKey.PipelineVersion,
            LastToolpath);
    }

    /// <summary>
    /// Nalaz 6.2: JEDINI čuvar nespremljenog rada. Zove se prije SVAKE destruktivne radnje (novi projekt,
    /// otvaranje drugog projekta, zatvaranje aplikacije).
    ///
    /// Autoritet je <c>ProjectSession.IsDirty</c> — jedini flag koji doista prati sve izmjene (dokument,
    /// rotacija, nul-točka, tehnologija). <c>ProjectViewModel.IsDirty</c> se NE koristi: postavlja se samo pri
    /// dodavanju DXF-a, pa bi kao zaštita bio lažno umirujuć.
    ///
    /// Vraća <c>true</c> ako se smije nastaviti. „Spremi" koji korisnik odustane (ne odabere datoteku) NE
    /// propušta dalje — inače bi odustajanje od spremanja tiho značilo odbacivanje.
    /// </summary>
    public async Task<bool> ConfirmDiscardUnsavedAsync()
    {
        if (!_session.IsDirty)
        {
            return true; // čisto → bez dijaloga
        }

        var choice = await _messages.AskUnsavedChangesAsync(
            "Nespremljene promjene",
            "Projekt ima promjene koje nisu spremljene. Želite li ih spremiti prije nastavka?")
            .ConfigureAwait(true);

        return choice switch
        {
            UnsavedChangesChoice.Save => await SaveAndConfirmAsync().ConfigureAwait(true),
            UnsavedChangesChoice.Discard => true, // svjesno odbacivanje
            _ => false,                            // Odustani — radnja se prekida
        };
    }

    /// <summary>Spremi i javi je li spremanje DOISTA prošlo (korisnik je mogao odustati od izbora datoteke).</summary>
    private async Task<bool> SaveAndConfirmAsync()
    {
        await SaveProjectAsync().ConfigureAwait(true);
        return !_session.IsDirty;
    }

    [RelayCommand]
    private async Task NewProjectAsync()
    {
        if (!await ConfirmDiscardUnsavedAsync().ConfigureAwait(true))
        {
            return;
        }

        NewProjectCore();
    }

    /// <summary>
    /// Zatvori aktualni JOB: uvijek pita o spremanju (Spremi / Ne spremi / Odustani), pa ostavlja prazan projekt.
    /// Nema paralelnih JOB-ova (zasad), pa „zatvoriti" znači vratiti se na prazno stanje u Job modu.
    /// </summary>
    [RelayCommand]
    private async Task CloseJobAsync()
    {
        if (IsCadMode)
        {
            return; // CAD se napušta samo kroz BackFromCadAsync (zaštita nespremljenih izmjena)
        }

        if (!await ConfirmDiscardUnsavedAsync().ConfigureAwait(true))
        {
            return;
        }

        WorkspaceMode = WorkspaceMode.Job;
        NewProjectCore();
        StatusText = "JOB zatvoren.";
    }

    private void NewProjectCore()
    {
        // Prazan projekt: resetiraj bazu (Id/naziv/putanja/izvori), Explorer (dijelovi/limovi),
        // REZATI odluke, selekciju i canvas. Sesija postaje čista (nema nespremljenih promjena).
        var document = new ProjectDocument { Name = "Bez naziva" };
        _project.NewProject();
        _session.Update(document);
        _job.LoadDocument(document);
        _selection.SelectItem(null);
        LastImport = null;
        LastToolpath = null;
        ExportGCodeBlockedReason = string.Empty; // 7.3b: razlog vrijedi za ODABRANI dio — bez odabira nema razloga
        Issues = [];
        SelectedIssue = null;
        HudName = string.Empty;
        PauseEnabled = false; // ADR-027: novi projekt kreće bez automatske pauze
        PauseIntervalMinutes = 5.0;
        Viewport.SetScene(RenderScene.Empty);
        _undoCoordinator.Reset(); // 10.2a: povijest prethodnog projekta se ne smije preliti u novi
        _session.MarkClean();
        ProjectDisplayName = UntitledProject; // 6.4: novi projekt još nema datoteku
        StatusText = "Novi projekt.";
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

        await SaveProjectToAsync(path).ConfigureAwait(true);
    }

    /// <summary>„Spremi kao": uvijek pita za novo ime; original ostaje netaknut, a projekt se nadalje vodi pod novim imenom.</summary>
    [RelayCommand]
    private async Task SaveProjectAsAsync()
    {
        var suggested = _project.FilePath is { } current ? Path.GetFileNameWithoutExtension(current) : _project.Name;
        var path = await _fileSave.PickSavePathAsync(suggested, ".ino").ConfigureAwait(true);
        if (path is null)
        {
            return;
        }

        await SaveProjectToAsync(path).ConfigureAwait(true);
    }

    private async Task SaveProjectToAsync(string path)
    {
        // ProjectSession je jedini izvor istine za persistenciju (ADR-013 rev.2): sastavljeni
        // dokument uđe u sesiju, sprema se sesijin dokument, pa se sesija označi „čistom".
        _session.Update(CurrentDocument());
        await _project.SaveAsync(_session.Document, path, CurrentCache(), _session.SnapshotPartToolpaths(), _baseToolpaths?.Snapshot()).ConfigureAwait(true);
        _session.MarkClean();
        _undoCoordinator.MarkSavePoint(); // 10.2b: povratak Undoom na OVU poziciju ponovno gasi zvjezdicu
        if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation("Projekt spremljen: {Path}", path);
        }
        ProjectDisplayName = Path.GetFileName(path); // 6.4: „Spremi kao" mijenja prikazano ime
        StatusText = FormattableString.Invariant($"Projekt spremljen: {Path.GetFileName(path)}");
        ProjectFileUsed?.Invoke(this, path);
    }

    /// <summary>Projekt je otvoren iz datoteke ili spremljen u nju (osim autosavea) — za popis „Nedavno".</summary>
    public event EventHandler<string>? ProjectFileUsed;

    /// <summary>
    /// Otvara projekt s popisa „Nedavno". Putanja se provjerava TEK OVDJE (pri kliku), u try/catch: datoteka na izvađenom
    /// sticku ili nedostupnom mrežnom disku ne smije srušiti ni zablokirati aplikaciju. Vraća false kad se projekt nije
    /// otvorio (nedostupan, otkazano ili greška) — pozivatelj ga tada izbacuje s popisa samo ako datoteka ne postoji.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "Nedostupna ili oštećena datoteka s popisa Nedavno ne smije srušiti aplikaciju; logira se i prijavljuje u status.")]
    public async Task<bool> OpenRecentProjectAsync(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        bool exists;
        try
        {
            exists = File.Exists(path);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Provjera nedavnog projekta nije uspjela: {Path}", path);
            exists = false;
        }

        if (!exists)
        {
            StatusText = FormattableString.Invariant($"Projekt nije dostupan: {path}");
            await _messages.ShowAsync("Nedavni projekt", FormattableString.Invariant($"Projekt nije dostupan (disk ili mapa ne postoji):\n{path}")).ConfigureAwait(true);
            return false;
        }

        if (!await ConfirmDiscardUnsavedAsync().ConfigureAwait(true))
        {
            return true; // korisnik je odustao; datoteka postoji pa ostaje na popisu
        }

        try
        {
            await OpenProjectAsync(path).ConfigureAwait(true);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Otvaranje nedavnog projekta nije uspjelo: {Path}", path);
            StatusText = "Otvaranje projekta nije uspjelo.";
            return true; // datoteka postoji (oštećena?) — ne izbacuje se s popisa automatski
        }
    }

    [RelayCommand]
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "Korisnička komanda: neispravan .ino ne smije srušiti aplikaciju; logira se i prijavljuje u status.")]
    private async Task OpenProjectFileAsync()
    {
        // Nalaz 6.2: guard ide PRIJE birača datoteka — nema smisla birati projekt pa tek onda pitati smijemo li
        // odbaciti trenutni. Guard NIJE u OpenProjectAsync jer se ona koristi i za oporavak autosavea, gdje
        // pitanje nema smisla (dokument je prazan, a korisnik je već odgovorio na ponudu oporavka).
        if (!await ConfirmDiscardUnsavedAsync().ConfigureAwait(true))
        {
            return;
        }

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

        // ADR-035 Inc 1 (6b-1) — INVARIJANTA (ne optimizacija): seed Layer-1 base-toolpath cachea MORA se
        // dogoditi PRIJE _job.LoadDocument (koji okida Reprocess). Bez toga bi reprocess regenerirao putanje
        // svih dijelova (grunf×N) umjesto cache-hita. Redoslijed: Seed → LoadDocument → Reprocess → HIT → Generate 0×.
        if (loaded.BaseToolpaths is not null)
        {
            _baseToolpaths?.Seed(loaded.BaseToolpaths);
        }

        // ADR-035 6b-2: seed Layer-2 (Single Part) cache u session prije nego panel konstruira VM (restore Ready).
        _session.SeedPartToolpaths(loaded.PartToolpaths);

        _project.ApplyLoaded(loaded, path == _project.AutoSavePath ? null : path);

        // Nalaz 10.2a: isti put kojim Undo/Redo vraća snapshot — da se otvaranje i restore ne mogu razići.
        ApplyDocumentCore(loaded.Document);

        // ADR-024 migracija: stari „DxfSources-only" projekt (bez dijelova) normalizira se u Parts —
        // svaki DXF izvor postaje dio (Technology=null, ADR-016), pa canvas/Issues/Properties idu kroz
        // jedini Part-tok (ShowSelectedPart/IPartProcessor). Nema više legacy render puta ni cachea.
        // Migracija je specifična za OTVARANJE: dokumenti u undo povijesti su već normalizirani.
        if (loaded.Document.Parts.Count == 0 && loaded.Document.DxfSources.Count > 0)
        {
            PartItemViewModel? migrated = null;
            foreach (var source in loaded.Document.DxfSources)
            {
                migrated = _job.AddDxfPartFromProjectCopy(source.SourcePath); // G3: podrijetlo nepoznato
            }

            if (migrated is not null)
            {
                _selection.SelectItem(migrated.Part); // → ShowSelectedPart nacrta zadnji migrirani dio
            }
        }

        // Nalaz 10.2a: povijest prethodnog projekta se briše, ovo stanje je nova polazna točka.
        _undoCoordinator.Reset();

        // G4 (O18): pri otvaranju se provjeravaju izvorne datoteke — SAMO oznaka, JOB se ne mijenja.
        var changedSources = _job.CheckSources();

        // Prikaži ime DATOTEKE (npr. "ino1.ino"), ne naziv projekta (koji je često "Bez naziva").
        var fileName = Path.GetFileName(path);
        if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation(
                "Projekt otvoren: {File} (format v{Version}, {Sources} DXF izvora).",
                fileName, loaded.FormatVersion, loaded.Document.DxfSources.Count);
        }
        StatusText = changedSources == 0
            ? FormattableString.Invariant($"Projekt otvoren: {fileName}")
            : FormattableString.Invariant($"Projekt otvoren: {fileName} · izvor promijenjen ili nedostupan: {changedSources}");
        ProjectDisplayName = fileName; // 6.4
        _session.MarkClean();
        if (path != _project.AutoSavePath)
        {
            ProjectFileUsed?.Invoke(this, path);
        }
    }

    /// <summary>
    /// Nalaz 10.2a — JEDINI put kojim gotov <see cref="ProjectDocument"/> ulazi u UI. Koriste ga
    /// otvaranje projekta i Undo/Redo restore, da se ta dva puta ne mogu razići (npr. da restore
    /// zaboravi obnoviti pauzu ili stroj, pa Undo vrati „skoro" prijašnje stanje).
    ///
    /// Izvedeni prikaz (scena, zadnji G-kod, razlog blokade) se ČISTI — toolpath je izvan povijesti
    /// (odluka 10.2) i regenerira se na zahtjev. Selekcija se NAMJERNO ne obnavlja u 10.2a:
    /// <c>LoadDocument</c> gradi nove <see cref="PartItemViewModel"/>-e, pa je vraćanje selekcije
    /// zaseban problem (Id → novi VM, trenutak rebuilda, sinkronizacija Explorera).
    /// </summary>
    private void ApplyDocumentCore(ProjectDocument document)
    {
        ActiveMachine = document.Machine;
        ActiveTechnology = document.Technology;
        PauseEnabled = document.Pause.Enabled; // ADR-027
        PauseIntervalMinutes = document.Pause.IntervalMinutes;

        // REDOSLIJED JE BITAN (regresija nađena u smokeu 10.2a): čišćenje izvedenog prikaza MORA ići
        // PRIJE LoadDocument. LoadDocument okida Reprocess → Reprocessed → ShowSelectedPart, koji scenu
        // već nacrta; čišćenje nakon toga obrisalo bi svjež crtež i Undo bi izgledao kao gubitak dijela.
        Viewport.SetScene(RenderScene.Empty);
        LastToolpath = null;
        ExportGCodeBlockedReason = string.Empty; // 7.3b: razlog vrijedi za ODABRANI dio

        // Dokument postaje istina sesije; Explorer (dijelovi/limovi) se hidrira iz njega.
        var selectedId = (_selection.Current as Part)?.Id;
        _session.Update(document);
        _job.LoadDocument(document);

        // Ponovni odabir istog dijela PO Id-u (ne po referenci — LoadDocument je izgradio nove
        // PartItemViewModel-e). Bez ovoga Properties ostaje na mrtvom VM-u i pokazuje STARU vrijednost,
        // pa Undo promjene debljine/materijala izgleda kao da ne radi iako je dokument uredno vraćen.
        // Radi se NAKON što je kolekcija gotova, pa nema utrke s rebuildom.
        if (selectedId is { } id)
        {
            var restored = _job.Parts.FirstOrDefault(p => p.Part.Id == id);
            _selection.SelectItem(restored?.Part); // dio više ne postoji (npr. Undo uvoza) → prazna selekcija
        }

        if (document.SimulationTimeSeconds is { } time)
        {
            Simulation.SpeedMultiplier = document.SimulationSpeed;
            Simulation.CurrentTime = time;
        }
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

        await _project.AutoSaveAsync(CurrentDocument(), CurrentCache(), _session.SnapshotPartToolpaths(), _baseToolpaths?.Snapshot()).ConfigureAwait(true);
    }

    /// <summary>
    /// Nalaz 10.8 — DIO kojem pripada <see cref="LastToolpath"/>. Putanja se u <c>ShowSelectedPart</c> gradi
    /// iz ODABRANOG dijela, pa je stroj tog dijela jedini ispravan za njezin G-kod.
    ///
    /// Selekcija drži snimku (<c>Part</c> je record), pa se traži ŽIVA verzija po Id-u; ako dio više nije u
    /// poslu, vraća se snimka — ista logika kao u <c>ShowSelectedPart</c>.
    /// </summary>
    private Part? ToolpathPart()
    {
        if (_selection.Current is not Part selected)
        {
            return null;
        }

        return _job.Parts.FirstOrDefault(p => p.Part.Id == selected.Id)?.Part ?? selected;
    }

    /// <summary>
    /// Nalaz 10.5 — JEDAN izvor predloženog naziva G-code datoteke u Jobu. Dijele ga izvoz i pregled, pa se
    /// ne mogu razići; isti princip kao jedan generator sadržaja u 10.6. Prije je na oba mjesta stajala
    /// doslovna konstanta <c>"program"</c>, koja na stroju ne kaže ni dio, ni materijal, ni stroj — a
    /// datoteke se na kontroleru razlikuju SAMO po nazivu.
    ///
    /// Simetrija sa Single Partom je namjerna i doslovna (isti <see cref="GCodeNaming"/>, isti argumenti,
    /// isti izvori): naziv projekta iz <c>ProjectSession.Document.Name</c>, naziv dijela, pa naziv PROFILA
    /// iz proveniencije. Naziv tehnologije postoji isključivo tamo — <c>Part.Technology</c> je snapshot
    /// postavki i ime uopće ne nosi.
    ///
    /// Kad proveniencije nema, šalje se <c>"—"</c> BAŠ kao u Single Partu. Taj rubni slučaj (em-dash prolazi
    /// kroz <c>Clean</c> i završi u nazivu) namjerno se ovdje NE popravlja — popravak bi promijenio i
    /// postojeće ponašanje Single Parta, što je zaseban opseg.
    /// </summary>
    private string SuggestGCodeFileName(Part part)
        => GCodeNaming.Suggest(
            _session.Document.Name,
            part.Name,
            part.TechnologyProvenance?.ProfileNameAtApply ?? "—",
            DateTime.UtcNow);

    /// <summary>
    /// Nalaz 10.8: uz postojanje putanje traži se i STROJ DIJELA. Prije je Job tiho koristio
    /// <c>ActiveMachine</c> (projektni stroj, ne-nullable s ugrađenim defaultom), pa je isti dio izvezen iz
    /// Joba i iz Single Parta davao programe za RAZLIČITE strojeve — razlika je uključivala `M31` i sigurnu
    /// visinu, dakle ono što stroj fizički izvodi.
    ///
    /// Odluka (2026-09-11): <c>Part.Machine</c> je autoritet. `Part + Technology + Machine → G-kod`.
    /// </summary>
    private bool CanExportGCode()
        => LastToolpath is not null
           && LastToolpath.Sequences.Count > 0
           && ToolpathPart()?.Machine is not null;

    /// <summary>
    /// Nalaz 10.6 — JEDINA generacija G-koda u Job modu; dijele je izvoz i pregled. Bez ovoga bi pregled
    /// imao vlastitu kopiju i dva puta bi se mogla razići (isti obrazac kao `HasToolpath` vs
    /// `PlacedToolpath` — „jedan pojam, jedno svojstvo").
    ///
    /// Upit o pauzi (ADR-027) NAMJERNO ostaje IZVAN ove metode: on mijenja postavke projekta, a pregled
    /// ne smije mijenjati ništa. Zato vrijedi: za ISTO stanje projekta pregled i izvoz daju isti G-kod;
    /// ako korisnik u izvozu prihvati prijedlog pauze, stanje se promijenilo — to je njegova odluka, ne
    /// razilaženje koda.
    /// </summary>
    private PostResult? TryGenerateGCode()
    {
        // 10.8 — obrana u dubini: gate to već traži, ali generiranje ne smije ovisiti o tome da ga je
        // netko prije pitao. Bez stroja dijela nema G-koda; NE poseže se za ActiveMachine.
        var machine = ToolpathPart()?.Machine;
        if (machine is null)
        {
            _logger.LogError("Izvoz G-koda: odabrani dio nema definiran stroj.");
            return null;
        }

        // N4: razrješenje postprocesora iz snapshota stroja je zajedničko svim modovima (PostProcessorResolver).
        var post = PostProcessorResolver.Resolve(_postCatalog, machine);
        if (post is null)
        {
            _logger.LogError("Postprocesor '{Id}' nije registriran.", machine.PostProcessorId);
            return null;
        }

        var result = post.Generate(LastToolpath!, CurrentPausePolicy); // ADR-027: pauza na sigurnim točkama

        foreach (var warning in result.Warnings)
        {
            _logger.LogWarning("[POST] {Warning}", warning);
        }

        return result;
    }

    /// <summary>
    /// Nalaz 10.6: pregled G-koda u vanjskom editoru. Isti gate kao izvoz ovog moda — pregled zrcali
    /// izvoz, pa se ne može vidjeti program koji se ne smije izvesti.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanExportGCode))]
    private async Task PreviewGCodeAsync()
    {
        if (_gcodeViewer is null)
        {
            return;
        }

        // 10.5: naziv dolazi s DIJELA, pa ga treba prije generiranja. Gate (CanExportGCode) ovo već jamči;
        // guard je obrana u dubini, jer RelayCommand.Execute ne provjerava CanExecute.
        var part = ToolpathPart();
        if (part is null)
        {
            return;
        }

        var result = TryGenerateGCode();
        if (result is null)
        {
            return;
        }

        var path = await _gcodeViewer
            .OpenAsync(SuggestGCodeFileName(part), result.FileExtension, result.GCode)
            .ConfigureAwait(true);
        if (path is not null)
        {
            StatusText = FormattableString.Invariant($"Pregled G-koda: {Path.GetFileName(path)}");
        }
    }

    [RelayCommand(CanExecute = nameof(CanExportGCode))]
    private async Task ExportGCodeAsync()
    {
        // 10.8: stroj za log dolazi s DIJELA, kao i stroj za generiranje. Drugi lookup na ActiveMachine je
        // uklonjen — ostao bi kao tihi drugi izvor istine u istoj metodi.
        // 10.5: isti Part nosi i stroj (za log) i podatke za naziv datoteke — jedan lookup, bez drugog izvora.
        var part = ToolpathPart();
        var machine = part?.Machine;
        if (part is null || machine is null)
        {
            return; // gate to već sprječava; ovdje samo ne idemo dalje
        }

        // ADR-027: dug rez bez uključene pauze → upozori i ponudi automatsku pauzu PRIJE generiranja.
        // Prijedlog intervala ovisi o ukupnom vremenu: pola posla, ali ne dulje od sigurnog niza
        // (npr. 6 min → ~3 min; 16 min → 5 min). Program sam bira sigurnu točku između rezova.
        if (!PauseEnabled && LastToolpath!.Statistics.TotalTimeSeconds > RecommendedMaxStretchMinutes * 60.0)
        {
            var totalMinutes = LastToolpath.Statistics.TotalTimeSeconds / 60.0;
            var suggested = Math.Round(Math.Clamp(totalMinutes / 2.0, 1.0, RecommendedMaxStretchMinutes));
            var enable = await _messages.ConfirmAsync(
                "Dug rez bez pauze",
                FormattableString.Invariant(
                    $"Procijenjeno vrijeme rada je ~{totalMinutes:0} min bez pauze — zrak i potrošni dio troše se cijelo vrijeme. Uključiti automatsku pauzu svakih ~{suggested:0} min rada? (program bira sigurnu točku između rezova)"))
                .ConfigureAwait(true);
            if (enable)
            {
                PauseIntervalMinutes = suggested;
                PauseEnabled = true;
            }
        }

        var result = TryGenerateGCode();
        if (result is null)
        {
            return;
        }

        var path = await _fileSave
            .SaveTextAsync(SuggestGCodeFileName(part), result.FileExtension, result.GCode)
            .ConfigureAwait(true);
        if (path is null)
        {
            return; // korisnik odustao
        }

        if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation(
                "G-kod izvezen: {Path} ({Post} / {Machine}, {Lines} redaka).",
                path, machine.PostProcessorId, machine.Name, result.GCode.Count(c => c == '\n'));
        }
        StatusText = FormattableString.Invariant($"G-kod spremljen: {Path.GetFileName(path)}");
    }

    /// <summary>Ima li odabrani dio ijednu grešku S LOKACIJOM (ADR-029) — inače nema što označiti u DXF-u.</summary>
    public bool CanExportGapReport => _selection.Current is Part && Issues.Any(d => d.Issue.Location is not null);

    /// <summary>
    /// ADR-029: izvezi DXF s vjernom geometrijom + oznakama grešaka (kružić = gap, kvadrat = samopresjek)
    /// za popravak u CAD-u. Marker-layeri zaključani; geometrija editabilna.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanExportGapReport))]
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "Izvoz datoteke (IO/netDxf) NE smije srušiti UI — greška se prikaže korisniku.")]
    private async Task ExportGapReportAsync()
    {
        if (_selection.Current is not Part selected)
        {
            return;
        }

        var item = _job.Parts.FirstOrDefault(p => p.Part.Id == selected.Id);
        var part = item?.Part ?? selected;

        // Cache pogodak (ADR-014): isti izvor/fingerprint kao ShowSelectedPart → bez ponovnog računanja.
        var result = _partProcessor.Process(part, _job.DxfSources);

        var path = await _fileSave.PickSavePathAsync(part.Name + "_greske", ".dxf").ConfigureAwait(true);
        if (path is null)
        {
            return; // korisnik odustao
        }

        try
        {
            _markerExporter.Export(path, result.Contours, result.Validation.Issues);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Izvoz DXF-a s oznakama grešaka nije uspio: {Path}", path);
            await _messages.ShowAsync("Izvoz nije uspio", ex.Message).ConfigureAwait(true);
            return;
        }

        StatusText = FormattableString.Invariant($"DXF s oznakama grešaka spremljen: {Path.GetFileName(path)}");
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

    /// <summary>
    /// Prigušuje auto-zoom na nalaz dok se <see cref="SelectedIssue"/> postavlja PROGRAMATSKI
    /// (očuvanje odabira nakon reobrade). ZoomToIssue tada bi poništio Extents koji je SetScene već
    /// napravio i vratio pogled na stari detalj (bug: promjena tehnologije „skoči" na zumirani nalaz).
    /// </summary>
    private bool _suppressIssueZoom;

    partial void OnSelectedIssueChanged(IssueDisplay? value)
    {
        HasSelectedIssue = value is not null;
        RefreshContourCutUi();
        if (value is not null && !_suppressIssueZoom)
        {
            Viewport.ZoomToIssue(value.Issue); // samo na KORISNIKOV klik na nalaz
        }
    }

    // ===== ADR-024 Faza 2: „Isključi iz reza" na ODABRANOM DIJELU (per-part ExcludedContourIds) =====

    /// <summary>Labela gumba: „Isključi iz reza" / „Vrati u rez" ovisno o stanju konture na dijelu.</summary>
    [ObservableProperty]
    private string _contourCutLabel = "Isključi iz reza";

    private PartItemViewModel? SelectedPartItem =>
        _selection.Current is Part p ? _job.Parts.FirstOrDefault(x => x.Part.Id == p.Id) : null;

    /// <summary>Ima li smisla REZATI/NE REZATI za odabrani nalaz (kontura) na odabranom dijelu.</summary>
    public bool CanToggleContourCut => SelectedPartItem is not null && (SelectedIssue?.Issue.ContourId ?? -1) >= 0;

    /// <summary>ADR-024: prebaci sudbinu konture (REZATI ↔ NE REZATI) na ODABRANOM dijelu → reobrada.</summary>
    [RelayCommand(CanExecute = nameof(CanToggleContourCut))]
    private void ToggleContourCut()
    {
        var item = SelectedPartItem;
        var contourId = SelectedIssue?.Issue.ContourId ?? -1;
        if (item is null || contourId < 0)
        {
            return;
        }

        if (item.IsContourExcluded(contourId))
        {
            item.IncludeContour(contourId);
        }
        else
        {
            item.ExcludeContour(contourId); // → Edit → reobrada → ShowSelectedPart (prigušena kontura, putanja bez nje)
        }

        RefreshContourCutUi();
    }

    private void RefreshContourCutUi()
    {
        OnPropertyChanged(nameof(CanToggleContourCut));
        ToggleContourCutCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanExcludeAllOpenContours));
        OnPropertyChanged(nameof(ExcludeAllOpenContoursLabel));
        ExcludeAllOpenContoursCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanReturnAllOpenContours));
        OnPropertyChanged(nameof(ReturnAllOpenContoursLabel));
        ReturnAllOpenContoursCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanExportGapReport)); // ADR-029: gumb za izvoz DXF-a s oznakama grešaka
        ExportGapReportCommand.NotifyCanExecuteChanged();
        var item = SelectedPartItem;
        var contourId = SelectedIssue?.Issue.ContourId ?? -1;
        ContourCutLabel = item is not null && contourId >= 0 && item.IsContourExcluded(contourId)
            ? "Vrati u rez"
            : "Isključi iz reza";
    }

    partial void OnIssuesChanged(IReadOnlyList<IssueDisplay> value)
    {
        OnPropertyChanged(nameof(CanExportGapReport)); // dostupnost izvoza prati nalaze odabranog dijela
        ExportGapReportCommand.NotifyCanExecuteChanged();
    }

    // ===== Bulk: isključi SVE otvorene konture iz reza (UX kad ima puno OPEN_CONTOUR upozorenja) =====

    /// <summary>Id-jevi otvorenih kontura (OPEN_CONTOUR) odabranog dijela koje JOŠ nisu isključene.</summary>
    private List<int> OpenContourIdsToExclude()
    {
        var item = SelectedPartItem;
        if (item is null)
        {
            return [];
        }

        return Issues
            .Where(i => i.Issue.Code == "OPEN_CONTOUR" && i.Issue.ContourId >= 0 && !item.IsContourExcluded(i.Issue.ContourId))
            .Select(i => i.Issue.ContourId)
            .Distinct()
            .ToList();
    }

    /// <summary>Ima li odabrani dio otvorenih kontura koje se mogu skupno isključiti iz reza.</summary>
    public bool CanExcludeAllOpenContours => OpenContourIdsToExclude().Count > 0;

    /// <summary>Labela gumba s brojem otvorenih kontura koje će se isključiti.</summary>
    public string ExcludeAllOpenContoursLabel =>
        FormattableString.Invariant($"Isključi sve otvorene iz reza ({OpenContourIdsToExclude().Count})");

    /// <summary>
    /// UX: skupno isključi SVE otvorene konture odabranog dijela iz reza (batch → JEDNA reobrada,
    /// ne N njih). Za pomoćne linije (savijanje/oznake) i nezatvorena slova koja operater ne reže.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanExcludeAllOpenContours))]
    private void ExcludeAllOpenContours()
    {
        var item = SelectedPartItem;
        var ids = OpenContourIdsToExclude();
        if (item is null || ids.Count == 0)
        {
            return;
        }

        item.ExcludeContours(ids); // → Edit → JEDNA reobrada → ShowSelectedPart
        RefreshContourCutUi();
    }

    /// <summary>Id-jevi otvorenih kontura (OPEN_CONTOUR) odabranog dijela koje SU trenutno isključene.</summary>
    private List<int> OpenContourIdsToInclude()
    {
        var item = SelectedPartItem;
        if (item is null)
        {
            return [];
        }

        return Issues
            .Where(i => i.Issue.Code == "OPEN_CONTOUR" && i.Issue.ContourId >= 0 && item.IsContourExcluded(i.Issue.ContourId))
            .Select(i => i.Issue.ContourId)
            .Distinct()
            .ToList();
    }

    /// <summary>Ima li odabrani dio isključenih otvorenih kontura koje se mogu skupno vratiti u rez.</summary>
    public bool CanReturnAllOpenContours => OpenContourIdsToInclude().Count > 0;

    /// <summary>Labela gumba s brojem otvorenih kontura koje će se vratiti u rez.</summary>
    public string ReturnAllOpenContoursLabel =>
        FormattableString.Invariant($"Vrati sve otvorene u rez ({OpenContourIdsToInclude().Count})");

    /// <summary>UX: skupno VRATI sve isključene otvorene konture odabranog dijela u rez (batch → jedna reobrada).</summary>
    [RelayCommand(CanExecute = nameof(CanReturnAllOpenContours))]
    private void ReturnAllOpenContours()
    {
        var item = SelectedPartItem;
        var ids = OpenContourIdsToInclude();
        if (item is null || ids.Count == 0)
        {
            return;
        }

        item.IncludeContours(ids); // → Edit → JEDNA reobrada → ShowSelectedPart
        RefreshContourCutUi();
    }

    public MainViewModel(
        IUndoService undoService,
        IDxfImporter importer,
        IFilePickerService filePicker,
        IPostProcessorCatalog postCatalog,
        IFileSaveService fileSave,
        ProjectViewModel project,
        JobViewModel job,
        ProjectSession session,
        ISelectionService selection,
        IPartProcessor partProcessor,
        IMessageService messages,
        IMarkerDxfExporter markerExporter,
        ILogger<MainViewModel> logger,
        Cad.CadViewerViewModel cadViewer,
        IImportClassificationDialog? importDialog = null,
        IBaseToolpathCache? baseToolpaths = null,
        ISinglePartPicker? singlePartPicker = null,
        IGCodeViewer? gcodeViewer = null,
        ISheetDialog? sheetDialog = null,   // N2a: dodavanje lima u Nestingu
        ISheetProgramComposer? sheetComposer = null,   // N4: G-kod za cijeli lim; null = Nesting bez izvoza
        ISheetCutOrderStrategyProvider? sheetCutOrder = null,   // N4c: strategije redoslijeda komada
        ISheetArrangeStrategyProvider? sheetArrange = null,   // N5.2b: automatski raspored otvorenog lima
        PreparedNfpSetBuilder? nfpBuilder = null,            // N5.4: NFP priprema, samo za INfpSheetArrangeStrategy
        IDispatcherService? dispatcher = null,               // N5.4: napredak i prekid na UI dretvi
        IImportIdentityProvider? importIdentities = null)    // F0: null = projektni cache s DXF izvorima se ne sprema
    {
        ArgumentNullException.ThrowIfNull(undoService);
        ArgumentNullException.ThrowIfNull(importer);
        ArgumentNullException.ThrowIfNull(filePicker);
        ArgumentNullException.ThrowIfNull(postCatalog);
        ArgumentNullException.ThrowIfNull(fileSave);
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentNullException.ThrowIfNull(partProcessor);
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(markerExporter);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(cadViewer);

        _cadViewer = cadViewer;
        _cadViewer.EditCommitHandler = CommitCadEditAsync;
        _cadViewer.AddDrawingToJobHandler = AddCadDrawingAsync;
        _undoService = undoService;
        _importer = importer;
        _filePicker = filePicker;
        _postCatalog = postCatalog;
        _fileSave = fileSave;
        _project = project;
        _job = job;
        _session = session;
        _selection = selection;
        _partProcessor = partProcessor;
        _messages = messages;
        _markerExporter = markerExporter;
        _logger = logger;
        _importDialog = importDialog;
        _importIdentities = importIdentities;
        _baseToolpaths = baseToolpaths; // ADR-035 Inc 1 (6b-1): Layer-1 cache za snapshot (Save) + seed (Open)
        _singlePartPicker = singlePartPicker; // ADR-037 §5: birač pozicije kad selekcija nije jednoznačna
        _gcodeViewer = gcodeViewer;           // 10.6: null u testovima — pregled je tada no-op

        // Nesting N1: gradi se OVDJE jer treba _job; sluša njegov Reprocessed, pa se sam osvježava.
        // N4: dobiva ISTE servise kojima Job već izvozi G-kod (katalog postprocesora, spremanje, pregled), plus
        // composer lima. Naziv projekta ide kao funkcija jer se mijenja kroz Novi/Otvori, a VM živi cijelu sesiju.
        Nesting = new NestingViewModel(
            _job, sheetDialog, sheetComposer, postCatalog, fileSave, gcodeViewer,
            () => _session.Document.Name, sheetCutOrder, sheetArrange, nfpBuilder, dispatcher);

        // „Otvori u Single Part" s lima prati odabir komada (točno jedan).
        Nesting.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(NestingViewModel.SelectedPlacementPart))
            {
                OpenSinglePartFromSheetCommand.NotifyCanExecuteChanged();
            }
        };

        _undoService.StateChanged += (_, _) =>
        {
            UndoCommand.NotifyCanExecuteChanged();
            RedoCommand.NotifyCanExecuteChanged();

            // Natpisi se moraju osvježiti ISTIM signalom kojim se mijenja i dostupnost gumba: nakon Undoa
            // na vrhu stoga je već sljedeći korak, pa bi zadržani natpis opisivao nešto što je upravo
            // poništeno — gore od praznog, jer izgleda točno.
            OnPropertyChanged(nameof(UndoTooltip));
            OnPropertyChanged(nameof(RedoTooltip));
        };

        // Dodavanje/brisanje dijela u Exploreru → projekt je „prljav" (ADR-013 rev.2 §2).
        _job.Parts.CollectionChanged += (_, _) =>
        {
            _session.MarkDirty();

            // Ulaz u Nesting i Single Part gejtan je na HasParts. Bez ove obavijesti gumbi bi ostali
            // zasivljeni i nakon prvog uvoza — CanExecute se ne preračunava sam.
            OnPropertyChanged(nameof(HasParts));
            EnterNestingModeCommand.NotifyCanExecuteChanged();
            EnterSinglePartModeCommand.NotifyCanExecuteChanged();
            EditSelectedPartInCadCommand.NotifyCanExecuteChanged();

            // ADR-016: ako je PRIKAZANI dio maknut (obrisan), očisti selekciju i canvas — inače
            // ostaje „duh" (a reobrada bi ga ponovno prikazala). Klik na sekciju ga po ADR-015 ne dira.
            if (_selection.Current is Part shown && _job.Parts.All(p => p.Part.Id != shown.Id))
            {
                _selection.SelectItem(null);
                Viewport.SetScene(RenderScene.Empty);
                LastToolpath = null;
                ExportGCodeBlockedReason = string.Empty;
                Issues = []; // ADR-024: nema dijela → nema nalaza (invarianta istog PartId-a)
                SelectedIssue = null;
                HudName = string.Empty; // obrisani prikazani dio → HUD prazan
            }
        };

        // Status-HUD mjerilo prati zoom/pan (ADR-022).
        Viewport.RedrawRequested += (_, _) => UpdateHudScale();

        // ADR-015: odabir dijela u Exploreru → canvas prikaže baš taj dio (selekcija → scena).
        _selection.Changed += (_, _) => ShowSelectedPart();
        _selection.Changed += (_, _) => EditSelectedPartInCadCommand.NotifyCanExecuteChanged(); // „Uredi u CAD-u" zasivljen bez pozicije
        _selection.Changed += (_, _) => RefreshContourCutUi(); // ADR-024: REZATI/NE REZATI gumb prati dio

        // ADR-017: promjena dimenzije/tehnologije reobradi posao, ali NE mijenja selekciju —
        // pa canvas osvježimo i na svaku reobradu (za trenutačno odabrani dio).
        _job.Reprocessed += (_, _) => ShowSelectedPart();

        // Nalaz 6.2 (ispravak): prljavost mora PRATITI IZMJENU, a ne pojedino pozivno mjesto. Prije se
        // MarkDirty zvao samo na Parts.CollectionChanged (dodavanje/brisanje dijela) plus ručno na dva-tri
        // mjesta u Single Partu. Zato je izmjena UNUTAR dijela — tehnologija, materijal, debljina, količina,
        // stroj, isključene konture — reobrađivala posao, a projekt ostajao „čist" i tiho se gubio pri
        // otvaranju drugog projekta ili zatvaranju.
        //
        // Reobrada je posljedica promjene CAM-ulaza, pa je ovo prirodno mjesto: SVI pozivatelji Reprocess()
        // su mutacije dokumenta. Promjena biblioteke tehnologija NE okida Reprocessed (ima vlastiti
        // TechnologyLibraryChanged, A-8.3.6d), pa nema lažnog prljanja iz vanjskog konteksta.
        //
        // LoadDocument također reobrađuje, ali i NewProject i OpenProjectAsync zovu MarkClean() NAKON njega.
        _job.Reprocessed += (_, _) => _session.MarkDirty();

        // N2a: dodavanje lima NE reobrađuje posao (nijedan CAM-ulaz se ne mijenja), pa gornja pretplata
        // ne bi okinula i projekt bi ostao „čist" — lim bi se tiho izgubio pri zatvaranju ili otvaranju
        // drugog projekta. Isti kvar koji je nalaz 6.2 popravio za izmjene unutar dijela, samo drugim putem.
        // Zaliha limova ide u dokument kroz ToDocument(), pa je njena promjena izmjena dokumenta.
        _job.Sheets.CollectionChanged += (_, _) => _session.MarkDirty();

        // N2b-1: isto vrijedi za nesting raspored — ni on ne prolazi kroz Reprocessed.
        _job.NestingLayoutChanged += (_, _) => _session.MarkDirty();

        // N5.4 4.4e: izbor raspoređivača u profilu posla — trajno stanje, mora zaprljati projekt.
        _job.NestingProfileChanged += (_, _) => _session.MarkDirty();

        // Nalaz 6.4: indikator nespremljenih promjena. Sesija je autoritet i ostaje jedini vlasnik logike —
        // ovdje se stanje samo PROJICIRA u bindable svojstvo. Sesija se ne zamjenjuje na Novi/Otvori (koriste
        // Update na istoj instanci), pa je jedna pretplata za život ViewModela dovoljna i nema se što odjaviti.
        _session.DirtyChanged += (_, _) => HasUnsavedChanges = _session.IsDirty;
        HasUnsavedChanges = _session.IsDirty; // početno stanje (sesija je mogla biti prljava prije nas)

        // Nalaz 10.2a: Undo/Redo. Koordinator se pretplaćuje na _job.Reprocessed SAM (u svom ctoru) i
        // mora to učiniti NAKON gornjih pretplata da snapshot vidi dokument nakon obrade. Nije
        // IDisposable namjerno: živi točno koliko i ovaj ViewModel, kao i sve ostale pretplate ovdje.
        _undoCoordinator = new UndoCoordinator(_undoService, _job, _session, CurrentDocument, ApplyDocumentCore);

        // Polazna točka za prazan projekt pri pokretanju. Bez ovoga bi PRVA izmjena nakon pokretanja
        // samo postavila bazu umjesto da uđe u povijest — dakle prvi uvoz DXF-a ne bi bio poništiv.
        _undoCoordinator.Reset();
    }

    /// <summary>
    /// ADR-015: gradi scenu canvasa iz ODABRANOG dijela. Geometrija/toolpath dolaze iz njegova
    /// (cacheiranog, ADR-014) <see cref="PartResult"/> — bez ponovnog računanja. Prazna/sekcijska
    /// selekcija čisti canvas. Reuse postojećeg <see cref="RenderScene"/>/SceneRenderera.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "Prikaz odabranog dijela (npr. DXF izvor nedostaje) ne smije srušiti aplikaciju; logira se i canvas se očisti.")]
    private void ShowSelectedPart()
    {
        // Samo odabir DIJELA mijenja canvas. Odabir sekcije/tehnologije/lima (ili prazno) NE dira
        // prikaz — čuva zadnji (npr. legacy „Otvori DXF") crtež da ne nestane klikom po stablu.
        if (_selection.Current is not Part selected)
        {
            return;
        }

        // Razriješi ŽIVU verziju dijela (dimenzije/tehnologija su se možda promijenile od selekcije;
        // Part je nepromjenjiv record pa selekcija drži stari). Ako nije u poslu, koristi odabrani.
        var item = _job.Parts.FirstOrDefault(p => p.Part.Id == selected.Id);
        var part = item?.Part ?? selected;

        // Status-HUD (ADR-022): aktivni dio — naziv · footprint · faza (mjerilo puni UpdateHudScale).
        HudName = item?.Name ?? part.Name;
        HudFootprint = item?.FootprintLabel ?? string.Empty;
        HudStage = item?.StageLabel ?? string.Empty;

        try
        {
            // Žive DXF izvore uzimamo iz JobViewModela (Explorer tok), NE iz persistencijske
            // sesije — session se sinkronizira tek pri Save/Open. Isti izvori (Sha256) daju isti
            // fingerprint pa je ovo cache pogodak (ADR-014), bez ponovnog računanja.
            var result = _partProcessor.Process(part, _job.DxfSources);

            var issues = new List<ValidationIssue>(result.Validation.Issues);
            foreach (var finding in result.Review)
            {
                issues.Add(finding.ToValidationIssue());
            }

            // ADR-024: isključene konture prikazane PRIGUŠENO (NE REZATI) — geometrija ostaje.
            var excluded = part.ExcludedContourIds.Select(c => c.Value).ToList();
            Viewport.SetScene(new RenderScene(result.Contours, issues, excluded)
            {
                KeepSheetContourIds = [.. part.KeepSheetContourIds.Select(c => c.Value)],
            });
            // Nalaz 7.3b (correctness, ne UX): putanja izračunata za PRIJAŠNJU klasifikaciju ne smije se ni
            // crtati ni izvesti. Promjena materijala/debljine ne uklanja snimku tehnologije, samo je čini
            // nekompatibilnom, pa je Job i dalje crtao rez za 2 mm na dijelu od 8 mm — a `CanExportGCode` čita
            // upravo `LastToolpath`, pa je gumb „G-kod" bio AKTIVAN i generirao program s krivim parametrima.
            // Jedan gate gasi troje: crtež, legendu i izvoz. Isti kriterij kao `PlacedToolpathState` (7.1/M1).
            var incompatible = part.Technology is not null && !TechnologyCompatibility.IsCompatible(part);
            LastToolpath = incompatible || result.Toolpaths.Count == 0 ? null : result.Toolpaths[0].Program;
            ExportGCodeBlockedReason = incompatible
                ? "G-kod nije dostupan — tehnologija nije kompatibilna s klasifikacijom. Odaberite odgovarajući profil."
                : part.Machine is null
                    // 10.8: bez stroja dijela nema G-koda. Prije se tiho uzimao projektni ActiveMachine.
                    ? "G-kod nije dostupan — dio nema definiran stroj. Odaberite ga u Properties."
                    : string.Empty;

            // 10.8: gate sada ovisi i o STROJU DIJELA, a stroj NIJE u PartProcessingFingerprintu — promjena
            // stroja daje cache-hit i ISTU instancu programa, pa `LastToolpath` ne bi javio promjenu i gumb
            // bi ostao u starom stanju. Zato bezuvjetna obavijest ovdje (pravilo: „izvedeno stanje mora biti
            // vidljivo kad se promijeni", ARCHITECTURE.md).
            ExportGCodeCommand.NotifyCanExecuteChanged();
            PreviewGCodeCommand.NotifyCanExecuteChanged();

            // ADR-024: Validation kartica prati ODABRANI dio (Issues = Validation + Review TOG dijela).
            // Jedan izvor istine — legacy LastPipeline više ne piše scenu ni nalaze (CurrentPartContext).
            var selectedCode = SelectedIssue?.Issue.Code;
            var selectedContourId = SelectedIssue?.Issue.ContourId ?? -1;
            var excludedSet = excluded.ToHashSet();
            Issues =
            [
                .. result.Validation.Issues.Select(i => new IssueDisplay(i, SuggestionsFor(i))
                {
                    IsExcludedFromCut = i.ContourId >= 0 && excludedSet.Contains(i.ContourId),
                }),
                .. result.Review.Select(f =>
                {
                    var vi = f.ToValidationIssue();
                    return new IssueDisplay(vi, f.Suggestions.Select(SuggestionDisplay.From).ToList())
                    {
                        IsExcludedFromCut = vi.ContourId >= 0 && excludedSet.Contains(vi.ContourId),
                    };
                }),
            ];

            // Očuvanje odabira nakon reobrade je PROGRAMATSKO — NE smije auto-zumirati na nalaz
            // (SetScene je već napravio Extents). Zoom na nalaz ostaje samo za korisnikov klik.
            _suppressIssueZoom = true;
            SelectedIssue = selectedCode is null
                ? null
                : Issues.FirstOrDefault(i => i.Issue.Code == selectedCode && i.Issue.ContourId == selectedContourId);
            _suppressIssueZoom = false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Prikaz odabranog dijela nije uspio: {Part}", part.Name);
            Viewport.SetScene(RenderScene.Empty);
            LastToolpath = null;
            ExportGCodeBlockedReason = string.Empty;
        }
    }

    [RelayCommand]
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "Korisnička komanda: nijedna greška (npr. WinUI file picker padne pod elevacijom) ne smije srušiti aplikaciju; logira se i prijavljuje u status.")]
    private async Task OpenDxfAsync()
    {
        IReadOnlyList<string> paths;
        try
        {
            // Višestruki odabir: označi 1..N DXF-ova odjednom — svi se unesu (bez ponavljanja gumba).
            // R3-E (R3-D20): ekstenzije iz usmjerivača uvoza (.dxf, .dwg) — ne tvrdo.
            paths = await _filePicker.PickOpenFilesAsync(ImportFormats.Extensions(_importer)).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            // WinUI FileOpenPicker NE radi u elevated (Administrator) procesu —
            // shell broker padne prije prikaza dijaloga. Ne rušimo aplikaciju.
            _logger.LogError(ex, "Otvaranje dijaloga za odabir datoteke nije uspjelo (pokrenuto kao administrator?).");
            StatusText = "Odabir datoteke nije moguć — ne pokreći aplikaciju kao administrator.";
            return;
        }

        if (paths.Count == 0)
        {
            return; // korisnik odustao — nije događaj vrijedan loga
        }

        // ADR-033 korak 4: klasifikacija uvoza (Stroj/Materijal/Debljina/Količina) — JEDAN batch default za sve
        // DXF-ove ovog uvoza; per-part korekcija ostaje u Properties. Odustanak od dijaloga → preskoči uvoz.
        ImportClassification? classification = null;
        if (_importDialog is not null)
        {
            classification = await _importDialog.AskAsync().ConfigureAwait(true);
            if (classification is null)
            {
                return;
            }
        }

        if (paths.Count == 1)
        {
            // Jedan crtež: legacy validacija/REZATI (Validation kartica), pa zapamti kao dio i
            // ODABERI ga — canvas ga crta kroz ShowSelectedPart (SIROVA geometrija bez putanje,
            // ADR-016). Status-sažetak ostaje iz ProcessDxfAsync; kod duplikata javi.
            var path = paths[0];
            StatusText = FormattableString.Invariant($"Učitavanje: {Path.GetFileName(path)}…");
            if (await ProcessDxfAsync(path).ConfigureAwait(true))
            {
                var before = _job.Parts.Count;
                PartItemViewModel item = null!;

                // 10.2a: uvoz je JEDNA gesta — dodavanje i klasifikacija idu u jedan korak povijesti.
                _undoCoordinator.Transaction(() =>
                {
                    item = _job.AddDxfPart(path);
                    if (_job.Parts.Count != before && classification is not null)
                    {
                        _job.ClassifyImportedParts([item], classification); // ADR-033: klasificiraj novi dio
                    }
                });

                _selection.SelectItem(item.Part);
                if (_job.Parts.Count == before)
                {
                    StatusText = FormattableString.Invariant($"Dio je već dodan: {item.Name}");
                    await NotifyDuplicatesSkippedAsync(1).ConfigureAwait(true);
                }
            }

            return;
        }

        // VIŠE datoteka: svaki DXF se PRVO validira importom kroz ISTI ugovor kao pojedinačni tok
        // (ProcessDxfAsync). U bulk ulaze SAMO ispravni; neispravan se preskače uz obavijest — jedan
        // loš DXF NE smije srušiti ni prekinuti uvoz ostalih (ranije: resolver bi bacio → crash).
        var validPaths = new List<string>();
        foreach (var path in paths)
        {
            if (await ProcessDxfAsync(path).ConfigureAwait(true))
            {
                validPaths.Add(path);
            }
        }

        var importFailed = paths.Count - validPaths.Count;

        // Ispravni postaju SIROVI dijelovi (ADR-016); jedan reprocess na kraju; prikaže se zadnji.
        var countBeforeBulk = _job.Parts.Count;
        IReadOnlyList<PartItemViewModel> items = [];

        // 10.2a: cijeli bulk uvoz (dodavanje + klasifikacija) je JEDAN korak povijesti.
        _undoCoordinator.Transaction(() =>
        {
            items = _job.AddDxfParts(validPaths);
            if (items.Count > 0 && classification is not null)
            {
                _job.ClassifyImportedParts(items, classification); // ADR-033: batch klasifikacija → jedan reprocess
            }
        });

        if (items.Count > 0)
        {
            _selection.SelectItem(items[^1].Part);
        }

        // Dedup po sadržaju: neki ISPRAVNI DXF-ovi mogu već biti u poslu — javi stvarno dodano.
        var added = _job.Parts.Count - countBeforeBulk;
        var duplicates = validPaths.Count - added;

        var status = FormattableString.Invariant($"Dodano dijelova: {added}");
        if (duplicates > 0)
        {
            status += FormattableString.Invariant($" · duplikata preskočeno: {duplicates}");
        }

        if (importFailed > 0)
        {
            status += FormattableString.Invariant($" · neispravnih preskočeno: {importFailed}");
        }

        StatusText = status;

        if (importFailed > 0)
        {
            await NotifyImportFailuresAsync(importFailed).ConfigureAwait(true);
        }
        else
        {
            await NotifyDuplicatesSkippedAsync(duplicates).ConfigureAwait(true);
        }
    }

    /// <summary>
    /// CAD → JOB: datoteke koje je CAD upravo zapisao (Spremi, WBLOCK, WB+) postaju pozicije tekućeg posla. Isti put kao uvoz DXF-a:
    /// jedna klasifikacija (Stroj/Materijal/Debljina/Količina) za sve datoteke, validacija, dedup po sadržaju i jedan korak povijesti.
    /// </summary>
    public Task SendFilesToJobAsync(IReadOnlyList<string> paths)
        => SendFilesToJobCoreAsync(paths, recordProvenance: true);

    private async Task SendFilesToJobCoreAsync(IReadOnlyList<string> paths, bool recordProvenance)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0)
        {
            return;
        }

        ImportClassification? classification = null;
        if (_importDialog is not null)
        {
            classification = await _importDialog.AskAsync().ConfigureAwait(true);
            if (classification is null)
            {
                StatusText = "Dodavanje u JOB otkazano.";
                return;
            }
        }

        var valid = new List<string>();
        foreach (var path in paths)
        {
            if (await ProcessDxfAsync(path).ConfigureAwait(true))
            {
                valid.Add(path);
            }
        }

        var before = _job.Parts.Count;
        IReadOnlyList<PartItemViewModel> items = [];
        _undoCoordinator.Transaction(() =>
        {
            items = recordProvenance ? _job.AddDxfParts(valid) : _job.AddDrawingParts(valid);
            if (items.Count > 0 && classification is not null)
            {
                _job.ClassifyImportedParts(items, classification);
            }
        });

        if (items.Count > 0)
        {
            _selection.SelectItem(items[^1].Part);
        }

        var added = _job.Parts.Count - before;
        StatusText = FormattableString.Invariant($"Dodano u JOB: {added}")
            + (valid.Count > added ? FormattableString.Invariant($" · duplikata preskočeno: {valid.Count - added}") : string.Empty)
            + (paths.Count > valid.Count ? FormattableString.Invariant($" · neispravnih preskočeno: {paths.Count - valid.Count}") : string.Empty);
    }

    /// <summary>
    /// Obavijest (pop-up) kad bulk uvoz preskoči DXF-ove koji se NE MOGU uvesti (npr. nepodržan
    /// format/verzija, oštećena datoteka). Ostali ispravni dijelovi su normalno uneseni.
    /// </summary>
    private async Task NotifyImportFailuresAsync(int failed)
    {
        if (failed <= 0)
        {
            return;
        }

        await _messages.ShowAsync(
            "Uvoz DXF-a",
            FormattableString.Invariant(
                $"Preskočeno neispravnih: {failed} (nije moguće uvesti — detalji u konzoli). Ostali dijelovi su uneseni."))
            .ConfigureAwait(true);
    }

    /// <summary>
    /// Ista obavijest (pop-up) kao Explorer „Dodaj DXF" kad dedup po sadržaju (Sha256) preskoči
    /// već uvezene DXF-ove — da toolbar i Explorer tok budu jednaki.
    /// </summary>
    private async Task NotifyDuplicatesSkippedAsync(int skipped)
    {
        if (skipped <= 0)
        {
            return;
        }

        await _messages.ShowAsync(
            "Uvoz DXF-a",
            FormattableString.Invariant(
                $"Preskočeno duplikata: {skipped} (isti DXF je već u projektu). Za više komada koristi Količinu."))
            .ConfigureAwait(true);
    }

    /// <summary>
    /// ADR-024: SAMO uvoz DXF-a (validacija ulaza). Geometrija, validacija, scena i putanja idu
    /// ISKLJUČIVO kroz Part-tok (ShowSelectedPart → IPartProcessor). Vraća false ako import ne uspije,
    /// pa pozivatelj NE dodaje dio (ne stvara se fantomski izvor u projektu).
    /// </summary>
    private async Task<bool> ProcessDxfAsync(string path)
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
                "Crtež učitan: {Entities} entiteta, {Segments} segmenata, layeri: [{Layers}], jedinice: {Units} (×{Scale}), upozorenja: {WarningCount}.",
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

        // R3-D21: status nosi broj SVIH preskočenih entiteta; razlozi (grupirani) su u konzoli/logu.
        StatusText = ImportFormats.LoadedStatus(path, result);
        return true;
    }

    /// <summary>R3-E2b (R3-D21): Explorer uvoz javlja sažetak preskočenih entiteta u istu statusnu traku.</summary>
    void IImportStatusSink.ReportImported(IReadOnlyList<ImportedDrawing> imports)
        => StatusText = ImportFormats.LoadedStatus(imports);

    /// <summary>
    /// Tooltip nad ↶: ŠTO će se poništiti, ne samo da se može poništiti.
    ///
    /// <para>Opis dolazi iz <see cref="IUndoService.UndoDescription"/>, dakle iz stvarnog koraka na vrhu
    /// povijesti — ne sastavlja se ovdje iz nečega drugog. To je namjerno (odluka Ivana): da ga ViewModel
    /// izvodi sam, mogao bi ostati točan i kad povijest nosi generički natpis, pa bi test bio zelen nad
    /// prikazom koji ne odgovara sadržaju povijesti.</para>
    ///
    /// <para>Prazna povijest → sam prečac; gumb je tada ionako zasivljen.</para>
    /// </summary>
    public string UndoTooltip => Describe("Poništi", _undoService.UndoDescription, "Ctrl+Z");

    /// <inheritdoc cref="UndoTooltip"/>
    public string RedoTooltip => Describe("Ponovi", _undoService.RedoDescription, "Ctrl+Y");

    private static string Describe(string verb, string? description, string shortcut)
        => string.IsNullOrWhiteSpace(description)
            ? FormattableString.Invariant($"{verb} ({shortcut})")
            : FormattableString.Invariant($"{verb}: {description} ({shortcut})");

    private bool CanUndo() => !IsCadMode && _undoService.CanUndo;

    private bool CanRedo() => !IsCadMode && _undoService.CanRedo;

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo()
    {
        if (IsCadMode)
        {
            return; // CAD pregled nikad ne smije poništiti JOB (čak ni ako netko zaobiđe CanExecute).
        }

        // 10.2b: ide kroz koordinator, ne izravno na servis — on vodi poziciju i jedini odlučuje o čistoći.
        _undoCoordinator.Undo();
        StatusText = "Poništeno";
    }

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo()
    {
        if (IsCadMode)
        {
            return;
        }

        _undoCoordinator.Redo(); // 10.2b: vidi Undo
        StatusText = "Ponovljeno";
    }
}
