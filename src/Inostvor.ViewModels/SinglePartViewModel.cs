using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Inostvor.Sdk.Post;

namespace Inostvor.ViewModels;

/// <summary>
/// ADR-032: TANKI orkestrator Single Part toka (Pozicija → auto-prijedlog profila → Primijeni → Kreiraj
/// putanju → Ready for G-code → Export). NE sadrži novu domensku logiku — samo poziva postojeće servise:
/// <see cref="TechnologyProfileLookup"/>, <see cref="TechnologyApplication"/>, <see cref="IPartProcessor"/>,
/// <see cref="SinglePartLayoutFactory"/>, <see cref="ISheetProgramComposer"/>, <see cref="ReadyForGCodeEvaluator"/>,
/// <see cref="IPartFingerprintService"/> (svježina) i postprocesor. Rotacija/lim su LAYOUT (ne geometrija):
/// rotacija prlja putanju (placement invariant), sama dimenzija lima ne.
/// </summary>
public sealed partial class SinglePartViewModel : ObservableObject
{
    private readonly IReadOnlyList<ProjectDxfSource> _dxfSources;
    private readonly IPartProcessor _processor;
    private readonly IPartFingerprintService _fingerprints;
    private readonly ISheetProgramComposer _composer;
    private readonly Func<IReadOnlyList<TechnologyEntry>> _profiles;
    private readonly IPostProcessorCatalog _postCatalog;
    private readonly IFileSaveService _fileSave;
    private readonly string _jobName;
    private readonly double _marginMm;
    private readonly Func<PausePolicy> _pausePolicy;
    // ADR-032: primjena tehnologije mora persistirati na STVARNI Part (kroz Job), inače Save čita Part bez tehnologije.
    private readonly Action<TechnologyEntry>? _persistApply;

    // ADR-035 6b-2 — Layer 2: VM NE posjeduje cache. Traži valjan entry (restore) i predaje novi (emit) sessionu.
    private readonly Func<Guid, string, PartToolpathEntry?>? _findValidToolpath;
    private readonly Action<PartToolpathEntry>? _storeToolpath;

    private Part _part;
    private PartResult? _result;
    private NestingLayout? _layout;
    private SheetProgram? _sheetProgram;
    private SheetStock? _sheet;
    private TechnologyEntry? _suggested;

    // Svježina (G5): otisak dijela + rotacija u trenutku zadnjeg „Kreiraj putanju".
    private string _freshPartFingerprint = "";
    private double _freshRotation;
    private bool _toolpathCreated;

    public SinglePartViewModel(
        Part part,
        IReadOnlyList<ProjectDxfSource> dxfSources,
        IPartProcessor processor,
        IPartFingerprintService fingerprints,
        ISheetProgramComposer composer,
        Func<IReadOnlyList<TechnologyEntry>> profiles,
        IPostProcessorCatalog postCatalog,
        IFileSaveService fileSave,
        string jobName,
        double marginMm = 10.0,
        Func<PausePolicy>? pausePolicy = null,
        Action<TechnologyEntry>? persistApply = null,
        Func<Guid, string, PartToolpathEntry?>? findValidToolpath = null,
        Action<PartToolpathEntry>? storeToolpath = null)
    {
        ArgumentNullException.ThrowIfNull(part);
        ArgumentNullException.ThrowIfNull(dxfSources);
        ArgumentNullException.ThrowIfNull(processor);
        ArgumentNullException.ThrowIfNull(fingerprints);
        ArgumentNullException.ThrowIfNull(composer);
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(postCatalog);
        ArgumentNullException.ThrowIfNull(fileSave);
        ArgumentNullException.ThrowIfNull(jobName);

        _part = part;
        _dxfSources = dxfSources;
        _processor = processor;
        _fingerprints = fingerprints;
        _composer = composer;
        _profiles = profiles;
        _postCatalog = postCatalog;
        _fileSave = fileSave;
        _jobName = jobName;
        _marginMm = marginMm;
        _pausePolicy = pausePolicy ?? (() => PausePolicy.Disabled);
        _persistApply = persistApply;
        _findValidToolpath = findValidToolpath;
        _storeToolpath = storeToolpath;

        Refresh();
    }

    // ADR-033 korak 5: stroj ISKLJUČIVO iz Parta (nikad Document.Machine). Single Part i Properties dijele isti izvor.
    private Guid MachineId => _part.Machine?.Id ?? Guid.Empty;

    // ---- Bindable state ----

    public string PartName => _part.Name;

    [ObservableProperty] private bool _geometryOk;
    [ObservableProperty] private string _material = "";
    [ObservableProperty] private double _thicknessMm;
    public string MachineName => _part.Machine?.Name ?? "—";

    [ObservableProperty] private bool _hasSuggestion;
    [ObservableProperty] private string _suggestedProfileName = "";
    [ObservableProperty] private string _suggestedProfileSummary = "";
    [ObservableProperty] private ProfileStatus _suggestedProfileStatus;
    [ObservableProperty] private string _suggestedProfileMeta = ""; // status + verzija (recept iz biblioteke)

    [ObservableProperty] private bool _hasTechnology;
    [ObservableProperty] private string _appliedTechnologyName = "—";
    [ObservableProperty] private string _appliedTechnologySummary = "—"; // snapshot na dijelu: naziv + verzija (proveniencija)

    // „Promijeni profil": SVI kandidati za ovu klasifikaciju (biblioteka), sortirani kao lookup. Bez
    // auto-promjene — operater svjesno odabere drugi (ChosenProfile) pa se primijeni (downstream dirty).
    [ObservableProperty] private IReadOnlyList<TechnologyEntry> _availableProfiles = [];
    [ObservableProperty] private TechnologyEntry? _chosenProfile;

    /// <summary>Nema još primijenjene tehnologije — za „Primijeni profil" gumb (bez inverznog konvertera).</summary>
    public bool NoTechnology => !HasTechnology;

    partial void OnHasTechnologyChanged(bool value) => OnPropertyChanged(nameof(NoTechnology));

    partial void OnChosenProfileChanged(TechnologyEntry? value)
    {
        // Svjesna zamjena: primijeni ODABRANI profil (osim ako je to već primijenjeni — bez suvišnog dirty-a).
        if (value is not null && value.Id != _part.TechnologyId)
        {
            ApplyEntry(value);
        }
    }

    [ObservableProperty] private double _rotationDegrees;
    [ObservableProperty] private string _layoutSummary = "";

    [ObservableProperty] private bool _hasToolpath;

    // ADR-035 2·C-3: read-only prezentacijski pristup za Single Part canvas (SinglePartHost).
    // Host SAMO prezentira ovo — ne reimplementira layout/toolpath/rotaciju.
    /// <summary>Nesting layout (jedan lim + placement dijela) ili <c>null</c> ako još nije spreman.</summary>
    public NestingLayout? Layout => _layout;

    /// <summary>Konture dijela na ISHODIŠTU (host ih placementom smješta na lim). Prazno ako nema rezultata.</summary>
    public IReadOnlyList<Contour> PartContours => _result?.Contours ?? [];

    /// <summary>
    /// PLACED toolpath (koordinate lima) za prikaz, ili <c>null</c> ako dio NEMA putanju (host ne izmišlja).
    /// Prvo Single Part vlastiti <c>_sheetProgram</c> (kreiran/restauriran); ako njega nema, a dio već ima
    /// (base) putanju iz Joba (<c>_result.HasToolpath</c>), komponira se placed toolpath iz POSTOJEĆEG
    /// <c>_result</c> (cache-hit Process + jeftin placement) — samo za prikaz, bez novog CAM izračuna.
    /// </summary>
    public ToolpathProgram? PlacedToolpath
    {
        get
        {
            if (_sheetProgram is { Operations.Count: > 0 })
            {
                return _sheetProgram.Operations[0].Toolpath;
            }

            if (_layout is not null && _result is { HasToolpath: true })
            {
                var programs = _composer.Compose(_layout, [_result]);
                return programs.Count > 0 && programs[0].Operations.Count > 0
                    ? programs[0].Operations[0].Toolpath
                    : null;
            }

            return null;
        }
    }
    [ObservableProperty] private int _pierceCount;
    [ObservableProperty] private string _estimatedTime = "";

    [ObservableProperty] private IReadOnlyList<ReadinessGate> _gates = [];
    [ObservableProperty] private bool _readyForGCode;

    [ObservableProperty] private int _autoExcludedCount;
    [ObservableProperty] private string _autoExcludedMessage = "";

    [ObservableProperty] private string _suggestedFileName = "";

    /// <summary>Odabrani stvarni lim (null = virtualni radni okvir; odluka A).</summary>
    public void SetSheet(SheetStock? sheet)
    {
        _sheet = sheet;
        RebuildLayout();
        RecomputeReadiness(); // sama dimenzija lima → samo G4 se mijenja; svježina netaknuta
    }

    // ---- Komande (tok) ----

    /// <summary>Primijeni predloženi profil → snapshot u dio. Auto-prijedlog SAM po sebi NE stvara snapshot.</summary>
    [RelayCommand(CanExecute = nameof(CanApplyProfile))]
    private void ApplyProfile()
    {
        if (_suggested is not null)
        {
            ApplyEntry(_suggested);
        }
    }

    private bool CanApplyProfile() => HasSuggestion;

    /// <summary>Primijeni KONKRETAN profil (prijedlog ili svjesno odabran „Promijeni profil"). Snapshot → putanja stale.</summary>
    private void ApplyEntry(TechnologyEntry entry)
    {
        _part = TechnologyApplication.Apply(_part, entry, DateTime.UtcNow);
        HasTechnology = true;
        AppliedTechnologyName = entry.Name;
        AppliedTechnologySummary = FormatApplied(_part.TechnologyProvenance);
        Material = _part.Material;
        ThicknessMm = _part.ThicknessMm;
        // Tehnologija se promijenila → putanja je stale dok se ne napravi (Kreiraj putanju).
        _toolpathCreated = false;
        RecomputeReadiness();
        RaiseCommandStates();

        // ADR-032: persistiraj primjenu na stvarni Part (kroz Job) da preživi Save/reload. Panel se rebuilda
        // na Reprocessed i preuzme svježe stanje; lokalni apply gore služi trenutnom prikazu do rebuilda.
        _persistApply?.Invoke(entry);
    }

    /// <summary>Kreiraj putanju: postojeći Single Part pipeline (processor → layout → compose). Osvježi report + gate-ove.</summary>
    [RelayCommand(CanExecute = nameof(CanCreateToolpath))]
    private void CreateToolpath()
    {
        _result = _processor.Process(_part, _dxfSources);
        RebuildLayout();

        if (_result.HasToolpath && _layout is not null)
        {
            var programs = _composer.Compose(_layout, [_result]);
            _sheetProgram = programs.Count > 0 ? programs[0] : null;
        }
        else
        {
            _sheetProgram = null;
        }

        _freshPartFingerprint = _fingerprints.Compute(_part, _dxfSources).Value;
        _freshRotation = RotationDegrees;
        _toolpathCreated = true;

        HasToolpath = _result.HasToolpath;
        PierceCount = _sheetProgram?.Statistics.PierceCount ?? 0;
        EstimatedTime = _sheetProgram is not null ? FormatSeconds(_sheetProgram.Statistics.TotalTimeSeconds) : "";

        RecomputeReadiness();
        RaiseCommandStates();

        // ADR-035 6b-2: predaj Layer-2 entry sessionu (VM ne posjeduje cache) da Ready/putanja prežive Save/Load.
        EmitToolpathEntry();
    }

    private bool CanCreateToolpath() => HasTechnology;

    /// <summary>
    /// ADR-035 6b-2 — Layer-2 ključ valjanosti Single Part izlaza: <see cref="SinglePartFingerprint.ToolpathValidity"/>
    /// (SheetProgram otisak iz aktualnog placementa + Material + PipelineVersion). <c>null</c> ako layout nije spreman.
    /// Machine NAMJERNO nije u ključu (ADR-034).
    /// </summary>
    private string CurrentToolpathFingerprint()
    {
        // ADR-035 6b-2: za Single Part je jedina stvarna placement-odluka ROTACIJA. Pozicija je IZVEDENA iz
        // geometrije (bounds + margina) — već pokrivena ppf-om i može varirati float-om pri re-importu složene
        // geometrije. Zato kanonski placement (Position 0,0): fingerprint ovisi o rotaciji, ne o izvedenoj poziciji.
        var placement = new Placement
        {
            PartId = _part.Id,
            SheetId = Guid.Empty,
            Position = new Point2(0, 0),
            RotationDegrees = RotationDegrees,
            Mirror = MirrorMode.None,
        };
        var partToolpathFp = _fingerprints.Compute(_part, _dxfSources).Value;
        var sheetFp = SinglePartFingerprint.SheetProgram(partToolpathFp, placement);
        return SinglePartFingerprint.ToolpathValidity(sheetFp, _part.Material, CacheKey.PipelineVersion);
    }

    private void EmitToolpathEntry()
    {
        if (_storeToolpath is null || _sheetProgram is null || _sheetProgram.Operations.Count == 0)
        {
            return;
        }

        var fp = CurrentToolpathFingerprint();
        if (fp is null)
        {
            return;
        }

        // Sprema ToolpathProgram + SheetStatistics (serijalizabilno; ADR-035 6a odluka), NE cijeli SheetProgram.
        _storeToolpath(new PartToolpathEntry(_part.Id, fp, _sheetProgram.Operations[0].Toolpath, _sheetProgram.Statistics));
    }

    /// <summary>
    /// ADR-035 6b-2 — obnovi Single Part proizvodno stanje iz Layer-2 cachea (Ready bez ponovnog klika).
    /// Layer 1 je već dao <see cref="_result"/> JEFTINO (cache-hit), pa je recompose jeftin i NE zove skupi
    /// generator ponovno. Bez valjanog entryja → ostaje „Potrebno ponovno izračunati".
    /// </summary>
    private void TryRestoreToolpath()
    {
        if (_toolpathCreated || _findValidToolpath is null || _layout is null
            || _result is null || !_result.HasToolpath)
        {
            return;
        }

        var fp = CurrentToolpathFingerprint();
        if (fp is null || _findValidToolpath(_part.Id, fp) is null)
        {
            return;
        }

        var programs = _composer.Compose(_layout, [_result]);
        _sheetProgram = programs.Count > 0 ? programs[0] : null;
        if (_sheetProgram is null)
        {
            return;
        }

        _freshPartFingerprint = _fingerprints.Compute(_part, _dxfSources).Value;
        _freshRotation = RotationDegrees;
        _toolpathCreated = true;
        HasToolpath = true;
        PierceCount = _sheetProgram.Statistics.PierceCount;
        EstimatedTime = FormatSeconds(_sheetProgram.Statistics.TotalTimeSeconds);
    }

    [RelayCommand]
    private void RotateLeft() => Rotate(-90);

    [RelayCommand]
    private void RotateRight() => Rotate(90);

    private void Rotate(double delta)
    {
        RotationDegrees = ((RotationDegrees + delta) % 360 + 360) % 360;
        RebuildLayout();
        // Placement invariant: rotacija prlja putanju → svježina pada, Ready pada dok se ne napravi ponovno.
        RecomputeReadiness();
        RaiseCommandStates();
    }

    /// <summary>Export G-koda — moguć ISKLJUČIVO iz stanja ReadyForGCode. Auto-naziv; naziv ne mijenja dirty.</summary>
    [RelayCommand(CanExecute = nameof(ReadyForGCode))]
    private async Task ExportAsync()
    {
        if (!ReadyForGCode || _sheetProgram is null || _part.Machine is null)
        {
            return;
        }

        var plugin = _postCatalog.Find(_part.Machine.PostProcessorId);
        if (plugin is null)
        {
            return;
        }

        var post = plugin.Create(plugin.DefaultDialect, _part.Machine);

        // ADR-027 pauza (M0) kroz POSTOJEĆI postprocesorski put — bez ručnog dodavanja teksta u G-kod.
        // Single Part je 1/1/1: jedina operacija = finalni postavljeni toolpath. Kad je pauza uključena,
        // emitiramo ga kroz Generate(ToolpathProgram, PausePolicy) (koji jedini podržava M0); inače
        // ostaje uniformni SheetProgram put (identičan dosadašnjem izlazu).
        var pause = _pausePolicy();
        var result = pause.Enabled && _sheetProgram.Operations.Count == 1
            ? post.Generate(_sheetProgram.Operations[0].Toolpath, pause)
            : post.Generate(_sheetProgram);
        await _fileSave.SaveTextAsync(SuggestedFileName, result.FileExtension, result.GCode).ConfigureAwait(true);
    }

    // ---- Orkestracija ----

    private void Refresh()
    {
        _result = _processor.Process(_part, _dxfSources); // bez tehnologije = geometrija/validacija (ADR-016)
        Material = _part.Material;
        ThicknessMm = _part.ThicknessMm;
        HasTechnology = _part.Technology is not null;
        AppliedTechnologyName = _part.TechnologyProvenance?.ProfileNameAtApply ?? "—";
        AppliedTechnologySummary = FormatApplied(_part.TechnologyProvenance);
        GeometryOk = !HasBlockingErrors(_result, _part);

        UpdateSuggestion();
        RebuildLayout();
        TryRestoreToolpath(); // ADR-035 6b-2: prije readiness — obnovi Ready iz Layer-2 cachea ako je valjan
        RecomputeReadiness();
        RaiseCommandStates();
    }

    private void UpdateSuggestion()
    {
        var candidates = TechnologyProfileLookup.Find(_profiles(), _part.Material, _part.ThicknessMm); // ADR-034: bez stroja
        AvailableProfiles = candidates; // svi kandidati za „Promijeni profil" (bez auto-promjene)
        _suggested = candidates.Count > 0 ? candidates[0] : null;
        HasSuggestion = _suggested is not null;
        if (_suggested is not null)
        {
            SuggestedProfileName = _suggested.Name;
            SuggestedProfileStatus = _suggested.Status;
            SuggestedProfileMeta = string.Create(CultureInfo.InvariantCulture, $"{_suggested.Status} · v{_suggested.Version}");
            var s = _suggested.Settings;
            SuggestedProfileSummary = string.Create(CultureInfo.InvariantCulture,
                $"{s.FeedRate:0} mm/min · kerf {s.KerfWidth:0.00} · pierce {s.PierceTime:0.00} s");
        }
        else
        {
            SuggestedProfileName = "";
            SuggestedProfileSummary = "";
            SuggestedProfileMeta = "";
        }
    }

    private void RebuildLayout()
    {
        var bounds = ContourBounds(_result);
        _layout = SinglePartLayoutFactory.Create(_part.Id, bounds, RotationDegrees, _marginMm, _sheet);
        var sheet = _layout.Sheets[0];
        LayoutSummary = _sheet is null
            ? string.Create(CultureInfo.InvariantCulture, $"Virtualni radni okvir {sheet.Width:0.#} × {sheet.Height:0.#} mm")
            : string.Create(CultureInfo.InvariantCulture, $"Lim {sheet.Width:0.#} × {sheet.Height:0.#} mm");
    }

    private void RecomputeReadiness()
    {
        var fits = _layout is not null && SinglePartLayoutFactory.FitsOnSheet(_layout);
        var fresh = _toolpathCreated
            && _freshPartFingerprint == _fingerprints.Compute(_part, _dxfSources).Value
            && _freshRotation == RotationDegrees;
        var hasCut = _toolpathCreated && (_result?.HasToolpath ?? false);

        AutoExcludedCount = CountAutoExcluded(_result);

        var readiness = ReadyForGCodeEvaluator.Evaluate(new SinglePartReadinessInput
        {
            Validation = _result?.Validation ?? new Core.Model.Validation.ValidationReport([]),
            ExcludedContourIds = _part.ExcludedContourIds.Select(c => c.Value).ToList(),
            HasTechnology = _part.Technology is not null,
            TechnologyCompatible = TechnologyCompatibility.IsCompatible(_part), // ADR-033: klasifikacija promijenjena → G2 pada
            Material = _part.Material,
            ThicknessMm = _part.ThicknessMm,
            MachineId = MachineId,
            FitsOnSheet = fits,
            IsFresh = fresh,
            HasToolpath = hasCut,
            AutoExcludedCount = AutoExcludedCount,
        });

        Gates = readiness.Gates;
        ReadyForGCode = readiness.ReadyForGCode;
        AutoExcludedMessage = AutoExcludedCount > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{AutoExcludedCount} kontura auto-izostavljeno (samopresjek)")
            : "";
        SuggestedFileName = GCodeNaming.Suggest(_jobName, _part.Name, AppliedTechnologyName, DateTime.UtcNow);
    }

    private void RaiseCommandStates()
    {
        ApplyProfileCommand.NotifyCanExecuteChanged();
        CreateToolpathCommand.NotifyCanExecuteChanged();
        ExportCommand.NotifyCanExecuteChanged();
    }

    partial void OnReadyForGCodeChanged(bool value) => ExportCommand.NotifyCanExecuteChanged();

    // ---- Pomoćno (čita postojeće modele; bez nove domenske logike) ----

    private static bool HasBlockingErrors(PartResult result, Part part)
    {
        var excluded = part.ExcludedContourIds.Select(c => c.Value).ToHashSet();
        foreach (var issue in result.Validation.Issues)
        {
            if (issue.Severity == Core.Model.Validation.ValidationSeverity.Error
                && !(issue.ContourId >= 0 && excluded.Contains(issue.ContourId)))
            {
                return true;
            }
        }

        return false;
    }

    private static int CountAutoExcluded(PartResult? result)
    {
        if (result is null)
        {
            return 0;
        }

        var n = 0;
        foreach (var finding in result.Review)
        {
            if (string.Equals(finding.Code, "CONTOUR_SKIPPED_ERROR", StringComparison.Ordinal))
            {
                n++;
            }
        }

        return n;
    }

    private static Aabb ContourBounds(PartResult? result)
    {
        if (result is null || result.Contours.Count == 0)
        {
            return new Aabb(0, 0, 0, 0);
        }

        var bounds = result.Contours[0].Bounds;
        for (var i = 1; i < result.Contours.Count; i++)
        {
            bounds = bounds.Union(result.Contours[i].Bounds);
        }

        return bounds;
    }

    private static string FormatApplied(TechnologyProvenance? provenance)
        => provenance is null
            ? "—"
            : string.Create(CultureInfo.InvariantCulture, $"{provenance.ProfileNameAtApply} · v{provenance.ProfileVersion}");

    private static string FormatSeconds(double seconds)
    {
        var total = (int)Math.Round(seconds);
        return string.Create(CultureInfo.InvariantCulture, $"{total / 60}:{total % 60:00}");
    }
}
