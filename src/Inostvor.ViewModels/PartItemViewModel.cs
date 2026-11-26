using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels;

/// <summary>
/// Spremnost dijela za rezanje (živi status u Project Exploreru). Izvedeno IZ backend
/// rezultata (validacija + Manufacturing Review), nikad računato u UI-u.
/// </summary>
public enum PartStatus
{
    /// <summary>Rezultat još nije izračunat (dio tek dodan).</summary>
    Pending = 0,

    /// <summary>Bez grešaka i bez proizvodnih upozorenja — spremno za rez.</summary>
    Ready = 1,

    /// <summary>Ima proizvodnih upozorenja (Review) — operater odlučuje.</summary>
    Warning = 2,

    /// <summary>Validacija javlja geometrijske greške — rez blokiran.</summary>
    Error = 3,
}

/// <summary>
/// Jedan redak "Pozicije" u Project Exploreru: DEFINICIJA dijela (<see cref="Project.Part"/>)
/// + njezino IZVEDENO stanje iz backenda (<see cref="PartResult"/>). Uredive vrijednosti
/// (količina, materijal, debljina) pišu natrag u definiciju i javljaju
/// <see cref="JobViewModel"/>-u da ponovno obradi posao. Statistika, nalazi, vrijeme i
/// broj pierceva ČITAJU SE iz <see cref="PartResult"/> — UI ništa ne preračunava
/// (backend to već ima; ADR-010).
/// </summary>
public sealed partial class PartItemViewModel : ObservableObject
{
    private Part _part;
    private readonly IPartStageResolver _stageResolver;
    private readonly Action<PartItemViewModel>? _onEdit;
    private readonly IShapeTemplate? _shapeTemplate;
    private readonly Func<IReadOnlyList<TechnologyEntry>>? _technologiesProvider;
    private readonly Action<PartItemViewModel, TechnologyEntry>? _applyTechnology;
    private readonly Func<IReadOnlyList<MachineProfile>>? _machinesProvider;
    private IReadOnlyList<string> _shapeErrors = [];
    private PartResult? _result;
    private Rendering.Scene.RenderScene _previewScene = Rendering.Scene.RenderScene.Empty;
    private bool _suppressEdit;

    /// <param name="part">Definicija dijela (izvor istine ovog retka).</param>
    /// <param name="stageResolver">Izvodi <see cref="PartStage"/> iz (part, result) — ADR-016.</param>
    /// <param name="onEdit">Poziva se kad korisnik promijeni uredivo polje (JobViewModel → reobrada).</param>
    /// <param name="shapeTemplate">Template oblika (za dimenzije + validaciju); null za DXF — ADR-017.</param>
    /// <param name="technologiesProvider">Živi popis tehnologija iz biblioteke (ADR-025); null = prazno.</param>
    /// <param name="applyTechnology">Primjena tehnologije na OVAJ dio (ADR-025) — JobViewModel.ApplyTechnology.</param>
    public PartItemViewModel(
        Part part,
        IPartStageResolver stageResolver,
        Action<PartItemViewModel>? onEdit = null,
        IShapeTemplate? shapeTemplate = null,
        Func<IReadOnlyList<TechnologyEntry>>? technologiesProvider = null,
        Action<PartItemViewModel, TechnologyEntry>? applyTechnology = null,
        Func<IReadOnlyList<MachineProfile>>? machinesProvider = null)
    {
        ArgumentNullException.ThrowIfNull(part);
        ArgumentNullException.ThrowIfNull(stageResolver);
        _part = part;
        _stageResolver = stageResolver;
        _onEdit = onEdit;
        _shapeTemplate = shapeTemplate;
        _technologiesProvider = technologiesProvider;
        _applyTechnology = applyTechnology;
        _machinesProvider = machinesProvider;
        _quantity = part.Quantity;
        _material = part.Material;
        _thicknessMm = part.ThicknessMm;
        _machine = part.Machine;
        _technologyName = "—";
        ShapeParameters = BuildShapeParameters(part, shapeTemplate?.Parameters ?? []);
        RecomputeShapeErrors();
    }

    private List<ShapeParameterItemViewModel> BuildShapeParameters(
        Part part, IReadOnlyList<ShapeParameterDefinition> definitions)
    {
        if (part.Source.Kind != PartSourceKind.Shape)
        {
            return [];
        }

        var items = new List<ShapeParameterItemViewModel>(definitions.Count);
        foreach (var def in definitions)
        {
            var value = part.Source.ShapeParameters.TryGetValue(def.Key, out var v) ? v : def.Default;
            items.Add(new ShapeParameterItemViewModel(def, value, OnShapeParameterCommitted));
        }

        return items;
    }

    private void OnShapeParameterCommitted(ShapeParameterItemViewModel _)
    {
        // Nova vrijednost dimenzije → prepiši parametre oblika, provjeri valjanost i reobradi (ADR-017).
        var values = ShapeParameters.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        Edit(_part with { Source = PartSource.FromShape(_part.Source.ShapeTemplateId, values) });
        RecomputeShapeErrors();
    }

    private void RecomputeShapeErrors()
    {
        _shapeErrors = _shapeTemplate is null || _part.Source.Kind != PartSourceKind.Shape
            ? []
            : _shapeTemplate.Validate(new ShapeParameterSet(
                ShapeParameters.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal)));
        OnPropertyChanged(nameof(ShapeErrors));
        OnPropertyChanged(nameof(HasShapeErrors));
    }

    /// <summary>Poruke validacije dimenzija oblika (npr. „rupa prelazi rub") — prazno = ispravno.</summary>
    public IReadOnlyList<string> ShapeErrors => _shapeErrors;

    /// <summary>Ima li grešaka u dimenzijama (za prikaz upozorenja u Properties).</summary>
    public bool HasShapeErrors => _shapeErrors.Count > 0;

    /// <summary>Stabilan Id dijela (ADR-006) — spona s <see cref="PartResult.PartId"/>.</summary>
    public Guid Id => _part.Id;

    /// <summary>Aktualna definicija dijela — koristi ju JobViewModel pri sastavljanju dokumenta.</summary>
    public Part Part => _part;

    public string Name => _part.Name;

    /// <summary>Izvor geometrije (DXF ili parametarski oblik).</summary>
    public PartSourceKind Kind => _part.Source.Kind;

    /// <summary>Kratka oznaka tipa za prikaz.</summary>
    /// <summary>R3-E (R3-D20): format crteža iz podrijetla (po ekstenziji pri uvozu); bez podrijetla (stari projekti) „DXF".</summary>
    public string TypeLabel => _part.Source.Kind == PartSourceKind.Dxf ? (_part.Provenance?.Format ?? "DXF") : "Oblik";

    /// <summary>Je li dio parametarski oblik (ima uredive dimenzije).</summary>
    public bool IsShape => _part.Source.Kind == PartSourceKind.Shape;

    /// <summary>G3/G4: je li dio iz DXF-a (samo takav ima izvornu datoteku i oznaku izvora).</summary>
    public bool IsDxf => _part.Source.Kind == PartSourceKind.Dxf;

    /// <summary>G3: izvorna datoteka iz podrijetla dijela, ili opis kad podrijetlo nije zapisano.</summary>
    public string SourceLabel => _part.Provenance?.OriginalPath ?? "Izvor nepoznat (stariji projekt)";

    private SourceChangeState _sourceState;

    /// <summary>
    /// G4 (O18): zadnje poznato stanje izvorne datoteke. SAMO OZNAKA — postavlja je <see cref="JobViewModel"/>
    /// provjerom; geometrija dijela se nikad ne mijenja zbog nje.
    /// </summary>
    public SourceChangeState SourceState
    {
        get => _sourceState;
        internal set
        {
            if (SetProperty(ref _sourceState, value))
            {
                OnPropertyChanged(nameof(SourceStateText));
                OnPropertyChanged(nameof(HasSourceWarning));
            }
        }
    }

    /// <summary>G4: tekst oznake izvora za Properties.</summary>
    public string SourceStateText => _sourceState switch
    {
        SourceChangeState.Unchanged => "Izvorna datoteka je nepromijenjena.",
        SourceChangeState.Changed => "Izvorna datoteka je promijenjena nakon uvoza. JOB i dalje koristi svoju kopiju.",
        SourceChangeState.Missing => "Izvorna datoteka nije pronađena. JOB i dalje koristi svoju kopiju.",
        SourceChangeState.Unreadable => "Izvorna datoteka se ne može pročitati. JOB i dalje koristi svoju kopiju.",
        _ => _part.Provenance is null ? string.Empty : "Izvor još nije provjeren.",
    };

    /// <summary>G4: izvor se razlikuje od JOB-ove kopije ili nije dostupan.</summary>
    public bool HasSourceWarning => _sourceState is SourceChangeState.Changed
        or SourceChangeState.Missing or SourceChangeState.Unreadable;

    /// <summary>G4: poveznica na provjeru u poslu (postavlja <see cref="JobViewModel"/>).</summary>
    internal Action<PartItemViewModel>? SourceCheck { get; init; }

    /// <summary>G4: ponovno provjeri izvornu datoteku ovog dijela. Ne mijenja dio.</summary>
    [RelayCommand]
    private void CheckSource() => SourceCheck?.Invoke(this);

    /// <summary>Uredive dimenzije oblika (prazno za DXF) — ADR-017 A4. Commit → reobrada.</summary>
    public IReadOnlyList<ShapeParameterItemViewModel> ShapeParameters { get; }

    /// <summary>Ima li uredivih dimenzija (za prikaz sekcije „Dimenzije").</summary>
    public bool HasShapeParameters => ShapeParameters.Count > 0;

    /// <summary>Preview scena dijela za galeriju (ADR-019) — iz stvarnih kontura rezultata.</summary>
    public Rendering.Scene.RenderScene PreviewScene => _previewScene;

    /// <summary>Ima li dio izračunatu geometriju (uvjet za pomak nul-točke — ADR-021).</summary>
    public bool HasGeometry => _previewScene.SegmentCount > 0;

    /// <summary>Kratki prikaz trenutne nul-točke (referentna točka u izvornoj geometriji).</summary>
    public string OriginLabel => _part.OriginOffset == Point2.Origin
        ? "0, 0 (izvorno)"
        : FormattableString.Invariant($"{_part.OriginOffset.X:0.#}, {_part.OriginOffset.Y:0.#}");

    /// <summary>ADR-021: postavi nul-točku (0,0) u donji-lijevi kut trenutnog okvira dijela.</summary>
    [RelayCommand(CanExecute = nameof(HasGeometry))]
    private void SetOriginToCorner()
        => ApplyOrigin(new Point2(_previewScene.Bounds.MinX, _previewScene.Bounds.MinY));

    /// <summary>ADR-021: postavi nul-točku (0,0) u središte trenutnog okvira dijela.</summary>
    [RelayCommand(CanExecute = nameof(HasGeometry))]
    private void SetOriginToCenter()
        => ApplyOrigin(_previewScene.Bounds.Center);

    /// <summary>ADR-021: vrati nul-točku na izvornu (0,0).</summary>
    [RelayCommand]
    private void ResetOrigin()
    {
        if (_part.OriginOffset == Point2.Origin)
        {
            return;
        }

        Edit(_part with { OriginOffset = Point2.Origin });
        OnPropertyChanged(nameof(OriginLabel));
    }

    // R je referentna točka u TRENUTNOM (već pomaknutom) prostoru; nova apsolutna nul-točka u
    // izvornoj geometriji = trenutni offset + R (ADR-021: OriginOffset_new = OriginOffset_cur + R).
    private void ApplyOrigin(Point2 reference)
    {
        var next = new Point2(_part.OriginOffset.X + reference.X, _part.OriginOffset.Y + reference.Y);
        Edit(_part with { OriginOffset = next });
        OnPropertyChanged(nameof(OriginLabel));
    }

    /// <summary>
    /// ADR-035 (2·C-3b1d): postavi APSOLUTNI <see cref="Project.Part.OriginOffset"/> (nul-točku) — koristi Single Part
    /// origin picker (računa novi offset preko <see cref="OriginAnchorService"/>). Mijenja geometriju → reobrada.
    /// </summary>
    internal void SetOrigin(Point2 offset)
    {
        if (_part.OriginOffset == offset)
        {
            return;
        }

        Edit(_part with { OriginOffset = offset });
    }

    /// <summary>
    /// Nalaz 7.5: zabilježi potvrdu odstupanja od DXF-a (otisak CAM-ulaza koji je operater pregledao).
    /// NE zove <c>Edit</c> jer potvrda nije CAM-ulaz i ne smije okinuti reobradu — mijenja se samo metapodatak
    /// dijela. Prljavost projekta poziva pozivatelj (Single Part panel preko sesije), kao i kod rotacije.
    /// </summary>
    internal void SetDeviationAcknowledged(string? fingerprint)
    {
        _part = _part with { DeviationAcknowledgedFingerprint = fingerprint };
        OnPropertyChanged(nameof(OriginLabel));
    }

    /// <summary>Je li kontura isključena iz reza (ADR-024 „NE REZATI").</summary>
    public bool IsContourExcluded(int contourId)
        => _part.ExcludedContourIds.Any(c => c.Value == contourId);

    /// <summary>ADR-024: isključi konturu iz reza (idempotentno) → reobrada (putanja bez nje).</summary>
    public void ExcludeContour(int contourId)
    {
        if (IsContourExcluded(contourId))
        {
            return;
        }

        var next = new List<ContourId>(_part.ExcludedContourIds) { new(contourId) };
        Edit(_part with { ExcludedContourIds = next });
    }

    /// <summary>ADR-024: vrati konturu u rez (ako je bila isključena) → reobrada.</summary>
    public void IncludeContour(int contourId)
    {
        if (!IsContourExcluded(contourId))
        {
            return;
        }

        var next = _part.ExcludedContourIds.Where(c => c.Value != contourId).ToList();
        Edit(_part with { ExcludedContourIds = next });
    }

    /// <summary>
    /// Isključi VIŠE kontura iz reza odjednom (batch → JEDNA reobrada, ne N njih). Idempotentno:
    /// već isključene se preskaču. Za brzo micanje svih otvorenih kontura (pomoćne linije).
    /// </summary>
    public void ExcludeContours(IReadOnlyCollection<int> contourIds)
    {
        ArgumentNullException.ThrowIfNull(contourIds);

        var seen = _part.ExcludedContourIds.Select(c => c.Value).ToHashSet();
        var toAdd = contourIds.Where(id => seen.Add(id)).ToList(); // Add vraća false ako je već isključena
        if (toAdd.Count == 0)
        {
            return;
        }

        var next = new List<ContourId>(_part.ExcludedContourIds);
        foreach (var id in toAdd)
        {
            next.Add(new ContourId(id));
        }

        Edit(_part with { ExcludedContourIds = next });
    }

    /// <summary>
    /// Vrati VIŠE kontura u rez odjednom (batch → JEDNA reobrada). Idempotentno: konture koje nisu
    /// isključene se preskaču. Inverz <see cref="ExcludeContours"/>.
    /// </summary>
    public void IncludeContours(IReadOnlyCollection<int> contourIds)
    {
        ArgumentNullException.ThrowIfNull(contourIds);

        var remove = contourIds.ToHashSet();
        var next = _part.ExcludedContourIds.Where(c => !remove.Contains(c.Value)).ToList();
        if (next.Count == _part.ExcludedContourIds.Count)
        {
            return; // ništa za vratiti
        }

        Edit(_part with { ExcludedContourIds = next });
    }

    /// <summary>
    /// Namjena konture na razini POZICIJE (Properties): „Zadrži komad" kad nije ništa označeno, „Zadrži lim" ili
    /// „Rez po liniji" kad su označene konture samo te vrste; <c>null</c> = pomiješano (obje vrste na istoj poziciji).
    /// </summary>
    public ContourPurpose? ContourPurposeValue
    {
        get
        {
            var hasSheet = _part.KeepSheetContourIds.Count > 0;
            var hasLine = _part.CutOnLineContourIds.Count > 0;
            if (hasSheet && hasLine)
            {
                return null;
            }

            return hasSheet ? ContourPurpose.KeepSheet : hasLine ? ContourPurpose.CutOnLine : ContourPurpose.KeepPiece;
        }
    }

    /// <summary>Opcije birača namjene (isti redoslijed kao <see cref="ContourPurpose"/>).</summary>
    public IReadOnlyList<string> ContourPurposeOptions { get; } = ["Zadrži komad", "Zadrži lim", "Rez po liniji"];

    /// <summary>Pozicija ima izračunatu geometriju koju je moguće označiti.</summary>
    public bool CanSetContourPurpose => _result is not null;

    /// <summary>Indeks za ComboBox; −1 = pomiješano (obje vrste oznaka).</summary>
    public int ContourPurposeIndex
    {
        get => ContourPurposeValue is { } purpose ? (int)purpose : -1;
        set
        {
            if (value >= 0 && value <= (int)ContourPurpose.CutOnLine)
            {
                SetContourPurpose((ContourPurpose)value);
            }
        }
    }

    /// <summary>
    /// Postavi namjenu na konture pozicije → JEDNA reobrada (Undo korak). „Zadrži lim" ide na vanjske konture koje
    /// nisu otok u rupi druge konture; „Rez po liniji" na sve zatvorene konture; „Zadrži komad" briše sve oznake.
    /// Pozicija bez izračunate geometrije nema što označiti → no-op.
    /// </summary>
    public void SetContourPurpose(ContourPurpose purpose)
    {
        if (_result is null || ContourPurposeValue == purpose)
        {
            return;
        }

        var contours = _result.Contours;
        var holes = contours.Where(c => c.Kind == ContourKind.Hole).ToList();
        IEnumerable<int> ids = purpose switch
        {
            ContourPurpose.KeepSheet => contours
                .Where(c => c.Kind == ContourKind.Outer && !holes.Any(h => h.Bounds.Contains(c.Bounds)))
                .Select(c => c.Id),
            ContourPurpose.CutOnLine => contours.Where(c => c.Kind is ContourKind.Outer or ContourKind.Hole).Select(c => c.Id),
            _ => contours.Select(c => c.Id),
        };

        var idList = ids.ToList();
        if (purpose != ContourPurpose.KeepPiece && idList.Count == 0)
        {
            return;
        }

        // Namjena je isključiva za sve konture pozicije: nova vrsta zamjenjuje prethodnu (Zadrži komad = čisto stanje).
        var cleared = _part.WithPurpose(contours.Select(c => c.Id), ContourPurpose.KeepPiece);
        Edit(cleared.WithPurpose(idList, purpose));
        OnPropertyChanged(nameof(ContourPurposeValue));
        OnPropertyChanged(nameof(ContourPurposeIndex));
    }

    /// <summary>Strana lead-in/out pozicije (neovisna o namjeni i o strani kerfa); zadano <see cref="LeadSide.Auto"/>.</summary>
    public LeadSide LeadSideValue => _part.LeadSide;

    /// <summary>Opcije birača strane lead-in/out (isti redoslijed kao <see cref="LeadSide"/>).</summary>
    public IReadOnlyList<string> LeadSideOptions { get; } = ["Automatski", "Unutra", "Izvana"];

    /// <summary>Indeks za ComboBox.</summary>
    public int LeadSideIndex
    {
        get => (int)_part.LeadSide;
        set
        {
            if (value >= 0 && value <= (int)LeadSide.Outside)
            {
                SetLeadSide((LeadSide)value);
            }
        }
    }

    /// <summary>
    /// Postavi stranu lead-in/out → JEDNA reobrada (Undo korak). Strana kerfa i namjena konture se NE mijenjaju;
    /// ako na odabranoj strani nema prostora, CAM izostavlja lead uz nalaz (ne prebacuje ga na suprotnu stranu).
    /// </summary>
    public void SetLeadSide(LeadSide side)
    {
        if (_part.LeadSide == side)
        {
            return;
        }

        Edit(_part with { LeadSide = side });
        OnPropertyChanged(nameof(LeadSideValue));
        OnPropertyChanged(nameof(LeadSideIndex));
    }

    [ObservableProperty]
    private int _quantity;

    private string _material;

    /// <summary>
    /// Materijal (klasifikacija). Manualno svojstvo s guardom: IGNORIRA spurious prazan upis iz editable
    /// ComboBoxa (WinUI null-out na recycle/load) — inače bi brisao već postavljen materijal. ComboBox nema
    /// praznu stavku pa je prazan upis uvijek spurious. Promjena → reobrada + moguća nekompatibilnost tehnologije.
    /// </summary>
    public string Material
    {
        get => _material;
        set
        {
            var v = value ?? "";
            if (string.IsNullOrEmpty(v) || v == _material)
            {
                return;
            }

            _material = v;
            OnPropertyChanged();
            Edit(_part with { Material = v });
            RaiseTechnologyChoicesChanged(); // ADR-034: promjena klasifikacije mijenja skup kompatibilnih tehnologija
        }
    }

    [ObservableProperty]
    private double _thicknessMm;

    /// <summary>ADR-033: stroj dijela (klasifikacija, Part-level autoritet). Promjena → reobrada + eventualna nekompatibilnost tehnologije.</summary>
    [ObservableProperty]
    private MachineProfile? _machine;

    /// <summary>Naziv stroja za prikaz; "—" ako nije klasificiran.</summary>
    public string MachineName => _part.Machine?.Name ?? "—";

    /// <summary>ADR-033: biblioteka strojeva za birač u Properties (klasifikacija). Prazno ako nema repozitorija.</summary>
    public IReadOnlyList<MachineProfile> AvailableMachines => _machinesProvider?.Invoke() ?? [];

    /// <summary>
    /// ADR-033 §6.1: distinktni materijali PRISUTNI u biblioteci tehnologija — da se materijal bira, ne pogađa.
    /// Ako željeni materijal nije na listi, prvo se mora napraviti tehnologija za njega (da se ovdje pojavi).
    /// </summary>
    public IReadOnlyList<string> AvailableMaterials => _materialsCache ??= ComputeMaterials();

    // A-8.3.6e-fix: KEŠIRANO. Getter je prije vraćao NOVU instancu pri svakom čitanju, pa je svaka notifikacija
    // preslagivala ItemsSource ComboBoxa, rušila SelectedItem i preko TwoWay upisivala null natrag u Material.
    private IReadOnlyList<string>? _materialsCache;

    // Konkretan List<string> (CA1859): interna metoda, poziva se i za SequenceEqual usporedbu prije notifikacije.
    private List<string> ComputeMaterials() => _technologiesProvider is null
        ? []
        : _technologiesProvider()
            .Select(t => t.Material)
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(m => m, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>Naziv tehnologije (iz biblioteke) za prikaz; "—" ako je ručno/nepostavljeno.</summary>
    [ObservableProperty]
    private string _technologyName;

    /// <summary>Živi popis tehnologija iz biblioteke za birač u Properties (ADR-025).</summary>
    /// <summary>
    /// ADR-033: SAMO profili KOMPATIBILNI s klasifikacijom dijela (Machine+Material+Thickness) — isti
    /// kriterij kao Single Part (<see cref="TechnologyProfileLookup"/>). Profil za 2 mm se NE nudi dijelu od
    /// 5 mm. Prazna lista = nema odgovarajuće tehnologije (ADR-031 §11: bez izmišljanja).
    /// </summary>
    public IReadOnlyList<TechnologyEntry> AvailableTechnologies => _technologiesProvider is null
        ? []
        : TechnologyProfileLookup.Find(_technologiesProvider(), _part.Material, _part.ThicknessMm); // ADR-034: bez stroja

    /// <summary>
    /// Odabrana tehnologija dijela (ADR-025). Get = trenutna po <see cref="Project.Part.TechnologyId"/>;
    /// set = PRIMIJENI (JobViewModel.ApplyTechnology → reobrada → putanja + markeri + faza „Spremno").
    /// </summary>
    public TechnologyEntry? SelectedTechnology
    {
        get => _part.TechnologyId == Guid.Empty
            ? null
            : AvailableTechnologies.FirstOrDefault(t => t.Id == _part.TechnologyId);
        set
        {
            if (value is not null && value.Id != _part.TechnologyId)
            {
                _applyTechnology?.Invoke(this, value);
            }
        }
    }

    /// <summary>
    /// Id odabrane tehnologije (ADR-025) — birač se veže po Id-u (SelectedValuePath), NE po instanci,
    /// da WinUI ComboBox pouzdano round-trips i pri PROMJENI tehnologije (različite instance iz GetAll).
    /// </summary>
    public Guid? SelectedTechnologyId
    {
        get => _part.TechnologyId == Guid.Empty ? null : _part.TechnologyId;
        set
        {
            if (value is Guid id && id != _part.TechnologyId)
            {
                var entry = AvailableTechnologies.FirstOrDefault(t => t.Id == id);
                if (entry is not null)
                {
                    _applyTechnology?.Invoke(this, entry);
                }
            }
        }
    }

    /// <summary>NumberBox-friendly (double) pogled na <see cref="Quantity"/> — WinUI NumberBox.Value je double.</summary>
    public double QuantityValue
    {
        get => Quantity;
        set => Quantity = (int)Math.Round(value);
    }

    partial void OnQuantityChanged(int value)
    {
        Edit(_part with { Quantity = Math.Max(1, value) });
        OnPropertyChanged(nameof(QuantityValue));
    }

    partial void OnMachineChanged(MachineProfile? value)
    {
        Edit(_part with { Machine = value }); // ADR-033: klasifikacija; može učiniti tehnologiju nekompatibilnom (G2)
        OnPropertyChanged(nameof(MachineName));

        // E1b-3: odabir stroja iz biblioteke daje svjež snimak, pa upozorenje mora nestati odmah.
        // Ovo javlja i AvailableMachines (svjež GetAll → ComboBox zamijeni ItemsSource i izgubi odabir).
        RefreshMachineState();

        // MachineId se javlja ZADNJI: ComboBox nakon zamjene izvora ponovno postavi SelectedValue iz modela
        // (inače odabir ostaje prazan do drugog klika).
        OnPropertyChanged(nameof(MachineId));
    }

    /// <summary>
    /// Id stroja za ComboBox u Properties (SelectedValuePath="Id"). Vezanje po Id-u je ROBUSNO — izbjegava
    /// record-jednakost <see cref="MachineProfile"/> (liste poput Capabilities kvare vrijednosnu usporedbu kad
    /// su instance iz različitih GetAll()/round-tripa). Setter razriješi stroj iz <see cref="AvailableMachines"/>.
    /// </summary>
    public Guid? MachineId
    {
        get => _part.Machine?.Id;
        set
        {
            // Ignoriraj null i isti-Id upis: ComboBox nema „prazno" stavku, pa je null upis SPURIOUS
            // (WinUI null-out na recycle/load) — inače bi brisao već postavljen stroj. Isti Id → no-op
            // (prekida binding re-entrancy: record-jednakost MachineProfile + svjež GetAll).
            if (value is not Guid id || id == _part.Machine?.Id)
            {
                return;
            }

            Machine = AvailableMachines.FirstOrDefault(m => m.Id == id);
        }
    }

    /// <summary>
    /// Nalaz 3.1 (isti razred kvara kao pad pri spremanju tehnologije): prazan <c>NumberBox</c> daje
    /// <c>double.NaN</c>, koji <c>JsonSerializer</c> ne može zapisati — ovdje bi to srušilo SPREMANJE PROJEKTA.
    /// Nevaljan unos se ODBIJA: model ostaje netaknut, a polje se vraća na zadnju valjanu vrijednost.
    /// Vraćanje ide pod <c>_suppressEdit</c> da ne izazove suvišnu reobradu (isti obrazac kao
    /// <c>SinglePartViewModel</c> kod koordinata nul-točke).
    /// </summary>
    partial void OnThicknessMmChanged(double value)
    {
        if (!double.IsFinite(value) || value < 0.0)
        {
            var previous = _suppressEdit;
            _suppressEdit = true;
            ThicknessMm = _part.ThicknessMm;
            _suppressEdit = previous;
            return;
        }

        Edit(_part with { ThicknessMm = value });
        RaiseTechnologyChoicesChanged(); // ADR-034: debljina bira tehnologiju → osvježi ponudu odmah (kao Single Part)
    }

    /// <summary>
    /// ADR-034: kad se promijeni klasifikacija (materijal/debljina), skup kompatibilnih tehnologija i odabir
    /// se moraju osvježiti ODMAH u Properties (birač je computed getter; WinUI ga re-čita tek na notifikaciju).
    /// Single Part to dobiva „besplatno" jer se VM gradi nanovo na svaki Refresh.
    /// </summary>
    /// <summary>
    /// Promjena KLASIFIKACIJE dijela (materijal/debljina). NAMJERNO ne dira <see cref="AvailableMaterials"/> —
    /// popis materijala ovisi ISKLJUČIVO o biblioteci, ne o debljini, a suvišna notifikacija ruši odabir u
    /// ComboBoxu (ItemsSource se presloži → SelectedItem se izgubi → TwoWay upiše null u Material).
    /// </summary>
    private void RaiseTechnologyChoicesChanged()
    {
        OnPropertyChanged(nameof(AvailableTechnologies));
        OnPropertyChanged(nameof(SelectedTechnology));
        OnPropertyChanged(nameof(SelectedTechnologyId));
        OnPropertyChanged(nameof(IsTechnologyStale));
    }

    /// <summary>
    /// ADR-045 A-8.3.6e: ponovno pročitaj SVE što je izvedeno iz biblioteke tehnologija. Zove se izvana iz
    /// <see cref="JobViewModel"/> kad se sama biblioteka promijeni u drugom panelu — inače
    /// <see cref="IsTechnologyStale"/> ostane zamrznut.
    ///
    /// Za <see cref="AvailableMaterials"/> notifikacija se diže SAMO kad se popis stvarno promijenio; inače bi
    /// svaka izmjena bilo koje tehnologije obrisala korisnikov odabir materijala.
    /// </summary>
    internal void RefreshTechnologyState()
    {
        // Usporedba ide prema TRENUTNOJ vrijednosti (getter forsira keš), ne prema polju: keš je lijen, pa bi
        // `_materialsCache is null` značilo „uvijek notificiraj" kod prvog osvježavanja.
        var current = AvailableMaterials;
        var fresh = ComputeMaterials();
        if (!current.SequenceEqual(fresh, StringComparer.Ordinal))
        {
            _materialsCache = fresh;
            OnPropertyChanged(nameof(AvailableMaterials));
        }

        RaiseTechnologyChoicesChanged();
    }

    /// <summary>
    /// E1b-3: odnos SNIMKA stroja u projektu prema biblioteci — <c>null</c> ako dio nema stroj.
    ///
    /// <para>Snimak je autoritet projekta (ADR-031/033) i ne mijenja se sam; ovdje se samo ČITA stanje.
    /// Izračun je u jezgri (<see cref="MachineApplication.Resolve(Part, IReadOnlyList{MachineProfile})"/>),
    /// a izvor biblioteke je isti <c>machinesProvider</c> koji već puni birač strojeva — bez nove
    /// infrastrukture.</para>
    /// </summary>
    public MachineProfileState? MachineState => MachineApplication.Resolve(_part, AvailableMachines);

    /// <summary>
    /// Profil postoji u biblioteci, ali se razlikuje od snimka — npr. netko je stroju upisao probe makro
    /// NAKON što je dio klasificiran. Dio se ne mijenja sam, pa mu to treba reći.
    /// </summary>
    public bool IsMachineStale => MachineState == MachineProfileState.Stale;

    /// <summary>
    /// Snimak nosi stroj kojega u biblioteci više nema. NAMJERNO odvojeno od
    /// <see cref="IsMachineStale"/>: ondje se nudi primjena aktualnog profila, ovdje toga nema — treba
    /// odabrati postojeći stroj.
    /// </summary>
    public bool IsMachineUnknown => MachineState == MachineProfileState.Unknown;

    /// <summary>
    /// ADR-045 A-8.3.6e, isti obrazac za biblioteku STROJEVA: ponovno pročitaj izvedeno stanje kad se
    /// biblioteka promijeni u drugom panelu. Bez ovoga getter se nikad ne pročita ponovno, pa upozorenje
    /// ostane nevidljivo do promjene selekcije — a upravo se to dogodi nakon upisa probe makroa (E1b-0).
    /// </summary>
    internal void RefreshMachineState()
    {
        OnPropertyChanged(nameof(AvailableMachines));
        OnPropertyChanged(nameof(MachineState));
        OnPropertyChanged(nameof(IsMachineStale));
        OnPropertyChanged(nameof(IsMachineUnknown));

        // E1b-4: CanExecute je izveden iz IsMachineStale, a to se ovdje upravo promijenilo. Bez ovoga bi
        // gumb ostao zasivljen nakon promjene biblioteke — isti razred kvara kao i sam prikaz.
        ApplyMachineProfileCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// E1b-4: preuzmi AKTUALNI profil iz biblioteke u snimak dijela. Izričita korisnikova odluka —
    /// snimak je autoritet projekta (ADR-031/033) i nikad se ne osvježava sam.
    ///
    /// <para>Namjerno NE uvodi vlastiti mehanizam zapisa ni vlastitu undo naredbu: upis ide kroz postojeći
    /// <see cref="Machine"/> setter → <c>Edit</c> → <c>_onEdit</c> → <c>Reprocess</c>, a
    /// <c>UndoCoordinator</c> na taj signal snima dokument i time nastaje TOČNO JEDAN korak povijesti.
    /// Undo vraća prethodni snimak, pa se <see cref="MachineProfileState.Stale"/> ponovno pojavi.</para>
    ///
    /// <para><c>CanExecute</c> je <see cref="IsMachineStale"/>, dakle <b>false za</b>
    /// <see cref="MachineProfileState.Unknown"/>: ondje nema profila koji bi se primijenio, pa je to
    /// poslovno pravilo naredbe, a ne stvar vidljivosti gumba.</para>
    /// </summary>
    [RelayCommand(CanExecute = nameof(IsMachineStale))]
    private void ApplyMachineProfile()
    {
        if (CurrentMachineProfile() is { } profile)
        {
            Machine = profile;
        }
    }

    // Profil iz biblioteke po Id-u SNIMKA. Ne rekonstruira se i ne traži po imenu (ADR-006: Id je stabilan,
    // ime nije) — primjenjuje se baš ona instanca koju je usporedba proglasila različitom.
    private MachineProfile? CurrentMachineProfile()
        => _part.Machine is { } snapshot
            ? AvailableMachines.FirstOrDefault(m => m.Id == snapshot.Id)
            : null;

    /// <summary>Primjenjuje tehnologiju iz biblioteke: kopira parametre + materijal/debljinu u dio.</summary>
    internal void ApplyTechnology(TechnologyEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        // ADR-031/033: SAMO snapshot + proveniencija. Profil je RECEPT — NIKAD ne mijenja klasifikaciju
        // dijela (Material/Thickness/Machine); te vrijednosti postavlja korisnik, a profil im se BIRA da odgovara.
        _part = TechnologyApplication.Apply(_part, entry, DateTime.UtcNow);

        _suppressEdit = true;
        TechnologyName = entry.Name;
        _suppressEdit = false;

        OnPropertyChanged(nameof(SelectedTechnology)); // birač u Properties prati primijenjenu tehnologiju
        OnPropertyChanged(nameof(SelectedTechnologyId));
        OnPropertyChanged(nameof(HasTechnology));
        OnPropertyChanged(nameof(IsTechnologyStale)); // nakon primjene snapshot je svjež
        _onEdit?.Invoke(this);
    }

    /// <summary>Ima li dio dodijeljenu tehnologiju (ADR-016) — bez nje je sirova geometrija, bez putanje.</summary>
    public bool HasTechnology => _part.TechnologyId != Guid.Empty || _part.Technology is not null;

    /// <summary>
    /// ADR-045 A-8.3.5b: snapshot tehnologije na dijelu razlikuje se od profila u biblioteci (npr. netko je
    /// promijenio Path Rules i primijenio ih na tehnologiju NAKON što je ta tehnologija dodijeljena dijelu).
    /// Dio se NE mijenja sam (ADR-031) — zato UI mora ponuditi „Primijeni ponovno".
    /// </summary>
    public bool IsTechnologyStale
        => CurrentProfile() is { } profile && TechnologyApplication.IsStale(_part, profile);

    /// <summary>
    /// Ponovno primijeni AKTUALNI profil iz biblioteke na dio (osvježi snapshot). Nužno jer ponovni odabir
    /// ISTE tehnologije u biraču ne radi ništa (setteri gejtaju na promjenu Id-a).
    /// </summary>
    [RelayCommand]
    private void ReapplyTechnology()
    {
        if (CurrentProfile() is { } profile)
        {
            ApplyTechnology(profile);
        }
    }

    // Aktualni profil iz biblioteke po Id-u dijela. NE koristi AvailableTechnologies (filtrirano po
    // materijalu/debljini) — dio može referencirati profil koji više ne odgovara klasifikaciji.
    private TechnologyEntry? CurrentProfile()
        => _part.TechnologyId == Guid.Empty || _technologiesProvider is null
            ? null
            : _technologiesProvider().FirstOrDefault(t => t.Id == _part.TechnologyId);

    /// <summary>
    /// ADR-016: UKLONI tehnologiju s dijela → vraća se na SIROVU geometriju BEZ cut-patha (faza
    /// „GeometryReady"). Reobrada. Za povratak na stanje prije dodjele tehnologije.
    /// </summary>
    public void ClearTechnology()
    {
        if (!HasTechnology)
        {
            return;
        }

        _part = _part with { TechnologyId = Guid.Empty, Technology = null, TechnologyProvenance = null };

        _suppressEdit = true;
        TechnologyName = "—";
        _suppressEdit = false;

        OnPropertyChanged(nameof(SelectedTechnology));
        OnPropertyChanged(nameof(SelectedTechnologyId));
        OnPropertyChanged(nameof(HasTechnology));
        OnPropertyChanged(nameof(IsTechnologyStale));
        _onEdit?.Invoke(this);
    }

    /// <summary>JobViewModel upisuje izvedeni rezultat nakon obrade posla (ili null kad nema).</summary>
    internal void SetResult(PartResult? result)
    {
        _result = result;
        _previewScene = result is { Contours.Count: > 0 }
            // Izostavljene konture idu u preview (sličice, Nesting lim): iscrtkane, a rupa ispunjena metalom.
            ? new Rendering.Scene.RenderScene(result.Contours, [], [.. _part.ExcludedContourIds.Select(c => c.Value)])
            {
                KeepSheetContourIds = [.. _part.KeepSheetContourIds.Select(c => c.Value)],
            }
            : Rendering.Scene.RenderScene.Empty;
        OnPropertyChanged(nameof(HasResult));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(Stage));
        OnPropertyChanged(nameof(StageLabel));
        OnPropertyChanged(nameof(Badge));
        OnPropertyChanged(nameof(FootprintLabel));
        OnPropertyChanged(nameof(PreviewScene));
        OnPropertyChanged(nameof(HasGeometry));
        OnPropertyChanged(nameof(OriginLabel));
        SetOriginToCornerCommand.NotifyCanExecuteChanged();
        SetOriginToCenterCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(PierceCount));
        OnPropertyChanged(nameof(CutLengthMm));
        OnPropertyChanged(nameof(EstimatedTime));
        OnPropertyChanged(nameof(FindingCount));
        OnPropertyChanged(nameof(Findings));
    }

    /// <summary>
    /// G5: zamjenjuje zapis dijela BEZ okidanja reobrade. Koristi ga samo <see cref="JobViewModel"/> pri zamjeni
    /// geometrije, koji sam pokreće JEDNU reobradu i, ako ona ne uspije, vraća prijašnji zapis istim putem.
    /// </summary>
    internal void ReplacePartRecord(Part updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        _part = updated;

        // Polja klasifikacije su zasebno stanje prikaza (postavlja ih konstruktor); bez sinkronizacije Properties bi
        // prikazivao stare/zadane vrijednosti (npr. prazan materijal, debljina 0) iako zapis dijela ima prave.
        // Generirana svojstva se postavljaju pod _suppressEdit: obavijeste prikaz, a Edit() ne dira zapis niti okida reobradu.
        var previous = _suppressEdit;
        _suppressEdit = true;
        try
        {
            Quantity = updated.Quantity;
            ThicknessMm = updated.ThicknessMm;
            Machine = updated.Machine;
        }
        finally
        {
            _suppressEdit = previous;
        }

        if (_material != updated.Material)
        {
            _material = updated.Material; // ručno svojstvo (guard protiv praznog upisa), pa se postavlja izravno
            OnPropertyChanged(nameof(Material));
            RaiseTechnologyChoicesChanged();
        }
    }

    private void Edit(Part updated)
    {
        if (_suppressEdit)
        {
            return;
        }

        _part = updated;
        _onEdit?.Invoke(this);
    }

    /// <summary>
    /// ADR-035 (P2): zapiši Single Part orijentaciju pripreme u živi <see cref="Part"/> BEZ reobrade posla.
    /// Rotacija je placement-invariant za Job pipeline (PartResult ne ovisi o njoj; rotacija se primjenjuje tek
    /// u Single Part layoutu), pa NE zove <c>_onEdit</c> — izbjegava reprocess/rebuild/selection churn na svaki
    /// klik. Save prirodno pokupi ažurirani Part (<see cref="JobViewModel.ToDocument"/> čita <see cref="Part"/>).
    /// „Prljavost" projekta poziva pozivatelj (ProjectSession.MarkDirty), koji ima referencu na sesiju.
    ///
    /// 10.2c: vraća <c>true</c> SAMO ako se kut doista promijenio. Pozivatelj po tome odlučuje hoće li
    /// gurnuti korak u Undo povijest — bez toga bi „Reset rotacije" na dijelu koji je već na 0° stvorio
    /// prazan korak koji ništa ne poništava.
    /// </summary>
    internal bool SetRotation(double degrees)
    {
        if (_part.RotationDegrees == degrees)
        {
            return false;
        }

        _part = _part with { RotationDegrees = degrees };
        return true;
    }

    public bool HasResult => _result is not null;

    /// <summary>
    /// N4: rezultat obrade ove pozicije, za komponiranje lima (<c>ISheetProgramComposer</c>) i za gate.
    /// <c>internal</c> jer je ulaz u CAM lanac, ne prikazni podatak — UI i dalje čita izvedena svojstva.
    /// Osvježava se na svakoj reobradi (<see cref="SetResult"/>), pa ne može zastarjeti.
    /// </summary>
    internal PartResult? Result => _result;

    /// <summary>Faza životnog ciklusa (ADR-016) — IZVEDENA preko <see cref="IPartStageResolver"/>.</summary>
    public PartStage Stage => _stageResolver.Resolve(_part, _result);

    /// <summary>Izvedeni vizualni badge (ADR-022) — jedan izvor za stablo i galeriju.</summary>
    public PartBadge Badge => PartBadge.From(Stage, Status);

    /// <summary>Gabarit dijela „Š × V mm" (ADR-022) iz <see cref="PreviewScene"/>; „—" bez geometrije.</summary>
    public string FootprintLabel => _previewScene.SegmentCount > 0
        ? FormattableString.Invariant($"{_previewScene.Bounds.Width:0.#} × {_previewScene.Bounds.Height:0.#} mm")
        : "—";

    /// <summary>Kratka oznaka faze za prikaz (Properties/stablo).</summary>
    public string StageLabel => Stage switch
    {
        PartStage.GeometryReady => "Bez tehnologije",
        PartStage.AwaitingToolpath => "Čeka putanju",
        PartStage.ToolpathReady => "Spremno za rez",
        PartStage.Error => "Greška",
        _ => "…",
    };

    /// <summary>Živi status — izveden iz najteže dijagnostike backenda (ne računa se u UI-u).</summary>
    public PartStatus Status =>
        _result is null ? PartStatus.Pending
        : _result.Validation.HasErrors ? PartStatus.Error
        : _result.Review.Count > 0 ? PartStatus.Warning
        : PartStatus.Ready;

    public string StatusLabel => Status switch
    {
        PartStatus.Ready => "Ready",
        PartStatus.Warning => "Warning",
        PartStatus.Error => "Error",
        _ => "…",
    };

    /// <summary>Broj probijanja — čita se iz toolpath statistike backenda.</summary>
    public int PierceCount => _result?.Toolpaths.Sum(t => t.Program.Statistics.PierceCount) ?? 0;

    /// <summary>Duljina reza [mm] — iz backend statistike.</summary>
    public double CutLengthMm => _result?.Toolpaths.Sum(t => t.Program.Statistics.CutLength) ?? 0.0;

    /// <summary>Procijenjeno vrijeme rezanja jednog komada — iz backend statistike.</summary>
    public string EstimatedTime => FormatTime(
        _result?.Toolpaths.Sum(t => t.Program.Statistics.TotalTimeSeconds) ?? 0.0);

    /// <summary>Broj proizvodnih nalaza (Manufacturing Findings).</summary>
    public int FindingCount => _result?.Review.Count ?? 0;

    /// <summary>Poruke proizvodnih nalaza za desni panel (Manufacturing Findings).</summary>
    public IReadOnlyList<string> Findings =>
        _result?.Review.Select(f => f.Message).ToList() ?? [];

    private static string FormatTime(double totalSeconds)
    {
        var total = (int)Math.Round(totalSeconds);
        return FormattableString.Invariant($"{total / 60} min {total % 60} s");
    }
}
