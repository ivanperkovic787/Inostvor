using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;

namespace Inostvor.ViewModels;

/// <summary>
/// JEDINA ulazna točka UI-a u posao (ADR-010/011/012): Project Explorer i svi paneli idu
/// ISKLJUČIVO kroz ovaj VM — nikad izravno na servise. Drži živo stanje posla (dijelovi,
/// limovi) i orkestrira postojeće backend servise: <see cref="IJobProcessor"/> (živi status
/// + rezultati po dijelu), <see cref="IManufacturingReportBuilder"/> (izvještaj),
/// <see cref="IShapeTemplateCatalog"/> (katalog oblika) i <see cref="ITechnologyRepository"/>
/// (biblioteka tehnologija). Izvedeni podaci se ČITAJU iz backend rezultata — VM ništa ne
/// preračunava.
///
/// Trajna struktura (V3/V4-ready): dijelovi, limovi, nesting i višestruki poslovi dodaju se
/// BEZ promjene ovog sučelja — nova stavka = nova metoda/kolekcija, ne novi model.
/// </summary>
public sealed partial class JobViewModel : ObservableObject
{
    private readonly IJobProcessor _jobProcessor;
    private readonly IShapeTemplateCatalog _shapeCatalog;
    private readonly ITechnologyRepository _technologies;
    private readonly IMachineProfileRepository? _machines;
    private readonly IManufacturingReportBuilder _reportBuilder;
    private readonly IFileHashService _fileHash;
    private readonly IPartStageResolver _stageResolver;
    private readonly IDxfWorkingCopyStore? _workingCopies;
    private readonly SourceChangeDetector _sourceDetector;

    /// <summary>
    /// G4: zadnje poznato stanje izvora po <c>Part.Id</c>. Živi u poslu, ne u <see cref="PartItemViewModel"/>-u,
    /// jer <see cref="LoadDocument"/> (Undo/Redo) gradi nove stavke — bez ovoga bi oznaka nestala na svaki Undo.
    /// Nije dio dokumenta: to je opažanje diska, ne odluka.
    /// </summary>
    private readonly Dictionary<Guid, SourceChangeState> _sourceStates = [];

    private readonly List<ProjectDxfSource> _dxfSources = [];
    private bool _reprocessing;
    private bool _suspendReprocess; // ADR-033 korak 4: batch klasifikacija — jedan Reprocess na kraju

    public JobViewModel(
        IJobProcessor jobProcessor,
        IShapeTemplateCatalog shapeCatalog,
        ITechnologyRepository technologies,
        IManufacturingReportBuilder reportBuilder,
        IFileHashService fileHash,
        IPartStageResolver stageResolver,
        IMachineProfileRepository? machines = null,
        IDxfWorkingCopyStore? workingCopies = null)
    {
        ArgumentNullException.ThrowIfNull(jobProcessor);
        ArgumentNullException.ThrowIfNull(shapeCatalog);
        ArgumentNullException.ThrowIfNull(technologies);
        ArgumentNullException.ThrowIfNull(reportBuilder);
        ArgumentNullException.ThrowIfNull(fileHash);
        ArgumentNullException.ThrowIfNull(stageResolver);
        _jobProcessor = jobProcessor;
        _shapeCatalog = shapeCatalog;
        _technologies = technologies;
        _reportBuilder = reportBuilder;
        _fileHash = fileHash;
        _stageResolver = stageResolver;
        _machines = machines;
        _workingCopies = workingCopies;
        _sourceDetector = new SourceChangeDetector(fileHash);

        // ADR-045 A-8.3.6e: IsTechnologyStale je IZVEDEN iz biblioteke tehnologija, a mijenja se u DRUGOM panelu
        // (npr. primjenom Path Rules na tehnologiju). Bez ove pretplate Properties nikad ne pročita getter ponovno,
        // pa upozorenje „Primijeni ponovno" ostane nevidljivo do promjene selekcije. Pretplata je JEDNA, na razini
        // posla — ne po dijelu, pa nema curenja kad se dijelovi rekreiraju pri otvaranju projekta.
        _technologies.Changed += OnTechnologyLibraryChanged;

        // E1b-3, isti razlog kao gore, samo za biblioteku STROJEVA: `IsMachineStale` je izveden iz nje, a
        // mijenja se u DRUGOM panelu (upis probe makroa u Properties). Bez ove pretplate upozorenje ostane
        // nevidljivo do promjene selekcije. `_machines` je opcionalan (testovi ga ne moraju dati).
        if (_machines is not null)
        {
            _machines.Changed += OnMachineLibraryChanged;
        }
    }

    /// <summary>
    /// ADR-045 A-8.3.6f: biblioteka tehnologija se promijenila. NAMJERNO zaseban događaj, a ne
    /// <see cref="Reprocessed"/> — Single Part panel na Reprocessed radi puni Rebuild i time gubi efemerno
    /// stanje „putanja napravljena"; ovdje se treba osvježiti samo izvedena zastarjelost snimke.
    /// </summary>
    public event EventHandler? TechnologyLibraryChanged;

    private void OnTechnologyLibraryChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(Technologies));
        foreach (var part in Parts)
        {
            part.RefreshTechnologyState();
        }

        TechnologyLibraryChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// E1b-3: biblioteka STROJEVA se promijenila (npr. upisan probe makro u Properties). Kao i kod
    /// tehnologije — zaseban događaj, ne <see cref="Reprocessed"/>: mijenja se samo izvedena zastarjelost
    /// snimka, ne rezultat obrade. Projekt se pritom NE dira (ADR-031/033).
    /// </summary>
    public event EventHandler? MachineLibraryChanged;

    private void OnMachineLibraryChanged(object? sender, EventArgs e)
    {
        foreach (var part in Parts)
        {
            part.RefreshMachineState();
        }

        MachineLibraryChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Pozicije posla — čvor "Pozicije" u Project Exploreru.</summary>
    public ObservableCollection<PartItemViewModel> Parts { get; } = [];

    /// <summary>Raspoloživi limovi (zaliha) — čvor „Limovi". Dodaju se u Nesting modu (N2a).</summary>
    public ObservableCollection<SheetStock> Sheets { get; } = [];

    private NestingLayout? _nestingLayout;

    /// <summary>
    /// Nesting raspored (ADR-011) — KORISNIČKA ODLUKA koja se sprema s projektom, ne cache.
    ///
    /// Namjerno NIJE <c>ObservableCollection</c> ni <c>[ObservableProperty]</c>: raspored je nepromjenjivi
    /// zapis koji se zamjenjuje u cjelini, pa je jedan „promijenio se" signal točniji od praćenja stavki.
    /// Postavljanje okida <see cref="NestingLayoutChanged"/>; <c>LoadDocument</c> ga zaobilazi (učitavanje
    /// nije izmjena). Reobrada se NE pokreće — raspored ne mijenja nijedan CAM-ulaz dijela.
    /// </summary>
    public NestingLayout? NestingLayout
    {
        get => _nestingLayout;
        set
        {
            if (!ReferenceEquals(_nestingLayout, value))
            {
                _nestingLayout = value;
                NestingLayoutChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>
    /// Raspored je izmijenjen. Sluša ga <c>MainViewModel</c> da označi projekt prljavim — kao i kod zalihe
    /// limova, ovo ne prolazi kroz <c>Reprocessed</c>, pa bez vlastitog signala promjena ne bi bila
    /// zabilježena i tiho bi se izgubila pri zatvaranju.
    /// </summary>
    public event EventHandler? NestingLayoutChanged;

    /// <summary>Živi DXF izvori posla (za razrješavanje geometrije odabranog dijela na canvasu).</summary>
    public IReadOnlyList<ProjectDxfSource> DxfSources => _dxfSources;

    [ObservableProperty]
    private string _projectName = "Bez naziva";

    [ObservableProperty]
    private PartItemViewModel? _selectedPart;

    /// <summary>Manufacturing Report opsega Job — čvor "Manufacturing Report".</summary>
    [ObservableProperty]
    private ManufacturingReport? _report;

    /// <summary>Katalog oblika za "Dodaj oblik" — otvoren skup (ADR-010).</summary>
    public IReadOnlyList<IShapeTemplate> ShapeTemplates => _shapeCatalog.Templates;

    /// <summary>Biblioteka tehnologija za "Promijeni tehnologiju" i čvor "Tehnologije".</summary>
    public IReadOnlyList<TechnologyEntry> Technologies => _technologies.GetAll();

    /// <summary>Dodaje dio iz DXF datoteke: registrira izvor (s hashom) i stvara dio koji ga referencira.</summary>
    public PartItemViewModel AddDxfPart(string filePath)
    {
        var item = AddDxfPartCore(filePath);
        Reprocess();
        return item;
    }

    /// <summary>
    /// Kao <see cref="AddDxfPart(string)"/>, ali NOVA pozicija dobiva zadani naziv (crtež iz „Mojih predložaka" — datoteka u
    /// biblioteci ima tehničko ime). Postojeća pozicija istog sadržaja (dedup) zadržava svoj naziv.
    /// </summary>
    public PartItemViewModel AddDxfPart(string filePath, string? name)
    {
        var before = Parts.Count;
        var item = AddDxfPartCore(filePath);
        if (Parts.Count > before && !string.IsNullOrWhiteSpace(name))
        {
            item.ReplacePartRecord(item.Part with { Name = name.Trim() });
        }

        Reprocess();
        return item;
    }

    /// <summary>
    /// BULK dodavanje više DXF-ova odjednom (višestruki odabir): svi se dodaju pa se posao
    /// reobradi JEDNOM na kraju (brzo — bez N reprocesa). Vraća dodane/postojeće dijelove
    /// (dedup po sadržaju/Sha256 vrijedi i ovdje).
    /// </summary>
    public IReadOnlyList<PartItemViewModel> AddDxfParts(IReadOnlyList<string> filePaths)
    {
        ArgumentNullException.ThrowIfNull(filePaths);
        var items = new List<PartItemViewModel>(filePaths.Count);
        foreach (var path in filePaths)
        {
            items.Add(AddDxfPartCore(path));
        }

        Reprocess();
        return items;
    }

    /// <summary>
    /// Kao <see cref="AddDxfParts"/>, ali BEZ podrijetla: za crteže koje je CAD upravo izvezao u privremenu datoteku
    /// („Dodaj crtež u JOB"). Privremena putanja nije izvorna datoteka (G3: izvor nepoznat), pa se ne bilježi.
    /// </summary>
    public IReadOnlyList<PartItemViewModel> AddDrawingParts(IReadOnlyList<string> filePaths)
    {
        ArgumentNullException.ThrowIfNull(filePaths);
        var items = new List<PartItemViewModel>(filePaths.Count);
        foreach (var path in filePaths)
        {
            items.Add(AddDxfPartCore(path, recordProvenance: false));
        }

        Reprocess();
        return items;
    }

    /// <summary>
    /// ADR-033 korak 4: primijeni klasifikaciju uvoza (Stroj / Materijal / Debljina / Količina) na SVE navedene
    /// dijelove — JEDAN Reprocess na kraju. To je batch default; per-part korekcija ostaje u Properties.
    /// </summary>
    public void ClassifyImportedParts(IReadOnlyList<PartItemViewModel> items, ImportClassification classification)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(classification);
        if (items.Count == 0)
        {
            return;
        }

        // Bez tihog nasljeđivanja stroja od drugih pozicija: korisnik ga bira u dijalogu (ili kasnije grupno u stablu).
        var machine = classification.Machine;

        _suspendReprocess = true;
        try
        {
            foreach (var item in items)
            {
                item.Machine = machine;
                item.Material = classification.Material;
                item.ThicknessMm = classification.ThicknessMm;
                item.Quantity = classification.Quantity;
            }
        }
        finally
        {
            _suspendReprocess = false;
        }

        Reprocess();
    }

    /// <summary>
    /// ADR-036 (Inkrement 1) — TRANSAKCIJSKA batch izmjena klasifikacije nad selekcijom: primijeni na SVE
    /// <paramref name="targets"/> pa JEDAN <see cref="Reprocess"/> (jedan refresh/dirty). Vrijednost se postavlja
    /// SVIM targetima bez obzira na prethodnu. Tehnologija se NIKAD ne dira (ADR-034); kompatibilnost (G2) se
    /// preračuna po dijelu kroz reprocess. Undo-friendly (jedna promjena = jedna transakcija).
    /// </summary>
    private void BatchApply(IReadOnlyList<PartItemViewModel> targets, Action<PartItemViewModel> apply)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(apply);
        if (targets.Count == 0)
        {
            return;
        }

        _suspendReprocess = true;
        try
        {
            foreach (var target in targets)
            {
                apply(target);
            }
        }
        finally
        {
            _suspendReprocess = false;
        }

        Reprocess(); // JEDNA transakcija za cijeli batch (ADR-036 D)
    }

    /// <summary>ADR-036: batch Material nad selekcijom (klasifikacija; ADR-034 kompatibilnost se preračuna po dijelu).</summary>
    public void BatchSetMaterial(IReadOnlyList<PartItemViewModel> targets, string material)
    {
        ArgumentNullException.ThrowIfNull(material);
        BatchApply(targets, t => t.Material = material);
    }

    /// <summary>ADR-036: batch Thickness nad selekcijom (klasifikacija; ADR-034 kompatibilnost se preračuna po dijelu).</summary>
    public void BatchSetThickness(IReadOnlyList<PartItemViewModel> targets, double thicknessMm)
        => BatchApply(targets, t => t.ThicknessMm = thicknessMm);

    /// <summary>ADR-036: batch Machine nad selekcijom (klasifikacija; ADR-034 — samo G-code postaje dirty, ne toolpath).</summary>
    public void BatchSetMachine(IReadOnlyList<PartItemViewModel> targets, MachineProfile? machine)
        => BatchApply(targets, t => t.Machine = machine);

    /// <summary>
    /// N6.1 (zahtjev Ivana): IZRIČITA grupna dodjela tehnologije. Recept se primjenjuje svakom dijelu
    /// (<see cref="PartItemViewModel.ApplyTechnology"/> — klasifikaciju NE mijenja), JEDNA obrada = jedan Undo korak.
    /// ADR-034 pravilo „batch ne dira tehnologiju" vrijedi za promjene klasifikacije; ovo je izričit izbor.
    /// Kompatibilnost (isti materijal i debljina) provjerava pozivatelj (<see cref="SelectionPropertiesViewModel"/>).
    /// </summary>
    public void BatchSetTechnology(IReadOnlyList<PartItemViewModel> targets, TechnologyEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        BatchApply(targets, t => t.ApplyTechnology(entry));
    }

    /// <summary>Namjena konture nad selekcijom: JEDNA transakcija (jedna reobrada, jedan Undo korak).</summary>
    public void BatchSetContourPurpose(IReadOnlyList<PartItemViewModel> targets, ContourPurpose purpose)
        => BatchApply(targets, t => t.SetContourPurpose(purpose));

    /// <summary>Strana lead-in/out za sve odabrane pozicije — jedan Undo korak (isti obrazac kao namjena).</summary>
    public void BatchSetLeadSide(IReadOnlyList<PartItemViewModel> targets, LeadSide side)
        => BatchApply(targets, t => t.SetLeadSide(side));

    /// <summary>ADR-036: batch Quantity nad selekcijom. Quantity NIJE u Technology lookup ključu (ADR-034) — ne dira tehnologiju.</summary>
    public void BatchSetQuantity(IReadOnlyList<PartItemViewModel> targets, int quantity)
        => BatchApply(targets, t => t.Quantity = quantity);

    /// <summary>
    /// Migracija starog projekta bez dijelova (ADR-024): izvor je već raspakirana kopija iz <c>.ino</c>, pa se
    /// podrijetlo NE zapisuje — privremena putanja nije izvorna datoteka (G3: izvor nepoznat).
    /// </summary>
    internal PartItemViewModel AddDxfPartFromProjectCopy(string filePath)
    {
        var item = AddDxfPartCore(filePath, recordProvenance: false);
        Reprocess();
        return item;
    }

    private PartItemViewModel AddDxfPartCore(string filePath, bool recordProvenance = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        // G2 (P7): JOB dobiva VLASTITU kopiju odmah pri uvozu. Izvorna datoteka se čita samo ovdje; resolver,
        // hash i spremanje projekta rade nad kopijom. Hash se računa nad KOPIJOM — Sha uvijek opisuje bajtove
        // koje JOB stvarno koristi. Bez radnog spremišta (testovi) ponašanje je staro: SourcePath = izvor.
        var workingPath = _workingCopies?.CopyIn(filePath) ?? filePath;
        var sha = _fileHash.HashFile(workingPath);

        // Dedup po SADRŽAJU (Sha256), ne po putanji: isti DXF se ne dodaje dvaput — bilo koja
        // kopija/lokacija, i NAKON reotvaranja projekta (izvor je tad raspakiran na drugu
        // putanju, ali hash je isti). Kopije/količine idu preko svojstva Quantity.
        var existing = FindExistingDxfSource(filePath, sha);
        if (existing is not null)
        {
            var existingPart = Parts.FirstOrDefault(p => p.Part.Source.DxfSourceId == existing.Id);
            if (existingPart is not null)
            {
                return existingPart;
            }
        }

        var source = ProjectDxfSource.Create(Path.GetFileName(filePath), workingPath, sha);
        _dxfSources.Add(source);

        // G3: podrijetlo — izvorna putanja i hash sadržaja koji je JOB preuzeo.
        var provenance = recordProvenance
            ? new GeometryProvenance
            {
                OriginalPath = filePath,
                Format = ImportFormats.FormatOf(filePath), // R3-E: format po ekstenziji (DXF/DWG)
                Sha256 = sha,
                RecordedAtUtc = DateTime.UtcNow,
            }
            : null;

        var part = new Part
        {
            Name = Path.GetFileNameWithoutExtension(filePath),
            Source = PartSource.FromDxf(source.Id),
            Provenance = provenance,
        };

        if (provenance is not null)
        {
            _sourceStates[part.Id] = SourceChangeState.Unchanged; // upravo pročitano
        }

        return AddPartCore(part);
    }

    /// <summary>
    /// G5 — ZAMJENA GEOMETRIJE dijela novom, NEPROMJENJIVOM verzijom (ROADMAP-FAZE §2.4).
    ///
    /// <para>Nova verzija = nova datoteka u radnom spremištu + novi <see cref="ProjectDxfSource"/> (novi Id, Sha nad
    /// zapisanim bajtovima). Dio zadržava identitet i sve odluke (<c>Part.Id</c>, tehnologija, količina, stroj,
    /// materijal, debljina, podrijetlo, nul-točka, rotacija — D2); mijenja se samo <c>DxfSourceId</c>. Novi Id i
    /// Sha mijenjaju fingerprint, pa slijedi nova obrada bez ručne invalidacije cachea.</para>
    ///
    /// <para>D1 (O17, sigurna varijanta): Id kontura su sekvencijalni (<c>ContourBuilder</c>), pa bi stare oznake
    /// „NE REZATI" mogle pogoditi DRUGE konture. Zato se sve brišu; povratna vrijednost je njihov broj.</para>
    ///
    /// <para>ATOMARNOST: zapis datoteke i hash rade se PRIJE ijedne izmjene posla — ako padnu, posao je netaknut.
    /// Ako padne reobrada, zapis dijela i popis izvora vraćaju se na prijašnje stanje i iznimka se prosljeđuje;
    /// korak povijesti ne nastaje (<c>Reprocessed</c> se ne javlja). Stara verzija se ne briše s diska.</para>
    /// </summary>
    /// <returns>Broj obrisanih oznaka izostavljenih kontura.</returns>
    public int ReplacePartGeometry(PartItemViewModel item, string fileName, ReadOnlySpan<byte> dxfContent)
        => ReplacePartGeometryCore(item, fileName, dxfContent, allowShapeConversion: false);

    /// <summary>
    /// Kao <see cref="ReplacePartGeometry"/>, ali dopušta i parametarsku (Shape) poziciju: ona postaje DXF pozicija
    /// (parametri oblika se gube, ostalo — <c>Part.Id</c>, klasifikacija, tehnologija, količina — ostaje). Koristi ga „Uredi u CAD-u".
    /// </summary>
    /// <returns>Broj obrisanih oznaka izostavljenih kontura.</returns>
    public int ReplaceOrConvertPartGeometry(PartItemViewModel item, string fileName, ReadOnlySpan<byte> dxfContent)
        => ReplacePartGeometryCore(item, fileName, dxfContent, allowShapeConversion: true);

    /// <summary>
    /// „Spremi kao novu poziciju" iz CAD-a: dodaje DXF kao novu poziciju i JEDNOM reobradom preuzima klasifikaciju
    /// predloška (stroj, materijal, debljina, tehnologija, količina, boja). Podrijetlo se ne bilježi (datoteka je privremena).
    /// Isti sadržaj kao postojeća pozicija: dedup po Sha256 vraća tu poziciju i <c>IsNew == false</c>.
    /// </summary>
    public (PartItemViewModel Item, bool IsNew) AddPartCopyOf(PartItemViewModel template, string dxfPath, string name)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentException.ThrowIfNullOrWhiteSpace(dxfPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var before = Parts.Count;
        var item = AddDxfPartCore(dxfPath, recordProvenance: false);
        if (Parts.Count == before)
        {
            return (item, false);
        }

        var source = template.Part;
        item.ReplacePartRecord(item.Part with
        {
            Name = name,
            Machine = source.Machine,
            Material = source.Material,
            ThicknessMm = source.ThicknessMm,
            Quantity = source.Quantity,
            TechnologyId = source.TechnologyId,
            Technology = source.Technology,
            TechnologyProvenance = source.TechnologyProvenance,
            Color = source.Color,
        });
        Reprocess();
        return (item, true);
    }

    private int ReplacePartGeometryCore(PartItemViewModel item, string fileName, ReadOnlySpan<byte> dxfContent, bool allowShapeConversion)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        if (!Parts.Contains(item))
        {
            throw new ArgumentException("Pozicija ne pripada ovom poslu.", nameof(item));
        }

        if (item.Part.Source.Kind != PartSourceKind.Dxf && !allowShapeConversion)
        {
            throw new InvalidOperationException("Geometrija se može zamijeniti samo poziciji iz DXF-a.");
        }

        if (_workingCopies is null)
        {
            throw new InvalidOperationException("Zamjena geometrije traži radno spremište sesije.");
        }

        // 1) Sve što može pasti zbog diska — PRIJE izmjene posla.
        var path = _workingCopies.Write(fileName, dxfContent);
        var sha = _fileHash.HashFile(path);

        // 2) Primjena (pamti se točno ono što se mijenja, za povrat).
        var previousPart = item.Part;
        var previousSources = _dxfSources.ToList();
        var version = ProjectDxfSource.Create(Path.GetFileName(fileName), path, sha);
        var cleared = previousPart.ExcludedContourIds.Count;

        _dxfSources.Add(version);
        item.ReplacePartRecord(previousPart with
        {
            Source = PartSource.FromDxf(version.Id),
            ExcludedContourIds = [],
            KeepSheetContourIds = [], // Id-ovi kontura vrijede samo za staru geometriju
            CutOnLineContourIds = [],
        });
        PruneDxfSources();
        _pendingEditDescription = "Zamjena geometrije";

        // 3) Jedna reobrada = jedan korak povijesti. Pad → povrat, bez koraka.
        try
        {
            Reprocess();
        }
        catch
        {
            item.ReplacePartRecord(previousPart);
            _dxfSources.Clear();
            _dxfSources.AddRange(previousSources);
            _pendingEditDescription = null;
            throw;
        }

        // Nesting uskladi komade te pozicije na limovima s novom geometrijom (ostaju na istom mjestu ili se skidaju uz upozorenje).
        PartGeometryReplaced?.Invoke(this, item.Part.Id);
        return cleared;
    }

    /// <summary>Geometrija pozicije je zamijenjena (npr. izmjena iz CAD-a) — nesting usklađuje njezine komade na limovima.</summary>
    public event EventHandler<Guid>? PartGeometryReplaced;

    /// <summary>
    /// G4 (O18): provjerava izvorne datoteke svih DXF dijelova i postavlja oznaku. NIŠTA ne mijenja u poslu —
    /// ni geometriju, ni podrijetlo, ni dokument (nije korak povijesti, ne prlja projekt).
    /// </summary>
    /// <returns>Broj dijelova čiji je izvor promijenjen, nestao ili nečitljiv.</returns>
    public int CheckSources()
    {
        var flagged = 0;
        foreach (var item in Parts)
        {
            if (CheckSourceCore(item) is SourceChangeState.Changed or SourceChangeState.Missing or SourceChangeState.Unreadable)
            {
                flagged++;
            }
        }

        return flagged;
    }

    /// <summary>G4: provjera izvora jednog dijela (gumb u Properties).</summary>
    internal void CheckSource(PartItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);
        CheckSourceCore(item);
    }

    private SourceChangeState CheckSourceCore(PartItemViewModel item)
    {
        if (item.Part.Source.Kind != PartSourceKind.Dxf)
        {
            return SourceChangeState.Unknown;
        }

        var state = _sourceDetector.Check(item.Part.Provenance);
        _sourceStates[item.Part.Id] = state;
        item.SourceState = state;
        return state;
    }

    /// <summary>
    /// Traži postojeći izvor primarno po Sha256 sadržaju (prava identiteta DXF-a; preživi
    /// reotvaranje projekta gdje se putanja mijenja). Fallback na putanju ako hash nije dostupan.
    /// </summary>
    private ProjectDxfSource? FindExistingDxfSource(string filePath, string sha)
    {
        if (!string.IsNullOrEmpty(sha))
        {
            var byHash = _dxfSources.FirstOrDefault(
                s => string.Equals(s.Sha256, sha, StringComparison.OrdinalIgnoreCase));
            if (byHash is not null)
            {
                return byHash;
            }
        }

        return _dxfSources.FirstOrDefault(
            s => string.Equals(s.SourcePath, filePath, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Dodaje dio iz kataloga oblika s DEFAULT parametrima templatea.</summary>
    public PartItemViewModel AddShapePart(string templateId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(templateId);
        var template = _shapeCatalog.Find(templateId)
            ?? throw new InvalidOperationException(
                FormattableString.Invariant($"Nepoznat oblik: '{templateId}'."));

        var parameters = template.Parameters.ToDictionary(
            p => p.Key, p => p.Default, StringComparer.Ordinal);

        return AddPart(new Part
        {
            Name = template.DisplayName,
            Source = PartSource.FromShape(templateId, parameters),
        });
    }

    /// <summary>
    /// Dodaje dio iz kataloga s UPISANIM mjerama (dijalog predloška). Ključevi koji nedostaju uzimaju default, nepoznati
    /// ključevi se ignoriraju; <paramref name="name"/> prazan → naziv oblika.
    /// </summary>
    public PartItemViewModel AddShapePart(string templateId, IReadOnlyDictionary<string, double> values, string? name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(templateId);
        ArgumentNullException.ThrowIfNull(values);
        var template = _shapeCatalog.Find(templateId)
            ?? throw new InvalidOperationException(
                FormattableString.Invariant($"Nepoznat oblik: '{templateId}'."));

        var parameters = template.Parameters.ToDictionary(
            p => p.Key, p => values.TryGetValue(p.Key, out var v) ? v : p.Default, StringComparer.Ordinal);

        return AddPart(new Part
        {
            Name = string.IsNullOrWhiteSpace(name) ? template.DisplayName : name.Trim(),
            Source = PartSource.FromShape(templateId, parameters),
        });
    }

    /// <summary>Briše dio; nepovezani DXF izvori se čiste. Zatim ponovna obrada posla.</summary>
    public void RemovePart(PartItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!Parts.Remove(item))
        {
            return;
        }

        PruneDxfSources();
        if (ReferenceEquals(SelectedPart, item))
        {
            SelectedPart = Parts.Count > 0 ? Parts[0] : null;
        }

        Reprocess();
    }

    /// <summary>
    /// Briše VIŠE dijelova odjednom (višestruka selekcija) — nepovezani DXF izvori se čiste, a
    /// posao se reobradi JEDNOM na kraju (brzo). Nepostojeći/duplirani unosi se ignoriraju.
    /// </summary>
    public void RemoveParts(IReadOnlyList<PartItemViewModel> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        var removedAny = false;
        foreach (var item in items)
        {
            if (item is not null && Parts.Remove(item))
            {
                removedAny = true;
            }
        }

        if (!removedAny)
        {
            return;
        }

        PruneDxfSources();
        if (SelectedPart is null || !Parts.Contains(SelectedPart))
        {
            SelectedPart = Parts.Count > 0 ? Parts[0] : null;
        }

        Reprocess();
    }

    /// <summary>Primjenjuje tehnologiju iz biblioteke na dio (kopira parametre) i reobrađuje.</summary>
    public void ApplyTechnology(PartItemViewModel item, TechnologyEntry entry)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(entry);
        if (!Parts.Contains(item))
        {
            return; // strani dio — ignoriraj (i vezuje metodu na instancu: CA1822)
        }

        item.ApplyTechnology(entry); // ApplyTechnology zove onEdit → Reprocess
    }

    /// <summary>Sastavlja dokument iz živog stanja (za spremanje); baza nosi Id/Naziv/tehnologiju/stroj.</summary>
    public ProjectDocument ToDocument(ProjectDocument baseDocument)
    {
        ArgumentNullException.ThrowIfNull(baseDocument);

        // G5 — SAMODOSTATAN I ČIST DOKUMENT: pišu se TOČNO izvori na koje pokazuje neki dio (union baznog
        // dokumenta i posla, dedup po stabilnom Id-u, ADR-006). Nekorištene verzije geometrije (nakon zamjene
        // ili brisanja dijela) i duplikati iz migracije starih projekata ne ulaze ni u .ino ni u Undo snimku.
        //
        // Ovo čisti samo DOKUMENT, nikad disk: datoteke verzija ostaju u radnom spremištu sesije, pa Undo
        // snimka koja ih još referencira uvijek ima s čega čitati (G2/G5).
        var referenced = Parts
            .Where(p => p.Part.Source.Kind == PartSourceKind.Dxf)
            .Select(p => p.Part.Source.DxfSourceId)
            .ToHashSet();
        var sources = baseDocument.DxfSources
            .Concat(_dxfSources)
            .Where(s => referenced.Contains(s.Id))
            .GroupBy(s => s.Id)
            .Select(g => g.First())
            .ToList();

        return baseDocument with
        {
            DxfSources = sources,
            Parts = Parts.Select(p => p.Part).ToList(),
            Sheets = Sheets.ToList(),
            NestingLayout = NestingLayout,

            // EKSPLICITNO, iako bi `baseDocument` svoj profil ionako zadržao: baza nije uvijek učitani
            // dokument (postoji put s `new ProjectDocument { Name = … }`), pa bi se bez ovoga učitani profil
            // tiho vratio na default pri spremanju — isti razred kvara koji je N2b-1 imao s rasporedom.
            NestingProfile = NestingProfile,
        };
    }

    /// <summary>Učitava dijelove/limove iz dokumenta (nakon reotvaranja) i reobrađuje posao.</summary>
    /// <summary>
    /// ATOMARNOST UČITAVANJA: <c>true</c> dok <see cref="LoadDocument"/> prekraja kolekcije.
    ///
    /// <para>Postoji zbog izmjerenog kvara (nalaz Ivana: „undo ne radi kod zakretanja i zrcaljenja").
    /// <c>LoadDocument</c> kreće s <c>Parts.Clear()</c>, a <c>ObservableCollection</c> to odmah javi. U tom
    /// trenu promatrač vidi posao BEZ IJEDNE POZICIJE — stanje koje nikad nije bilo stvarno. <c>NestingViewModel</c>
    /// je na tu obavijest obnavljao grupe, dobio ih nula i zatvorio otvoreni lim; kasnije obnove su grupe vratile,
    /// ali lim je ostao zatvoren. Posljedica: svaki Undo/Redo nad otvorenim limom izbacio bi operatera na popis
    /// grupa i ništa ne bi izgledalo poništeno.</para>
    ///
    /// <para>Invarijanta koju ovo uspostavlja: izvana se vidi STARI dokument, pa NOVI — nikad međukorak.
    /// Promatrači koji ovise o cjelovitom stanju čitaju ovu zastavicu i preskaču obnovu; završnu obnovu im
    /// donosi <see cref="Reprocessed"/>, koji se javlja NAKON što je učitavanje gotovo.</para>
    ///
    /// <para>Danas je čita samo <c>NestingViewModel</c> — jedini promatrač kojem je međustanje bilo štetno.
    /// Ostali (Explorer, galerija, oznaka prljavosti) namjerno ostaju nepromijenjeni: njima je međuobnova
    /// suvišan rad, ali ne i pogrešno ponašanje, a mijenjanje toga je zaseban zahvat.</para>
    /// </summary>
    public bool IsLoadingDocument { get; private set; }

    /// <summary>
    /// N5.2b-1: nesting profil posla — „kako se slaže" (rub, razmak, dopuštene rotacije, strategija).
    ///
    /// <para>Dosad ga ViewModel NIJE imao. To nije bio nemar nego posljedica: <c>ProjectDocument.NestingProfile</c>
    /// je postojao, ali ga ni <c>LoadDocument</c> nije čitao ni <c>ToDocument</c> pisao, pa nesting UI nije imao
    /// odakle uzeti razmak i dopuštene rotacije. Otuda i hardkodirani razmak u ručnom postavljanju — taj se
    /// NAMJERNO ne dira u ovom koraku (N5.3).</para>
    ///
    /// <para>Samo za čitanje izvana: editor profila ne postoji, a jedini pisač je učitavanje dokumenta. Stariji
    /// dokument bez profila dobiva <see cref="NestingProfile.Default"/> sam po sebi, jer je polje u modelu
    /// nenullable s tom početnom vrijednošću — migracija zato nije potrebna.</para>
    /// </summary>
    public NestingProfile NestingProfile { get; private set; } = NestingProfile.Default;

    /// <summary>
    /// N5.4 4.4e: izbor raspoređivača otvorenog lima, spremljen u profil posla
    /// (<see cref="NestingProfile.ArrangeStrategySettingKey"/>).
    ///
    /// <para><b>Vlastiti korak povijesti.</b> Profil je dio snimke dokumenta koju hvata Undo, pa promjena
    /// izbora MORA biti zaseban korak — inače bi Undo neke nepovezane izmjene tiho vratio i raniji izbor.
    /// Isti izbor ne stvara korak.</para>
    ///
    /// <para>Jedini pisač profila osim učitavanja dokumenta; editor profila i dalje ne postoji.</para>
    /// </summary>
    /// <returns><c>true</c> ako se profil promijenio.</returns>
    internal bool SetArrangeStrategy(string strategyId, string description)
    {
        ArgumentNullException.ThrowIfNull(strategyId);

        if (NestingProfile.Settings.TryGetValue(NestingProfile.ArrangeStrategySettingKey, out var current)
            && string.Equals(current, strategyId, StringComparison.Ordinal))
        {
            return false;
        }

        var settings = new Dictionary<string, string>(NestingProfile.Settings, StringComparer.Ordinal)
        {
            [NestingProfile.ArrangeStrategySettingKey] = strategyId,
        };
        NestingProfile = NestingProfile with { Settings = settings };

        // Dva signala, dvije odgovornosti: profil je trajno stanje (MainViewModel → MarkDirty), a izmjena
        // je korak povijesti (UndoCoordinator). EditedWithoutReprocess sam NE prlja projekt.
        NestingProfileChanged?.Invoke(this, EventArgs.Empty);
        NotifyEditedWithoutReprocess(description);
        return true;
    }

    /// <summary>
    /// ADR-049: zamijeni profil posla (npr. uključi „komad u rupi"). Isti obrazac kao <see cref="SetArrangeStrategy"/>:
    /// vlastiti korak povijesti, signal za prljavi projekt; ista vrijednost ne stvara korak.
    /// </summary>
    /// <returns><c>true</c> ako se profil promijenio.</returns>
    internal bool SetNestingProfile(NestingProfile updated, string description)
    {
        ArgumentNullException.ThrowIfNull(updated);
        ArgumentNullException.ThrowIfNull(description);

        var same = updated.AllowedRotations.SequenceEqual(NestingProfile.AllowedRotations)
            && updated.Settings.Count == NestingProfile.Settings.Count
            && updated.Settings.All(kv => NestingProfile.Settings.TryGetValue(kv.Key, out var v) && string.Equals(v, kv.Value, StringComparison.Ordinal));
        if (same)
        {
            return false;
        }

        NestingProfile = updated;
        NestingProfileChanged?.Invoke(this, EventArgs.Empty);
        NotifyEditedWithoutReprocess(description);
        return true;
    }

    /// <summary>
    /// N5.4 4.4e: profil posla je izmijenjen korisnikovom gestom. Sluša ga <c>MainViewModel</c> da označi
    /// projekt prljavim — isti razlog i obrazac kao <see cref="NestingLayoutChanged"/>. <c>LoadDocument</c>
    /// ga ne okida (učitavanje nije izmjena).
    /// </summary>
    public event EventHandler? NestingProfileChanged;

    /// <summary>
    /// Dokument je učitan (otvaranje projekta, Undo, Redo) — javlja se NAKON što je stanje cjelovito, a prije
    /// reobrade. Za prikaze koji opisuju prijašnje stanje (npr. skočni status rasporeda) i trebaju ga zaboraviti.
    /// </summary>
    public event EventHandler? DocumentLoaded;

    public void LoadDocument(ProjectDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        document = Inostvor.Core.Services.PartMachineMigration.Apply(document); // ADR-033: stari projekt → Part.Machine iz Document.Machine

        IsLoadingDocument = true;
        try
        {
            ProjectName = document.Name;

            _dxfSources.Clear();
            _dxfSources.AddRange(document.DxfSources);

            Parts.Clear();
            foreach (var part in document.Parts)
            {
                Parts.Add(NewItem(part));
            }

            Sheets.Clear();
            foreach (var sheet in document.Sheets)
            {
                Sheets.Add(sheet);
            }

            // N2b-1: bez ovoga je raspored bio MRTVO POLJE — `ProjectDocument.NestingLayout` je postojao, ali ga
            // `ToDocument()` nije pisao ni `LoadDocument()` čitao, pa bi se svaki raspored tiho izgubio pri
            // spremanju. Ne okida `NestingLayoutChanged`: učitavanje nije korisnikova izmjena.
            _nestingLayout = document.NestingLayout;

            // N5.2b-1: profil je dio stanja posla, ne izvedeni podatak — bez zadržavanja bi automatski
            // raspored morao izmišljati razmak i dopuštene rotacije.
            NestingProfile = document.NestingProfile;

            SelectedPart = Parts.Count > 0 ? Parts[0] : null;
        }
        finally
        {
            // `finally`, ne obična dodjela: iznimka usred prekrajanja ne smije ostaviti posao trajno
            // „u učitavanju" — inače bi svaka sljedeća promjena tiho prestala osvježavati sučelje.
            IsLoadingDocument = false;
        }

        DocumentLoaded?.Invoke(this, EventArgs.Empty);

        // IZVAN zastavice i NAMJERNO zadnje: dokument je sada cjelovit, pa `Reprocessed` nosi završnu obnovu.
        RearrangeRequiredPieces = 0;
        _reprocessingAfterLoad = true;
        try
        {
            Reprocess();
        }
        finally
        {
            _reprocessingAfterLoad = false;
        }
    }

    /// <summary>
    /// Pokreće backend obradu posla i UPISUJE rezultate po dijelu (živi status) + gradi izvještaj.
    /// Jedino mjesto gdje UI dodiruje CAM — sve ostalo čita gotove rezultate.
    /// </summary>
    /// <summary>Javlja se nakon svake reobrade (npr. da canvas osvježi prikaz odabranog dijela).</summary>
    public event EventHandler? Reprocessed;

    /// <summary>
    /// Nalaz 10.2c — dokument je izmijenjen, ali reobrada NIJE potrebna. Danas to javlja samo rotacija
    /// pripreme (ADR-035 P2): ona je placement-invariant za Job pipeline, pa se namjerno ne reobrađuje —
    /// inače bi svaki klik srušio <c>SinglePartViewModel</c> i s njim efemerno „putanja napravljena".
    ///
    /// Postoji zato što <c>UndoCoordinator</c> mora vidjeti i takvu izmjenu da bi joj dao korak povijesti,
    /// a <c>SinglePartPanel</c> nema (ni ne smije imati) referencu na koordinator — obje strane imaju
    /// JobViewModel, pa ide ovuda. Reobrada se NE pokreće.
    /// </summary>
    public event EventHandler? EditedWithoutReprocess;

    /// <summary>Javlja izmjenu dokumenta koja ne traži reobradu (vidi <see cref="EditedWithoutReprocess"/>).</summary>
    internal void NotifyEditedWithoutReprocess(string? description = null)
    {
        _pendingEditDescription = description;
        EditedWithoutReprocess?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// IME KORISNIČKE GESTE za sljedeći korak povijesti („Zakretanje 90° ulijevo", „Uklanjanje 3 s lima"…).
    ///
    /// <para>Postoji zato što <c>UndoCoordinator</c> snima GENERIČKI — na signal „nešto se promijenilo" — pa
    /// po prirodi ne zna ŠTO je operater učinio. Bez ovoga svaki korak nosi isti natpis „Izmjena projekta",
    /// a tooltip nad ↶ ne može reći što će se poništiti.</para>
    ///
    /// <para>Prenosi se poljem, a ne argumentom događaja, da <c>EditedWithoutReprocess</c> ostane
    /// <c>EventHandler</c> kakav jest — mijenjanje njegova potpisa diralo bi javni ugovor zbog čistog
    /// prikaza. Vrijednost se POTROŠI pri čitanju, pa ne može procuriti u sljedeći, nepovezani korak.</para>
    /// </summary>
    private string? _pendingEditDescription;

    internal string? ConsumePendingEditDescription()
    {
        var description = _pendingEditDescription;
        _pendingEditDescription = null;
        return description;
    }

    public void Reprocess()
    {
        if (_reprocessing || _suspendReprocess)
        {
            return; // rekurzivna reobrada (ApplyTechnology) ili batch klasifikacija (ClassifyImportedParts)
        }

        _reprocessing = true;
        try
        {
            var document = ToDocument(new ProjectDocument { Name = ProjectName });
            var job = _jobProcessor.Process(document);

            var byPartId = job.Parts.ToDictionary(p => p.Part.Id, p => p.Result);
            foreach (var item in Parts)
            {
                item.SetResult(byPartId.TryGetValue(item.Id, out var result) ? result : null);
            }

            Report = _reportBuilder.Build(new ReportContext
            {
                Scope = ReportScope.Job,
                Project = document,
                Job = job,
            });
        }
        finally
        {
            _reprocessing = false;
        }

        // Izmjena dijela (materijal, debljina, stroj) koja ga razilazi s limom skida ga s lima PRIJE `Reprocessed`:
        // tako `UndoCoordinator` snima izmjenu dijela i uklanjanje kao JEDAN korak. Učitavanje (otvaranje, Undo,
        // Redo) ništa ne uklanja — dokument je tada već konzistentan kakav je spremljen.
        if (!_reprocessingAfterLoad)
        {
            RemoveIncompatiblePlacements();
        }

        Reprocessed?.Invoke(this, EventArgs.Empty);
    }

    private bool _reprocessingAfterLoad;

    /// <summary>
    /// Koliko je komada zadnjim izmjenama skinuto s limova jer dio više ne pripada limu (materijal, debljina ili
    /// stroj). Veće od nule = „POTREBNO PRESLAGIVANJE". NE sprema se u projekt; briše se pri učitavanju
    /// dokumenta i kad korisnik uspješno ponovno presloži.
    /// </summary>
    public int RearrangeRequiredPieces { get; internal set; }

    private void RemoveIncompatiblePlacements()
    {
        var result = SheetCompatibility.RemoveIncompatible(
            _nestingLayout,
            [.. Parts.Select(p => p.Part)],
            [.. Sheets]);

        if (result.RemovedPieces == 0)
        {
            return;
        }

        RearrangeRequiredPieces += result.RemovedPieces;
        NestingLayout = result.Layout;   // okida NestingLayoutChanged → projekt je izmijenjen
    }

    private PartItemViewModel AddPart(Part part)
    {
        var item = AddPartCore(part);
        Reprocess();
        return item;
    }

    private PartItemViewModel AddPartCore(Part part)
    {
        var item = NewItem(part);
        Parts.Add(item);
        SelectedPart = item;
        return item;
    }

    private PartItemViewModel NewItem(Part part)
    {
        // Za oblik: dohvati template iz kataloga (uredive dimenzije + validacija u Properties, ADR-017).
        var shapeTemplate = part.Source.Kind == PartSourceKind.Shape
            ? _shapeCatalog.Find(part.Source.ShapeTemplateId)
            : null;

        var item = new PartItemViewModel(
            part, _stageResolver, _ => Reprocess(), shapeTemplate,
            technologiesProvider: () => _technologies.GetAll(), // živi popis (ADR-025)
            applyTechnology: ApplyTechnology,                    // primjena na taj dio → reobrada
            machinesProvider: () => _machines?.GetAll() ?? [])   // ADR-033: biblioteka strojeva za birač
        {
            TechnologyName = ResolveTechnologyName(part.TechnologyId),
            SourceCheck = CheckSource,
        };
        item.SourceState = _sourceStates.GetValueOrDefault(part.Id, SourceChangeState.Unknown);
        return item;
    }

    private string ResolveTechnologyName(Guid technologyId)
    {
        if (technologyId == Guid.Empty)
        {
            return "—";
        }

        foreach (var entry in _technologies.GetAll())
        {
            if (entry.Id == technologyId)
            {
                return entry.Name;
            }
        }

        return "—";
    }

    private void PruneDxfSources()
    {
        var used = Parts
            .Where(p => p.Part.Source.Kind == PartSourceKind.Dxf)
            .Select(p => p.Part.Source.DxfSourceId)
            .ToHashSet();

        _dxfSources.RemoveAll(s => !used.Contains(s.Id));
    }
}
