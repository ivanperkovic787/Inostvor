using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Review;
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
    private readonly Func<PausePolicy> _pausePolicy;
    // ADR-032: primjena tehnologije mora persistirati na STVARNI Part (kroz Job), inače Save čita Part bez tehnologije.
    private readonly Action<TechnologyEntry>? _persistApply;

    // ADR-016: uklanjanje tehnologije (sirova geometrija, bez putanje) — simetrično _persistApply-u, kroz Job → reobrada.
    private readonly Action? _persistRemove;

    // ADR-035 6b-2 — Layer 2: VM NE posjeduje cache. Traži valjan entry (restore) i predaje novi (emit) sessionu.
    private readonly Func<Guid, string, PartToolpathEntry?>? _findValidToolpath;
    private readonly Action<PartToolpathEntry>? _storeToolpath;

    // ADR-035 (P2): zapiši orijentaciju pripreme u živi Part BEZ reobrade (lagana persistencija; Save je pokupi).
    private readonly Action<double>? _persistRotation;

    // ADR-035 (2·C-3b1d): zapiši NUL-TOČKU (OriginOffset) u živi Part → REOBRADA (mijenja geometriju).
    private readonly Action<Point2>? _persistOrigin;

    // Nalaz 7.5: zapiši POTVRDU odstupanja u živi Part kroz Job, da preživi Save/Load. Potvrda NE mijenja
    // CAM-ulaz (nije u otisku), pa ne smije okinuti reobradu — samo se zabilježi i osvježi spremnost.
    // `null` kao vrijednost znači PONIŠTI potvrdu — isti kanal, bez drugog callbacka. Polje na Partu je ionako
    // nullable, pa je to prirodna semantika i nema dva mjesta koja pišu isto svojstvo.
    private readonly Action<string?>? _persistAcknowledgement;

    // Nalaz 6.1: KLASIFIKACIJA (materijal/debljina) iz Single Parta. Oba callbacka završavaju na postojećim
    // setterima PartItemViewModela, pa ovdje NEMA vlastite logike: NaN-zaštita (3.1), odbacivanje praznog
    // materijala, „ista vrijednost = bez izmjene", Edit() → Reprocess() → otisak → kompatibilnost → dirty →
    // Undo snapshot ostaju na jednom mjestu.
    private readonly Action<string>? _persistMaterial;
    private readonly Action<double>? _persistThickness;

    // Nalaz 6.1: popis materijala dolazi iz PartItemViewModela (biblioteka tehnologija je jedini izvor).
    // NEMA drugog izračuna — inače bi se dva popisa mogla razići („jedan pojam — jedno svojstvo").
    private readonly Func<IReadOnlyList<string>>? _materials;

    // Nalaz 10.6: pregled G-koda u vanjskom editoru + odvod za postprocesorska upozorenja, koja su se
    // dosad u Single Partu TIHO gubila (Job ih je logirao). VM ne poznaje logger — tvornica ga spaja.
    private readonly IGCodeViewer? _gcodeViewer;
    private readonly Action<string>? _logWarning;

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
        Action<PartToolpathEntry>? storeToolpath = null,
        Action<double>? persistRotation = null,
        Action<Point2>? persistOrigin = null,
        Action? persistRemove = null,
        Action<string?>? persistAcknowledgement = null,
        Action<string>? persistMaterial = null,
        Action<double>? persistThickness = null,
        Func<IReadOnlyList<string>>? materials = null,
        IGCodeViewer? gcodeViewer = null,
        Action<string>? logWarning = null)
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
        _persistRotation = persistRotation;
        _persistOrigin = persistOrigin;
        _persistRemove = persistRemove;
        _persistAcknowledgement = persistAcknowledgement;
        _persistMaterial = persistMaterial;
        _persistThickness = persistThickness;
        _materials = materials;
        _gcodeViewer = gcodeViewer;
        _logWarning = logWarning;

        Refresh();
    }

    // ADR-033 korak 5: stroj ISKLJUČIVO iz Parta (nikad Document.Machine). Single Part i Properties dijele isti izvor.
    private Guid MachineId => _part.Machine?.Id ?? Guid.Empty;

    // ---- Bindable state ----

    public string PartName => _part.Name;

    /// <summary>Id pozicije (host po njemu razlikuje „ista pozicija, nova obrada" od „druga pozicija").</summary>
    public Guid PartId => _part.Id;

    /// <summary>Konture izostavljene iz reza (ADR-024) — prikaz ih crta iscrtkano, a rupu ispunjava metalom.</summary>
    public IReadOnlyList<int> ExcludedContourIds => [.. _part.ExcludedContourIds.Select(c => c.Value)];

    /// <summary>Konture s namjenom „Zadrži lim" — prikaz ih ne ispunjava kao komad (samo prikaz).</summary>
    public IReadOnlyList<int> KeepSheetContourIds => [.. _part.KeepSheetContourIds.Select(c => c.Value)];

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

    /// <summary>
    /// ADR-045 A-8.3.6f: snimka tehnologije na dijelu razlikuje se od profila u biblioteci (npr. netko je
    /// promijenio Path Rules i primijenio ih na tehnologiju NAKON što je ta tehnologija dodijeljena dijelu).
    /// Ovdje je to ozbiljnije nego u Job panelu: Single Part je mod u kojem se izvozi G-kod, pa bi se bez
    /// upozorenja program generirao iz ZASTARJELOG snimka. Detekcija je Core (<c>TechnologyApplication.IsStale</c>);
    /// materijalizira se u <see cref="Refresh"/> jer ovaj VM drži postavljena, a ne izvedena svojstva.
    /// </summary>
    [ObservableProperty] private bool _isTechnologyStale;

    /// <summary>Nema još primijenjene tehnologije — za „Primijeni profil" gumb (bez inverznog konvertera).</summary>
    public bool NoTechnology => !HasTechnology;

    partial void OnHasTechnologyChanged(bool value) => OnPropertyChanged(nameof(NoTechnology));

    /// <summary>
    /// Nalaz 7.2: zašto je „Primijeni profil" zasivljen (prazno = nije zasivljen). Isti obrazac koji je već
    /// dokazan kod „Spremi" u biblioteci tehnologija (nalaz 3.1): zasivljen gumb BEZ objašnjenja je samo drugi
    /// način da korisnik ne zna što se dogodilo. Bez ovoga se u Single Partu upada u stanje bez izlaza.
    /// </summary>
    public string ApplyProfileBlockedReason
    {
        get
        {
            if (HasSuggestion)
            {
                return string.Empty;
            }

            var material = string.IsNullOrWhiteSpace(_part.Material) ? "(bez materijala)" : _part.Material;
            return string.Create(CultureInfo.InvariantCulture,
                $"Nema tehnologije za {material} · {_part.ThicknessMm:0.#} mm — dodaj je u Biblioteci tehnologija.");
        }
    }

    partial void OnHasSuggestionChanged(bool value) => OnPropertyChanged(nameof(ApplyProfileBlockedReason));

    /// <summary>
    /// Aktualni profil iz biblioteke po Id-u dijela. NAMJERNO ne koristi <see cref="AvailableProfiles"/> — ono je
    /// filtrirano po materijalu/debljini, a dio može nositi profil koji više ne odgovara klasifikaciji (ista
    /// zamka koju smo već riješili u <see cref="PartItemViewModel"/>).
    /// </summary>
    private TechnologyEntry? CurrentProfile()
        => _part.TechnologyId == Guid.Empty
            ? null
            : _profiles().FirstOrDefault(t => t.Id == _part.TechnologyId);

    /// <summary>
    /// Ponovno primijeni AKTUALNI profil iz biblioteke (osvježi snimku). Nužno jer ponovni odabir ISTE
    /// tehnologije u biraču ne radi ništa — <c>OnChosenProfileChanged</c> gejta na promjenu Id-a.
    /// </summary>
    [RelayCommand]
    private void ReapplyTechnology()
    {
        if (CurrentProfile() is { } profile)
        {
            ApplyEntry(profile);
        }
    }

    partial void OnChosenProfileChanged(TechnologyEntry? value)
    {
        // Svjesna zamjena: primijeni ODABRANI profil (osim ako je to već primijenjeni — bez suvišnog dirty-a).
        if (value is not null && value.Id != _part.TechnologyId)
        {
            ApplyEntry(value);
        }
    }

    [ObservableProperty] private double _rotationDegrees;
    [ObservableProperty] private string _rotationText = "0"; // ULAZ za apsolutni kut (proizvoljna vrijednost)
    [ObservableProperty] private string _layoutSummary = "";

    // ADR-035 (2·C-3b1e): margina = razmak od bounding boxa dijela do ruba (virtualnog) radnog okvira. Default 10 mm.
    // Placement-invariant (kao lim): mijenja Position/okvir, NE prlja putanju (fingerprint koristi kanonski placement).
    [ObservableProperty] private double _marginMm = 10.0;

    partial void OnMarginMmChanged(double value)
    {
        if (!double.IsFinite(value) || value < 0.0)
        {
            return; // NumberBox može dati NaN/negativno na rubu — factory baca na negativno; ignoriraj
        }

        RebuildLayout();
        RecomputeReadiness(); // samo G4/okvir; svježina netaknuta (placement invariant, kao SetSheet)
    }

    // ADR-035 (2·C-3b1d): nul-točka (ADR-021) uređiva u Single Partu. Label = trenutni OriginOffset;
    // OriginXText/YText su TEKST ULAZ za ručni pomak (prima „-5", „5.5"/„5,5", prazno=0) — parsira se u komandi.
    [ObservableProperty] private string _originLabel = "";
    [ObservableProperty] private string _originXText = "0";
    [ObservableProperty] private string _originYText = "0";

    /// <summary>Ima li dio izračunatu geometriju — uvjet za pomak nul-točke (ADR-021).</summary>
    public bool HasGeometry => _result is { Contours.Count: > 0 };

    // ---- Nalaz 7.5: potvrda odstupanja od DXF-a ----

    /// <summary>
    /// Vrijedi li potvrda za TRENUTNI CAM-ulaz. Potvrda je spremljena kao otisak
    /// (<c>Part.DeviationAcknowledgedFingerprint</c>); promijeni li se tehnologija, kerf, debljina, geometrija
    /// ili „NE REZATI" odluka, otisak se razlikuje i potvrda tiho prestaje vrijediti — bez ijedne dodatne grane.
    /// </summary>
    private bool IsDeviationAcknowledged()
        => _part.DeviationAcknowledgedFingerprint is { } acknowledged
           && string.Equals(acknowledged, _fingerprints.Compute(_part, _dxfSources).Value, StringComparison.Ordinal);

    /// <summary>
    /// Treba li ponuditi potvrdu. Autoritet je EVALUATOR, ne broj nalaza ni tekst poruke: gumb se nudi točno
    /// kad G7 padne. UI ne smije zaključivati iz nalaza jer bi tada postojala dva mjesta koja odlučuju isto.
    /// </summary>
    public bool NeedsDeviationAcknowledgement
        => Gates.Any(g => string.Equals(g.Code, "G7", StringComparison.Ordinal) && !g.Passed);

    /// <summary>Je li odstupanje potvrđeno I još uvijek relevantno (postoje nalazi) — za tekst u panelu.</summary>
    public bool HasAcknowledgedDeviation
        => _result is not null
           && FindingClassification.CountTopologyChanging(_result.Review) > 0
           && IsDeviationAcknowledged();

    /// <summary>
    /// Operater izričito prihvaća da rezultat odstupa od DXF-a. Bilježi se otisak TRENUTNOG CAM-ulaza —
    /// potvrda vrijedi za točno onaj rezultat koji je pregledao, i ni za jedan drugi.
    /// </summary>
    [RelayCommand]
    private void AcknowledgeDeviation()
    {
        var fingerprint = _fingerprints.Compute(_part, _dxfSources).Value;
        SetAcknowledgement(fingerprint);
    }

    /// <summary>
    /// Povlači potvrdu odstupanja. Bez ovoga je potvrda bila JEDNOSMJERNA: klik greškom nije se dao ispraviti,
    /// jer promjena pa vraćanje na staro vrati isti otisak i potvrda opet vrijedi.
    ///
    /// NE traži dodatnu potvrdu — poništenje vodi u SIGURNIJE stanje (G7 opet blokira izvoz), pa se ničim ne
    /// riskira. Korisnik uvijek može potvrditi ponovno.
    /// </summary>
    [RelayCommand]
    private void RevokeDeviationAcknowledgement() => SetAcknowledgement(null);

    /// <summary>
    /// Jedini put za pisanje potvrde — i postavljanje i poništavanje. Oba MORAJU proći isti readiness put, inače
    /// bi poništenje spremilo <c>null</c> a UI ostao na starom stanju.
    /// </summary>
    private void SetAcknowledgement(string? fingerprint)
    {
        _part = _part with { DeviationAcknowledgedFingerprint = fingerprint };
        _persistAcknowledgement?.Invoke(fingerprint); // kroz Job → preživi Save/Load (ADR-032 obrazac)
        RecomputeReadiness();                          // → G7 se preračuna → ReadyForGCode → izvoz
        RaiseCommandStates();
    }

    [ObservableProperty] private bool _hasToolpath;

    // ADR-035 2·C-3: read-only prezentacijski pristup za Single Part canvas (SinglePartHost).
    // Host SAMO prezentira ovo — ne reimplementira layout/toolpath/rotaciju.
    /// <summary>Nesting layout (jedan lim + placement dijela) ili <c>null</c> ako još nije spreman.</summary>
    public NestingLayout? Layout => _layout;

    /// <summary>
    /// Odabrana ZALIHA (N2c, odluka A1): jedini autoritet za dimenzije stvarnog lima. <c>null</c> = virtualni
    /// radni okvir, koji dimenzije nosi u <see cref="Layout"/>. Host mora razlikovati ta dva slučaja.
    /// </summary>
    public SheetStock? Sheet => _sheet;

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
            // Nalaz 7.1 (M1): prikaz je gejtan ZASEBNO od proizvodnog stanja. Fallback ispod komponira putanju
            // iz _result kad god dio nosi snimku tehnologije — a promjena klasifikacije snimku ne uklanja, samo
            // je čini nekompatibilnom. Bez ove brave crtali bismo rez izračunat za staru debljinu.
            if (PlacedToolpathState != PlacedToolpathState.Ready)
            {
                return null;
            }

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

    /// <summary>
    /// Nalaz 7.1 (M1): smije li se putanja prikazati i, ako ne, zašto. Kriterij je KOMPATIBILNOST + SVJEŽINA —
    /// „crta se samo putanja koja odgovara trenutnom dijelu i njegovoj trenutnoj tehnologiji".
    ///
    /// NAMJERNO ne gleda G4 („stane na lim"): takva je putanja ispravna i baš nju korisnik treba vidjeti.
    /// NAMJERNO ne dira <see cref="HasToolpath"/>: to je proizvodno stanje, ne pitanje prikaza.
    /// </summary>
    public PlacedToolpathState PlacedToolpathState
    {
        get
        {
            if (!HasTechnology)
            {
                return PlacedToolpathState.None;
            }

            // ADR-033/034: snimka je vezana uz klasifikaciju u trenutku primjene. Provjera ide PRIJE svježine —
            // ako tehnologija ne odgovara, „zastarjelo zbog rotacije" bi bio krivi (i manje koristan) razlog.
            if (!TechnologyCompatibility.IsCompatible(_part))
            {
                return PlacedToolpathState.Incompatible;
            }

            if (!_toolpathCreated)
            {
                return PlacedToolpathState.None; // u ovom kontekstu još nije izračunata (ni obnovljena iz cachea)
            }

            return IsToolpathFresh() ? PlacedToolpathState.Ready : PlacedToolpathState.Stale;
        }
    }

    /// <summary>Jedini dom teksta o stanju putanje (HUD na canvasu ga samo prikazuje).</summary>
    public string ToolpathStatusText => PlacedToolpathState switch
    {
        PlacedToolpathState.Ready => "Putanja spremna",
        PlacedToolpathState.Incompatible => "Putanja zastarjela — tehnologija ne odgovara klasifikaciji",
        PlacedToolpathState.Stale => "Putanja zastarjela — dio je promijenjen nakon izračuna",
        _ => "Nema putanje",
    };

    /// <summary>
    /// Svježina (G5): otisak dijela + rotacija moraju odgovarati stanju u trenutku zadnjeg izračuna.
    /// JEDNA definicija za readiness (G5) i za prikaz (M1) — da se ta dva nikad ne raziđu.
    /// </summary>
    private bool IsToolpathFresh()
        => _toolpathCreated
           && _freshPartFingerprint == _fingerprints.Compute(_part, _dxfSources).Value
           && _freshRotation == RotationDegrees;
    [ObservableProperty] private int _pierceCount;
    [ObservableProperty] private string _cutLengthLabel = "";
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

    /// <summary>
    /// ADR-016: UKLONI tehnologiju → sirova geometrija BEZ putanje (kao „Ukloni tehnologiju" u Properties).
    /// Persistira kroz Job (reobrada → panel rebuild); lokalno stanje se odmah osvježi do rebuilda.
    /// </summary>
    [RelayCommand]
    private void RemoveTechnology()
    {
        if (!HasTechnology)
        {
            return;
        }

        _part = _part with { TechnologyId = Guid.Empty, Technology = null, TechnologyProvenance = null };
        HasTechnology = false;
        AppliedTechnologyName = "—";
        AppliedTechnologySummary = "—";
        _toolpathCreated = false; // putanja više ne vrijedi
        RecomputeReadiness();
        RaiseCommandStates();

        _persistRemove?.Invoke();
    }

    /// <summary>Primijeni KONKRETAN profil (prijedlog ili svjesno odabran „Promijeni profil"). Snapshot → putanja stale.</summary>
    private void ApplyEntry(TechnologyEntry entry)
    {
        _part = TechnologyApplication.Apply(_part, entry, DateTime.UtcNow);
        HasTechnology = true;
        AppliedTechnologyName = entry.Name;
        AppliedTechnologySummary = FormatApplied(_part.TechnologyProvenance);
        RefreshTechnologyStale(); // snimka je upravo osvježena → upozorenje mora nestati odmah, bez rebuilda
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
        CutLengthLabel = _sheetProgram is not null ? FormattableString.Invariant($"{_sheetProgram.Statistics.CutLength:0.#} mm") : "";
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
    /// ADR-035 6b-2 + nalaz 7.1 (C1) — obnovi Single Part proizvodno stanje BEZ ponovnog klika.
    ///
    /// Dva ulaza, oba jeftina (Layer 1 je <see cref="_result"/> već dao kao cache-hit, a <c>Compose</c> je
    /// čista placement transformacija — CAM se NE pokreće ponovno):
    ///
    /// 1. <b>Layer-2 cache</b> (ADR-035 6b-2): korisnik je putanju eksplicitno napravio i ona je spremljena;
    ///    obnavlja se preko otiska valjanosti, pa preživi Save/Load.
    /// 2. <b>Preuzimanje iz aktualnog rezultata</b> (C1): Job i Single Part dijele ISTI <c>PartResult</c>. Ako
    ///    on nosi kompatibilnu putanju za ovaj dio, nema smisla da Single Part tvrdi da putanje nema samo zato
    ///    što njegova lokalna zastavica nije postavljena — „Kreiraj putanju" bi u tom stanju izveo doslovno isti
    ///    <c>Compose</c> i ne bi proizveo nijednu novu informaciju.
    ///
    /// Svježina se ovdje ne PROVJERAVA nego OSTVARUJE: komponira se iz trenutnog <c>_result</c> i trenutne
    /// rotacije, pa je žig svježine istinit po konstrukciji.
    ///
    /// Preuzimanje je stanje u MEMORIJI — <c>EmitToolpathEntry</c> se NE zove. Layer-2 cache je artefakt koji
    /// korisnik svjesno stvara; punjenje pri samom ulasku u Single Part označilo bi projekt promijenjenim bez
    /// ijedne korisničke izmjene.
    /// </summary>
    private void TryRestoreToolpath()
    {
        if (_toolpathCreated || _layout is null || _result is null || !_result.HasToolpath)
        {
            return;
        }

        // C1, uvjet 1: rezultat mora pripadati OVOM dijelu (bez toga bismo plasirali tuđu geometriju).
        // C1, uvjeti 2+3: tehnologija postoji I odgovara trenutnoj klasifikaciji (ADR-033/034) — isti kriterij
        // koji gejta prikaz (M1), pa se prikaz i proizvodno stanje ne mogu razići.
        var adoptable = _result.PartId == _part.Id
                        && _part.Technology is not null
                        && TechnologyCompatibility.IsCompatible(_part);

        if (!adoptable && !HasValidCachedToolpath())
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
        CutLengthLabel = FormattableString.Invariant($"{_sheetProgram.Statistics.CutLength:0.#} mm");
        EstimatedTime = FormatSeconds(_sheetProgram.Statistics.TotalTimeSeconds);
    }

    /// <summary>Ima li sesija Layer-2 zapis koji odgovara trenutnom otisku valjanosti (ADR-035 6b-2).</summary>
    private bool HasValidCachedToolpath()
    {
        if (_findValidToolpath is null)
        {
            return false;
        }

        var fp = CurrentToolpathFingerprint();
        return fp is not null && _findValidToolpath(_part.Id, fp) is not null;
    }

    // Strelice: ↶ = ulijevo/CCW (+90 na zaslonu, Y+ gore), ↷ = udesno/CW (−90). Predznaci moraju pratiti glif.
    [RelayCommand]
    private void RotateLeft() => Rotate(90);

    [RelayCommand]
    private void RotateRight() => Rotate(-90);

    /// <summary>Reset rotacije na 0° (kao reset nul-točke, ali za orijentaciju).</summary>
    [RelayCommand]
    private void ResetRotation() => SetRotationTo(0);

    /// <summary>Postavi APSOLUTNI kut iz teksta (proizvoljna vrijednost, ne samo ±90). Prazno/nevaljano se ignorira.</summary>
    [RelayCommand]
    private void ApplyRotationAngle()
    {
        if (TryParseCoord(RotationText, out var deg))
        {
            SetRotationTo(deg);
        }
    }

    // ---- Klasifikacija (nalaz 6.1) ----

    /// <summary>
    /// Nalaz 6.1: popis materijala iz biblioteke tehnologija, posuđen iz <c>PartItemViewModel</c>.
    /// NIJE vlastiti izračun — dva popisa bi se mogla razići.
    /// </summary>
    public IReadOnlyList<string> AvailableMaterials => _materials?.Invoke() ?? [];

    /// <summary>
    /// Nalaz 6.1: materijal se primjenjuje ODMAH (ComboBox, nema tipkanja). Setter nema domensku logiku —
    /// sve odlučuje <c>PartItemViewModel.Material</c> (odbacivanje iste vrijednosti, Edit → Reprocess).
    ///
    /// Jedini lokalni guard je UI artefakt, ne pravilo: editable ComboBox u WinUI zna pri recycleu upisati
    /// prazno. Tada se persist NE zove, ali se mora dići notifikacija da kontrola ponovno pročita stvarnu
    /// vrijednost — bez toga nema reobrade ni rebuilda, pa polje ostane vizualno prazno. Isti kvar je već
    /// nastao u Properties (vidi PartItemViewModel, A-8.3.6e-fix).
    /// </summary>
    public string SelectedMaterial
    {
        get => _part.Material;
        set
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                OnPropertyChanged(); // vrati prikaz na stvarnu vrijednost
                return;
            }

            _persistMaterial?.Invoke(value);
        }
    }

    /// <summary>
    /// Nalaz 6.1: TEKST u polju debljine — privremen dok korisnik ne potvrdi. Namjerno odvojen od
    /// <see cref="ThicknessMm"/>, koje je i dalje ISKLJUČIVO stvarna vrijednost iz <c>Part</c>.
    /// Tipkanje ne dira dokument, ne okida reobradu i ne stvara korak Undo povijesti.
    /// </summary>
    [ObservableProperty]
    private string _thicknessText = "";

    /// <summary>Zašto „Primijeni" nije ništa učinio; prazno = nema greške. Tihi no-op je klasa problema koju izbjegavamo.</summary>
    [ObservableProperty]
    private string _thicknessInputError = "";

    /// <summary>
    /// Nalaz 6.1: JEDAN potvrđeni unos = jedan <c>Edit()</c> = jedan korak povijesti. Neispravan unos ne
    /// dira dokument ni povijest, pa NaN nikad ne dođe do persistencije (nalaz 3.1).
    /// </summary>
    [RelayCommand]
    private void ApplyThickness()
    {
        ThicknessInputError = "";

        if (!TryParseCoord(ThicknessText, out var mm) || !double.IsFinite(mm))
        {
            ThicknessInputError = "Debljina — vrijednost nije upisana ili nije broj.";
            return;
        }

        if (mm <= 0.0)
        {
            ThicknessInputError = "Debljina mora biti veća od 0.";
            return;
        }

        // Ista vrijednost → PartItemViewModel je odbacuje, pa nema ni reobrade ni koraka povijesti.
        _persistThickness?.Invoke(mm);
    }

    private void Rotate(double delta) => SetRotationTo(RotationDegrees + delta);

    private void SetRotationTo(double degrees)
    {
        RotationDegrees = ((degrees % 360) + 360) % 360; // normalizacija na [0, 360)
        RotationText = RotationDegrees.ToString("0.#", CultureInfo.InvariantCulture);
        _persistRotation?.Invoke(RotationDegrees); // ADR-035 (P2): zapiši u živi Part odmah (bez reobrade), preživi Save/Load
        RebuildLayout();
        // Placement invariant: rotacija prlja putanju → svježina pada, Ready pada dok se ne napravi ponovno.
        RecomputeReadiness();
        RaiseCommandStates();
    }

    // ---- Nul-točka (ADR-021 / ADR-035 2·C-3b1d) ----
    // Origin mijenja GEOMETRIJU (fingerprint) → persist ide kroz živi Part uz REOBRADU (za razliku od rotacije).
    // Nakon reobrade panel gradi NOVI SinglePartViewModel; putanja/Ready padaju dok se ne izradi ponovno.

    /// <summary>Postavi nul-točku na jedno od 9 sidara ROTIRANOG okvira (kako se vidi na zaslonu).</summary>
    [RelayCommand(CanExecute = nameof(HasGeometry))]
    private void SetOriginAnchor(string anchor)
    {
        if (!Enum.TryParse<OriginAnchor>(anchor, out var a))
        {
            return;
        }

        // Sidra na TIJESNOM rotiranom okviru (isti koji se crta) — inače nul-točka ide na generozni kut izvan bboxa.
        var next = OriginAnchorService.FromAnchor(_part.OriginOffset, RotatedContourBounds(RotationDegrees), RotationDegrees, a);
        PersistOriginIfFinite(next);
    }

    /// <summary>Poseban slučaj: pomakni nul-točku za (X, Y) u prikazanom frameu, od trenutne nul-točke.</summary>
    [RelayCommand(CanExecute = nameof(HasGeometry))]
    private void ApplyOriginCoordinates()
    {
        // Nevaljan/parcijalan unos (npr. samo „-") → ignoriraj (nikad NaN u geometriju → nema crasha).
        if (!TryParseCoord(OriginXText, out var dx) || !TryParseCoord(OriginYText, out var dy))
        {
            return;
        }

        var next = OriginAnchorService.FromDelta(_part.OriginOffset, RotationDegrees, dx, dy);
        PersistOriginIfFinite(next);
    }

    // Prima „-5", „5.5" i „5,5" (hr zarez), prazno = 0. Odbija smeće/parcijalno.
    private static bool TryParseCoord(string? text, out double value)
    {
        value = 0.0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true; // prazno polje = 0 pomak
        }

        return double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            && double.IsFinite(value);
    }

    private void PersistOriginIfFinite(Point2 offset)
    {
        if (double.IsFinite(offset.X) && double.IsFinite(offset.Y))
        {
            _persistOrigin?.Invoke(offset);
        }
    }

    /// <summary>Reset: vrati nul-točku na IZVORNU (0,0) part-nul-točku.</summary>
    [RelayCommand]
    private void ResetOrigin()
    {
        if (_part.OriginOffset == Point2.Origin)
        {
            return;
        }

        _persistOrigin?.Invoke(Point2.Origin);
    }

    private static string FormatOrigin(Point2 origin)
        => origin == Point2.Origin
            ? "0, 0 (izvorno)"
            : FormattableString.Invariant($"{origin.X:0.#}, {origin.Y:0.#}");

    /// <summary>Export G-koda — moguć ISKLJUČIVO iz stanja ReadyForGCode. Auto-naziv; naziv ne mijenja dirty.</summary>
    [RelayCommand(CanExecute = nameof(ReadyForGCode))]
    private async Task ExportAsync()
    {
        if (!ReadyForGCode)
        {
            return;
        }

        var result = TryGenerateGCode(); // 10.6: guardovi (sheetProgram/Machine/plugin) su unutra
        if (result is null)
        {
            return;
        }

        await _fileSave.SaveTextAsync(SuggestedFileName, result.FileExtension, result.GCode).ConfigureAwait(true);
    }

    /// <summary>
    /// Nalaz 10.6 — JEDINA generacija G-koda u Single Part modu; dijele je izvoz i pregled, pa se ne mogu
    /// razići. Zadržava postojeću M0 razvilicu netaknutom.
    ///
    /// Usput ispravljena asimetrija nađena u inventaru: <c>result.Warnings</c> su se ovdje **tiho gubili**,
    /// dok ih Job uredno logira. Sada se logiraju u oba moda.
    /// </summary>
    private PostResult? TryGenerateGCode()
    {
        if (_sheetProgram is null || _part.Machine is null)
        {
            return null;
        }

        // N4: zajedničko razrješenje postprocesora iz snapshota stroja (PostProcessorResolver).
        var post = PostProcessorResolver.Resolve(_postCatalog, _part.Machine);
        if (post is null)
        {
            return null;
        }

        // ADR-027 pauza (M0) kroz POSTOJEĆI postprocesorski put — bez ručnog dodavanja teksta u G-kod.
        // Single Part je 1/1/1: jedina operacija = finalni postavljeni toolpath. Kad je pauza uključena,
        // emitiramo ga kroz Generate(ToolpathProgram, PausePolicy) (koji jedini podržava M0); inače
        // ostaje uniformni SheetProgram put (identičan dosadašnjem izlazu).
        var pause = _pausePolicy();
        var result = pause.Enabled && _sheetProgram.Operations.Count == 1
            ? post.Generate(_sheetProgram.Operations[0].Toolpath, pause)
            : post.Generate(_sheetProgram);

        foreach (var warning in result.Warnings)
        {
            _logWarning?.Invoke(warning);
        }

        return result;
    }

    /// <summary>
    /// Nalaz 10.6: pregled G-koda u vanjskom editoru. ISTI gate kao izvoz ovog moda (<c>ReadyForGCode</c>) —
    /// pregled zrcali izvoz, pa se ne može vidjeti program koji se ne smije izvesti.
    /// </summary>
    [RelayCommand(CanExecute = nameof(ReadyForGCode))]
    private async Task PreviewGCodeAsync()
    {
        if (_gcodeViewer is null || !ReadyForGCode)
        {
            return;
        }

        var result = TryGenerateGCode();
        if (result is null)
        {
            return;
        }

        await _gcodeViewer.OpenAsync(SuggestedFileName, result.FileExtension, result.GCode).ConfigureAwait(true);
    }

    // ---- Orkestracija ----

    private void Refresh()
    {
        _result = _processor.Process(_part, _dxfSources); // bez tehnologije = geometrija/validacija (ADR-016)
        RotationDegrees = _part.RotationDegrees; // ADR-035 (P2): seed orijentaciju pripreme iz Parta (prije RebuildLayout)
        RotationText = RotationDegrees.ToString("0.#", CultureInfo.InvariantCulture);
        OriginLabel = FormatOrigin(_part.OriginOffset); // ADR-035 (2·C-3b1d): trenutna nul-točka
        OnPropertyChanged(nameof(HasGeometry));
        Material = _part.Material;
        ThicknessMm = _part.ThicknessMm;

        // 6.1: tekstualni unos se seeda iz STVARNE vrijednosti na svaki Refresh. Panel se rebuilda nakon
        // uspješne primjene, pa je time i eventualna poruka o grešci prirodno prazna na novom VM-u.
        ThicknessText = _part.ThicknessMm.ToString("0.###", CultureInfo.InvariantCulture);
        OnPropertyChanged(nameof(SelectedMaterial));
        OnPropertyChanged(nameof(AvailableMaterials));

        HasTechnology = _part.Technology is not null;
        AppliedTechnologyName = _part.TechnologyProvenance?.ProfileNameAtApply ?? "—";
        AppliedTechnologySummary = FormatApplied(_part.TechnologyProvenance);
        RefreshTechnologyStale(); // A-8.3.6f: nakon svakog Refresh-a (panel ga radi na Reprocessed/selekciju)
        GeometryOk = !HasBlockingErrors(_result, _part);

        UpdateSuggestion();
        RebuildLayout();
        TryRestoreToolpath(); // ADR-035 6b-2: prije readiness — obnovi Ready iz Layer-2 cachea ako je valjan
        RecomputeReadiness();
        RaiseCommandStates();
    }

    /// <summary>
    /// Preračunaj zastarjelost snimke. Jedini autoritet je Core; VM ne duplicira usporedbu.
    /// Zove se iznutra (Refresh/ApplyEntry) i izvana iz panela kad se promijeni biblioteka tehnologija —
    /// namjerno UMJESTO punog rebuilda, koji bi srušio efemerno stanje „putanja napravljena".
    /// </summary>
    internal void RefreshTechnologyStale()
        => IsTechnologyStale = CurrentProfile() is { } profile && TechnologyApplication.IsStale(_part, profile);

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
        // TIJESNI AABB rotirane geometrije (ne AABB-rotiranog-AABB-a): ispravan okvir za bilo koji kut (2·C-3b1e).
        var rotatedBounds = RotatedContourBounds(RotationDegrees);
        _layout = SinglePartLayoutFactory.Create(_part.Id, rotatedBounds, RotationDegrees, MarginMm, _sheet);
        // N2c, odluka A1: dva razdvojena slučaja. STVARNI LIM → dimenzije čitamo iz zalihe (`_sheet`), jer je
        // ona jedini autoritet. VIRTUALNI OKVIR → nema zalihe, pa svoje dimenzije nosi sam u layoutu.
        var sheet = _layout.Sheets[0];
        LayoutSummary = _sheet is null
            ? string.Create(CultureInfo.InvariantCulture, $"Virtualni radni okvir {sheet.Width:0.#} × {sheet.Height:0.#} mm")
            : string.Create(CultureInfo.InvariantCulture, $"Lim {_sheet.Width:0.#} × {_sheet.Height:0.#} mm");
    }

    /// <summary>
    /// Jedan „coarse" signal (ADR-035 2·C-3b1): emitira se na kraju <see cref="RecomputeReadiness"/> —
    /// jedina metoda koju zovu SVI mutatori (Create/Rotate/ApplyProfile/SetSheet/Refresh). SinglePartHost
    /// ga sluša → Rebuild() → nova scena bez ponovnog ulaska u Single Part. Ne nosi payload (host čita stanje).
    /// </summary>
    public event EventHandler? Changed;

    private void RecomputeReadiness()
    {
        var fits = _layout is not null && SinglePartLayoutFactory.FitsOnSheet(_layout);
        var fresh = IsToolpathFresh(); // M1: ista definicija koju koristi i gate prikaza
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
            // Nalaz 7.5 (G7): samo nalazi koji mijenjaju TOPOLOGIJU rezultata (rupa nestaje, ostaje most).
            // Lead nalazi NE ulaze — geometrija je kod njih ispravna, postoji samo rizik kvalitete.
            DeviatingFindingCount = FindingClassification.CountTopologyChanging(_result?.Review ?? []),
            DeviationAcknowledged = IsDeviationAcknowledged(),
            AutoExcludedCount = AutoExcludedCount,
        });

        Gates = readiness.Gates;
        ReadyForGCode = readiness.ReadyForGCode;
        AutoExcludedMessage = AutoExcludedCount > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{AutoExcludedCount} kontura auto-izostavljeno (samopresjek)")
            : "";
        SuggestedFileName = GCodeNaming.Suggest(_jobName, _part.Name, AppliedTechnologyName, DateTime.UtcNow);

        // M1: gate prikaza je izveden iz istih ulaza kao readiness → javi ga u istom trenutku.
        OnPropertyChanged(nameof(PlacedToolpathState));
        OnPropertyChanged(nameof(ToolpathStatusText));
        OnPropertyChanged(nameof(ApplyProfileBlockedReason));

        // Nalaz 7.5: OBA su računata svojstva bez vlastitog backing fielda. Bez ovih notifikacija UI ih je
        // ažurirao samo slučajno — checklist (Gates je ObservableProperty) osvježio bi se, a gumbi ostali na
        // staroj vrijednosti. Rezultat: „Poništi potvrdu" vidljiv dok checklist traži potvrdu.
        OnPropertyChanged(nameof(NeedsDeviationAcknowledgement));
        OnPropertyChanged(nameof(HasAcknowledgedDeviation));

        Changed?.Invoke(this, EventArgs.Empty); // ADR-035 2·C-3b1: presloži Single Part scenu (host sluša)
    }

    private void RaiseCommandStates()
    {
        ApplyProfileCommand.NotifyCanExecuteChanged();
        CreateToolpathCommand.NotifyCanExecuteChanged();
        ExportCommand.NotifyCanExecuteChanged();
        SetOriginAnchorCommand.NotifyCanExecuteChanged();
        ApplyOriginCoordinatesCommand.NotifyCanExecuteChanged();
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

    // TIJESNI AABB stvarno ROTIRANE geometrije (oko ishodišta), za bilo koji kut — ne AABB-rotiranog-AABB-a.
    // Isti PlacementTransform kao nizvodno (rotacija oko (0,0)); arc bulge je uključen (ArcSeg.Bounds).
    private Aabb RotatedContourBounds(double degrees)
    {
        if (_result is not { Contours.Count: > 0 } result)
        {
            return ContourBounds(_result);
        }

        var rotationOnly = new Placement
        {
            PartId = _part.Id,
            SheetId = Guid.Empty,
            Position = new Point2(0, 0),
            RotationDegrees = degrees,
            Mirror = MirrorMode.None,
        };
        var transform = new PlacementTransform(rotationOnly);

        Aabb? bounds = null;
        foreach (var contour in result.Contours)
        {
            var rotated = transform.Apply(contour).Bounds;
            bounds = bounds is null ? rotated : bounds.Value.Union(rotated);
        }

        return bounds ?? ContourBounds(_result);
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
