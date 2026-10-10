using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;

namespace Inostvor.ViewModels.Workspace;

/// <summary>
/// Tab „Single Part" (ADR-032) — AKCIJSKI proizvodni tok, sibling Propertiesu i Validationu, NE
/// Properties template. Properties opisuje ŠTO pozicija jest (svojstva, uređivanje); Single Part
/// odgovara „mogu li je SADA pretvoriti u G-kod i što još treba" (prijedlog → primjena → putanja →
/// Ready → export). Selection-driven: za odabranu poziciju gradi <see cref="SinglePartViewModel"/>
/// preko tvornice; Part ostaje izvor istine, panel je samo UI nad postojećom orkestracijom.
/// </summary>
public sealed partial class SinglePartPanelViewModel : ObservableObject
{
    private readonly ISelectionService _selection;
    private readonly JobViewModel _job;
    private readonly ProjectSession _session;
    private readonly SinglePartViewModelFactory _factory;
    private readonly IOperatorPauseState _pauseState;

    internal SinglePartPanelViewModel(
        ISelectionService selection,
        JobViewModel job,
        ProjectSession session,
        SinglePartViewModelFactory factory,
        IOperatorPauseState pauseState)
    {
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(pauseState);

        _selection = selection;
        _job = job;
        _session = session;
        _factory = factory;
        _pauseState = pauseState;

        // Ponovna gradnja na: promjenu odabira i reobradu posla (izmjene svojstava/exclusiona/tehnologije).
        // NE na DocumentChanged: Save (serijalizacija) mijenja dokument bez reprocesa, a rebuild bi izgubio
        // efemerni „putanja napravljena" → Ready bi pao na Save. Stroj čita Part (ADR-034), pa Document ne treba.
        _selection.Changed += OnContextChanged;
        _job.Reprocessed += OnContextChanged;

        // ADR-045 A-8.3.6f: promjena biblioteke tehnologija NE smije raditi puni Rebuild (izgubio bi efemerno
        // „putanja napravljena", isto obrazloženje kao za DocumentChanged gore). Osvježavamo samo izvedenu
        // zastarjelost snimke na trenutnom dijelu.
        _job.TechnologyLibraryChanged += OnTechnologyLibraryChanged;

        Rebuild();
    }

    private void OnTechnologyLibraryChanged(object? sender, EventArgs e)
        => Current?.RefreshTechnologyStale();

    /// <summary>Single Part tok za trenutno odabranu poziciju (null = ništa nije odabrano).</summary>
    [ObservableProperty]
    private SinglePartViewModel? _current;

    // ADR-035 (2·C-3b1e): odabrano sidro nul-točke za VIZUALNI highlight na 3×3 mreži. Živi na PANELU
    // (ne na Currentu) jer origin-klik reprocesira → Current se rekreira, a highlight mora preživjeti.
    private Guid _lastPartId;

    [ObservableProperty]
    private OriginAnchor? _selectedOriginAnchor;

    /// <summary>Klik na jedno od 9 sidara: zapamti za highlight (preživi reprocess) + izvrši na Currentu.</summary>
    [RelayCommand]
    private void PickOriginAnchor(string anchor)
    {
        if (Enum.TryParse<OriginAnchor>(anchor, out var a))
        {
            SelectedOriginAnchor = a;
            Current?.SetOriginAnchorCommand.Execute(anchor);
        }
    }

    /// <summary>Ručni pomak koordinata: nul-točka više nije na sidru → makni highlight.</summary>
    [RelayCommand]
    private void ApplyOriginCoordinates()
    {
        SelectedOriginAnchor = null;
        Current?.ApplyOriginCoordinatesCommand.Execute(null);
    }

    /// <summary>Reset nul-točke: natrag na izvornu → makni highlight.</summary>
    [RelayCommand]
    private void ResetOrigin()
    {
        SelectedOriginAnchor = null;
        Current?.ResetOriginCommand.Execute(null);
    }

    // ---- Grafički odabir i izostavljanje kontura ----------------------------------------------------------
    //
    // Odabir živi na PANELU (ne na Currentu): izostavljanje reprocesira → Current se rekreira, a odabir mora
    // preživjeti. Briše se pri promjeni pozicije; nakon reobrade/Undo/Redo host predaje nove konture i
    // ContourSelection zadržava samo Id-ove koji i dalje postoje.

    private PartItemViewModel? _item;

    /// <summary>Odabrane konture na Single Part crtežu (samo prikaz — ne mijenja dokument).</summary>
    public ContourSelection ContourSelection { get; } = new();

    /// <summary>Koliko odabranih kontura se još reže — na njih djeluje „Izostavi iz rezanja".</summary>
    public int ExcludableSelectedCount
        => _item is { } item ? ContourSelection.SelectedIds.Count(id => !item.IsContourExcluded(id)) : 0;

    /// <summary>Koliko odabranih kontura je izostavljeno — na njih djeluje „Vrati u rezanje".</summary>
    public int IncludableSelectedCount
        => _item is { } item ? ContourSelection.SelectedIds.Count(item.IsContourExcluded) : 0;

    /// <summary>„Odaberi sve rupe iste veličine" ima smisla samo uz barem jednu odabranu KRUŽNU rupu.</summary>
    public bool CanSelectSameSizeHoles => ContourSelection.HasSelectedCircularHole;

    /// <summary>
    /// Izostavi odabrane konture koje se još režu — JEDAN <c>Edit</c> (postojeći <c>ExcludeContours</c>) = jedna
    /// reobrada = jedan Undo korak. Već izostavljene se ne diraju.
    /// </summary>
    public void ExcludeSelectedContours()
    {
        if (_item is not { } item)
        {
            return;
        }

        var ids = ContourSelection.SelectedIds.Where(id => !item.IsContourExcluded(id)).ToList();
        if (ids.Count > 0)
        {
            item.ExcludeContours(ids);
        }
    }

    /// <summary>Vrati odabrane izostavljene konture u rezanje — jedan <c>Edit</c>, jedna reobrada, jedan Undo korak.</summary>
    public void IncludeSelectedContours()
    {
        if (_item is not { } item)
        {
            return;
        }

        var ids = ContourSelection.SelectedIds.Where(item.IsContourExcluded).ToList();
        if (ids.Count > 0)
        {
            item.IncludeContours(ids);
        }
    }

    /// <summary>Zamijeni odabir svim kružnim rupama istog polumjera (±0,01 mm) kao odabrane kružne rupe.</summary>
    public void SelectSameSizeHoles() => ContourSelection.SelectSameSizeCircularHoles();

    /// <summary>Poništi odabir kontura (bez promjene dokumenta).</summary>
    public void ClearContourSelection() => ContourSelection.Clear();

    /// <summary>Ima li odabranu poziciju (panel prikazuje tok umjesto praznog stanja).</summary>
    public bool HasPart => Current is not null;

    /// <summary>Nema odabrane pozicije — prazno stanje (placeholder), bez inverznog konvertera u XAML-u.</summary>
    public bool NoPart => Current is null;

    /// <summary>
    /// ADR-027: DIJELJENA Job-razina pauza (M0) — isti izvor kao Properties podnožak (<see cref="MainViewModel"/>).
    /// Toggle ovdje i u Properties mijenjaju istu vrijednost; izvoz je čita lijeno kroz postojeći PausePolicy.
    /// </summary>
    public IOperatorPauseState PauseState => _pauseState;

    partial void OnCurrentChanged(SinglePartViewModel? value)
    {
        OnPropertyChanged(nameof(HasPart));
        OnPropertyChanged(nameof(NoPart));
    }

    private void OnContextChanged(object? sender, EventArgs e) => Rebuild();

    private void Rebuild()
    {
        // Živi Part iz posla po Id-u (odabir nosi snapshot; izvor istine je PartItemViewModel.Part).
        var selected = _selection.Current as Part;
        var item = selected is null ? null : _job.Parts.FirstOrDefault(p => p.Part.Id == selected.Id);
        _item = item;
        if (item is null)
        {
            Current = null;
            SelectedOriginAnchor = null;
            ContourSelection.Clear();
            _lastPartId = Guid.Empty;
            return;
        }

        // Highlight sidra i odabir kontura vrijede samo unutar iste pozicije; nova pozicija → očisti
        // (reprocess iste = zadrži).
        if (_lastPartId != item.Part.Id)
        {
            SelectedOriginAnchor = null;
            ContourSelection.Clear();
            _lastPartId = item.Part.Id;
        }

        var document = _session.Document;
        Current = _factory.Create(
            // ADR-033 korak 5: stroj dolazi iz Parta (item.Part.Machine), NE iz document.Machine.
            item.Part, _job.DxfSources, () => _job.Technologies, document.Name,
            // ADR-027: pauza kroz postojeći PausePolicy mehanizam, iz DIJELJENOG izvora (isti kao Properties).
            // Izvoz je čita LIJENO u trenutku klika — toggle bilo gdje i dalje vrijedi.
            pausePolicy: () => new PausePolicy { Enabled = _pauseState.PauseEnabled, IntervalMinutes = _pauseState.PauseIntervalMinutes },
            // ADR-032: primjena tehnologije u Single Partu persistira na stvarni Part kroz Job (Reprocess → rebuild),
            // pa preživi Save/reload. Bez ovoga Save čita Part bez tehnologije i Ready pada.
            persistApply: entry => _job.ApplyTechnology(item, entry),
            // ADR-035 6b-2: Layer-2 restore/emit kroz SESSION (VM ne posjeduje cache) — Ready/putanja prežive Save/Load.
            findValidToolpath: (partId, fp) => _session.FindValidToolpath(partId, fp),
            storeToolpath: entry => _session.StoreToolpath(entry),
            // ADR-035 (P2): orijentacija pripreme → živi Part BEZ reobrade (item.SetRotation) + prljavost sesije
            // (MarkDirty ne mijenja dokument ni ne javlja DocumentChanged, pa nema rebuild/selection churna).
            // 10.2c: rotacija SADA ima svoj korak povijesti, pa se vratila na obični MarkDirty — ljepljiva
            // zastavica ostaje samo za potvrdu odstupanja i Layer-2 cache. REDOSLIJED je bitan: prvo upis u
            // živi Part, pa tek onda obavijest, da snapshot uhvati NOVU rotaciju.
            persistRotation: degrees =>
            {
                if (!item.SetRotation(degrees))
                {
                    return; // isti kut → bez prljanja i bez praznog koraka povijesti
                }

                _session.MarkDirty();
                _job.NotifyEditedWithoutReprocess();
            },
            // ADR-035 (2·C-3b1d): nul-točka → živi Part UZ reobradu (item.SetOrigin → onEdit → Reprocess → rebuild).
            persistOrigin: offset => item.SetOrigin(offset),
            // ADR-016: ukloni tehnologiju → sirova geometrija bez putanje; kroz Job (reobrada → rebuild), preživi Save.
            persistRemove: () => item.ClearTechnology(),
            // Nalaz 7.5: potvrda odstupanja → živi Part BEZ reobrade (nije CAM-ulaz), uz MarkDirty da preživi
            // Save. Isti obrazac kao persistRotation — vidi tamošnji komentar o izbjegavanju rebuild/selection
            // churna: puni rebuild bi ovdje srušio efemerno stanje „putanja napravljena".
            // 10.2b: kao i rotacija — izvan Undo povijesti, pa ljepljivo prljavo do sljedećeg spremanja.
            persistAcknowledgement: fingerprint => { item.SetDeviationAcknowledged(fingerprint); _session.MarkDirtyOutsideHistory(); },
            // Nalaz 6.1: klasifikacija ide kroz POSTOJEĆE settere PartItemViewModela — dakle bez ijedne nove
            // odluke u Single Partu. Odatle „besplatno" dolaze: NaN-zaštita (3.1), odbacivanje praznog
            // materijala i iste vrijednosti, Edit() → Reprocess() → otisak → kompatibilnost → dirty →
            // Undo snapshot. Popis materijala je isti onaj koji vidi Properties.
            persistMaterial: value => item.Material = value,
            persistThickness: mm => item.ThicknessMm = mm,
            materials: () => item.AvailableMaterials);
    }
}
