using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Inostvor.Cad;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering.Scene;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// C1 izrez 2: SAMO-CITANJE CAD pregledac u postojecem prozoru (ADR-048 §14). Vlastiti Viewport/Simulation, odvojeni od
/// JOB-a; nikad ne dira JOB, ne sprema, ne crta, ne uredjuje. Dokument se ucitava kroz <see cref="ICadDocumentLoader"/>
/// (bez ovisnosti o DXF adapteru). Nepodrzani entiteti se NE prikazuju i to je uvijek vidljivo u
/// <see cref="UnsupportedNotice"/>.
/// </summary>
public sealed partial class CadViewerViewModel : ICanvasHost, ICanvasPointerHandler, ICanvasHoverHandler
{
    private const double PickRadiusPixels = 6.0;

    /// <summary>Pomak ispod ovog praga [px] je još uvijek KLIK, ne okvir (isto pravilo kao Single Part i Nesting).</summary>
    private const double BandThresholdPixels = 4.0;

    private readonly ICadDocumentLoader _loader;
    private readonly ICadDocumentSaver? _saver;
    private readonly IFileSaveService? _fileSave;
    private readonly IMessageService? _messages;
    private readonly CadSelection _selection = new();
    private CadSceneResult? _built;

    // Gesta lijeve tipke (klik ili okvir). Klik se primjenjuje odmah pri pritisku (kao i dosad); ako se pointer
    // pomakne iznad praga, odabir se vrati na stanje PRIJE pritiska i okvir se primijeni nad njim pri otpuštanju.
    private bool _pressed;
    private Point2 _pressWorld;
    private double _pressScale = 1.0;
    private bool _pressCtrl;
    private bool _pressShift;
    private bool _pressAdditive;
    private int[] _baseSelection = [];
    private SelectionBandState? _band;

    public CadViewerViewModel(
        ICadDocumentLoader loader,
        ICadDocumentSaver? saver = null,
        IFileSaveService? fileSave = null,
        IMessageService? messages = null)
    {
        ArgumentNullException.ThrowIfNull(loader);
        _loader = loader;
        _saver = saver;
        _fileSave = fileSave;
        _messages = messages;
        Viewport.RedrawRequested += (_, _) =>
        {
            UpdateHudScale();
            RefreshProperties();
        };
        Viewport.ViewChangedByUser += (_, _) => MarkViewChanged();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ViewportViewModel Viewport { get; } = new();

    public SimulationViewModel Simulation { get; } = new();

    // ---- ICanvasHost: CAD nema putanju/pravila/referencu ----

    public ToolpathProgram? LastToolpath => null;

    public IReadOnlyList<RuleLegendItem> RuleLegend => [];

    public bool HasRuleLegend => false;

    public ReferenceFrame? Reference => null;

    public bool HasHud => !string.IsNullOrEmpty(_hudName);

    private string _hudName = string.Empty;

    public string HudName
    {
        get => _hudName;
        private set
        {
            if (Set(ref _hudName, value))
            {
                Raise(nameof(HasHud));
            }
        }
    }

    private string _hudFootprint = string.Empty;

    public string HudFootprint { get => _hudFootprint; private set => Set(ref _hudFootprint, value); }

    private string _hudStage = string.Empty;

    public string HudStage { get => _hudStage; private set => Set(ref _hudStage, value); }

    private string _hudScale = string.Empty;

    public string HudScale { get => _hudScale; private set => Set(ref _hudScale, value); }

    private double _hudScaleBarPixels;

    public double HudScaleBarPixels { get => _hudScaleBarPixels; private set => Set(ref _hudScaleBarPixels, value); }

    // ---- stanje pregledaca ----

    private CadDocument? _document;

    /// <summary>Otvoreni dokument (samo za citanje) ili <c>null</c>.</summary>
    public CadDocument? Document
    {
        get => _document;
        private set
        {
            var old = _document;
            if (Set(ref _document, value))
            {
                if (old is not null)
                {
                    old.StateChanged -= OnDocumentStateChanged;
                }

                if (value is not null)
                {
                    value.StateChanged += OnDocumentStateChanged;
                }

                Raise(nameof(HasDocument));
                Raise(nameof(CanInquire));
                Raise(nameof(UnitsText));
                if (value is not null)
                {
                    SetSnapKindsSilently(_defaultSnapKinds); // novi crtež počinje sa zadanim vrstama snapa iz korisničkih postavki
                }

                ResetInquiry();
                ClearLog();
                _activeLayerName = null;
                _previousLayerName = null;
                _layerHistory.Clear();
                _layerSession = null;
                RebuildLayers();
                RefreshProperties();
                RaiseDimStyleState();
                SaveStatus = string.Empty;
                RaiseSaveState();
            }
        }
    }

    public bool HasDocument => _document is not null;

    // ---- spremanje (izrez „Spremi / Spremi kao") ----

    private bool _isSaving;

    /// <summary>Spremanje je u tijeku (dijalog ili zapis): sprječava ponovni ulaz.</summary>
    public bool IsSaving
    {
        get => _isSaving;
        private set
        {
            if (Set(ref _isSaving, value))
            {
                RaiseSaveState();
            }
        }
    }

    private string _saveStatus = string.Empty;

    /// <summary>„Spremljeno: putanja" nakon USPJEŠNOG spremanja; prazno inače (i pri neuspjehu/otkazivanju).</summary>
    public string SaveStatus
    {
        get => _saveStatus;
        private set
        {
            if (Set(ref _saveStatus, value))
            {
                Raise(nameof(HasSaveStatus));
            }
        }
    }

    public bool HasSaveStatus => _saveStatus.Length > 0;

    /// <summary>Dokument je izmijenjen od zadnjeg otvaranja/spremanja (model: Revision != SavedRevision).</summary>
    public bool IsDirty => _document?.IsDirty == true;

    /// <summary>Radna datoteka koju je INOSTVOR zapisao; <c>null</c> dok nije spremljeno. Izvor se nikad ne piše.</summary>
    public string? FilePath => _document?.FilePath;

    /// <summary>Putanja za prikaz: radna datoteka, inače izvor.</summary>
    public string DisplayPath => _document?.FilePath ?? _document?.SourcePath ?? string.Empty;

    private bool SavingPossible => _document is not null && !_isSaving && !_isLoading && _saver is not null && _fileSave is not null && _messages is not null;

    /// <summary>Spremi kao je moguć: otvoren dokument, nije u tijeku učitavanje ni spremanje, a usluge su dostupne.</summary>
    public bool CanSaveAs => SavingPossible;

    /// <summary>
    /// Spremi je moguć za izmijenjen dokument. Crtež otvoren izravno u CAD-u: prvo Spremi traži potvrdu prepisivanja izvorne DXF
    /// datoteke (DWG izvor otvara „Spremi kao”); nakon toga je datoteka vezana pa Spremi piše bez pitanja.
    /// </summary>
    public bool CanSave => SavingPossible && (IsDirty || _document?.ViewChanged == true);

    // Promjena pogleda (zoom/pan) omogućuje Spremi i traži odluku pri zatvaranju, jer se pogled zapisuje u datoteku; ne ulazi u Undo.
    // Zastavica živi u dokumentu, pa preživi promjenu kartice.
    private void MarkViewChanged()
    {
        if (_document is null || _document.ViewChanged)
        {
            return;
        }

        _document.ViewChanged = true;
        Raise(nameof(CanSave));
    }

    /// <summary>
    /// Brisanje odabranih entiteta je moguće: otvoren dokument sa scenom, barem jedan odabrani entitet, nije u tijeku
    /// spremanje ni učitavanje i nema aktivne geste (tipka miša je još pritisnuta ili se razvlači okvir).
    /// </summary>
    public bool CanDelete => _document is not null && _built is not null && !_isSaving && !_isLoading && !_pressed && _tool is null && _selection.Count > 0;

    /// <summary>
    /// Poništavanje je moguće: dokument ima radnju za poništiti i nije u tijeku spremanje, učitavanje, gesta ni odluka o
    /// nespremljenim izmjenama.
    /// </summary>
    public bool CanUndo => _document?.CanUndo == true && HistoryAllowed;

    /// <summary>Ponavljanje je moguće: isti uvjeti kao <see cref="CanUndo"/>, za poništenu radnju.</summary>
    public bool CanRedo => _document?.CanRedo == true && HistoryAllowed;

    private bool HistoryAllowed => !_isSaving && !_isLoading && !_pressed && !_decisionPending && _tool is null;

    /// <summary>Tooltip gumba Poništi, s opisom radnje koju bi poništio.</summary>
    public string UndoTooltip => _document?.UndoDescription is { } d ? $"Poništi: {d} (Ctrl+Z)" : "Poništi (Ctrl+Z)";

    /// <summary>Tooltip gumba Ponovi, s opisom radnje koju bi ponovio.</summary>
    public string RedoTooltip => _document?.RedoDescription is { } d ? $"Ponovi: {d} (Ctrl+Y)" : "Ponovi (Ctrl+Y)";

    private void OnDocumentStateChanged(object? sender, EventArgs e)
    {
        // Poruka „Spremljeno: …" vrijedi samo dok je dokument čist; kad postane izmijenjen, uklanja se i ne vraća (ni Undo-om).
        if (_document?.IsDirty == true)
        {
            SaveStatus = string.Empty;
        }

        RaiseSaveState();
    }

    private void RaiseHistoryState()
    {
        Raise(nameof(CanUndo));
        Raise(nameof(CanRedo));
        Raise(nameof(UndoTooltip));
        Raise(nameof(RedoTooltip));
    }

    private void RaiseSaveState()
    {
        RaiseHistoryState();
        Raise(nameof(CanDelete));
        Raise(nameof(IsDirty));
        Raise(nameof(FilePath));
        Raise(nameof(DisplayPath));
        Raise(nameof(CanSave));
        Raise(nameof(CanSaveAs));
        Raise(nameof(CanInquire));
    }

    private string? _error;

    /// <summary>Jasna poruka o neuspjelom otvaranju; <c>null</c> = nema greske.</summary>
    public string? Error
    {
        get => _error;
        private set
        {
            if (Set(ref _error, value))
            {
                Raise(nameof(HasError));
            }
        }
    }

    public bool HasError => !string.IsNullOrEmpty(_error);

    private string _unsupportedNotice = string.Empty;

    /// <summary>
    /// Obavijest o entitetima koji NISU prikazani (tip x broj) — prazna samo kad ih nema. Ne smije se tiho izgubiti.
    /// </summary>
    public string UnsupportedNotice
    {
        get => _unsupportedNotice;
        private set
        {
            if (Set(ref _unsupportedNotice, value))
            {
                Raise(nameof(HasUnsupportedNotice));
            }
        }
    }

    public bool HasUnsupportedNotice => _unsupportedNotice.Length > 0;

    private string _warningsText = string.Empty;

    /// <summary>Upozorenja iz citanja i izgradnje scene (preskoceni degenerirani entiteti, ogranicene elipse...).</summary>
    public string WarningsText
    {
        get => _warningsText;
        private set
        {
            if (Set(ref _warningsText, value))
            {
                Raise(nameof(HasWarnings));
            }
        }
    }

    public bool HasWarnings => _warningsText.Length > 0;

    private string _selectionText = string.Empty;

    /// <summary>Opis odabira, npr. „LINE #12 · sloj CUT"; „Odabrano: 3" za vise.</summary>
    public string SelectionText { get => _selectionText; private set => Set(ref _selectionText, value); }

    private string _selectionDetailsText = string.Empty;

    /// <summary>
    /// E2: svojstva JEDNOG odabranog LINE/CIRCLE/ARC-a u jedinicama crteža (prazno za ostale tipove i za višestruki odabir). Samo prikaz:
    /// ne ulazi u reviziju, stanje „izmijenjeno" ni povijest.
    /// </summary>
    public string SelectionDetailsText { get => _selectionDetailsText; private set => Set(ref _selectionDetailsText, value); }

    private string _cursorText = string.Empty;

    /// <summary>E2: koordinate pokazivača u jedinicama crteža (prazno kad pokazivač nije nad canvasom ili nema dokumenta).</summary>
    public string CursorText { get => _cursorText; private set => Set(ref _cursorText, value); }

    /// <summary>
    /// E2: pokazivač nad canvasom (<c>null</c> = napustio ga je). Osvježava SAMO tekst koordinata — ne dira dokument, odabir, scenu,
    /// reviziju ni povijest. Bez dokumenta nema koordinata.
    /// </summary>
    public void PointerHovered(Point2? world)
    {
        // OSNAP/OTRACK: pokazivač se hvata na točke crteža; koordinate i živa DIST linija koriste snapanu točku.
        _lastHover = world;
        if (_gripDrag is not null && _gripSticky)
        {
            if (world is { } hover)
            {
                UpdateGripDrag(hover); // grip čeka drugi klik: pokazivač vuče entitet, snap je aktivan
            }

            return;
        }

        var trace = Diagnostics is not null;
        var t0 = trace ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        var a0 = trace ? GC.GetAllocatedBytesForCurrentThread() : 0;
        world = ApplySnapToHover(world);
        var t1 = trace ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        var a1 = trace ? GC.GetAllocatedBytesForCurrentThread() : 0;
        UpdateToolPreview(world);
        var t2 = trace ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        var a2 = trace ? GC.GetAllocatedBytesForCurrentThread() : 0;

        var tCursor = trace ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        CursorText = world is { } w && _document is { } d && double.IsFinite(w.X) && double.IsFinite(w.Y)
            ? CadEntityDescription.Cursor(w.X, w.Y, UnitLabel(d), _unitSettings)
            : string.Empty;
        var cursorMs = trace ? System.Diagnostics.Stopwatch.GetElapsedTime(tCursor).TotalMilliseconds : 0;

        // DIST: nakon prve točke živi prikaz udaljenosti do pokazivača (samo tekst; ništa se ne sprema).
        if (_distanceActive && _distanceFirst is { } first && world is { } p && _document is { } doc
            && double.IsFinite(p.X) && double.IsFinite(p.Y))
        {
            InquiryText = CadInquiry.DistanceText(first.X, first.Y, p.X, p.Y, UnitLabel(doc), _unitSettings) + " — kliknite drugu točku";
            SetMeasureLine(new SceneMeasureLine(first, p));
        }

        if (trace)
        {
            var snapMs = System.Diagnostics.Stopwatch.GetElapsedTime(t0, t1).TotalMilliseconds;
            var prevMs = System.Diagnostics.Stopwatch.GetElapsedTime(t1, t2).TotalMilliseconds;
            var restMs = System.Diagnostics.Stopwatch.GetElapsedTime(t2).TotalMilliseconds;
            if (snapMs + prevMs + restMs > 15)
            {
                var resolveMs = System.Diagnostics.Stopwatch.GetElapsedTime(0, _dxResolveTicks).TotalMilliseconds;
                var acquireMs = System.Diagnostics.Stopwatch.GetElapsedTime(0, _dxAcquireTicks).TotalMilliseconds;
                var overlayMs = System.Diagnostics.Stopwatch.GetElapsedTime(0, _dxOverlayTicks).TotalMilliseconds;
                Diagnostics!(FormattableString.Invariant($"hover: snap {snapMs:F1} ms (razrješenje {resolveMs:F1} + zahvaćanje {acquireMs:F1} + overlay/PushScene {overlayMs:F1}) / {(a1 - a0) / 1048576.0:F1} MB, pregled+scena {prevMs:F1} ms / {(a2 - a1) / 1048576.0:F1} MB, ostalo {restMs:F1} ms (tekst koordinata {cursorMs:F1}) / {(GC.GetAllocatedBytesForCurrentThread() - a2) / 1048576.0:F1} MB, GC gen0/1/2 {GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)}; zadnji snap: {CadSnap.DiagSummary()}"));
            }
        }
    }

    public int SelectedCount => _selection.Count;

    // ---- gornja traka: aktivni sloj i upiti (DIST / AREA / LIST). Sve je SAMO prikaz/stanje pregledača: ne ulazi u dokument,
    // reviziju, povijest ni spremanje. Mjere su u jedinicama crteža. ----

    private IReadOnlyList<CadLayerItem> _layers = [];

    /// <summary>Slojevi otvorenog dokumenta za birač (naziv + oznake skriven/zaključan/zamrznut iz modela). Prazno bez dokumenta.</summary>
    public IReadOnlyList<CadLayerItem> Layers { get => _layers; private set => Set(ref _layers, value); }

    public bool HasLayers => _layers.Count > 0;

    private string? _activeLayerName;

    /// <summary>
    /// Aktivni sloj pregledača. Pamti se kao stanje prikaza (NE u dokumentu): CAD pregled još nema alata za crtanje, pa sloj zasad samo
    /// označava gdje će se novi entiteti stvarati. Nepoznat, prazan ili <c>null</c> naziv se ignorira (ComboBox zna upisati <c>null</c>).
    /// </summary>
    public string? ActiveLayerName
    {
        get => _activeLayerName;
        set
        {
            if (string.IsNullOrEmpty(value) || _document?.FindLayer(value) is not { } layer
                || string.Equals(_activeLayerName, layer.Name, StringComparison.Ordinal))
            {
                return;
            }

            _previousLayerName = _activeLayerName;
            _activeLayerName = layer.Name;
            Raise(nameof(ActiveLayerName));
            Raise(nameof(CanLayerPrevious));
            Raise(nameof(ActiveLayer));
        }
    }

    private void RebuildLayers()
    {
        Layers = _document is null
            ? []
            : [.. _document.Layers.Select(l => new CadLayerItem(l.Name, LayerDisplay(l)))];
        _activeLayerName = _document is null
            ? null
            : (_activeLayerName is not null && _document.FindLayer(_activeLayerName) is { } keep
                ? keep.Name
                : (_document.FindLayer(CadDocument.DefaultLayerName)?.Name ?? (_document.Layers.Count > 0 ? _document.Layers[0].Name : null)));
        if (_document is null || (_previousLayerName is not null && _document.FindLayer(_previousLayerName) is null))
        {
            _previousLayerName = null;
        }

        Raise(nameof(HasLayers));
        Raise(nameof(ActiveLayerName));
        Raise(nameof(ObjectBarProperties));
    }

    private static string LayerDisplay(CadLayer l)
    {
        var flags = new List<string>(3);
        if (!l.Visible)
        {
            flags.Add("isključen");
        }

        if (l.Frozen)
        {
            flags.Add("zamrznut");
        }

        if (l.Locked)
        {
            flags.Add("zaključan");
        }

        return flags.Count == 0 ? l.Name : l.Name + " (" + string.Join(", ", flags) + ")";
    }

    /// <summary>Jedinice crteža za statusni prikaz (npr. „Jedinice: cm"; „jed." kad nisu poznate). Prazno bez dokumenta.</summary>
    public string UnitsText => _document is null ? string.Empty : "Jedinice: " + UnitLabel(_document);

    private const int CommandLogCapacity = 200;
    private const int CommandLinesShown = 3;
    private readonly List<string> _commandLog = [];

    /// <summary>
    /// Naredbeni redak u stilu AutoCAD-a, SAMO ZA ČITANJE: zadnje tri linije povijesti naredbi (naredba, upit, rezultat).
    /// Nije ulaz za tipkanje i nije dio dokumenta, povijesti ni spremanja.
    /// </summary>
    public string CommandLineText => string.Join('\n', _commandLog.Skip(Math.Max(0, _commandLog.Count - (_commandLineExpanded ? CommandLinesExpanded : CommandLinesShown))));

    private const int CommandLinesExpanded = 18;
    private bool _commandLineExpanded;

    /// <summary>F2 (kao u AutoCAD-u): naredbeni redak se razvuče na više linija povijesti ili vrati na tri.</summary>
    public bool CommandLineExpanded
    {
        get => _commandLineExpanded;
        set
        {
            if (_commandLineExpanded != value)
            {
                _commandLineExpanded = value;
                Raise(nameof(CommandLineText));
                Raise(nameof(CommandLineExpanded));
            }
        }
    }

    private void Log(string line)
    {
        _commandLog.Add(line);
        if (_commandLog.Count > CommandLogCapacity)
        {
            _commandLog.RemoveRange(0, _commandLog.Count - CommandLogCapacity);
        }

        Raise(nameof(CommandLineText));
    }

    private void ClearLog()
    {
        if (_commandLog.Count > 0)
        {
            _commandLog.Clear();
            Raise(nameof(CommandLineText));
        }
    }

    private enum InquiryKind { None, Distance, Selection }

    private InquiryKind _inquiryKind;
    private bool _distanceActive;
    private Point2? _distanceFirst;
    private SceneMeasureLine? _measureLine;
    private int? _lastShiftHitId;
    private bool _areaActive;
    private bool _listActive;
    private bool _massActive;
    private IReadOnlyList<CadPropertyRow> _massRows = [];

    /// <summary>MASSPROP je odabrana naredba (gumb istaknut): klik na lik prikazuje težište i momente tromosti u Properties panelu.</summary>
    public bool IsMassActive => _massActive;

    private void SetMassActive(bool value)
    {
        if (_massActive != value)
        {
            _massActive = value;
            Raise(nameof(IsMassActive));
        }

        if (!value && _massRows.Count > 0)
        {
            _massRows = [];
            RefreshProperties();
        }
    }

    /// <summary>LIST je odabrana naredba (gumb istaknut) do Esc-a ili druge naredbe; klik na entitet odmah ispisuje detalje.</summary>
    public bool IsListActive => _listActive;

    private void SetListActive(bool value)
    {
        if (_listActive != value)
        {
            _listActive = value;
            Raise(nameof(IsListActive));
        }
    }

    /// <summary>AREA je odabrana naredba (gumb istaknut kao DIST) do Esc-a ili druge naredbe.</summary>
    public bool IsAreaActive => _areaActive;

    private void SetAreaActive(bool value)
    {
        if (_areaActive != value)
        {
            _areaActive = value;
            Raise(nameof(IsAreaActive));
        }
    }


    /// <summary>DIST: mjerna dužina za prikaz (gumica nakon prve točke, nakon druge ostaje do sljedećeg mjerenja/Esc). Samo prikaz.</summary>
    internal SceneMeasureLine? MeasureLine => _measureLine;

    private void SetMeasureLine(SceneMeasureLine? line)
    {
        if (_measureLine == line)
        {
            return;
        }

        _measureLine = line;
        PushScene(keepView: true);
    }
    private string _inquiryText = string.Empty;

    /// <summary>Rezultat zadnjeg upita (DIST, AREA, LIST) u jedinicama crteža; prazno kad nema upita.</summary>
    public string InquiryText
    {
        get => _inquiryText;
        private set
        {
            if (Set(ref _inquiryText, value))
            {
                Raise(nameof(HasInquiryText));
            }
        }
    }

    public bool HasInquiryText => _inquiryText.Length > 0;

    /// <summary>DIST je aktivan: pritisci na canvas ne odabiru entitete nego zadaju točke mjerenja.</summary>
    public bool IsDistanceActive => _distanceActive;

    /// <summary>Gumbi upita rade samo nad otvorenim dokumentom koji se ne učitava ni sprema.</summary>
    public bool CanInquire => _document is not null && !_isLoading && !_isSaving;

    private void ResetInquiry()
    {
        AbortTool();
        var hadSnapOverlay = ResetSnapState();
        var wasActive = _distanceActive;
        if (wasActive)
        {
            Log("*Prekinuto*");
        }

        _distanceActive = false;
        _distanceFirst = null;
        SetMeasureLine(null);
        SetAreaActive(false);
        SetListActive(false);
        SetMassActive(false);
        _inquiryKind = InquiryKind.None;
        InquiryText = string.Empty;
        if (wasActive)
        {
            Raise(nameof(IsDistanceActive));
            Raise(nameof(IsPointInputActive));
        }

        if (hadSnapOverlay)
        {
            PushScene(keepView: true); // marker snapa i zahvaćene točke nestaju s naredbom
        }
    }

    /// <summary>DIST: uključuje/isključuje mjerenje udaljenosti dviju točaka (klik, klik). Točke su NEPOMIČNE na crtežu (bez privlačenja).</summary>
    public void ToggleDistance()
    {
        if (!CanInquire)
        {
            return;
        }

        if (_distanceActive)
        {
            ResetInquiry();
            return;
        }

        ResetInquiry();
        _distanceActive = true;
        _inquiryKind = InquiryKind.Distance;
        InquiryText = "DIST: kliknite prvu točku (Esc prekida).";
        Log("Naredba: DIST");
        Log("Prva točka:");
        Raise(nameof(IsDistanceActive));
        Raise(nameof(IsPointInputActive));
    }

    private bool DistancePicked(Point2 world)
    {
        if (!double.IsFinite(world.X) || !double.IsFinite(world.Y) || _document is null)
        {
            return true;
        }

        world = SnapForTool(world); // OSNAP: točka mjerenja je snapana (ako je uključen i ima pogotka)
        ConsumeOneShotSnap(); // jednokratno nadjačavanje vrijedi samo za ovu točku
        ClearAcquired(); // zahvaćene točke i smjerovi vrijede samo za jedan upit točke (kao u AutoCAD-u)

        return DistancePointAccepted(world);
    }

    /// <summary>
    /// DIST: točka upisana u naredbeni redak (X,Y · @dX,dY · @duljina&lt;kut). Koordinate se NE hvataju osnapom — upisana točka je
    /// točna kakva je. <c>false</c> = nema aktivnog DIST-a, prazan unos ili neispravan zapis (poruka je u naredbenom retku).
    /// </summary>
    public bool EnterCoordinates(string? text)
    {
        var input = text?.Trim() ?? string.Empty;
        if (_tool is { } activeTool && _document is not null)
        {
            return ToolText(activeTool, input);
        }

        if (_gripDrag is not null && _document is not null && input.Length > 0)
        {
            return EnterGripPoint(input);
        }

        if (!_distanceActive && _document is not null)
        {
            return RunTypedCommand(input);
        }

        if (!_distanceActive || _document is null || input.Length == 0)
        {
            return false;
        }

        Log("> " + input);
        if (!CadInquiry.TryParsePoint(input, _distanceFirst, out var point))
        {
            const string error = "Neispravna točka. Unesite X,Y, @dX,dY ili @duljina<kut.";
            Log(error);
            InquiryText = "DIST: " + error;
            return false;
        }

        ConsumeOneShotSnap();
        ClearAcquired();
        return DistancePointAccepted(point);
    }

    private bool DistancePointAccepted(Point2 world)
    {
        if (_document is null)
        {
            return true;
        }

        if (_distanceFirst is not { } first)
        {
            _distanceFirst = world;
            SetMeasureLine(new SceneMeasureLine(world, world));
            InquiryText = "DIST: kliknite drugu točku.";
            Log(string.Create(CultureInfo.InvariantCulture, $"  {CadEntityDescription.Cursor(world.X, world.Y, UnitLabel(_document))}"));
            Log("Druga točka:");
            return true;
        }

        _distanceFirst = null; // alat ostaje aktivan za sljedeće mjerenje
        SetMeasureLine(new SceneMeasureLine(first, world)); // konačna dužina ostaje vidljiva
        InquiryText = CadInquiry.DistanceText(first.X, first.Y, world.X, world.Y, UnitLabel(_document), _unitSettings);
        Log("  " + InquiryText);
        Log("Prva točka (Esc za izlaz):");
        return true;
    }

    /// <summary>LIST: detalji odabranog entiteta — isti tekst i isti izvor kao donja traka (E2), bez dupliciranja logike.</summary>
    public void ListSelected()
    {
        if (!CanInquire)
        {
            return;
        }

        CancelDistanceOnly();
        SetListActive(true);
        _inquiryKind = InquiryKind.Selection;
        InquiryText = _selection.Count switch
        {
            0 => "LIST: nema odabranog entiteta.",
            1 => "LIST: " + SelectionText + (SelectionDetailsText.Length > 0 ? " · " + SelectionDetailsText : " · (svojstva za ovaj tip još nisu podržana)"),
            _ => string.Create(CultureInfo.InvariantCulture, $"LIST: odabrano je {_selection.Count} entiteta; odaberite jedan."),
        };
        Log("Naredba: LIST");
        Log("  " + InquiryText);
    }

    /// <summary>AREA: površina odabranog zatvorenog obrisa (kružnica, puna elipsa, zatvorena polilinija); ostalo se jasno odbija.</summary>
    public void AreaSelected()
    {
        if (!CanInquire || _document is not { } doc)
        {
            return;
        }

        CancelDistanceOnly();
        SetAreaActive(true);
        _inquiryKind = InquiryKind.Selection;
        if (_selection.Count == 0)
        {
            InquiryText = "AREA: nema odabranog entiteta.";
        }
        else if (_selection.Count > 1)
        {
            // Shift+klik odabire cijelu konturu (lanac); AREA je tada zbraja kao jednu zatvorenu konturu.
            var chain = new List<CadEntity>();
            foreach (var id in _selection.Ids)
            {
                if (doc.FindEntity(id) is { } found)
                {
                    chain.Add(found);
                }
            }

            InquiryText = CadInquiry.TryChainArea(chain, out _, out var chainReason) || _lastShiftHitId is not { } clickedId
                || chainReason is not ("kontura se grana" or "lanac nije zatvoren")
                ? CadInquiry.ChainAreaText(chain, UnitLabel(doc))
                : CadInquiry.LoopAreaText(SelectableEntities(doc), clickedId, UnitLabel(doc));
        }
        else
        {
            InquiryText = doc.FindEntity(_selection.Ids.First()) is { } e
                ? CadInquiry.AreaText(e, UnitLabel(doc))
                : "AREA: odabrani entitet više ne postoji.";
        }

        Log("Naredba: AREA");
        Log("  " + InquiryText);
    }

    /// <summary>MASSPROP: površina, težište i momenti tromosti odabranog zatvorenog lika (kružnica, elipsa, polilinija ili kontura od više entiteta; Shift+klik).</summary>
    public void MassPropsSelected()
    {
        if (!CanInquire || _document is not { } doc)
        {
            return;
        }

        CancelDistanceOnly();
        SetMassActive(true);
        _inquiryKind = InquiryKind.Selection;
        Log("Naredba: MASSPROP");
        var reason = "nema odabranog entiteta";
        var mom = default(Mom);
        CadBounds? bounds = null;
        var holes = 0;
        var ok = false;
        var selected = new List<CadEntity>();
        foreach (var id in _selection.Ids)
        {
            if (doc.FindEntity(id) is { } found)
            {
                selected.Add(found);
            }
        }

        if (selected.Count == 1)
        {
            ok = CadMoments.TryOf(selected[0], out mom, out reason);
            bounds = selected[0].Bounds;
        }
        else if (selected.Count > 1)
        {
            var components = GroupComponents(doc, selected);
            if (components.Count == 1)
            {
                // Jedna kontura od više entiteta (Shift+klik); ako lanac grana ili ima razmak, traži se najmanja petlja kroz klik.
                ok = CadInquiry.TryChainArea(selected, out _, out mom, out reason);
                bounds = UnionBounds(selected);
                if (!ok && _lastShiftHitId is { } clicked && reason is "kontura se grana" or "lanac nije zatvoren")
                {
                    bounds = null;
                    ok = CadInquiry.TryLoopArea(
                        SelectableEntities(doc), clicked, CadChains.DefaultTolerance, CadInquiry.LoopGapTolerance,
                        out _, out _, out _, out mom, out reason);
                }
            }
            else
            {
                // Više kontura: najveća je vanjska, ostale su rupe (presjek cijevi, lima s provrtima).
                var contours = new List<(Mom M, CadBounds B)>();
                ok = true;
                foreach (var component in components)
                {
                    Mom cm;
                    string cr;
                    var cok = component.Count == 1
                        ? CadMoments.TryOf(component[0], out cm, out cr)
                        : CadInquiry.TryChainArea(component, out _, out cm, out cr);
                    if (!cok)
                    {
                        ok = false;
                        reason = cr;
                        break;
                    }

                    contours.Add((cm, UnionBounds(component)));
                }

                if (ok)
                {
                    ok = CadMoments.TrySection(contours, out mom, out var outerBounds, out holes, out reason);
                    bounds = outerBounds;
                }
            }
        }

        if (ok && MassProps.TryFrom(mom, bounds, out var props))
        {
            var unit = UnitLabel(doc);
            _massRows = CadPropertyRows.Mass(props, unit);
            var head = holes > 0
                ? string.Create(CultureInfo.InvariantCulture, $"MASSPROP: presjek s {holes} rupa(e)")
                : "MASSPROP";
            InquiryText = string.Create(
                CultureInfo.InvariantCulture,
                $"{head}: površina {CadEntityDescription.Num(props.Area)} {unit}², težište ({CadEntityDescription.Num(props.Cx)}, {CadEntityDescription.Num(props.Cy)})");
            Log("  " + InquiryText);

            // Momenti otpora i u naredbenom retku (uz Properties): zaseban redak, da stane u zadnje tri linije povijesti.
            if (double.IsFinite(props.Wx) && double.IsFinite(props.Wy))
            {
                var modulus = string.Create(
                    CultureInfo.InvariantCulture,
                    $"  Moment otpora: Wx = {CadEntityDescription.Num(props.Wx)} {unit}³, Wy = {CadEntityDescription.Num(props.Wy)} {unit}³");
                Log(modulus);
            }

            RefreshProperties();
            return;
        }
        else
        {
            _massRows = [];
            InquiryText = "MASSPROP: nije moguće — " + (ok ? "lik nema površinu" : reason) + ".";
        }

        Log("  " + InquiryText);
        RefreshProperties();
    }

    private static CadBounds UnionBounds(List<CadEntity> entities)
    {
        var box = entities[0].Bounds;
        for (var i = 1; i < entities.Count; i++)
        {
            box = box.Union(entities[i].Bounds);
        }

        return box;
    }

    /// <summary>Razdvaja odabrane entitete u zasebne konture (povezani krajevima unutar tolerancije lanca; samo među ODABRANIMA).</summary>
    private static List<List<CadEntity>> GroupComponents(CadDocument doc, List<CadEntity> selected)
    {
        var remaining = new HashSet<int>(selected.Select(e => e.Id));
        var components = new List<List<CadEntity>>();
        foreach (var e in selected)
        {
            if (!remaining.Contains(e.Id))
            {
                continue;
            }

            var ids = CadChains.ConnectedIds(doc, e.Id).Where(remaining.Contains).ToList();
            if (ids.Count == 0)
            {
                ids = [e.Id];
            }

            var component = new List<CadEntity>();
            foreach (var id in ids)
            {
                remaining.Remove(id);
                if (doc.FindEntity(id) is { } member)
                {
                    component.Add(member);
                }
            }

            components.Add(component);
        }

        return components;
    }

    private static List<CadEntity> SelectableEntities(CadDocument doc)
    {
        var all = new List<CadEntity>();
        foreach (var e in doc.Entities)
        {
            if (doc.FindLayer(e.Layer) is { IsSelectable: true })
            {
                all.Add(e);
            }
        }

        return all;
    }

    private void CancelDistanceOnly()
    {
        AbortTool();
        ClearAcquired();
        SetAreaActive(false);
        SetListActive(false);
        SetMassActive(false);
        if (_distanceActive)
        {
            _distanceActive = false;
            _distanceFirst = null;
            SetMeasureLine(null);
            Raise(nameof(IsDistanceActive));
            Raise(nameof(IsPointInputActive));
        }
    }

    private int _openVersion;
    private bool _isLoading;

    /// <summary>Izrez 9b: trenutno traje asinkrono ucitavanje (za pokazatelj „Ucitavam…" i onemogucen gumb Otvori).</summary>
    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (Set(ref _isLoading, value))
            {
                Raise(nameof(IsNotLoading));
                Raise(nameof(CanInquire));
                RaiseHistoryState();
                Raise(nameof(CanDelete));
                Raise(nameof(CanSave));
                Raise(nameof(CanSaveAs));
            }
        }
    }

    public bool IsNotLoading => !_isLoading;

    /// <summary>
    /// Izrez 9b: sve sto se moze izracunati BEZ dodirivanja stanja pregledaca (citanje, izgradnja scene, obavijesti,
    /// upozorenja, tekst gabarita). Cista funkcija nad putanjom i loaderom — sigurna za pozadinsku nit; nikad ne dira
    /// svojstva VM-a, viewport ni odabir.
    /// </summary>
    private sealed record PreparedOpen(
        CadLoadResult Result, CadSceneResult? Built, string UnsupportedNotice, string Warnings, string Footprint);

    /// <summary>Gabarit nacrtanih entiteta za zaglavlje; prazno kad nema nacrtanih. Isti izracun pri otvaranju i nakon brisanja.</summary>
    private static string FormatFootprint(CadDocument document)
        => document.DrawnBounds() is { } b
            ? string.Create(CultureInfo.InvariantCulture, $"{b.Width:0.#} × {b.Height:0.#} {UnitLabel(document)}")
            : string.Empty;

    /// <summary>
    /// Oznaka jedinica za mjere (E1a): iz <c>$INSUNITS</c> izvora; <c>jed.</c> kad jedinice nisu deklarirane ili nisu podržane.
    /// <c>null</c> (dokument bez podatka o jedinicama, npr. ručno izgrađen) zadržava dosadašnji „mm". Pravi čitač nikad ne daje <c>null</c>.
    /// </summary>
    private static string UnitLabel(CadDocument document)
        => document.SourceUnits is { } units ? CadDrawingUnitsInfo.Label(units) : "mm";

    /// <summary>
    /// Jedna linija upozorenja o jedinicama crteža (prazno za mm i za dokument bez podatka o jedinicama). CAD ne pretvara mjerilo;
    /// uvoz u Job za nedeklarirane i nepodržane jedinice pretpostavlja milimetre — korisnik to mora znati.
    /// </summary>
    internal static string BuildUnitsNotice(CadDocument document)
    {
        var label = document.SourceUnits is { } u ? CadDrawingUnitsInfo.Label(u) : string.Empty;
        return document.SourceUnits switch
        {
            null or CadDrawingUnits.Millimeters => string.Empty,
            CadDrawingUnits.Unitless =>
                "Crtež nema deklariranih jedinica ($INSUNITS=0). Mjere su u jedinicama crteža; uvoz u Job pretpostavlja mm.",
            CadDrawingUnits.Undeclared =>
                "U zaglavlju crteža nema $INSUNITS. Mjere su u jedinicama crteža; uvoz u Job pretpostavlja mm.",
            CadDrawingUnits.Other =>
                "Jedinice crteža '" + (document.SourceUnitsName ?? "?") + "' nisu podržane. Mjere su u jedinicama crteža; uvoz u Job pretpostavlja mm.",
            _ => "Jedinice crteža: " + label + ". CAD ne pretvara mjerilo; mjere se prikazuju u " + label + ".",
        };
    }

    /// <summary>Trenutne jedinice crteža; <c>null</c> bez crteža.</summary>
    public CadDrawingUnits? DrawingUnits => _document?.SourceUnits;

    /// <summary>Korisnik mijenja jedinice crteža (samo deklaracija, bez skaliranja geometrije).</summary>
    public bool SetDrawingUnits(CadDrawingUnits units)
    {
        if (_document is null || _built is null || _document.SourceUnits == units)
        {
            return false;
        }

        _document.ChangeSourceUnits(units);
        WarningsText = BuildWarnings(_document, _built);
        HudFootprint = FormatFootprint(_document);
        UpdateHudScale();
        Raise(nameof(UnitsText));
        Raise(nameof(CanSave));
        Log("Jedinice crteža: " + CadDrawingUnitsInfo.Label(units));
        return true;
    }

    private PreparedOpen Prepare(string path)
    {
        // Paket 3: mjerenje faza otvaranja (samo kad je uključena dijagnostika; inače su svi pozivi bez učinka). Završava u Apply/ApplyAsNewTab.
        Inostvor.Kernel.OpenProfile.Begin(Path.GetFileName(path), Diagnostics is not null);
        CadBuildProfile.Enabled = Inostvor.Kernel.OpenProfile.Enabled;
        if (CadBuildProfile.Enabled)
        {
            CadBuildProfile.Reset();
        }

        try
        {
            CadLoadResult result;
            using (Inostvor.Kernel.OpenProfile.Phase("1-2. učitavanje datoteke (parsing + konverzija u CAD model, ukupno)"))
            {
                result = _loader.Load(path);
            }

            if (!result.Succeeded)
            {
                return new PreparedOpen(result, null, string.Empty, string.Empty, string.Empty);
            }

            var document = result.Document!;
            CadSceneResult built;
            using (Inostvor.Kernel.OpenProfile.Phase("3-4. izgradnja scene i prostornog indeksa (CadSceneBuilder.Build, ukupno)"))
            {
                built = CadSceneBuilder.Build(document);
            }

            using (Inostvor.Kernel.OpenProfile.Phase("gabarit, obavijesti i upozorenja"))
            {
                var footprint = FormatFootprint(document);
                return new PreparedOpen(result, built, BuildUnsupportedNotice(document), BuildWarnings(document, built), footprint);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            return new PreparedOpen(
                new CadLoadResult(null, $"Datoteka se ne moze otvoriti: {ex.Message}"), null, string.Empty, string.Empty, string.Empty);
        }
    }

    /// <summary>Izrez 9b: primjena pripremljenog rezultata na stanje pregledaca. UVIJEK na UI niti (svojstva su vezana na sucelje).</summary>
    private void Apply(string path, PreparedOpen prepared)
    {
        using (Inostvor.Kernel.OpenProfile.Phase("5. primjena na UI niti (Apply: stanje, PushScene, viewport)"))
        {
            ApplyCore(path, prepared);
        }

        FinishOpenProfile();
    }

    /// <summary>Paket 3: zatvara mjerenje otvaranja i zapisuje izvještaj (no-op kad dijagnostika nije uključena).</summary>
    private static void FinishOpenProfile()
    {
        if (Inostvor.Kernel.OpenProfile.Enabled)
        {
            Inostvor.Kernel.OpenProfile.Note(CadBuildProfile.Report());
            CadBuildProfile.Enabled = false;
            Diagnostics?.Invoke(Inostvor.Kernel.OpenProfile.End());
        }
    }

    private void ApplyCore(string path, PreparedOpen prepared)
    {
        var result = prepared.Result;
        _selection.Clear();
        ResetGesture();
        if (!result.Succeeded)
        {
            Document = null;
            _built = null;
            Error = string.IsNullOrWhiteSpace(result.Error) ? "Datoteka se ne moze otvoriti." : result.Error;
            UnsupportedNotice = string.Empty;
            WarningsText = string.Empty;
            HudName = string.Empty;
            HudFootprint = string.Empty;
            HudStage = string.Empty;
            SelectionText = string.Empty;
            SelectionDetailsText = string.Empty;
            CursorText = string.Empty;
            RaiseSelectionState();
            Viewport.SetScene(RenderScene.Empty);
            ActivateNeighbourAfterLoss(); // otvorene kartice ostaju; bez njih je pregledač prazan
            return;
        }

        Document = result.Document!;
        BindDocumentToActiveTab(result.Document!);
        Error = null;
        _built = prepared.Built;

        UnsupportedNotice = prepared.UnsupportedNotice;
        WarningsText = prepared.Warnings;

        HudName = Path.GetFileName(path);
        Log("Otvoreno: " + HudName);
        HudStage = "CAD mode";
        HudFootprint = prepared.Footprint;

        CursorText = string.Empty; // koordinate starog dokumenta (i njegove oznake jedinica) ne smiju preživjeti otvaranje novog
        UpdateSelectionText();
        RaiseSelectionState();
        PushScene(keepView: false);
        _savedViewPending = result.Document!.SavedView is not null;
        result.Document.ViewChanged = false;
        UpdateHudScale(); // oznaka jedinica ovisi o novom dokumentu, ne samo o kameri
    }

    /// <summary>
    /// Ucitava datoteku SAMO ZA CITANJE, sinkrono (omot oko <see cref="Prepare"/> + <see cref="Apply"/>). Neuspjeh = jasna
    /// greska + prazna scena; izvor se nikad ne mijenja. Poziv poništava eventualno asinkrono ucitavanje u tijeku.
    /// </summary>
    public void Open(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _openVersion++;
        IsLoading = false;
        Apply(path, Prepare(path));
    }

    /// <summary>
    /// Izrez 9b: isto sto i <see cref="Open"/>, ali skupi dio (citanje, izgradnja scene) ide na pozadinsku nit, a rezultat
    /// se primjenjuje na pozivateljevoj (UI) niti. Vraca <c>true</c> ako je rezultat primijenjen; <c>false</c> ako je
    /// zahtjev u medjuvremenu zastario (noviji <c>Open</c>/<c>OpenAsync</c> ili <see cref="Close"/>) pa je odbacen.
    /// Zahtjev u tijeku se ne prekida fizicki — samo mu se zabranjuje primjena rezultata.
    /// </summary>
    public async Task<bool> OpenAsync(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var version = ++_openVersion;
        IsLoading = true;
        try
        {
            var prepared = await Task.Run(() => Prepare(path)).ConfigureAwait(true);
            if (version != _openVersion)
            {
                return false; // zastarjelo: noviji zahtjev ili Close — ne diraj stanje ni pokazatelj
            }

            IsLoading = false;
            Apply(path, prepared);
            return true;
        }
        finally
        {
            if (version == _openVersion)
            {
                IsLoading = false; // i pri neocekivanoj iznimci; zastarjeli zahtjev ne gasi pokazatelj novijeg
            }
        }
    }

    /// <summary>
    /// Spremi kao: odabir putanje, procjena (zaštita izvora, SPLINE, potvrde), zapis, pa tek na USPJEH veza dokumenta s datotekom i
    /// spremljena revizija. Otkazivanje i svaki neuspjeh ne mijenjaju ništa. Vraća true samo ako je datoteka zapisana.
    /// </summary>
    public async Task<bool> SaveAsAsync()
    {
        if (CanSaveAs && _document is { } active && _editSessions.TryGetValue(active, out var session))
        {
            return await SaveEditSessionAsync(active, session).ConfigureAwait(true);
        }

        return await SaveAsCoreAsync(offerAddToJob: true).ConfigureAwait(true);
    }

    private async Task<bool> SaveAsCoreAsync(bool offerAddToJob)
    {
        if (!CanSaveAs)
        {
            return false;
        }

        var document = _document!;
        var version = _openVersion;
        IsSaving = true;
        SaveStatus = string.Empty;
        try
        {
            var suggested = Path.GetFileNameWithoutExtension(document.FilePath ?? document.SourcePath);
            var path = await _fileSave!.PickSavePathAsync(string.IsNullOrWhiteSpace(suggested) ? "crtez" : suggested, SaveExtensions()).ConfigureAwait(true);
            if (path is null || !StillCurrent(document, version))
            {
                return false;
            }

            var saved = await SaveCoreAsync(document, version, path, CadSaveMode.SaveAs).ConfigureAwait(true);
            if (saved && offerAddToJob && await WantsAddToJobAsync(path).ConfigureAwait(true))
            {
                RaiseFilesWritten([path]);
            }

            return saved;
        }
        finally
        {
            IsSaving = false;
        }
    }

    /// <summary>
    /// Upit nakon uspješnog spremanja: dodati li datoteku u tekući JOB (aplikacija prikazuje dijalog; dodavanje vodi kroz uobičajenu
    /// klasifikaciju Stroj/Materijal/Debljina/Količina). <c>null</c> = nikad ne pita.
    /// </summary>
    public Func<string, Task<bool>>? AddToJobPrompt { get; set; }

    private async Task<bool> WantsAddToJobAsync(string path)
        => AddSavesToJob || (AddToJobPrompt is { } prompt && await prompt(path).ConfigureAwait(true));

    /// <summary>Ekstenzije koje saver zna zapisati, odvojene s ';' (npr. ".dxf;.dwg"); saver bez <see cref="ICadSaveFormats"/> zapisuje samo DXF.</summary>
    private string SaveExtensions() => _saver is ICadSaveFormats formats ? string.Join(';', formats.SaveExtensions) : ".dxf";

    /// <summary>Spremi: piše u vezanu datoteku; bez veze radi kao <see cref="SaveAsAsync"/>. Vezana datoteka izmijenjena izvana traži potvrdu.</summary>
    public async Task<bool> SaveAsync()
    {
        if (!SavingPossible)
        {
            return false;
        }

        var document = _document!;
        if (_editSessions.TryGetValue(document, out var editSession))
        {
            return await SaveEditSessionAsync(document, editSession).ConfigureAwait(true);
        }

        var target = document.FilePath;
        var mode = CadSaveMode.Save;
        if (target is null)
        {
            // Crtež otvoren izravno u CAD-u: Spremi ide u izvornu DXF datoteku (uz potvrdu); za DWG nema zapisa u istom formatu.
            if (document.SourcePath is { } source && string.Equals(Path.GetExtension(source), ".dxf", StringComparison.OrdinalIgnoreCase))
            {
                target = source;
                mode = CadSaveMode.SaveAs;
            }
            else
            {
                return await SaveAsAsync().ConfigureAwait(true);
            }
        }

        var version = _openVersion;
        IsSaving = true;
        SaveStatus = string.Empty;
        try
        {
            var saved = await SaveCoreAsync(document, version, target, mode).ConfigureAwait(true);
            if (saved && await WantsAddToJobAsync(target).ConfigureAwait(true))
            {
                RaiseFilesWritten([target]);
            }

            return saved;
        }
        finally
        {
            IsSaving = false;
        }
    }

    /// <summary>Pogled pri spremanju ulazi u datoteku (DXF VPORT), pa se crtež otvara u zadnjem pogledu, a ne uklopljen na cijeli crtež.</summary>
    private void StampCurrentView(CadDocument document)
    {
        var camera = Viewport.Camera;
        if (camera.ViewportHeight > 10.0 && camera.Scale > 0)
        {
            var view = new CadSavedView(camera.Center.X, camera.Center.Y, camera.ViewportHeight / camera.Scale);
            if (view.IsValid)
            {
                document.SavedView = view;
            }
        }
    }

    private bool _savedViewPending;

    /// <summary>
    /// Pogled iz datoteke za prvi prikaz tek otvorenog crteža (jednokratno): <c>true</c> samo ako datoteka nosi pogled koji dodiruje crtež
    /// (inače se crtež uklapa kao dosad, npr. za DXF s nesmislenim zadanim VPORT-om).
    /// </summary>
    public bool TryTakeSavedView(out double centerX, out double centerY, out double height)
    {
        centerX = centerY = height = 0;
        var pending = _savedViewPending;
        _savedViewPending = false;
        if (!pending || _document?.SavedView is not { IsValid: true } view)
        {
            return false;
        }

        var bounds = Viewport.Scene.Bounds;
        var aspect = Viewport.Camera.ViewportWidth / Math.Max(Viewport.Camera.ViewportHeight, 1.0);
        var halfH = view.Height / 2.0;
        var halfW = halfH * aspect;
        var visible = new Aabb(view.CenterX - halfW, view.CenterY - halfH, view.CenterX + halfW, view.CenterY + halfH);
        if (bounds.MaxX < visible.MinX || bounds.MinX > visible.MaxX || bounds.MaxY < visible.MinY || bounds.MinY > visible.MaxY)
        {
            return false;
        }

        centerX = view.CenterX;
        centerY = view.CenterY;
        height = view.Height;
        return true;
    }

    private bool StillCurrent(CadDocument document, int version) => ReferenceEquals(_document, document) && version == _openVersion;

    private async Task<bool> SaveCoreAsync(CadDocument document, int version, string path, CadSaveMode mode)
    {
        var saver = _saver!;
        var messages = _messages!;
        StampCurrentView(document);

        var targetsSource = CadExportPolicy.TargetsSource(document, path);
        var overwritesSource = mode != CadSaveMode.Save && targetsSource;
        var assessment = targetsSource ? CadExportPolicy.Assess(document, path, allowSourceOverwrite: true) : saver.Assess(document, path);
        if (!assessment.Allowed)
        {
            await messages.ShowAsync("Spremanje nije moguće", assessment.RefusalReason ?? "Odredište nije dopušteno.").ConfigureAwait(true);
            return false;
        }

        if (overwritesSource)
        {
            var proceedSource = await messages.ConfirmAsync(
                "Prepisivanje izvornog crteža",
                "Spremanjem se prepisuje izvorna datoteka:" + Environment.NewLine + path + Environment.NewLine + Environment.NewLine +
                "Sljedeća spremanja u ovoj datoteci neće pitati. Nastaviti?").ConfigureAwait(true);
            if (!proceedSource || !StillCurrent(document, version))
            {
                return false;
            }
        }

        var acknowledgeLoss = false;
        if (assessment.RequiresAcknowledgement)
        {
            var proceed = await messages.ConfirmAsync(
                "Spremanje gubi dio crteža",
                string.Join(Environment.NewLine, assessment.Warnings) + Environment.NewLine + Environment.NewLine + "Nastaviti sa spremanjem?").ConfigureAwait(true);
            if (!proceed || !StillCurrent(document, version))
            {
                return false;
            }

            acknowledgeLoss = true;
        }

        var acknowledgeExternal = false;
        if (mode == CadSaveMode.Save && (saver.CheckBoundFile(document) is CadBoundFileState.Missing or CadBoundFileState.Changed))
        {
            var overwrite = await messages.ConfirmAsync(
                "Datoteka je izmijenjena izvana",
                "Spremljena datoteka je izmijenjena izvan INOSTVOR-a ili više ne postoji:" + Environment.NewLine + path + Environment.NewLine + Environment.NewLine +
                "Prepisati je trenutnim crtežom?").ConfigureAwait(true);
            if (!overwrite || !StillCurrent(document, version))
            {
                return false;
            }

            acknowledgeExternal = true;
        }

        if (!StillCurrent(document, version))
        {
            return false; // dokument je zamijenjen tijekom dijaloga: nema zapisa
        }

        var result = saver.Save(document, path, new CadSaveRequest(mode, acknowledgeLoss, acknowledgeExternal, targetsSource));
        if (!result.Success)
        {
            await messages.ShowAsync("Spremanje nije uspjelo", result.Error ?? "Zapis nije uspio.").ConfigureAwait(true);
            return false;
        }

        if (StillCurrent(document, version))
        {
            SaveStatus = "Spremljeno: " + path;
            document.ViewChanged = false;
            Raise(nameof(CanSave));

            // Naslov prati stvarno vezanu datoteku (ne izvor) i mijenja se TEK nakon uspješnog spremanja: svi neuspjesi i odbijanja
            // su se vratili iznad, pa naslov ostaje na prethodnoj datoteci. Zastarjeli dokument naslov ne dira.
            if (document.FilePath is { } savedPath && Path.GetFileName(savedPath) is { Length: > 0 } savedName)
            {
                HudName = savedName;
            }
        }

        // Napomena uz USPJEŠNO spremanje (npr. pomoćna datoteka koju nije bilo moguće obrisati, s točnom putanjom) mora stići do
        // korisnika; „Spremljeno" ostaje istina, a napomena se prikazuje i kad je dokument u međuvremenu zamijenjen (odnosi se na disk).
        if (!string.IsNullOrEmpty(result.PostSaveNotice))
        {
            await messages.ShowAsync("Spremljeno uz napomenu", result.PostSaveNotice).ConfigureAwait(true);
        }

        return true;
    }

    // ---- zaštita nespremljenih izmjena (faza A) ----

    private bool _decisionPending;

    /// <summary>
    /// Smije li se dokument ODBACITI (napuštanje CAD-a, otvaranje drugog crteža, zatvaranje prozora). <c>true</c> samo ako nema
    /// dokumenta, dokument nije izmijenjen, korisnik je izričito odabrao Odbaci, ili je Spremi DOISTA uspjelo (rezultat spremanja
    /// <c>true</c> I isti dokument I <c>!IsDirty</c>). Otkazivanje, odbijen izvoz, greška zapisa, iznimka, spremanje u tijeku i
    /// već aktivna odluka (single-flight) sve BLOKIRAJU (<c>false</c>). Čist put završava sinkrono, bez čekanja.
    /// </summary>
    public async Task<bool> ConfirmDiscardAsync()
    {
        if (_tabs.Count <= 1)
        {
            return await ConfirmDiscardActiveAsync().ConfigureAwait(true);
        }

        // Više otvorenih crteža: svaki nespremljen mora proći odluku (aktivni prvi); Odustani na bilo kojem prekida cijelu radnju.
        var pending = _tabs.Where(t => t.IsDirty).OrderBy(t => ReferenceEquals(t, _activeTab) ? 0 : 1).ToList();
        foreach (var tab in pending)
        {
            if (!tab.IsDirty || !_tabs.Contains(tab))
            {
                continue; // u međuvremenu spremljena ili zatvorena
            }

            if (!ActivateTab(tab) || !await ConfirmDiscardActiveAsync().ConfigureAwait(true))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Odluka o nespremljenim izmjenama SAMO aktivnog crteža (zamjena aktivnog dokumenta, zatvaranje jedne kartice).</summary>
    private async Task<bool> ConfirmDiscardActiveAsync()
    {
        var document = _document;
        if (document is null || (!document.IsDirty && (!document.ViewChanged || _editSessions.ContainsKey(document))))
        {
            return true; // crtež koji uređuje poziciju: sama promjena pogleda nije izmjena pozicije
        }

        // Bez usluge poruka korisnik se ne može pitati, pa se dirty dokument ne smije odbaciti.
        if (_isSaving || _decisionPending || _messages is null)
        {
            return false;
        }

        _decisionPending = true;
        RaiseHistoryState();
#pragma warning disable CA1031 // granica sustava: iznimka dijaloga ili spremanja mora BLOKIRATI nastavak, ne srušiti proces
        try
        {
            var choice = await _messages.AskUnsavedChangesAsync(
                "Nespremljene promjene",
                "Crtež ima promjene koje nisu spremljene. Želite li ih spremiti prije nastavka?").ConfigureAwait(true);

            switch (choice)
            {
                case UnsavedChangesChoice.Discard:
                    return true; // svjesno odbacivanje
                case UnsavedChangesChoice.Save:
                    var saved = await SaveAsync().ConfigureAwait(true);
                    if (saved && ReferenceEquals(_lastCommittedEditDocument, document))
                    {
                        return true; // izmjena je primijenjena na JOB poziciju, a privremeni crtež je zatvoren
                    }

                    return saved && ReferenceEquals(_document, document) && !document.IsDirty && !document.ViewChanged;
                default:
                    return false; // Odustani
            }
        }
        catch (Exception)
        {
            return false;
        }
        finally
        {
            _decisionPending = false;
            RaiseHistoryState();
        }
#pragma warning restore CA1031
    }

    /// <summary>Otvara crtež tek nakon što zaštita nespremljenih izmjena dopusti odbacivanje trenutnog; inače <c>false</c> bez promjene.</summary>
    public async Task<bool> OpenGuardedAsync(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!await ConfirmDiscardActiveAsync().ConfigureAwait(true))
        {
            return false;
        }

        return await OpenAsync(path).ConfigureAwait(true);
    }

    /// <summary>Zatvara SVE crteže (kartice) i prazni scenu (izlazak iz CAD moda). Ne dira JOB.</summary>
    public void Close()
    {
        _openVersion++; // poništava ucitavanje u tijeku — njegov rezultat se nece primijeniti
        IsLoading = false;
        ClearAllTabs();
        ResetViewer();
    }

    private void ResetViewer()
    {
        _selection.Clear();
        ResetGesture();
        Document = null;
        _built = null;
        Error = null;
        UnsupportedNotice = string.Empty;
        WarningsText = string.Empty;
        HudName = string.Empty;
        HudFootprint = string.Empty;
        HudStage = string.Empty;
        SelectionText = string.Empty;
        SelectionDetailsText = string.Empty;
        CursorText = string.Empty;
        RaiseSelectionState();
        Viewport.SetScene(RenderScene.Empty);
    }

    /// <summary>Uklopi pogled na cijeli crtez.</summary>
    public void Fit() => Viewport.ZoomExtents();

    /// <summary>Uklapanje na zahtjev korisnika (ikona Zoom Extents): kao <see cref="Fit"/>, ali promjena pogleda omogućuje Spremi.</summary>
    public void FitByUser()
    {
        Fit();
        MarkViewChanged();
    }

    /// <summary>Id-evi odabranih entiteta (za testove i prikaz).</summary>
    public IReadOnlyCollection<int> SelectedIds => _selection.Ids;

    internal CadSceneResult? LastBuild => _built;

    // ---- ICanvasPointerHandler: klik = odabir, Ctrl+klik = prebaci ----

    private const long DoubleClickMilliseconds = 450;
    private int? _lastClickId;
    private long _lastClickTick;

    public bool PointerPressed(Point2 world) => PointerPressed(world, ctrl: false);

    public bool PointerPressed(Point2 world, bool ctrl) => PointerPressed(world, ctrl, shift: false);

    /// <summary>
    /// Shift+klik = cijela kontura (lanac spojenih entiteta, tolerancija <see cref="CadChains.DefaultTolerance"/>).
    /// Shift+Ctrl+klik prebacuje cijeli lanac: ako je sav odabran, uklanja ga; inace ga dodaje.
    /// </summary>
    public bool PointerPressed(Point2 world, bool ctrl, bool shift)
    {
        if (_document is null || _built is null)
        {
            return false;
        }

        if (_gripDrag is not null && _gripSticky)
        {
            EndGripDrag(world); // drugi klik postavlja grip (kao u AutoCAD-u), snap vrijedi
            return true;
        }

        if (_distanceActive)
        {
            return DistancePicked(world); // DIST troši klik: odabir se ne mijenja
        }

        if (TryPickEditCurve(world))
        {
            return true; // uređivanje Vector Texta: klik odabire novu krivulju
        }

        if (_tool is { } tool && tool.Wants != CadToolWants.Selection)
        {
            TemporaryOrtho = ctrl; // Ctrl pri kliku: privremeni ORTHO za točku naredbe
            try
            {
                return ToolPointerPressed(tool, world, shift);
            }
            finally
            {
                TemporaryOrtho = false;
            } // točka ili cilj naredbe: odabir se ne mijenja
        }

        if (!ctrl && !shift && TryBeginGrip(world))
        {
            return true; // grip odabranog entiteta: povlačenje rasteže entitet, odabir se ne mijenja
        }

        var scale = Viewport.Camera.Scale;

        // Pocetak geste: pamti se odabir PRIJE pritiska (za okvir i za Esc) i modifikatori. Klik nize radi kao i prije.
        _pressed = true;
        _pressWorld = world;
        _pressScale = scale > 0 && double.IsFinite(scale) ? scale : 1.0;
        _pressCtrl = ctrl;
        _pressShift = shift;
        _pressAdditive = _tool is { Wants: CadToolWants.Selection }; // odabir objekata za naredbu (kao AutoCAD): klik i okvir DODAJU odabiru
        _baseSelection = [.. _selection.Ids];
        _band = null;
        Raise(nameof(CanDelete)); // gesta je u tijeku: brisanje je blokirano do otpuštanja
        RaiseHistoryState();

        var tolerance = scale > 0 ? PickRadiusPixels / scale : 1.0;
        var hit = CadHitTester.Pick(_document, new CadPoint(world.X, world.Y), tolerance);

        if (hit is null)
        {
            // Klik u prazno bez Ctrl-a ponistava odabir; s Ctrl-om ga ne dira.
            if (!ctrl && !_pressAdditive && _selection.Count > 0)
            {
                _selection.Clear();
                OnSelectionChanged();
            }

            return true;
        }

        // Brzi dvoklik na isti objekt (bez aktivne naredbe): Vector Text otvara karticu za uređivanje, ostalo otvara Svojstva ako nisu prikazana.
        var clickTick = Environment.TickCount64;
        if (_tool is null && !ctrl && !shift && _lastClickId == hit.Id && clickTick - _lastClickTick < DoubleClickMilliseconds)
        {
            if (hit is CadVectorTextObject)
            {
                _selection.Set([hit.Id]);
                OnSelectionChanged();
                _lastClickId = null;
                BeginVectorTextEdit(hit.Id);
                return true;
            }

            if (!_propertiesVisible)
            {
                ShowProperties();
            }
        }

        _lastClickId = hit.Id;
        _lastClickTick = clickTick;

        _lastShiftHitId = shift ? hit.Id : null;
        if (shift)
        {
            var chain = CadChains.ConnectedIds(_document, hit.Id);
            if (ctrl && chain.All(_selection.Contains))
            {
                _selection.Set(_selection.Ids.Except(chain).ToArray());
            }
            else if (ctrl)
            {
                _selection.Set(_selection.Ids.Union(chain).ToArray());
            }
            else
            {
                _selection.Set(chain);
            }
        }
        else if (ctrl)
        {
            _selection.Toggle(hit.Id);
        }
        else if (_pressAdditive)
        {
            _selection.Set(_selection.Ids.Union([hit.Id]).ToArray());
        }
        else
        {
            _selection.Set([hit.Id]);
        }

        if (Groups.Count > 0 && !ctrl && _selection.Contains(hit.Id))
        {
            _selection.Set(Groups.Expand(_selection.Ids)); // klik na člana grupe odabire cijelu grupu
        }

        OnSelectionChanged();
        if (_areaActive)
        {
            AreaSelected(); // AREA odabrana: svaki klik na entitet (i Shift+klik na konturu) odmah daje površinu
        }
        else if (_listActive)
        {
            ListSelected(); // LIST odabran: klik na entitet odmah ispisuje detalje
        }
        else if (_massActive)
        {
            MassPropsSelected(); // MASSPROP odabran: klik na lik odmah daje težište i momente
        }

        return true;
    }

    /// <summary>Okvir je aktivan (pointer povučen iznad praga, tipka još pritisnuta).</summary>
    public bool HasActiveBand => _band is not null;

    /// <summary>
    /// Pomak: iznad praga (4 px) razvlači okvir; smjer po UKUPNOM pomaku od pritiska — udesno = Window, ulijevo =
    /// Crossing (AutoCAD). Pri prvom prijelazu praga odabir se vraća na stanje prije pritiska (klik učinjen pri
    /// pritisku ne smije ostati), a okvir se primjenjuje tek pri otpuštanju.
    /// </summary>
    public void PointerMoved(Point2 world)
    {
        if (_gripDrag is not null)
        {
            UpdateGripDrag(world);
            return;
        }

        if (!_pressed)
        {
            return;
        }

        var dx = world.X - _pressWorld.X;
        var dy = world.Y - _pressWorld.Y;
        var threshold = BandThresholdPixels / _pressScale;
        if (_band is null && (dx * dx) + (dy * dy) < threshold * threshold)
        {
            return; // još uvijek klik
        }

        if (_band is null)
        {
            _selection.Set(_baseSelection);
            UpdateSelectionText();
            RaiseSelectionState();
        }

        _band = new SelectionBandState(Aabb.FromCorners(_pressWorld, world), IsCrossing: dx < 0.0);
        PushScene(keepView: true);
    }

    /// <summary>
    /// Otpuštanje. Bez okvira je to bio klik (već primijenjen pri pritisku). S okvirom: obično zamjenjuje odabir,
    /// Shift DODAJE postojećem, Ctrl PREBACUJE (isto značenje kao Ctrl+klik i kao okvir u Single Partu).
    /// </summary>
    public void PointerReleased(Point2 world)
    {
        if (_gripDrag is not null)
        {
            if (!_gripMoved)
            {
                _gripSticky = true; // klik na grip bez povlačenja: rastezanje čeka sljedeći klik
                RaiseToolState();
                return;
            }

            EndGripDrag(world);
            return;
        }

        if (!_pressed)
        {
            return;
        }

        PointerMoved(world); // uključi završnu poziciju
        _pressed = false;
        RefreshLayerEditorState();
        Raise(nameof(CanDelete));
        RaiseHistoryState();
        if (_band is not { } band || _document is null)
        {
            _band = null;
            ApplySelectionTool();
            return;
        }

        _band = null;
        var b = band.Bounds;
        var window = new CadBounds(b.MinX, b.MinY, b.MaxX, b.MaxY);
        _tool?.NoteSelectionWindow(window, band.IsCrossing); // STRETCH pomiče samo točke unutar okvira
        var picked = CadHitTester.PickWindow(_document, window, band.IsCrossing);
        var hits = (band.IsCrossing ? RefineCrossing(picked, window, b) : picked)
            .Select(e => e.Id)
            .ToArray();

        IEnumerable<int> result;
        if (_pressShift || _pressAdditive)
        {
            result = _baseSelection.Union(hits);
        }
        else if (_pressCtrl)
        {
            result = _baseSelection.Except(hits).Union(hits.Except(_baseSelection));
        }
        else
        {
            result = hits;
        }

        _selection.Set(Groups.Count > 0 ? Groups.Expand(result) : result);
        OnSelectionChanged();
        ApplySelectionTool();
    }

    /// <summary>Naredba koja se primjenjuje odmah na odabir (MATCHPROP): klik ili okvir se predaju alatu, odabir se briše.</summary>
    private void ApplySelectionTool()
    {
        if (_tool is not { AppliesOnSelection: true } tool || _selection.Count == 0)
        {
            return;
        }

        var picked = SelectedEntities();
        _selection.Clear();
        OnSelectionChanged();
        ApplyOutcome(tool, tool.SelectionPicked(ToolEnv(), picked));
    }

    /// <summary>
    /// Esc: otkazuje gestu u tijeku (okvir ili pritisnutu tipku) i vraća odabir na stanje PRIJE pritiska.
    /// Vraća <c>false</c> (ništa ne dira) kad nema aktivne geste.
    /// </summary>
    public bool CancelGesture()
    {
        Log("*ESC*"); // svaki pritisak Esc ostaje u povijesti naredbenog retka (F2), koliko god puta zaredom

        if (_vectorTextEdit is not null)
        {
            EndVectorTextEdit(); // Esc ili zatvaranje kartice: odustajanje od uređivanja teksta
            return true;
        }

        if (_oneShotSnap is not null)
        {
            ConsumeOneShotSnap(); // Esc prvo poništava jednokratni snap, tek sljedeći Esc prekida naredbu (ili rastezanje grippa)
            PushScene(keepView: true);
            return true;
        }

        if (CancelGripDrag())
        {
            return true;
        }

        if (_distanceActive || _areaActive || _listActive || _massActive || _tool is not null)
        {
            ResetInquiry(); // Esc prekida naredbu; nedovršena geometrija se odbacuje, dokument ostaje netaknut
            DeselectAll(); // kao u AutoCAD-u: Esc skida i odabir s crteža
            return true;
        }

        if (_acquired.Count > 0 || _parallelDirs.Count > 0)
        {
            ClearAcquired(); // Esc briše zahvaćene točke praćenja osnapa
            return true;
        }

        if (!_pressed)
        {
            return DeselectAll(); // bez geste: Esc poništava odabir (true samo kad je išta bilo odabrano)
        }

        _pressed = false;
        _band = null;
        _selection.Set(_baseSelection);
        OnSelectionChanged();
        return true;
    }

    private bool DeselectAll()
    {
        if (_selection.Count == 0)
        {
            return false;
        }

        _selection.Set([]);
        OnSelectionChanged();
        return true;
    }

    /// <summary>Ctrl+A: odabire sve ODABIRLJIVE entitete (skriveni, zamrznuti i zaključani slojevi izostavljeni).</summary>
    public void SelectAll()
    {
        if (_document is null || _pressed)
        {
            return;
        }

        _selection.Set(CadHitTester.PickAll(_document).Select(e => e.Id));
        OnSelectionChanged();
    }

    private void ResetGesture()
    {
        _pressed = false;
        _band = null;
        _baseSelection = [];
    }

    /// <summary>
    /// Briše SVE trenutačno odabrane entitete jednom naredbom (gumb Obriši, tipka Delete). Uzima se snimka odabranih Id-eva PRIJE
    /// brisanja i briše se po Id-u (nikad ponovnim hit-testom). Id kojeg više nema u dokumentu preskače se bez učinka; drugi se entitet
    /// nikad ne briše (Id-evi se ne recikliraju). Brisanje je JEDNA evidentirana radnja (<see cref="CadDocument.RemoveRange"/>) koju je
    /// moguće poništiti (<see cref="UndoRequestedAsync"/>); revizija raste za 1 po uklonjenom entitetu. Jedini praktični prekid je
    /// iznimka brojača revizije (bez ikakve promjene modela), a <c>finally</c> usklađuje odabir i scenu sa stvarnim stanjem modela.
    /// Bez odabira, bez dokumenta, tijekom učitavanja/spremanja i tijekom geste nije ništa (bez iznimke). Izvorna datoteka se ne dira;
    /// mijenja se samo radni model. Ne ulazi u JOB.
    /// </summary>
    public void DeleteRequested()
    {
        if (!CanDelete)
        {
            return;
        }

        var document = _document!;
        var targets = _selection.Ids.OrderBy(id => id).Select(document.FindEntity).OfType<CadEntity>().ToArray();
        var description = targets.Length == 1
            ? string.Create(CultureInfo.InvariantCulture, $"Brisanje: {targets[0].TypeName} #{targets[0].Id}")
            : string.Create(CultureInfo.InvariantCulture, $"Brisanje odabira ({targets.Length})");
        Log("Naredba: ERASE");
        Log("  " + description);
        try
        {
            if (targets.Length > 0)
            {
                document.RemoveRange([.. targets.Select(e => e.Id)], description);
            }
        }
        finally
        {
            SynchronizeAfterModelChange(document);
        }
    }

    /// <summary>
    /// Poništava zadnje brisanje (Ctrl+Z / gumb Poništi): vraća entitete na ista mjesta i odabire ih. Ništa ne radi kad
    /// <see cref="CanUndo"/> nije istinit. Neuspjeh primjene ne mijenja model, korak ostaje u povijesti, korisnik dobiva poruku, a
    /// ponovnog pokušaja nema.
    /// </summary>
    public Task UndoRequestedAsync()
    {
        if (_tool is { } tool && _document is not null)
        {
            // Usred naredbe Ctrl+Z poništava samo zadnji korak naredbe (kao U); izvan naredbe cijelu prošlu naredbu.
            if (tool.UndoStep(ToolEnv()) is { } step)
            {
                ApplyOutcome(tool, step);
            }

            return Task.CompletedTask;
        }

        return ApplyHistoryAsync(undo: true);
    }

    /// <summary>Ponavlja zadnje poništeno brisanje (Ctrl+Y / gumb Ponovi); odabir se čisti. Pravila kao <see cref="UndoRequestedAsync"/>.</summary>
    public Task RedoRequestedAsync() => ApplyHistoryAsync(undo: false);

#pragma warning disable CA1031 // granica sustava: iznimka modela ili rukovatelja događaja mora se prikazati korisniku, ne srušiti proces
    private async Task ApplyHistoryAsync(bool undo)
    {
        if (!(undo ? CanUndo : CanRedo))
        {
            return;
        }

        var document = _document!;
        var revisionBefore = document.Revision;
        var idsBefore = document.Entities.Select(e => e.Id).ToHashSet();
        Exception? failure = null;
        try
        {
            _ = undo ? document.Undo() : document.Redo();
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        // Model je atomaran do podizanja događaja: ako je revizija promijenjena, radnja JE primijenjena (iznimku je tada mogao
        // baciti samo rukovatelj događaja) i sve ovisno o geometriji mora se uskladiti sa stvarnim stanjem.
        var applied = document.Revision != revisionBefore;
        if (applied)
        {
            Log(undo ? "Naredba: UNDO" : "Naredba: REDO");
            try
            {
                if (document.RestoredViewSettings is { } restoredSettings)
                {
                    ApplyViewSettings(restoredSettings);
                }
                else if (undo)
                {
                    _selection.Set(document.Entities.Select(e => e.Id).Where(id => !idsBefore.Contains(id)));
                }
                else
                {
                    _selection.Clear();
                }
            }
            finally
            {
                SynchronizeAfterModelChange(document);
                AfterTablesRestored();
            }
        }

        if (failure is null)
        {
            return;
        }

        if (_messages is null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }

        var title = applied
            ? (undo ? "Poništeno uz grešku" : "Ponovljeno uz grešku")
            : (undo ? "Poništavanje nije moguće" : "Ponavljanje nije moguće");
        var text = applied
            ? "Promjena je primijenjena, ali obrada promjene nije uspjela: " + failure.Message
            : failure.Message;
        await _messages!.ShowAsync(title, text).ConfigureAwait(true);
    }
#pragma warning restore CA1031

    /// <summary>
    /// Nakon promjene modela uskladuje sve sto ovisi o geometriji: odabir (uklanja Id-eve kojih vise nema), scenu (potpuna ponovna
    /// izgradnja iz modela), gabarit, upozorenja (degenerirani/elipse iz nove scene; tekst o gubitku atributa iz modela) i stanje spremanja.
    /// </summary>
    private void SynchronizeAfterModelChange(CadDocument document)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        _selection.Prune(document);
        Groups.Prune(id => document.FindEntity(id) is not null);
        _built =CadSceneBuilder.Build(document);
        var tBuild = sw.Elapsed.TotalMilliseconds;
        HudFootprint = FormatFootprint(document);
        WarningsText = BuildWarnings(document, _built);
        var tWarn = sw.Elapsed.TotalMilliseconds;
        UpdateSelectionText();
        RaiseSelectionState();
        RaiseSaveState();
        var tState = sw.Elapsed.TotalMilliseconds;
        PushScene(keepView: true);
        var tPush = sw.Elapsed.TotalMilliseconds;
        Diagnostics?.Invoke(string.Create(
            CultureInfo.InvariantCulture,
            $"SynchronizeAfterModelChange: ukupno {tPush:F1} ms (scena {tBuild:F1} = konture {CadSceneBuilder.LastContoursMilliseconds:F1} + indeks {CadSceneBuilder.LastSceneMilliseconds:F1}, upozorenja {tWarn - tBuild:F1}, stanje {tState - tWarn:F1}, PushScene {tPush - tState:F1}); entiteta {document.Entities.Count}; indeks: {Inostvor.Rendering.Scene.RenderScene.LastPhases}"));
    }

    /// <summary>Dijagnostika (samo za mjerenje): prima kratke tekstove o trajanju skupih koraka. Zadano <c>null</c> = ništa se ne zapisuje.</summary>
    public static Action<string>? Diagnostics { get; set; }

    private void RaiseSelectionState()
    {
        Raise(nameof(SelectedCount));
        Raise(nameof(CanDelete));
        Raise(nameof(SelectedDimensionCount));
        Raise(nameof(HasSelectedDimensions));
        Raise(nameof(SelectionDimStyleName));
        Raise(nameof(SelectionDimProperties));
        Raise(nameof(SelectionGeneralProperties));
        Raise(nameof(ObjectBarProperties));
        RaiseHistoryState();
    }

    private void OnSelectionChanged()
    {
        UpdateSelectionText();
        RaiseSelectionState();
        PushScene(keepView: true);

        // Obavijest u naredbenom retku (kao u AutoCAD-u): koliko je objekata odabrano; ista brojka se ne ponavlja.
        if (_selection.Count != _lastLoggedSelectionCount)
        {
            _lastLoggedSelectionCount = _selection.Count;
            if (_selection.Count > 0)
            {
                Log(string.Create(CultureInfo.InvariantCulture, $"Odabrano: {_selection.Count} {(_selection.Count == 1 ? "objekt" : "objekata")}."));
            }
        }
    }

    private int _lastLoggedSelectionCount;

    private void RefreshLayerEditorState()
    {
        var canChange = CanChangeLayer;
        if (canChange != _lastCanChangeLayer)
        {
            _lastCanChangeLayer = canChange;
            Raise(nameof(CanChangeLayer));
        }
    }

    private string? _lastSelectionLayer;
    private bool _lastCanChangeLayer;
    private IReadOnlyList<CadPropertyRow> _properties = [];

    /// <summary>Properties panel (samo čitanje): odabrani entitet, pogled i crtež. Prazno bez dokumenta. Color/Linetype/Lineweight nisu u modelu pa se ne prikazuju.</summary>
    public IReadOnlyList<CadPropertyRow> Properties { get => _properties; private set => Set(ref _properties, value); }

    private string _selectionTitle = string.Empty;

    /// <summary>Naslov na vrhu Svojstava: vrsta odabranog objekta (npr. „Kutna kota (Angular Dimension)”), „ALL (n)” za više objekata ili „Nema odabira”.</summary>
    public string SelectionTitle { get => _selectionTitle; private set => Set(ref _selectionTitle, value); }

    private void RefreshProperties()
    {
        if (_document is not { } doc)
        {
            if (_properties.Count > 0)
            {
                Properties = [];
            }

            return;
        }

        var selectionLayer = SelectionLayerName;
        if (!string.Equals(selectionLayer, _lastSelectionLayer, StringComparison.Ordinal))
        {
            _lastSelectionLayer = selectionLayer;
            Raise(nameof(SelectionLayerName)); // samo kad se stvarno promijeni: bez suvišnih osvježenja izbornika
        }

        RefreshLayerEditorState();

        var unit = UnitLabel(doc);
        var rows = new List<CadPropertyRow>();
        if (_selection.Count == 0)
        {
            SelectionTitle = "Nema odabira";
        }
        else if (_selection.Count == 1 && doc.FindEntity(_selection.Ids.First()) is { } e)
        {
            SelectionTitle = e is CadInsert namedInsert
                ? CadEntityDescription.Title(e) + Environment.NewLine + "Naziv bloka: " + namedInsert.BlockName
                : CadEntityDescription.Title(e);
            var geometry = CadPropertyRows.Geometry(e, unit);
            if (geometry.Count > 0)
            {
                rows.Add(new("Geometrija", string.Empty, true));
                rows.AddRange(geometry);
            }
        }
        else
        {
            SelectionTitle = string.Create(CultureInfo.InvariantCulture, $"ALL ({_selection.Count})");
        }

        if (_massRows.Count > 0)
        {
            rows.Add(new("Težište i momenti", string.Empty, true));
            rows.AddRange(_massRows);
        }

        var cam = Viewport.Camera;
        var scale = cam.Scale > 0 && double.IsFinite(cam.Scale) ? cam.Scale : 1.0;
        rows.Add(new("Pogled", string.Empty, true));
        rows.Add(new("Središte X", CadEntityDescription.Num(cam.Center.X)));
        rows.Add(new("Središte Y", CadEntityDescription.Num(cam.Center.Y)));
        rows.Add(new("Visina", CadEntityDescription.Num(cam.ViewportHeight / scale)));
        rows.Add(new("Širina", CadEntityDescription.Num(cam.ViewportWidth / scale)));
        rows.Add(new("Crtež", string.Empty, true));
        rows.Add(new("Jedinice", unit));
        rows.Add(new("Entiteta", doc.Entities.Count.ToString(CultureInfo.InvariantCulture)));

        if (!rows.SequenceEqual(_properties))
        {
            Properties = rows; // pan/zoom osvježava samo pogled; bez promjene vrijednosti panel se ne gradi iznova
        }
    }

    private void UpdateSelectionText()
    {
        UpdateSelectionTextCore();
        RefreshProperties();
    }

    private void UpdateSelectionTextCore()
    {
        if (_inquiryKind == InquiryKind.Selection)
        {
            _inquiryKind = InquiryKind.None;
            InquiryText = string.Empty; // LIST/AREA opisuju odabir; kad se odabir promijeni, rezultat je zastario
            _massRows = [];
        }

        if (_document is null || _selection.Count == 0)
        {
            SelectionText = string.Empty;
            SelectionDetailsText = string.Empty;
            return;
        }

        if (_selection.Count == 1)
        {
            var id = _selection.Ids.First();
            var e = _document.FindEntity(id);
            SelectionText = e is null
                ? string.Empty
                : e is CadInsert insert
                    ? string.Create(CultureInfo.InvariantCulture, $"{e.TypeName} „{insert.BlockName}” #{e.Id} · sloj {e.Layer}")
                    : string.Create(CultureInfo.InvariantCulture, $"{e.TypeName} #{e.Id} · sloj {e.Layer}");
            SelectionDetailsText = e is null ? string.Empty : CadEntityDescription.Describe(e, UnitLabel(_document));
            return;
        }

        SelectionText = string.Create(CultureInfo.InvariantCulture, $"Odabrano: {_selection.Count}");
        SelectionDetailsText = string.Empty;
    }

    /// <summary>
    /// Izrez 8b: Crossing po STVARNOJ geometriji. <see cref="CadHitTester.PickWindow"/> je grubi predodabir po okviru
    /// entiteta (zadrzava i entitete cijeli unutra); ostale kandidate se provjerava nad konturom iz CAD scene (isti
    /// segmenti koji se crtaju) pravilom Joba i Single Parta — <see cref="ContourSelection.Touches"/>: kontura se
    /// odabire ako okvir stvarno sijece ili dodiruje neki segment. Prozor unutar supljine zatvorene konture, bez dodira,
    /// ne odabire konturu. Entitet bez konture u sceni (degeneriran) zadrzava ponasanje po okviru. Window se NE dira.
    /// </summary>
    private IReadOnlyList<CadEntity> RefineCrossing(IReadOnlyList<CadEntity> candidates, CadBounds window, Aabb band)
    {
        if (_built is null)
        {
            return candidates;
        }

        // Jedan entitet može imati više kontura (Vector Text: svako slovo): odabire se ako je dodirnuta BILO KOJA.
        var contours = new Dictionary<int, List<Contour>>(_built.Scene.Contours.Count);
        foreach (var contour in _built.Scene.Contours)
        {
            if (!contours.TryGetValue(contour.Id, out var list))
            {
                contours[contour.Id] = list = [];
            }

            list.Add(contour);
        }

        var result = new List<CadEntity>(candidates.Count);
        foreach (var entity in candidates)
        {
            if (entity is CadDimension dimension)
            {
                // Kota se crta iz vlastite geometrije (kotne i pomoćne linije, strelice, tekst), a scena za nju ima samo obris teksta:
                // zato se Crossing provjerava nad svim potezima kote, a ne samo nad tekstom.
                if (window.Contains(entity.Bounds) || DimensionTouchesWindow(dimension, window))
                {
                    result.Add(entity);
                }

                continue;
            }

            if (window.Contains(entity.Bounds)
                || !contours.TryGetValue(entity.Id, out var found)
                || found.Any(c => ContourSelection.Touches(c, band)))
            {
                result.Add(entity);
            }
        }

        return result;
    }

    private static bool DimensionTouchesWindow(CadDimension dimension, CadBounds window)
    {
        var geometry = CadDimGeometry.Build(dimension);
        foreach (var poly in geometry.Lines.Concat(geometry.TextStrokes))
        {
            for (var i = 0; i < poly.Count; i++)
            {
                var a = poly[i];
                var b = i + 1 < poly.Count ? poly[i + 1] : a;
                if (SegmentTouchesWindow(a, b, window))
                {
                    return true;
                }
            }
        }

        return geometry.Arcs.Count > 0 && window.Intersects(geometry.Bounds);
    }

    /// <summary>Dužina siječe ili dodiruje pravokutnik (Liang–Barsky).</summary>
    private static bool SegmentTouchesWindow(CadPoint a, CadPoint b, CadBounds w)
    {
        double t0 = 0, t1 = 1;
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        ReadOnlySpan<double> p = [-dx, dx, -dy, dy];
        ReadOnlySpan<double> q = [a.X - w.MinX, w.MaxX - a.X, a.Y - w.MinY, w.MaxY - a.Y];
        for (var i = 0; i < 4; i++)
        {
            if (p[i] == 0)
            {
                if (q[i] < 0)
                {
                    return false;
                }

                continue;
            }

            var r = q[i] / p[i];
            if (p[i] < 0)
            {
                t0 = Math.Max(t0, r);
            }
            else
            {
                t1 = Math.Min(t1, r);
            }

            if (t0 > t1)
            {
                return false;
            }
        }

        return true;
    }

    private void PushScene(bool keepView)
    {
        if (_built is null)
        {
            return;
        }

        // Izrez 7a: geometrija i prostorni indeks (_built.Scene) se NE grade iznova pri promjeni odabira — dijele se; mijenja se
        // samo odabir i okvir selekcije.
        // Uređivanje Vector Texta: original je prigušen i nije istaknut kao odabran, da se pregled novog teksta jasno vidi.
        var editId = _vectorTextEdit?.Id;
        var scene = _built.Scene.WithMeasureLine(_measureLine).WithSnapOverlay(_snapOverlay).WithSelection(
            [.. _selection.Ids.Where(id => id != editId)],
            _band is { } band ? new SceneSelectionRect(band.Bounds, band.IsCrossing) : null);
        if (editId is { } dimmed)
        {
            scene = scene.WithContourColors(new Dictionary<int, uint>(scene.ContourColors) { [dimmed] = 0x333333u });
        }

        var frames = VectorTextFrames();
        if (_previewPaths.Count > 0 || frames.Count > 0)
        {
            scene = scene.WithPreview([.. _previewPaths, .. frames]);
        }

        var gripScene = GripScene();
        if (gripScene.Count > 0)
        {
            scene = scene.WithGrips(gripScene);
        }

        if (_gridOn || _lwtOn)
        {
            scene = scene.WithDisplay(_gridOn ? _gridStep : 0, _lwtOn);
        }

        if (keepView)
        {
            Viewport.SetSceneKeepingView(scene);
        }
        else
        {
            Viewport.SetScene(scene);
        }
    }

    internal static string BuildUnsupportedNotice(CadDocument document)
    {
        var summary = document.UnsupportedSummary();
        if (summary.Count == 0)
        {
            return string.Empty;
        }

        // Tip i broj ostaju na pocetku svakog dijela; iza njih razlozi (do 3 razlicita po tipu), da se nepodrzani entiteti
        // jasno razlikuju od degeneriranih i da korisnik vidi ZASTO (npr. periodicki SPLINE, vise od 4096 tetiva).
        var parts = summary.Select(s =>
        {
            var reasons = document.Unsupported
                .Where(u => string.Equals(u.TypeName, s.TypeName, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(u.Reason))
                .GroupBy(u => u.Reason, StringComparer.Ordinal)
                .OrderByDescending(g => g.Count())
                .ThenBy(g => g.Key, StringComparer.Ordinal)
                .ToList();
            var head = string.Create(CultureInfo.InvariantCulture, $"{s.TypeName} × {s.Count}");
            if (reasons.Count == 0)
            {
                return head;
            }

            var shown = reasons.Take(3).Select(g => string.Create(CultureInfo.InvariantCulture, $"{g.Key} (×{g.Count()})"));
            var more = reasons.Count > 3 ? string.Create(CultureInfo.InvariantCulture, $"; +{reasons.Count - 3} drugih razloga") : string.Empty;
            return head + " [" + string.Join("; ", shown) + more + "]";
        });
        return "NIJE prikazano (nepodrzani entiteti): " + string.Join(", ", parts);
    }

    private static string BuildWarnings(CadDocument document, CadSceneResult built)
    {
        var lines = new List<string>();
        var unitsNotice = BuildUnitsNotice(document);
        if (unitsNotice.Length > 0)
        {
            lines.Add(unitsNotice);
        }

        lines.AddRange(document.Warnings);
        lines.AddRange(CadAttributeLossText.Describe(document));
        if (built.SkippedDegenerate > 0)
        {
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"Preskoceno degeneriranih entiteta: {built.SkippedDegenerate}."));
        }

        if (built.EllipsesOverCap > 0)
        {
            lines.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"Elipsa prikazana s ogranicenim brojem segmenata (tolerancija nije postignuta): {built.EllipsesOverCap}."));
        }

        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>
    /// Mjerna traka u jedinicama crteža (E1a): mm i dokument bez podatka o jedinicama ostaju kao prije (oznake mm/m); cm, m, in, ft i
    /// „jed." nose vlastitu oznaku, nikad „mm". Kamera CAD-a radi izravno u jedinicama crteža.
    /// </summary>
    private void UpdateHudScale()
    {
        var units = _document?.SourceUnits;
        (HudScale, HudScaleBarPixels) = units is { } u && u != CadDrawingUnits.Millimeters
            ? ScaleBar.Compute(Viewport.Camera.Scale, CadDrawingUnitsInfo.Label(u))
            : ScaleBar.Compute(Viewport.Camera.Scale);
    }

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        Raise(name);
        return true;
    }

    private void Raise(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
