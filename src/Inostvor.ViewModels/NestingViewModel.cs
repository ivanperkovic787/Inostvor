using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;
using Inostvor.Sdk.Post;

namespace Inostvor.ViewModels;

/// <summary>
/// Hrvatska množina: 1 → jednina, 2–4 → prvi oblik množine, 5+ → drugi. Iznimka su 11–14, koji uvijek idu u
/// „mnogo" bez obzira na zadnju znamenku (11 grupa, a ne „11 grupa" po pravilu za 1). Bez ovoga sučelje piše
/// „2 grupa", što nije hrvatski.
/// </summary>
internal static class CroatianPlural
{
    public static string Of(int count, string one, string few, string many)
    {
        if (count % 100 is >= 11 and <= 14)
        {
            return many;
        }

        return (count % 10) switch
        {
            1 => one,
            2 or 3 or 4 => few,
            _ => many,
        };
    }
}

/// <summary>
/// Jedna pozicija u Nesting modu. Omata postojeći <see cref="PartItemViewModel"/> — naziv, količina i
/// pregled se NE grade ponovno, nego se koristi isti model kao u galeriji i stablu.
/// </summary>
public sealed class NestingPartViewModel
{
    public required PartItemViewModel Item { get; init; }

    /// <summary>Što nedostaje da bi pozicija ušla u grupu. Prazno = klasificirana.</summary>
    public string Reason { get; init; } = "";

    /// <summary>
    /// Klasificirana pozicija se crta kao i dosad (s ispunom); neklasificirana samo obrisom — odluka
    /// korisnika: nedefinirane pozicije se VIDE, ali se moraju razlikovati.
    /// </summary>
    public bool IsClassified => Reason.Length == 0;

    /// <summary>Količina s mjernom jedinicom — gol broj u stupcu ne kaže čega je toliko.</summary>
    public string QuantityLabel => string.Create(CultureInfo.InvariantCulture, $"{Item.QuantityValue} kom");

    /// <summary>
    /// Ima li pozicija uopće geometriju — POSTOJEĆE svojstvo dijela (ADR-021), ne nova definicija.
    /// Klasifikacija (stroj/materijal/debljina) geometriju NE traži, pa klasificirana pozicija može biti
    /// prazna, a takva u procjenu površine ne može ništa dodati.
    /// </summary>
    public bool HasGeometry => Item.HasGeometry;

    /// <summary>
    /// Površina GABARITA puta količina. [mm²] Isti izvor koji već hrani <c>FootprintLabel</c> u Properties.
    /// Rotacija iz Single Parta se NE uzima u obzir — za orijentacijsku brojku to nije bitno, a uvođenje
    /// rotiranog okvira ovdje značilo bi drugu definiciju gabarita nego drugdje u sučelju.
    /// </summary>
    public double FootprintAreaMm2 => HasGeometry
        ? Item.PreviewScene.Bounds.Width * Item.PreviewScene.Bounds.Height * Item.QuantityValue
        : 0.0;
}

/// <summary>
/// N2b-2: jedan KOMAD postavljen na lim. Omata domenski <see cref="Placement"/> i dodaje dvije izvedene
/// oznake koje se ne spremaju jer su čista posljedica trenutnog rasporeda.
///
/// KOLIZIJA JE GABARITNA (AABB), ne stvarnog oblika — odluka Ivana. Za konkavne pozicije to daje LAŽNE
/// UZBUNE: dvije vilice lijepo uklopljene jedna u drugu bit će označene kao sudar iako se metal ne dodiruje.
/// Prihvatljivo jer oznaka ništa ne brani i ne dira G-kod; true-shape se NE uvodi.
/// </summary>
public sealed class PlacedPartViewModel
{
    public required Placement Placement { get; init; }

    public required PartItemViewModel Item { get; init; }

    /// <summary>Gabarit se preklapa s gabaritom druge postavljene pozicije.</summary>
    public required bool HasCollision { get; init; }

    /// <summary>Gabarit nije cijeli unutar lima.</summary>
    public required bool IsOutsideSheet { get; init; }

    /// <summary>
    /// N3: redni broj rezanja na ovom limu, <c>1..N</c>. IZVEDEN iz položaja u <c>NestedSheet.Placements</c> —
    /// ta lista JE autoritet redoslijeda, pa se broj nigdje ne sprema. Dodavanje <c>Placement.Order</c> bi
    /// značilo drugi izvor iste istine, a to je greška koju je ovaj projekt već platio dvaput (kopirane
    /// dimenzije lima u N2c, zastarjeli gabarit u N2b-2).
    /// </summary>
    public required int CutOrder { get; init; }

    public bool HasProblem => HasCollision || IsOutsideSheet;

    /// <summary>
    /// S1: metal je bliži drugom komadu od razmaka profila (<c>d &lt; S − 0,1 mm</c>, točna udaljenost), a ne dodiruje ga.
    /// UPOZORENJE, ne problem: NE ulazi u <see cref="HasProblem"/> ni u spremnost G-koda. Par u koliziji se ne mjeri —
    /// crveno ima prednost (odluka <c>S1-ODLUKA-OZNAKA-RAZMAKA.md</c>).
    /// </summary>
    public bool HasSpacingViolation { get; init; }

    /// <summary>N5.11 M3: zaključan komad — automatski raspoređivači ga ne miču (ručno povlačenje je dopušteno).</summary>
    public bool IsLocked => Placement.LockedByUser;
}

/// <summary>
/// N2b-1: jedna pozicija u traci ispod otvorenog lima. Nosi isti <see cref="PartItemViewModel"/> kao popis i
/// galerija — sličica, naziv i boja dolaze iz istog izvora, pa su pozicija u popisu, u traci i (od N2b-2) na
/// limu vizualno ista stvar.
/// </summary>
public sealed class SheetStripItemViewModel
{
    public required PartItemViewModel Item { get; init; }

    /// <summary>Koliko komada te pozicije posao traži.</summary>
    public required int Required { get; init; }

    /// <summary>
    /// Koliko ih je postavljeno — kroz SVE limove te grupe, ne samo kroz otvoreni. Operatera zanima koliko mu
    /// je još ostalo. Do N2b-2 je uvijek 0: placementa nema.
    /// </summary>
    public required int Placed { get; init; }

    /// <summary>„8/0" — traženo / postavljeno (Lantek obrazac).</summary>
    public string CountLabel => string.Create(CultureInfo.InvariantCulture, $"{Required}/{Placed}");

    /// <summary>Sve postavljeno — pozicija je „gotova" za ovaj raspored.</summary>
    public bool IsComplete => Placed >= Required && Required > 0;
}

/// <summary>
/// Proizvodna grupa u prikazu: naslov, ukupna količina, pozicije, i procjena potrebne površine lima.
///
/// PROCJENA POVRŠINE (N2a) je ISKLJUČIVO izvedeni UI podatak. Ne sprema se u dokument, ne ulazi u
/// <see cref="NestingLayout"/>, ne određuje broj ni dimenzije limova i ne koristi se za iskorištenje ni
/// obračun. Služi jednom: da operater prije dodavanja lima ima osjećaj veličine.
///
/// ZAŠTO NIJE TOČNA, i zašto je to u redu: zbroj gabarita precjenjuje konkavne dijelove (u okviru vilice ima
/// više praznog nego materijala, a dobar nesting te šupljine popunjava) i podcjenjuje zbog razmaka, ruba lima
/// i ostatka trake. Koja sila prevlada ovisi o obliku, pa brojka nije ni donja ni gornja granica — zato
/// natpis nosi „~" i ne tvrdi smjer. Ispravak je jeftin: ako ne stane, operater doda lim.
/// </summary>
public sealed class NestingGroupViewModel
{
    public required string Title { get; init; }

    public required int TotalQuantity { get; init; }

    public required IReadOnlyList<NestingPartViewModel> Parts { get; init; }

    /// <summary>
    /// Identitet grupe — POSTOJEĆI <see cref="ManufacturingGroupKey"/>, record s vrijednosnom jednakošću.
    /// Nema novog „GroupId": grupa već ima stabilan identitet i UI koncept ne treba postati domena.
    /// </summary>
    public required ManufacturingGroupKey Key { get; init; }

    /// <summary>Materijal grupe — lim koji joj može poslužiti mora imati isti.</summary>
    public string Material => Key.Material;

    /// <summary>Debljina grupe. [mm]</summary>
    public double ThicknessMm => Key.ThicknessMm;

    /// <summary>
    /// Limovi iz zalihe koji odgovaraju materijalu i debljini ove grupe. Lim NEMA stroj, pa dvije grupe koje
    /// se razlikuju samo po stroju vide ISTE limove — to je namjerno: lim je sirovina, a ne resurs stroja.
    /// </summary>
    public required IReadOnlyList<SheetStock> Sheets { get; init; }

    /// <summary>
    /// A1: potrošnja zaliha OVE grupe, izvedena kroz <see cref="StockConsumption"/> — isti izračun koji čita i
    /// Manufacturing Report. Prazno kad grupa nema limova.
    /// </summary>
    public required IReadOnlyList<StockUsage> StockUsage { get; init; }

    /// <summary>
    /// Raspored traži više limova nego što ih zaliha ima. NALAZ, ne greška: ništa nije obrisano, blokirano ni
    /// preuređeno — operater sam odlučuje hoće li dodati limove ili maknuti komade.
    ///
    /// Grupa je označena ako je BILO KOJA njezina zaliha prekoračena. Zaliha je zajednička s drugim strojnim
    /// grupama (<see cref="SharedNote"/>), pa prekoračenje može doći i od lima otvorenog u susjednoj grupi —
    /// to je i razlog zašto se broji po zalihi, a ne po grupi.
    /// </summary>
    public bool HasStockWarning => StockUsage.Any(u => u.IsOverConsumed);

    /// <summary>Prazno kad je zaliha dostatna; inače „Raspored traži 3, na zalihi 1".</summary>
    public string StockWarning
    {
        get
        {
            var over = StockUsage.Where(u => u.IsOverConsumed).ToList();
            if (over.Count == 0)
            {
                return "";
            }

            var required = over.Sum(u => u.Materialized);
            var available = over.Sum(u => u.Available);

            return string.Create(CultureInfo.InvariantCulture,
                $"Raspored traži {required} {CroatianPlural.Of(required, "lim", "lima", "limova")}, na zalihi {available}");
        }
    }

    /// <summary>Procjena potrebne površine. [m²] Vidi napomenu na tipu — orijentacija, ne odluka.</summary>
    public double RequiredAreaM2 => Parts.Sum(p => p.FootprintAreaMm2) / 1_000_000.0;

    /// <summary>Koliko pozicija u grupi nema geometriju i zato ne ulazi u procjenu.</summary>
    public int PartsWithoutGeometry => Parts.Count(p => !p.HasGeometry);

    /// <summary>
    /// Ukupna površina dodanih limova. [m²] Limovi neograničene količine (<c>Quantity == 0</c>) se ne
    /// zbrajaju — vidi <see cref="HasUnlimitedSheet"/>.
    /// </summary>
    public double AvailableAreaM2 =>
        Sheets.Sum(s => s.Width * s.Height * Math.Max(0, s.Quantity)) / 1_000_000.0;

    /// <summary><c>SheetStock.Quantity == 0</c> znači neograničeno — tada zbroj površine nema smisla.</summary>
    public bool HasUnlimitedSheet => Sheets.Any(s => s.Quantity <= 0);

    public bool HasSheets => Sheets.Count > 0;

    /// <summary>
    /// Koliko DRUGIH grupa vidi istu zalihu (razlikuju se samo po stroju). Lim nema stroj, pa je zaliha
    /// zajednička — a bez ove brojke prikaz je lagao: svaka grupa je ispisivala punu zalihu kao svoju, pa je
    /// dva lima izgledalo kao četiri.
    /// </summary>
    public required int SharingGroups { get; init; }

    /// <summary>Prazno kad grupa ne dijeli zalihu ni s kim.</summary>
    public string SharedNote => SharingGroups <= 0
        ? ""
        : string.Create(CultureInfo.InvariantCulture,
            $"dijeli se s još {SharingGroups} {CroatianPlural.Of(SharingGroups, "grupom", "grupe", "grupa")}");

    /// <summary>„~3.20 m²", ili „—" kad nijedna pozicija nema geometriju.</summary>
    public string RequiredAreaLabel => Parts.Any(p => p.HasGeometry)
        ? string.Create(CultureInfo.InvariantCulture, $"Potrebno ~{RequiredAreaM2:0.00} m²")
        : "—";

    /// <summary>Prazno kad su sve pozicije s geometrijom — inače kaže koliko ih je izvan procjene.</summary>
    public string GeometryNote => PartsWithoutGeometry == 0
        ? ""
        : string.Create(CultureInfo.InvariantCulture,
            $"{PartsWithoutGeometry} {CroatianPlural.Of(PartsWithoutGeometry, "pozicija", "pozicije", "pozicija")} bez geometrije nije uračunato");

    /// <summary>
    /// Ukupan broj FIZIČKIH limova. Jedan <see cref="SheetStock"/> je jedan unos u zalihu i može nositi više
    /// komada (<c>Quantity</c>) — operater koji upiše „2" dodao je dva lima, ne jedan. Brojanje ZAPISA umjesto
    /// komada bilo je kvar u prvoj verziji N2a: površina je bila točna, a broj nije.
    /// </summary>
    public int SheetPieces => Sheets.Sum(s => Math.Max(0, s.Quantity));

    /// <summary>
    /// „Zaliha 4.00 m² (2 lima)", ili poruka o neograničenoj zalihi.
    ///
    /// NAMJERNO „Zaliha", a ne „Dodano": lim je sirovina bez stroja, pa istu zalihu vide SVE grupe istog
    /// materijala i debljine. „Dodano" je zvučalo kao „dodano ovoj grupi" — dva lima vidljiva u dvije grupe
    /// čitala su se kao četiri. Koliko ih grupa dijeli kaže <see cref="SharedNote"/>.
    /// </summary>
    public string AvailableAreaLabel
    {
        get
        {
            if (Sheets.Count == 0)
            {
                return "Nema limova u zalihi";
            }

            // Neograničena zaliha: ni površina ni broj komada nemaju vrijednost, pa se ne izmišljaju.
            if (HasUnlimitedSheet)
            {
                return "Zaliha: neograničena";
            }

            var pieces = string.Create(CultureInfo.InvariantCulture,
                $"{SheetPieces} {CroatianPlural.Of(SheetPieces, "lim", "lima", "limova")}");

            return string.Create(CultureInfo.InvariantCulture, $"Zaliha {AvailableAreaM2:0.00} m² ({pieces})");
        }
    }
}

/// <summary>
/// Nesting N1 — prikaz posla grupiranog po `Stroj · Materijal · Debljina` (Manufacturing Group).
///
/// OPSEG (N1 + N2a): prikaz grupa, procjena potrebne površine i dodavanje limova u zalihu. Nema algoritma
/// slaganja, ne zove se <c>INestingService</c>, ne dira se <c>SheetProgram</c>, CAM ni postprocesor.
/// RASPORED (placement) dolazi u N2b — do tada lim postoji kao sirovina, ali na njemu ništa ne stoji.
///
/// Osvježavanje ide kroz POSTOJEĆI signal: svaka izmjena klasifikacije (Properties, Single Part) prolazi
/// kroz <c>PartItemViewModel.Edit</c> → <c>JobViewModel.Reprocess</c> → <see cref="JobViewModel.Reprocessed"/>.
/// Ne uvodi se novi notification lanac — u ovoj je sesiji izostala notifikacija šest puta bila uzrok kvara,
/// pa se vežemo na signal koji već postoji i koji se već koristi na istom mjestu (SinglePartPanel).
/// </summary>
public sealed partial class NestingViewModel : ObservableObject
{
    private readonly JobViewModel _job;
    private readonly ISheetDialog? _sheetDialog;   // N2a; null = nema UI za dodavanje (testovi, headless)

    // N4: put od lima do G-koda. Svi su neobavezni — bez njih gate i dalje radi i daje razlog, samo se ne može
    // generirati. Tako headless testovi i dalje grade VM s jednim argumentom.
    private readonly ISheetProgramComposer? _composer;
    private readonly IPostProcessorCatalog? _postCatalog;
    private readonly IFileSaveService? _fileSave;
    private readonly IGCodeViewer? _gcodeViewer;
    private readonly Func<string> _jobName;

    /// <summary>N4c: strategije redoslijeda komada. <c>null</c> = birač se ne nudi (headless).</summary>
    private readonly ISheetCutOrderStrategyProvider? _cutOrder;

    /// <summary>N5.2b: raspoređivač otvorenog lima. <c>null</c> → naredba je nedostupna.</summary>
    private readonly ISheetArrangeStrategyProvider? _arrange;

    /// <summary>
    /// N5.4: producent NFP skupa. Koristi se SAMO kad je razriješena <see cref="INfpSheetArrangeStrategy"/>;
    /// Row ga ne vidi. <c>null</c> uz NFP strategiju je nedosljedna DI konfiguracija (iznimka).
    /// </summary>
    private readonly PreparedNfpSetBuilder? _nfpBuilder;

    /// <summary>
    /// N5.4: prebacivanje napretka i poruke prekida na UI dretvu. <c>null</c> (headless, stari testovi) →
    /// napredak se ne javlja; terminalni status ionako postavlja VM nakon <c>await</c>, na UI dretvi.
    /// </summary>
    private readonly IDispatcherService? _dispatcher;

    public NestingViewModel(
        JobViewModel job,
        ISheetDialog? sheetDialog = null,
        ISheetProgramComposer? composer = null,
        IPostProcessorCatalog? postCatalog = null,
        IFileSaveService? fileSave = null,
        IGCodeViewer? gcodeViewer = null,
        Func<string>? jobName = null,
        ISheetCutOrderStrategyProvider? cutOrder = null,
        ISheetArrangeStrategyProvider? arrange = null,
        PreparedNfpSetBuilder? nfpBuilder = null,
        IDispatcherService? dispatcher = null)
    {
        ArgumentNullException.ThrowIfNull(job);
        _job = job;
        _arrange = arrange;
        _nfpBuilder = nfpBuilder;
        _dispatcher = dispatcher;
        _sheetDialog = sheetDialog;
        _composer = composer;
        _postCatalog = postCatalog;
        _fileSave = fileSave;
        _gcodeViewer = gcodeViewer;
        _jobName = jobName ?? (() => "");
        _cutOrder = cutOrder;

        // `Reprocessed` se javlja NAKON što je `LoadDocument` gotov, pa je on nositelj završne obnove i ne
        // gejta se. Kolekcijske obavijesti se gejtaju: tijekom učitavanja opisuju međustanje, ne stvarnost.
        _job.Reprocessed += (_, _) => Refresh();          // promjena klasifikacije bilo gdje
        _job.PartGeometryReplaced += (_, partId) => ReconcileAfterGeometryReplaced(partId);
        _job.Parts.CollectionChanged += (_, _) => RefreshUnlessLoading(); // uvoz/brisanje pozicije
        _job.Sheets.CollectionChanged += (_, _) => RefreshUnlessLoading();

        // Undo/Redo (i otvaranje projekta) učitavaju dokument: poruka skočnog statusa opisuje stanje koje više ne
        // postoji, pa se briše. Nije korak povijesti — samo posljedica učitavanja. Dok raspored traje, poruku vodi
        // operacija (njezin rezultat ionako postaje „Stale").
        _job.DocumentLoaded += (_, _) =>
        {
            if (!IsArranging)
            {
                ArrangeStatus = "";
            }

            OnPropertyChanged(nameof(PartInHoleEnabled));   // ADR-049: profil se mogao vratiti Undo-om
            RaiseRotationFlags();
            PlaceInHolesCommand.NotifyCanExecuteChanged();
        };

        // N5.11 M4: zajednički „Prekini" prati obje generirane naredbe za prekid.
        AutoArrangeCancelCommand.CanExecuteChanged += (_, _) => CancelArrangeCommand.NotifyCanExecuteChanged();
        ArrangeSelectionCancelCommand.CanExecuteChanged += (_, _) => CancelArrangeCommand.NotifyCanExecuteChanged();
        ArrangeAllCancelCommand.CanExecuteChanged += (_, _) => CancelArrangeCommand.NotifyCanExecuteChanged();
        FillCancelCommand.CanExecuteChanged += (_, _) => CancelArrangeCommand.NotifyCanExecuteChanged();   // N6.1
        FillOpenGroupCancelCommand.CanExecuteChanged += (_, _) => CancelArrangeCommand.NotifyCanExecuteChanged();   // N6.1 §13

        Refresh();
    }

    /// <summary>
    /// Obnova SAMO nad cjelovitim stanjem posla.
    ///
    /// <para>Izmjereni kvar: <c>LoadDocument</c> kreće s <c>Parts.Clear()</c>, pa je prva obavijest koja stigne
    /// „posao nema nijednu poziciju". <see cref="Refresh"/> bi tada izgradio NULA grupa, zaključio da je grupa
    /// otvorenog lima nestala i pozvao <c>CloseSheet()</c>. Kasnije obavijesti vrate grupe, ali lim više nitko
    /// ne otvara — pa je svaki Undo/Redo nad otvorenim limom završavao na popisu grupa.</para>
    ///
    /// <para>Ovdje se NE izmišlja pravilo tipa „prazne pozicije ne zatvaraju lim": prazan posao i posao u
    /// prekrajanju dvije su različite stvari i <see cref="Refresh"/> ih ne smije brkati. Razlikuje ih
    /// <see cref="JobViewModel.IsLoadingDocument"/>, koji zna je li riječ o stvarnom stanju ili o međukoraku.</para>
    /// </summary>
    private void RefreshUnlessLoading()
    {
        if (_job.IsLoadingDocument)
        {
            return;
        }

        Refresh();
    }

    /// <summary>Grupe koje SMIJU na isti lim.</summary>
    public ObservableCollection<NestingGroupViewModel> Groups { get; } = [];

    /// <summary>
    /// Pozicije koje ne mogu ni u jednu grupu. NE skrivaju se — operater mora vidjeti zašto mu pozicija
    /// nedostaje na limu, umjesto da je tiho nema.
    /// </summary>
    public ObservableCollection<NestingPartViewModel> Unclassified { get; } = [];

    /// <summary>
    /// Zaliha limova. Lim je SIROVINA (materijal, debljina, dimenzije) i NEMA stroj — koji ga stroj reže
    /// određuju pozicije koje na njega stanu, a jednostrojnost je već zajamčena ključem grupe.
    ///
    /// Zbirni popis, deterministički poredan. Nakon uklanjanja panela „LIMOVI" (odluka: limovi se ionako vide
    /// u svojoj grupi, pa je zaseban popis bio drugi prikaz istog) više se ne iscrtava u cjelini — ostaje kao
    /// jedina projekcija cijele zalihe na razini Nestinga i kao stabilan ulaz za buduće korake.
    /// </summary>
    public ObservableCollection<SheetStock> Sheets { get; } = [];

    /// <summary>Ima li posao ijednu poziciju koja se ne može nestati — za prikaz odjeljka s razlozima.</summary>
    public bool HasUnclassified => Unclassified.Count > 0;

    public bool HasGroups => Groups.Count > 0;

    /// <summary>Ponovno izgradi prikaz iz trenutnog stanja posla. Čita, ne mijenja.</summary>
    public void Refresh() => RefreshCore(false);

    /// <summary>
    /// Isto kao <see cref="Refresh"/>. <paramref name="otvoriLimNakon"/> = pozivatelj ODMAH nakon ovoga otvara lim
    /// (<see cref="OpenSheetById"/>), koji sam ponovno gradi traku i izvedeno stanje lima — pa se ovdje ta dva koraka
    /// ne rade dvaput (inače se kolizije, razmaci i gate računaju za isti raspored dvaput). Ako pozivatelj lim ne uspije
    /// otvoriti, dužan je sam pozvati <see cref="RebuildOpenSheetView"/>.
    /// </summary>
    private void RefreshCore(bool otvoriLimNakon)
    {
        // N5.4 4.4e: izbor raspoređivača živi u profilu posla — Undo i otvaranje projekta ga mijenjaju
        // kroz LoadDocument, pa se birač mora osvježiti ovdje, na istom signalu kao sve ostalo.
        OnPropertyChanged(nameof(SelectedArrangeStrategyId));
        RaiseStrategyFlags();

        // Indeks Part.Id → PartItemViewModel: grupiranje radi nad domenskim `Part`-om (čista Core logika),
        // a prikaz treba ŽIVI VM (naziv, količina, pregled). Bez indeksa bi ovo bilo O(n²) po poziciji.
        var items = _job.Parts.ToDictionary(p => p.Part.Id);
        var grouping = ManufacturingGrouping.From([.. _job.Parts.Select(p => p.Part)]);

        // Koliko grupa dijeli istu zalihu = koliko ih ima isti materijal i debljinu (razlikuju se samo po
        // stroju). Lim nema stroj, pa je zaliha zajednička — i to se MORA vidjeti, inače svaka grupa ispisuje
        // punu zalihu kao svoju i dva lima izgledaju kao četiri.
        var sharing = grouping.Groups
            .GroupBy(g => (g.Key.Material, g.Key.ThicknessMm))
            .ToDictionary(g => g.Key, g => g.Count());

        // A1: potrošnja se računa JEDNOM po obnovi, iz jedinog autoriteta, pa se dijeli grupama. Da svaka
        // grupa broji sama, dvije grupe koje dijele istu zalihu mogle bi se raziću u odgovoru o njoj.
        var usage = StockConsumption.Evaluate(_job.NestingLayout, [.. _job.Sheets])
            .ToDictionary(u => u.StockId);

        Groups.Clear();
        foreach (var group in grouping.Groups)
        {
            var groupSheets = MatchingSheets(group.Key);
            Groups.Add(new NestingGroupViewModel
            {
                Title = ManufacturingGrouping.DisplayName(group),
                TotalQuantity = group.TotalQuantity,
                Key = group.Key,
                SharingGroups = sharing[(group.Key.Material, group.Key.ThicknessMm)] - 1,
                Sheets = groupSheets,
                StockUsage = [.. groupSheets
                    .Where(s => usage.ContainsKey(s.Id))
                    .Select(s => usage[s.Id])],
                Parts = [.. group.Parts
                    .Where(p => items.ContainsKey(p.Id))
                    .Select(p => new NestingPartViewModel { Item = items[p.Id] })],
            });
        }

        Unclassified.Clear();
        foreach (var unclassified in grouping.Unclassified)
        {
            if (items.TryGetValue(unclassified.Part.Id, out var item))
            {
                Unclassified.Add(new NestingPartViewModel { Item = item, Reason = unclassified.Reason });
            }
        }

        // Poredak PRIKAZA, ne poretka u dokumentu: `_job.Sheets` ostaje kako je unesen (to je ono što se
        // sprema), a panel „LIMOVI" slaže limove istim ključem kojim su složene i grupe — materijal, pa
        // debljina, istim `Ordinal` komparatorom kao `ManufacturingGrouping.From`. Bez toga se limovi istog
        // materijala razbacaju po redoslijedu unosa i panel se prestane poklapati s grupama iznad.
        // Lim nema stroj, pa ključ staje na debljini. LINQ je stabilan → unutar iste debljine ostaje
        // redoslijed unosa, što je predvidivo: zadnje dodani lim je zadnji u svojoj skupini.
        Sheets.Clear();
        foreach (var sheet in _job.Sheets
            .OrderBy(s => s.Material.Trim(), StringComparer.Ordinal)
            .ThenBy(s => s.ThicknessMm))
        {
            Sheets.Add(sheet);
        }

        // Otvoreni lim mora postojati u AKTUALNOM rasporedu, a njegova grupa u aktualnoj klasifikaciji.
        // Nakon otvaranja drugog projekta, ili nakon promjene stroja/materijala/debljine pozicija, jedno od
        // toga može nestati — canvas tada ne smije ostati na limu bez pokrića.
        var current = OpenSheet is { } open
            ? _job.NestingLayout?.Sheets.FirstOrDefault(s => s.Id == open.Id)
            : null;

        var sheetGone = OpenSheet is not null && current is null;
        var groupGone = OpenSheetGroupKey is { } key && !Groups.Any(g => g.Key == key);

        if (sheetGone || groupGone)
        {
            CloseSheet();
        }
        else
        {
            // BUG (nalaz Ivana: „undo ne radi kod zakretanja i zrcaljenja"). `OpenSheet` je KOPIJA lima koju
            // VM drži sam. Uređivanje je konzistentno jer `ReplaceSheet` piše i u raspored i u ovu kopiju, ali
            // Undo/Redo vraća SAMO raspored (`ApplyDocumentCore → LoadDocument`). Ovdje se dotad provjeravalo
            // samo POSTOJI li lim tog Id-a — a postojao je, Undo ga ne briše nego mu mijenja sadržaj. Provjera
            // je prolazila i canvas je nastavio crtati zastarjelu kopiju: rotacija, zrcaljenje, pomak,
            // redoslijed i nul-točka ostajali su na ekranu iako su u dokumentu već vraćeni.
            //
            // Zato se kopija OVDJE ponovno uzima iz rasporeda, koji je jedini autoritet. Pri običnom
            // uređivanju je to bez učinka: `NestedSheet` je record (strukturna jednakost), pa `OpenSheet`
            // dobiva jednaku vrijednost i `[ObservableProperty]` ne okida ništa.
            OpenSheet = current;

            // Klasifikacija/količine su se možda promijenile → osvježi brojke u traci i stanje na limu.
            if (!otvoriLimNakon)
            {
                RebuildOpenSheetView();
            }
        }

        OnPropertyChanged(nameof(HasUnclassified));
        OnPropertyChanged(nameof(HasGroups));
        OnPropertyChanged(nameof(Summary));
        NotifyRearrangeWarning();
    }

    /// <summary>Traka pozicija i izvedeno stanje otvorenog lima (kolizije, razmaci, gate, putanja) iz aktualnog rasporeda.</summary>
    private void RebuildOpenSheetView()
    {
        RebuildStrip();
        RebuildPlacements();
    }

    /// <summary>
    /// N2b-1: lim koji je trenutno OTVOREN na canvasu, ili <c>null</c> dok se gleda popis grupa. Varijanta A:
    /// canvas preuzima cijeli radni prostor, „← Natrag" vraća na popis.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOpenSheet))]
    [NotifyPropertyChangedFor(nameof(OpenSheetTitle))]
    [NotifyPropertyChangedFor(nameof(SheetPositionLabel))]
    [NotifyPropertyChangedFor(nameof(CanOpenPreviousSheet))]
    [NotifyPropertyChangedFor(nameof(CanOpenNextSheet))]
    private NestedSheet? _openSheet;

    public bool HasOpenSheet => OpenSheet is not null;

    /// <summary>Limovi iste grupe (stroj, materijal, debljina) kao otvoreni, redom iz rasporeda — za strelice prethodni/sljedeći lim.</summary>
    private List<NestedSheet> SiblingSheets()
        => OpenSheet is { } open ? SiblingSheetsOf(open) : [];

    /// <summary>Izdignut kad se otvori lim iz serije od više limova iste grupe — UI tada kratko „zatreperi" oznakom „Lim 1 / x".</summary>
    public event EventHandler? SheetSeriesOpened;

    private void AnnounceSheetSeries()
    {
        if (SiblingSheets().Count > 1)
        {
            SheetSeriesOpened?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Prvi lim (redni broj 1) grupe kojoj pripada <paramref name="sheet"/>; sam lim ako je jedini.</summary>
    private NestedSheet FirstSheetOfGroup(NestedSheet sheet)
        => SiblingSheetsOf(sheet) is { Count: > 0 } siblings ? siblings[0] : sheet;

    private List<NestedSheet> SiblingSheetsOf(NestedSheet open)
    {
        if (_job.NestingLayout is not { } layout)
        {
            return [];
        }

        var stock = _job.Sheets.FirstOrDefault(s => s.Id == open.SheetStockId);
        return
        [
            .. layout.Sheets.Where(s =>
            {
                if (s.MachineId != open.MachineId)
                {
                    return false;
                }

                var other = _job.Sheets.FirstOrDefault(x => x.Id == s.SheetStockId);
                return other is not null && stock is not null
                    && string.Equals(other.Material, stock.Material, StringComparison.Ordinal)
                    && other.ThicknessMm.Equals(stock.ThicknessMm);
            }),
        ];
    }

    /// <summary>„Lim 2 / 3" za otvoreni lim u njegovoj grupi; prazno dok lim nije otvoren.</summary>
    public string SheetPositionLabel
    {
        get
        {
            var siblings = SiblingSheets();
            var index = OpenSheet is { } open ? siblings.FindIndex(s => s.Id == open.Id) : -1;
            return index < 0 ? "" : string.Create(CultureInfo.InvariantCulture, $"Lim {index + 1} / {siblings.Count}");
        }
    }

    public bool CanOpenPreviousSheet => OpenSheet is { } open && SiblingSheets().FindIndex(s => s.Id == open.Id) > 0;

    public bool CanOpenNextSheet
    {
        get
        {
            var siblings = SiblingSheets();
            return OpenSheet is { } open && siblings.FindIndex(s => s.Id == open.Id) is var i && i >= 0 && i < siblings.Count - 1;
        }
    }

    /// <summary>Otvara prethodni lim iste grupe. <c>false</c> kad ga nema.</summary>
    public bool OpenPreviousSheet() => OpenSiblingSheet(-1);

    /// <summary>Otvara sljedeći lim iste grupe. <c>false</c> kad ga nema.</summary>
    public bool OpenNextSheet() => OpenSiblingSheet(+1);

    private bool OpenSiblingSheet(int step)
    {
        if (OpenSheet is not { } open)
        {
            return false;
        }

        var siblings = SiblingSheets();
        var index = siblings.FindIndex(s => s.Id == open.Id);
        var target = index + step;
        if (index < 0 || target < 0 || target >= siblings.Count)
        {
            return false;
        }

        OpenSheet = siblings[target];
        SetSelection(null);
        RebuildStrip();
        RebuildPlacements();
        return true;
    }

    /// <summary>
    /// Zaliha iz koje je otvoreni lim uzet. <c>null</c> za virtualni okvir ili ako je zaliha obrisana —
    /// tada se dimenzije ne mogu razriješiti i lim nema svojstva za uređivanje.
    /// </summary>
    public SheetStock? OpenSheetStock => OpenSheet is { } sheet
        ? _job.Sheets.FirstOrDefault(s => s.Id == sheet.SheetStockId)
        : null;

    /// <summary>
    /// Ploha otvorenog lima u koordinatama lima, razriješena iz ZALIHE (N2c). <c>null</c> kad zalihe nema —
    /// stanje je nevaljano i vidi se, umjesto da se prikrije zastarjelim brojkama.
    /// </summary>
    public Aabb? OpenSheetBounds
    {
        get
        {
            if (OpenSheet is not { } sheet)
            {
                return null;
            }

            return NestedSheetSize.Resolve(sheet, [.. _job.Sheets]) is { } size
                ? new Aabb(0, 0, size.Width, size.Height)
                : null;
        }
    }

    /// <summary>
    /// N2c: je li odabran LIM (klik na njegov rub). Odabir lima i odabir komada se isključuju — operater
    /// u svakom trenutku uređuje jedno ili drugo.
    /// </summary>
    public bool IsSheetSelected { get; private set; }

    /// <summary>
    /// Operater je kliknuo na rub lima. App sloj na ovo otvara svojstva — ViewModel ne zna za prozore.
    /// </summary>
    public event EventHandler? SheetPropertiesRequested;

    /// <summary>Naslov iznad canvasa: „Čelik · 5 mm · 2000 × 1000 mm". Prazno kad lim nije otvoren.</summary>
    public string OpenSheetTitle
    {
        get
        {
            if (OpenSheet is not { } sheet)
            {
                return "";
            }

            var stock = _job.Sheets.FirstOrDefault(s => s.Id == sheet.SheetStockId);
            if (stock is null)
            {
                return "Lim bez zalihe";   // nevaljano stanje se VIDI, ne prikriva starim dimenzijama
            }

            return string.Create(CultureInfo.InvariantCulture,
                $"{stock.Material} · {stock.ThicknessMm:0.#} mm · {stock.Width:0.#} × {stock.Height:0.#} mm");
        }
    }

    /// <summary>
    /// Grupa kojoj otvoreni lim pripada. Identitet je POSTOJEĆI <see cref="ManufacturingGroupKey"/> — lim
    /// nosi <c>MachineId</c>, materijal i debljina dolaze iz zalihe.
    /// </summary>
    public ManufacturingGroupKey? OpenSheetGroupKey { get; private set; }

    /// <summary>
    /// Pozicije grupe otvorenog lima — traka na dnu canvasa. Prazno dok lim nije otvoren.
    /// </summary>
    public ObservableCollection<SheetStripItemViewModel> OpenSheetParts { get; } = [];

    /// <summary>N2b-2: komadi postavljeni na OTVORENI lim, s izvedenim oznakama problema.</summary>
    public ObservableCollection<PlacedPartViewModel> OpenSheetPlacements { get; } = [];

    /// <summary>
    /// N2d: JEDINI AUTORITET za selekciju. Prije je to bio jedan <c>Guid?</c>, pa bi višestruki odabir tražio
    /// drugu, usporednu listu — dva izvora istine koji se prvom greškom raziđu. Zato je skup jedini stvarni
    /// podatak, a <see cref="SelectedPlacementId"/> i <see cref="HasSelectedPlacement"/> su IZVEDENI iz njega.
    /// </summary>
    private readonly HashSet<Guid> _selected = [];

    private Point2 _dragAnchor;                      // svjetska točka hvatišta u trenutku pritiska
    private Dictionary<Guid, Point2> _dragOrigins = []; // Placement.Position SVIH odabranih u trenutku pritiska
    private bool _dragging;

    // N2d: stanje geste između pritiska i otpuštanja. Pritisak ne odlučuje ništa osim hvata li grupu; sve
    // ostalo se zna tek na otpuštanju, pa se ovdje pamti kontekst pritiska.
    private Point2 _pressWorld;
    private double _pressEdgeTolerance;
    private double _bandThreshold;
    private bool _bandActive;

    private SelectionBandState? _selectionBand;

    /// <summary>
    /// Okvir selekcije dok se razvlači, ili <c>null</c>. Prikaz ga crta; ništa se ne odabire dok se okvir ne
    /// otpusti.
    /// </summary>
    public SelectionBandState? SelectionBand
    {
        get => _selectionBand;
        private set
        {
            if (!Equals(_selectionBand, value))
            {
                _selectionBand = value;
                OnPropertyChanged(nameof(SelectionBand));
            }
        }
    }

    /// <summary>
    /// Odabrani komadi na limu. Prazno = ništa nije odabrano. Tip je <see cref="IReadOnlySet{T}"/>, ne obična
    /// kolekcija: crtanje pita „je li OVAJ komad odabran" za svaki komad u svakoj obnovi scene, pa provjera
    /// mora biti izravna, a ne linearno pretraživanje.
    /// </summary>
    public IReadOnlySet<Guid> SelectedPlacementIds => _selected;

    /// <summary>
    /// Odabrani komad kad je odabran TOČNO JEDAN — inače <c>null</c>. Izvedeno iz <see cref="SelectedPlacementIds"/>,
    /// nikad zasebno stanje.
    /// </summary>
    public Guid? SelectedPlacementId => _selected.Count == 1 ? _selected.First() : null;

    public bool HasSelectedPlacement => _selected.Count > 0;

    /// <summary>
    /// Dio jedinog odabranog komada na limu (ulaz „Otvori u Single Part"); <c>null</c> kad nije odabran točno jedan.
    /// </summary>
    public Part? SelectedPlacementPart => SelectedPlacementId is { } id
        ? OpenSheetPlacements.FirstOrDefault(p => p.Placement.Id == id)?.Item.Part
        : null;

    public int SelectedPlacementCount => _selected.Count;

    /// <summary>
    /// Natpis gumba za uklanjanje. Brojka se pokazuje tek od dva komada (odluka Ivana): tada operater prije
    /// klika vidi koliko će ih nestati, a kod jednog bi „(1)" bio samo šum.
    /// </summary>
    public string RemoveSelectionLabel => _selected.Count > 1
        ? string.Create(CultureInfo.InvariantCulture, $"Ukloni s lima ({_selected.Count})")
        : "Ukloni s lima";

    /// <summary>
    /// JEDINO mjesto koje mijenja selekciju. Sve obavijesti idu odavde, pa se izvedena svojstva ne mogu
    /// razići sa skupom.
    /// </summary>
    private void SetSelection(IEnumerable<Guid>? ids)
    {
        var next = ids is null ? [] : new HashSet<Guid>(ids);
        if (_selected.SetEquals(next))
        {
            return;
        }

        _selected.Clear();
        _selected.UnionWith(next);

        OnPropertyChanged(nameof(SelectedPlacementIds));
        OnPropertyChanged(nameof(SelectedPlacementId));
        OnPropertyChanged(nameof(SelectedPlacementPart));
        OnPropertyChanged(nameof(HasSelectedPlacement));
        OnPropertyChanged(nameof(SelectedPlacementCount));
        OnPropertyChanged(nameof(RemoveSelectionLabel));

        // N3: može li se pomaknuti ovisi o TOME ŠTO je odabrano, pa granice moraju pratiti selekciju.
        NotifyOrderChanged();
    }

    /// <summary>
    /// N2b-2: stavi JEDAN komad pozicije na otvoreni lim.
    ///
    /// SMJEŠTAJ NIJE NESTING. Deterministično (N5.3): desno od geometrijskog sidra reda (najviši red, u njemu
    /// najdesniji komad), uz razmak iz profila, preskačući zauzeto; ako red nema mjesta, novi red iznad svega
    /// postavljenog — sve unutar korisne plohe (margina iz profila). Ako ni tamo ne stane, komad se SVEJEDNO
    /// postavlja i označava — dogovor je da izlazak označavamo, a ne branimo. Pravi raspored operater napravi
    /// povlačenjem ili automatskim raspoređivanjem (N5).
    /// </summary>
    public void PlaceOnOpenSheet(SheetStripItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (OpenSheet is not { } sheet || _job.NestingLayout is not { } layout)
        {
            return;
        }

        // GRANICA KOLIČINE: posao traži N komada i toliko ih se smije postaviti — ni jedan više. Bez ovoga je
        // brojka „N/M" bila samo informacija, pa je operater mogao naslagati 23 komada pozicije koja se traži
        // 12 puta; raspored bi tvrdio da treba rezati nešto što nitko nije naručio.
        if (item.Placed >= item.Required)
        {
            return;
        }

        // BUG (viđen u aplikaciji): geometrija dijela NE počinje nužno u (0,0) — DXF nosi svoje koordinate.
        // `Placement.Position` je TRANSLACIJA, pa dio završi na `Position + Bounds`, a ne na `Position`.
        // Prije se gabarit računao kao da dio počinje u ishodištu, pa su okvir za sudar i okvir za pogađanje
        // mišem stajali negdje drugdje nego sam dio: komadi uredno na limu prijavljivali su „izvan lima".
        //
        // Zato se cilja KUT GABARITA, a translacija se izvodi iz njega.
        var box = item.Item.PreviewScene.Bounds;
        var corner = NextFreeCorner(sheet, box.Width, box.Height);

        var placement = new Placement
        {
            PartId = item.Item.Part.Id,
            SheetId = sheet.Id,
            Position = new Point2(corner.X - box.MinX, corner.Y - box.MinY),
            BoundingBox = new Aabb(corner.X, corner.Y, corner.X + box.Width, corner.Y + box.Height),
        };

        // NAMJERNO bez automatskog odabira: pravilo „prvi klik označi, drugi vuče" mora vrijediti UVIJEK.
        // Da se postavljeni komad sam označi, prvi klik na njega odmah bi ga povukao, pa bi ista gesta
        // ponekad označavala a ponekad pomicala — upravo ono što je i bio problem.
        ReplaceSheet(
            layout,
            sheet with { Placements = [.. sheet.Placements, placement] },
            countsChanged: true,
            description: FormattableString.Invariant($"Postavljanje pozicije {item.Item.Part.Name}"));
    }

    /// <summary>
    /// Ukloni SVE odabrane komade s lima. Brojke u traci se time vraćaju.
    ///
    /// N2d: uklanjanje ide u JEDNOJ obnovi rasporeda, ne po komadu. Obnova po komadu značila bi N punih
    /// preslagivanja scene i trake za jednu korisničku radnju — isti uzrok trzanja koji je u N2b-2 riješen
    /// jednom obavijesti po promjeni.
    /// </summary>
    public void RemoveSelectedPlacement()
    {
        if (_selected.Count == 0 || OpenSheet is not { } sheet || _job.NestingLayout is not { } layout)
        {
            return;
        }

        ReplaceSheet(
            layout,
            sheet with { Placements = [.. sheet.Placements.Where(p => !_selected.Contains(p.Id))] },
            countsChanged: true,
            description: _selected.Count > 1
                ? FormattableString.Invariant($"Uklanjanje {_selected.Count} s lima")
                : "Uklanjanje s lima");

        SetSelection(null);
    }

    // ---- N4: G-kod za CIJELI LIM ---------------------------------------------------------------------

    /// <summary>
    /// Ishod gatea za OTVORENI lim. <c>null</c> dok lim nije otvoren. Računa se na svakoj obnovi izvedenog
    /// stanja komada, dakle na istom mjestu gdje se već računaju sudari i izlazak izvan lima.
    /// </summary>
    private SheetGCodeReadiness? _sheetReadiness;

    /// <summary>
    /// Zašto se G-kod lima ne može generirati — konkretno, po poziciji. Prazno kad se može ili kad lim nije
    /// otvoren. Gumb je tada onemogućen, a ovo stoji u njegovom tooltipu: nedostupna naredba bez razloga je
    /// isto što i tiha greška.
    /// </summary>
    [ObservableProperty]
    private string _exportSheetGCodeBlockedReason = "";

    /// <summary>Je li potrebno preslagivanje (dijelovi skinuti s lima zbog promjene materijala, debljine ili stroja).</summary>
    public bool HasRearrangeWarning => _job.RearrangeRequiredPieces > 0;

    /// <summary>Trajno upozorenje; ostaje dok korisnik ne presloži (ili dok se dokument ne učita).</summary>
    public string RearrangeWarningText => _job.RearrangeRequiredPieces > 0
        ? FormattableString.Invariant(
            $"POTREBNO PRESLAGIVANJE — Neki su dijelovi uklonjeni s lima zbog promjene materijala, debljine ili tehnologije (uklonjeno komada: {_job.RearrangeRequiredPieces}). Preostale dijelove potrebno je ponovno presložiti.")
        : "";

    private void NotifyRearrangeWarning()
    {
        OnPropertyChanged(nameof(HasRearrangeWarning));
        OnPropertyChanged(nameof(RearrangeWarningText));
    }

    private bool SheetReady => _sheetReadiness is { Ready: true } && _composer is not null && _postCatalog is not null;

    private bool CanExportSheetGCode() => SheetReady && _fileSave is not null;

    private bool CanPreviewSheetGCode() => SheetReady && _gcodeViewer is not null;

    /// <summary>Izvoz G-koda cijelog lima u datoteku. Gate je prošao prije nego što se komanda uopće omogući.</summary>
    [RelayCommand(CanExecute = nameof(CanExportSheetGCode))]
    private async Task ExportSheetGCodeAsync()
    {
        if (TryGenerateSheetGCode() is not { } result)
        {
            return;
        }

        await _fileSave!
            .SaveTextAsync(SuggestSheetGCodeFileName(), result.FileExtension, result.GCode)
            .ConfigureAwait(true);
    }

    /// <summary>Pregled istog G-koda u vanjskom editoru. ISTI gate kao izvoz — ne vidi se ono što se ne smije izvesti.</summary>
    [RelayCommand(CanExecute = nameof(CanPreviewSheetGCode))]
    private async Task PreviewSheetGCodeAsync()
    {
        if (TryGenerateSheetGCode() is not { } result)
        {
            return;
        }

        await _gcodeViewer!
            .OpenAsync(SuggestSheetGCodeFileName(), result.FileExtension, result.GCode)
            .ConfigureAwait(true);
    }

    /// <summary>
    /// JEDINA generacija G-koda lima; dijele je izvoz i pregled (isti razlog kao u Job modu — dvije kopije
    /// bi se prvom izmjenom razišle).
    ///
    /// Stroj dolazi iz gatea, a gate ga je uzeo iz <c>Part.Machine</c> snapshota — biblioteka strojeva se
    /// nigdje na ovom putu ne čita (nalaz 10.8).
    ///
    /// Bez <c>PausePolicy</c>: sheet-level M0 nije dio N4 (vidi <c>GCodePostBase.Generate(SheetProgram)</c>).
    /// </summary>
    private PostResult? TryGenerateSheetGCode()
    {
        if (_sheetReadiness is not { Ready: true, Machine: { } machine }
            || OpenSheet is not { } sheet
            || _composer is null
            || _postCatalog is null)
        {
            return null;
        }

        // Komponira se SAMO otvoreni lim: composer radi nad rasporedom, pa mu se preda raspored od jednog lima
        // umjesto da se gradi i odbacuje program za svaki drugi lim u projektu.
        var programs = _composer.Compose(new NestingLayout { Sheets = [sheet] }, CollectResults());
        if (programs.Count != 1)
        {
            return null;
        }

        return PostProcessorResolver.Resolve(_postCatalog, machine)?.Generate(WithRemnantCut(programs[0]));
    }

    /// <summary>
    /// N4b: STVARNA PUTANJA OTVORENOG LIMA — vodeći hod iz (0,0) lima, pa probod/lead-in/rez/lead-out svakog
    /// komada redom, s prijelazima između njih. Obični <see cref="ToolpathProgram"/>, jer ga renderer i
    /// simulacija već znaju čitati.
    ///
    /// IZVEDENO STANJE, NE IZVOR ISTINE: autoritet ostaje <c>NestedSheet.Placements</c>. Ne sprema se u projekt
    /// i ne ulazi u undo — regenerira se iz rasporeda nakon svake POTVRĐENE promjene.
    ///
    /// <c>null</c> dok lim nije otvoren, dok nije spreman za G-kod, ili kad composer nije dostupan (headless).
    /// Vezanje uz gate je svjesno: tako se putanja crta točno onda kad je i moguće izrezati je, a
    /// <c>Compose</c> ne može baciti na placementu bez rezultata.
    /// </summary>
    public ToolpathProgram? SheetToolpath { get; private set; }

    /// <summary>
    /// Korak B: gabarit STVARNOG REZA trenutnog rasporeda — pravokutnik koji obuhvaća probode, leadove i
    /// rezne poteze svih postavljenih komada. Redovito je veći od gabarita kontura, jer leadovi izlaze izvan
    /// obrisa; brzi hodovi u njega NE ulaze (vidi <see cref="SheetToolpathBuilder.CutBounds"/>).
    ///
    /// NIJE „minimalni potreban lim" — to je zasebno pitanje. Ovdje stoji samo izmjereni trag.
    ///
    /// Izveden iz <see cref="SheetToolpath"/> i dijeli mu cijeli životni vijek: računa se u istom koraku,
    /// gasi se zajedno s njim, i ne preračunava se usred povlačenja. Namjerno bez zasebnog cachea —
    /// postojeći mehanizam izvedenog stanja ga već nosi.
    /// </summary>
    public Aabb? SheetCutBounds { get; private set; }

    /// <summary>
    /// Preračunaj putanju lima. Zove se SAMO nakon potvrđene promjene rasporeda — nikad iz petlje pomaka miša
    /// (vidi <see cref="RebuildPlacements"/>).
    /// </summary>
    private void RebuildSheetToolpath()
    {
        _lastPathPierceCount = -1;
        if (OpenSheet is not { } sheet || _composer is null || _sheetReadiness is not { Ready: true })
        {
            SheetToolpath = null;
            SheetCutBounds = null;
            return;
        }

        var programs = _composer.Compose(new NestingLayout { Sheets = [sheet] }, CollectResults());
        _lastPathPierceCount = programs.Count == 1 ? programs[0].Statistics.PierceCount : 0;
        // Gabarit reza se mjeri BEZ reza ostatka (on ide od ruba do ruba i svaki bi gabarit razvukao na cijeli lim).
        SheetCutBounds = programs.Count == 1 ? SheetToolpathBuilder.CutBounds(SheetToolpathBuilder.Flatten(programs[0])) : null;
        SheetToolpath = programs.Count == 1 ? SheetToolpathBuilder.Flatten(WithRemnantCut(programs[0])) : null;
    }

    /// <summary>Rezultati obrade svih pozicija posla — ulaz za composer (bira po <c>PartId</c>).</summary>
    private List<PartResult> CollectResults()
    {
        var results = new List<PartResult>(_job.Parts.Count);
        foreach (var item in _job.Parts)
        {
            if (item.Result is { } result)
            {
                results.Add(result);
            }
        }

        return results;
    }

    /// <summary>
    /// Naziv datoteke za lim. Lim nema ime i ne dobiva ga — sastavnice su projekt, snapshot stroja, zaliha i
    /// IZVEDENI redni broj lima unutar istog stroja.
    /// </summary>
    private string SuggestSheetGCodeFileName()
    {
        var stock = OpenSheetStock;
        return GCodeNaming.SuggestSheet(
            _jobName(),
            _sheetReadiness?.Machine?.Name ?? "",
            stock?.Material ?? "",
            stock?.ThicknessMm ?? 0.0,
            OpenSheetOrdinal(),
            DateTime.UtcNow);
    }

    /// <summary>Koji je po redu otvoreni lim među limovima ISTOG stroja. 1-baziran; bez lima ili rasporeda → 1.</summary>
    private int OpenSheetOrdinal()
    {
        if (OpenSheet is not { } sheet || _job.NestingLayout is not { } layout)
        {
            return 1;
        }

        var index = layout.Sheets
            .Where(s => s.MachineId == sheet.MachineId)
            .ToList()
            .FindIndex(s => s.Id == sheet.Id);

        return index < 0 ? 1 : index + 1;
    }

    /// <summary>
    /// Preračunaj gate za otvoreni lim. Zove se iz <see cref="RebuildPlacements"/> (svaka promjena na limu) i
    /// iz <see cref="CloseSheet"/> — dakle iz istih čvorova kroz koje već prolazi svako izvedeno stanje.
    /// </summary>
    private void RecomputeSheetGCodeReadiness()
    {
        if (OpenSheet is not { } sheet)
        {
            _sheetReadiness = null;
            ExportSheetGCodeBlockedReason = "";
        }
        else
        {
            var parts = new Dictionary<Guid, Part>();
            var results = new Dictionary<Guid, PartResult>();
            foreach (var item in _job.Parts)
            {
                parts[item.Part.Id] = item.Part;
                if (item.Result is { } result)
                {
                    results[item.Part.Id] = result;
                }
            }

            _sheetReadiness = SheetGCodeReadinessEvaluator.Evaluate(new SheetGCodeReadinessInput
            {
                Sheet = sheet,
                Parts = parts,
                Results = results,
            });

            // Iznad postojećeg gatea (njegovi kriteriji ostaju nepromijenjeni): dok traje „POTREBNO PRESLAGIVANJE"
            // ili dok na limu stoji dio koji mu ne pripada po materijalu/debljini/stroju, G-kod se ne smije izvesti.
            if (_sheetReadiness.Ready)
            {
                var stock = _job.Sheets.FirstOrDefault(s => s.Id == sheet.SheetStockId);
                var foreign = sheet.Placements
                    .Select(p => parts.TryGetValue(p.PartId, out var part) ? part : null)
                    .Where(part => part is not null && !SheetCompatibility.IsPartCompatible(sheet, stock, part))
                    .Select(part => part!.Name)
                    .Distinct()
                    .ToList();

                if (foreign.Count > 0)
                {
                    _sheetReadiness = new SheetGCodeReadiness
                    {
                        Ready = false,
                        BlockedReason = "Na limu su dijelovi koji mu ne odgovaraju po materijalu, debljini ili stroju: "
                            + string.Join(", ", foreign) + ". Potrebno je preslagivanje.",
                    };
                }
                else if (_spacingEditedSheets.Contains(sheet.Id) && _layoutViolationCount > 0)
                {
                    _sheetReadiness = new SheetGCodeReadiness
                    {
                        Ready = false,
                        BlockedReason = "Margina ili razmak lima su promijenjeni, a " + _layoutViolationCount.ToString(CultureInfo.InvariantCulture)
                            + " komada ih ne zadovoljava. Potrebno je preslagivanje.",
                    };
                }
                else if (_job.RearrangeRequiredPieces > 0)
                {
                    _sheetReadiness = new SheetGCodeReadiness
                    {
                        Ready = false,
                        BlockedReason = "Potrebno preslagivanje: dijelovi su uklonjeni s lima zbog promjene materijala, debljine ili tehnologije.",
                    };
                }
            }

            ExportSheetGCodeBlockedReason = _sheetReadiness.Ready ? "" : _sheetReadiness.BlockedReason;
        }

        ExportSheetGCodeCommand.NotifyCanExecuteChanged();
        PreviewSheetGCodeCommand.NotifyCanExecuteChanged();
        RecomputePathToggle();
    }

    // Paket C (bilješka 18): putanja je u Nestingu po defaultu SKRIVENA; prikaz je samo opcija (kao kerf).
    private bool _isPathVisible;

    /// <summary>
    /// Naredba „Kreiraj putanju": preračuna putanju lima i prikaže je. Dostupna samo kad je prekidač dostupan
    /// (sve pozicije na limu iste tehnologije).
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanTogglePath))]
    private void CreatePath()
    {
        RebuildSheetToolpath();
        if (OpenSheet is { PathCreated: false } created && SheetToolpath is not null
            && _job.NestingLayout is { } lay)
        {
            // Snima se u JOB (samo zastavica); izvještaj prikazuje probijanja/hodove/vrijeme samo za limove s izrađenom putanjom.
            ReplaceSheet(lay, created with { PathCreated = true }, countsChanged: false, description: "Kreiraj putanju");
        }

        IsPathVisible = true;
        PlacementsChanged?.Invoke(this, EventArgs.Empty);

        // Vidljiva povratna informacija (ne samo uključen prikaz kao oko): što je stvoreno ili zašto nije.
        ArrangeStatus = _lastPathPierceCount switch
        {
            > 0 => FormattableString.Invariant($"Putanja stvorena: {_lastPathPierceCount} probijanja."),
            0 => "Putanja nije stvorena: na limu nema rezova.",
            _ => string.IsNullOrEmpty(ExportSheetGCodeBlockedReason)
                ? "Putanja nije stvorena."
                : "Putanja nije stvorena: " + ExportSheetGCodeBlockedReason,
        };
    }

    private int _lastPathPierceCount = -1;

    /// <summary>Za otvoreni lim je zadan „Kreiraj putanju" (putanja se tek tada crta i ulazi u izvještaj).</summary>
    public bool OpenSheetPathCreated => OpenSheet is { PathCreated: true };

    /// <summary>
    /// „Kreiraj putanju" uz izbor metode redoslijeda (UI pita „Kojom metodom?"): primijeni metodu na komade otvorenog
    /// lima (jedan korak povijesti; njezina ikona u grupi Rezanje ostaje istaknuta), pa izradi i prikaži putanju.
    /// </summary>
    public void CreatePathWith(string strategyId)
    {
        if (!CanTogglePath)
        {
            return;
        }

        if (OpenSheet is { Placements.Count: > 1 } && CutOrderStrategies.Any(s => IsId(s.Id, strategyId)))
        {
            SelectedCutOrderStrategyId = strategyId;
            ApplyCutOrderStrategy(strategyId);
        }

        CreatePath();
    }

    /// <summary>Prekidač prikaza putanje na limu. Bez učinka dok je <see cref="CanTogglePath"/> false (putanja se tada ne crta).</summary>
    public bool IsPathVisible
    {
        get => _isPathVisible;
        set
        {
            if (SetProperty(ref _isPathVisible, value))
            {
                PlacementsChanged?.Invoke(this, EventArgs.Empty); // host ponovno crta scenu
            }
        }
    }

    private bool _canTogglePath;

    /// <summary>
    /// Prekidač je upotrebljiv samo kad su SVE pozicije na limu definirane kroz ISTU tehnologiju (i sve je ima).
    /// Inače se putanja ne prikazuje, a gumb je zasivljen.
    /// </summary>
    public bool CanTogglePath
    {
        get => _canTogglePath;
        private set => SetProperty(ref _canTogglePath, value);
    }

    private string _pathToggleReason = "";

    /// <summary>Razlog zašto prekidač putanje nije dostupan (prazno kad jest).</summary>
    public string PathToggleReason
    {
        get => _pathToggleReason;
        private set => SetProperty(ref _pathToggleReason, value);
    }

    private void RecomputePathToggle()
    {
        var reason = "";
        if (OpenSheet is not { } sheet || sheet.Placements.Count == 0)
        {
            reason = "Nema komada na limu.";
        }
        else
        {
            var parts = _job.Parts.ToDictionary(p => p.Part.Id, p => p.Part);
            var used = sheet.Placements
                .Select(p => parts.TryGetValue(p.PartId, out var part) ? part : null)
                .ToList();
            if (used.Exists(p => p is null || p.Technology is null))
            {
                reason = "Putanja se prikazuje tek kad sve pozicije na limu imaju tehnologiju.";
            }
            else if (used.Select(p => p!.TechnologyId).Distinct().Count() > 1)
            {
                reason = "Putanja se prikazuje samo kad sve pozicije na limu koriste istu tehnologiju.";
            }
        }

        PathToggleReason = reason;
        CanTogglePath = reason.Length == 0;
        CreatePathCommand.NotifyCanExecuteChanged();
    }

    // ---- N4c: strategije redoslijeda rezanja komada --------------------------------------------------

    /// <summary>Ponuda za birač. Prazno kad provider nije dostupan (headless).</summary>
    public IReadOnlyList<ISheetCutOrderStrategy> CutOrderStrategies => _cutOrder?.Strategies ?? [];

    public bool HasCutOrderStrategies => CutOrderStrategies.Count > 0;

    /// <summary>
    /// Strategija odabrana u biraču. Odabir sam po sebi NIŠTA ne mijenja — red se prekraja tek naredbom
    /// (<see cref="ApplyCutOrderCommand"/>). Tako operater vidi što bira prije nego izgubi svoj raspored.
    /// </summary>
    [ObservableProperty]
    private string _selectedCutOrderStrategyId = ManualSheetCutOrderStrategy.StrategyId;

    /// <summary>Strategija kojom je NASTAO trenutni red otvorenog lima. Prazno → <c>manual</c>.</summary>
    public string AppliedCutOrderStrategyId
        => OpenSheet is { } sheet && sheet.CutOrderStrategyId.Length > 0
            ? sheet.CutOrderStrategyId
            : ManualSheetCutOrderStrategy.StrategyId;

    private bool CanApplyCutOrder()
        => _cutOrder is not null && OpenSheet is { Placements.Count: > 1 };

    /// <summary>
    /// N4c: primijeni odabranu strategiju na otvoreni lim.
    ///
    /// EKSPLICITNA NAREDBA, ne automatizam: raspored je operaterov rad i ne smije se prekrojiti sam od sebe
    /// dok slaže komade. Sve se događa u JEDNOM <see cref="ReplaceSheet"/> — dakle jedan korak povijesti,
    /// jedna obnova scene, jedno preračunavanje putanje.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanApplyCutOrder))]
    private void ApplyCutOrder() => ApplyCutOrderStrategy(SelectedCutOrderStrategyId);

    // ---- N5.2b: automatski raspored otvorenog lima ---------------------------------------------------

    /// <summary>
    /// Ima li što raspoređivati. Prazan lim daje <c>NoChange</c> i bez naredbe, ali gumb nema smisla nuditi.
    /// N5.11 M3 („Presloži lim"): treba barem jedan NEzaključan komad — zaključani se ne miču.
    /// </summary>
    public bool CanArrangeOpenSheet
        => _arrange is not null && !IsArranging && OpenSheet is { } sheet && sheet.Placements.Any(p => !p.LockedByUser);

    /// <summary>
    /// N5.11 M4 („Rasporedi odabrano"): treba barem jedan ODABRAN i NEzaključan komad. Zaključani odabrani nije
    /// kandidat (zaključavanje ima prednost pred odabirom).
    /// </summary>
    public bool CanArrangeSelection
        => _arrange is not null && !IsArranging && OpenSheet is { } sheet
        && sheet.Placements.Any(p => !p.LockedByUser && _selected.Contains(p.Id));

    /// <summary>
    /// N5.11 M5 („Rasporedi sve"): barem jedan NEzaključan komad na limu ILI barem jedna preostala količina u traci.
    /// </summary>
    public bool CanArrangeAll
        => _arrange is not null && !IsArranging && OpenSheet is { } sheet
        && (sheet.Placements.Any(p => !p.LockedByUser) || OpenSheetParts.Any(p => p.Required > p.Placed));

    /// <summary>
    /// N5.11 M5 (odluka b): „Rasporedi sve" — kandidati = postojeći nezaključani + NOVI komadi za preostale količine
    /// (postoje samo u ulazu, upisuju se tek uz uspjeh, na kraj liste); fiksni = zaključani. Sve ili ništa.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanArrangeAll), IncludeCancelCommand = true)]
    private async Task ArrangeAllAsync(CancellationToken cancellationToken)
        => await ArrangeAllOnOpenSheetAsync(cancellationToken).ConfigureAwait(true);

    /// <summary>„Rasporedi preostale": svi komadi na limu ostaju na mjestu, slažu se samo preostale količine.</summary>
    [RelayCommand(CanExecute = nameof(CanArrangeRemaining), IncludeCancelCommand = true)]
    private async Task ArrangeRemainingAsync(CancellationToken cancellationToken)
        => await ArrangeRemainingOnOpenSheetAsync(null, cancellationToken).ConfigureAwait(true);

    /// <summary>
    /// N5.11 M4: „Rasporedi odabrano" — kandidati = odabrani ∩ nezaključani, fiksni = svi ostali. Isti tok kao
    /// „Presloži lim" (priprema, provjera fiksnih prije mutacije, sve ili ništa, jedan korak povijesti).
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanArrangeSelection), IncludeCancelCommand = true)]
    private async Task ArrangeSelectionAsync(CancellationToken cancellationToken)
        => await ArrangeSelectionOnOpenSheetAsync(cancellationToken).ConfigureAwait(true);

    /// <summary>
    /// Jedan „Prekini" za obje operacije rasporeda (skočni status): prekida onu koja traje. Omogućen dok se
    /// operacija može prekinuti; nakon klika se onemogući (prekid je zatražen).
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanCancelArrange))]
    private void CancelArrange()
    {
        if (AutoArrangeCancelCommand.CanExecute(null))
        {
            AutoArrangeCancelCommand.Execute(null);
        }

        if (ArrangeSelectionCancelCommand.CanExecute(null))
        {
            ArrangeSelectionCancelCommand.Execute(null);
        }

        if (ArrangeAllCancelCommand.CanExecute(null))
        {
            ArrangeAllCancelCommand.Execute(null);
        }

        if (FillCancelCommand.CanExecute(null))
        {
            FillCancelCommand.Execute(null);
        }

        if (FillOpenGroupCancelCommand.CanExecute(null))
        {
            FillOpenGroupCancelCommand.Execute(null);
        }
    }

    private bool CanCancelArrange()
        => AutoArrangeCancelCommand.CanExecute(null)
        || ArrangeSelectionCancelCommand.CanExecute(null)
        || ArrangeAllCancelCommand.CanExecute(null)
        || FillCancelCommand.CanExecute(null)
        || FillOpenGroupCancelCommand.CanExecute(null);

    /// <summary>
    /// N5.4: naredba je ASINKRONA, s generiranom naredbom za prekid (<c>AutoArrangeCancelCommand</c>).
    ///
    /// <para>Ništa novo se ne gradi: <c>AsyncRelayCommand</c> iz CommunityToolkit.Mvvm već daje token,
    /// naredbu za prekid i blokiranje drugog pokretanja dok prvo traje.</para>
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanArrangeOpenSheet), IncludeCancelCommand = true)]
    private async Task AutoArrangeAsync(CancellationToken cancellationToken)
        => await ArrangeOpenSheetAsync(cancellationToken).ConfigureAwait(true);

    /// <summary>Traje li automatski raspored. Za prikaz naredbe za prekid.</summary>
    [ObservableProperty]
    private bool _isArranging;

    /// <summary>
    /// „Automatski rasporedi otvoreni lim" — PRESLOŽI postojeće komade, ne dodaje nove.
    ///
    /// <para>Ugovor: docs/design/N5-2-AUTOMATSKI-RASPORED.md. Ukratko: isti multiset <c>Placement.Id</c>,
    /// all-or-nothing, jedan korak povijesti, podaci lima netaknuti.</para>
    /// </summary>
    /// <summary>
    /// Ključ izbora raspoređivača je <see cref="NestingProfile.ArrangeStrategySettingKey"/> (Core, jedno
    /// mjesto). Kad ključa nema, prosljeđuje se prazan Id i odluku preuzima DOKUMENTIRANI rezervni izbor
    /// providera — pa ime konkretne strategije ne propada u ViewModel.
    /// </summary>
    private static string ArrangeStrategyIdOf(NestingProfile profile)
        => profile.Settings.TryGetValue(NestingProfile.ArrangeStrategySettingKey, out var id) ? id : string.Empty;

    // ---- N5.4 4.4e: izbor raspoređivača ---------------------------------------------------------------

    /// <summary>Ponuda za birač, redom registracije. Prazno kad provider nije dostupan (headless).</summary>
    public IReadOnlyList<ISheetArrangeStrategy> ArrangeStrategies => _arrange?.Strategies ?? [];

    /// <summary>Birač ima smisla tek kad postoji izbor — s jednom strategijom se ne prikazuje.</summary>
    public bool HasArrangeStrategies => ArrangeStrategies.Count > 1;

    /// <summary>
    /// Raspoređivač odabran u PROFILU POSLA — ne VM stanje. Čita se kroz provider, pa nepoznat ili prazan id
    /// prikazuje rezervni (Row); piše se kroz <see cref="JobViewModel"/> kao vlastiti korak povijesti.
    /// Dok raspored traje, izbor se ne mijenja (plan je već uzeo strategiju).
    /// </summary>
    public string SelectedArrangeStrategyId
    {
        get => _arrange?.Resolve(ArrangeStrategyIdOf(_job.NestingProfile)).Id ?? string.Empty;
        set
        {
            if (_arrange is null || IsArranging || string.IsNullOrEmpty(value)
                || string.Equals(value, SelectedArrangeStrategyId, StringComparison.Ordinal))
            {
                return;
            }

            var strategija = _arrange.Resolve(value);
            if (_job.SetArrangeStrategy(strategija.Id, $"Raspoređivač: {strategija.DisplayName}"))
            {
                OnPropertyChanged();
                FillCommand.NotifyCanExecuteChanged();   // N6.1: Popuni ovisi o tome podržava li raspoređivač popunjavanje
                FillOpenGroupCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Izbor raspoređivača se ne mijenja dok raspored traje.</summary>
    public bool CanChangeArrangeStrategy => !IsArranging;

    partial void OnIsArrangingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanChangeArrangeStrategy));
        OnPropertyChanged(nameof(CanResetOpenGroup));

        // N5.11 M4: dvije operacije rasporeda se međusobno isključuju — dok jedna traje, druga nije dostupna.
        OnPropertyChanged(nameof(CanArrangeOpenSheet));
        OnPropertyChanged(nameof(CanArrangeSelection));
        OnPropertyChanged(nameof(CanArrangeAll));
        OnPropertyChanged(nameof(CanArrangeRemaining));
        AutoArrangeCommand.NotifyCanExecuteChanged();
        ArrangeSelectionCommand.NotifyCanExecuteChanged();
        ArrangeAllCommand.NotifyCanExecuteChanged();
        ArrangeRemainingCommand.NotifyCanExecuteChanged();
        CancelArrangeCommand.NotifyCanExecuteChanged();

        // N6.0: margina / razmak se ne mijenjaju dok raspored traje (plan je već sastavljen s njima).
        NotifySheetSpacingAvailability();

        // N6.1: Popuni grupe je isključiv s rasporedom lima.
        FillCommand.NotifyCanExecuteChanged();
        FillOpenGroupCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Ishod zadnjeg automatskog rasporeda, na korisničkom jeziku. Prazno = nema što reći.
    ///
    /// <para>Isti obrazac kao <see cref="ExportSheetGCodeBlockedReason"/>, samo NAKNADNO: onaj kaže zašto
    /// naredba nije dostupna, ovaj što se dogodilo kad je izvršena. Novi servis, dijalog ni signal prema
    /// <c>MainViewModel</c> nisu potrebni.</para>
    ///
    /// <para><b>Tekst nije nova semantika.</b> Samo prevodi VEĆ utvrđen ishod u rečenicu; geometriju ne
    /// provjerava ponovno.</para>
    /// </summary>
    [ObservableProperty]
    private string _arrangeStatus = "";

    /// <summary>
    /// Skočni status: × zatvara poruku. Briše SAMO tekst — raspored, povijest i operacija u tijeku se ne diraju
    /// (napredak koji još stiže ponovno ga ispisuje). Poruka inače ostaje do sljedeće operacije; sama ne nestaje.
    /// </summary>
    [RelayCommand]
    private void DismissArrangeStatus() => ArrangeStatus = "";

    /// <summary>Poruka za raspored koji se nije promijenio (revizija N5.2: i „bez promjene" se javlja).</summary>
    private const string NemaPromjena = "Raspored je već takav - nema promjena.";

    /// <summary>S1: τ — povreda razmaka je <c>d &lt; S − τ</c> (izmjereno: NFP sam odstupa do 0,083 mm ispod S).</summary>
    internal const double SpacingToleranceMm = 0.1;

    /// <summary>
    /// Limovi kojima je margina/razmak mijenjan RUČNO (N6.0). Za takav lim, dok neki komad ne zadovoljava nove vrijednosti
    /// (izvan korisne plohe ili bliže od razmaka), G-kod nije dostupan i javlja se „presložite lim". Gate se sam oslobodi
    /// čim raspored zadovolji vrijednosti. Ostali limovi: S1 (amber) ostaje samo upozorenje, kao dosad.
    /// </summary>
    private readonly HashSet<Guid> _spacingEditedSheets = [];

    private int _layoutViolationCount;

    /// <summary>
    /// Geometrija pozicije je zamijenjena (izmjena iz CAD-a): komadi te pozicije na limovima ostaju na istom mjestu s NOVOM
    /// geometrijom ako i dalje stanu (unutar lima i margine, bez preklapanja metala); inače se skidaju s lima, računaju se
    /// u „potrebno preslagivanje" i korisnik dobiva upozorenje.
    /// </summary>
    private void ReconcileAfterGeometryReplaced(Guid partId)
    {
        if (_job.NestingLayout is not { } layout)
        {
            return;
        }

        var items = _job.Parts.ToDictionary(p => p.Part.Id);
        if (!items.TryGetValue(partId, out var changed))
        {
            return;
        }

        var stocks = _job.Sheets.ToList();
        var removed = 0;
        var newSheets = new List<NestedSheet>(layout.Sheets.Count);
        foreach (var sheet in layout.Sheets)
        {
            if (!sheet.Placements.Any(p => p.PartId == partId))
            {
                newSheets.Add(sheet);
                continue;
            }

            Aabb? box = NestedSheetSize.Resolve(sheet, stocks) is { } size ? new Aabb(0, 0, size.Width, size.Height) : null;
            var margin = Math.Max(0.0, sheet.EdgeMarginMm);
            var metals = sheet.Placements
                .Select(p => (Placement: p, Metal: items.TryGetValue(p.PartId, out var it) ? PlacedMetal.From(p, it.PreviewScene.Contours) : null))
                .ToList();

            var keep = new List<Placement>(metals.Count);
            foreach (var (placement, metal) in metals)
            {
                if (placement.PartId != partId || metal is null)
                {
                    keep.Add(placement);
                    continue;
                }

                var outside = OutsideUsableArea(box, margin, metal.Bounds) || (box is { } b && !b.Contains(metal.Bounds));
                var overlaps = metals.Any(o => !ReferenceEquals(o.Placement, placement) && o.Metal is not null && o.Metal.Overlaps(metal));
                if (outside || overlaps)
                {
                    removed++;
                }
                else
                {
                    keep.Add(placement);
                }
            }

            newSheets.Add(keep.Count == sheet.Placements.Count ? sheet : sheet with { Placements = keep });
        }

        if (removed == 0)
        {
            return;
        }

        _job.RearrangeRequiredPieces += removed;
        _job.NestingLayout = layout with { Sheets = newSheets };
        Refresh();
        ArrangeStatus = string.Create(
            CultureInfo.InvariantCulture,
            $"Pozicija „{changed.Name}“ je promijenjena: {removed} komad(a) više ne stane na lim (preklapanje ili izlazak izvan lima) pa je skinuto s lima. Potrebno je preslagivanje.");
    }

    /// <summary>Komad (okvir) je izvan korisne plohe = lim umanjen za marginu po strani (tolerancija τ). Margina ≤ τ → nema provjere.</summary>
    private static bool OutsideUsableArea(Aabb? sheetBox, double marginMm, Aabb box)
        => marginMm > SpacingToleranceMm
            && sheetBox is { } b
            && !new Aabb(
                b.MinX + marginMm - SpacingToleranceMm, b.MinY + marginMm - SpacingToleranceMm,
                b.MaxX - marginMm + SpacingToleranceMm, b.MaxY - marginMm + SpacingToleranceMm).Contains(box);

    /// <summary>
    /// Poruka pripada LIMU: kad se otvori drugi lim ili se ode natrag na popis, stara poruka nestaje. Ista instanca
    /// lima (Undo/Redo, izmjena rasporeda) poruku ne briše. Dok raspored traje, poruku vodi operacija (napredak i
    /// završni ishod), pa se tada ne dira.
    /// </summary>
    partial void OnOpenSheetChanged(NestedSheet? oldValue, NestedSheet? newValue)
    {
        if (oldValue?.Id != newValue?.Id && !IsArranging)
        {
            ArrangeStatus = "";
        }

        if (oldValue?.Id != newValue?.Id)
        {
            // Putanja se na svakom limu prikazuje tek nakon „Kreiraj putanju" (prije je prikaz ostajao uključen s prošlog
            // lima pa je putanja iskakala čim je tehnologija bila poznata). Rezanje pokazuje metodu kojom je red nastao.
            // Oko ostaje uključeno za sve limove; putanja se crta samo na limovima gdje je „Kreiraj putanju" zadan
            // (tako se odmah vidi koji lim nema putanju).
            SelectedCutOrderStrategyId = AppliedCutOrderStrategyId;
            OnPropertyChanged(nameof(AppliedCutOrderStrategyId));
            RaiseStrategyFlags();
        }

        RefreshSheetSpacing();
        RebuildSheetTabs();   // N6.1 §13: aktivni lim u traci limova
    }

    /// <summary>
    /// SINKRONA varijanta — priprema, raspoređivanje i commit u jednom koraku na pozivajućoj dretvi.
    ///
    /// <para>Zadržana jer je ponašanje N5.2 zaključano njezinim testovima; asinkrona varijanta koristi
    /// iste korake, samo raspoređivanje prebacuje s UI dretve.</para>
    /// </summary>
    public SheetArrangeOperationOutcome ArrangeOpenSheet() => Rasporedi(OpsegRasporeda.Lim);

    /// <summary>N5.11 M4: sinkrona „Rasporedi odabrano" (isti put kao <see cref="ArrangeOpenSheet"/>).</summary>
    public SheetArrangeOperationOutcome ArrangeSelectionOnOpenSheet() => Rasporedi(OpsegRasporeda.Odabrano);

    /// <summary>N5.11 M4: asinkrona „Rasporedi odabrano" (isti tok kao <see cref="ArrangeOpenSheetAsync"/>).</summary>
    public Task<SheetArrangeOperationOutcome> ArrangeSelectionOnOpenSheetAsync(CancellationToken cancellationToken)
        => RasporediAsync(OpsegRasporeda.Odabrano, cancellationToken);

    /// <summary>N5.11 M5: sinkrona „Rasporedi sve".</summary>
    public SheetArrangeOperationOutcome ArrangeAllOnOpenSheet() => Rasporedi(OpsegRasporeda.Sve);

    /// <summary>N5.11 M5: asinkrona „Rasporedi sve".</summary>
    public Task<SheetArrangeOperationOutcome> ArrangeAllOnOpenSheetAsync(CancellationToken cancellationToken)
        => RasporediAsync(OpsegRasporeda.Sve, cancellationToken);

    /// <summary>Asinkrona „Presloži lim" — vidi <see cref="RasporediAsync"/>.</summary>
    public Task<SheetArrangeOperationOutcome> ArrangeOpenSheetAsync(CancellationToken cancellationToken)
        => RasporediAsync(OpsegRasporeda.Lim, cancellationToken);

    /// <summary>
    /// N5.11: OPSEG operacije rasporeda. Određuje samo tko je kandidat; sve ostalo (fiksni, provjere, commit) je
    /// isti put.
    /// </summary>
    private enum OpsegRasporeda
    {
        /// <summary>„Presloži lim": kandidati = svi nezaključani.</summary>
        Lim,

        /// <summary>„Rasporedi odabrano" (M4): kandidati = odabrani ∩ nezaključani.</summary>
        Odabrano,

        /// <summary>„Rasporedi sve" (M5, odluka b): kandidati = svi nezaključani + novi za preostale količine.</summary>
        Sve,

        /// <summary>
        /// „Rasporedi preostale": kandidati = SAMO novi komadi preostalih količina (opcionalno samo odabrane vrste pozicija);
        /// svi komadi koji su već na limu ostaju na mjestu kao zaključani.
        /// </summary>
        Preostalo,
    }

    /// <summary>Vrste pozicija (Part.Id) koje „Rasporedi preostale" smije slagati; <c>null</c> = sve vrste s manjkom.</summary>
    private HashSet<Guid>? _samoVrste;

    /// <summary>„Rasporedi preostale" je moguć kad lim ima manjak (barem jednu preostalu količinu u traci).</summary>
    public bool CanArrangeRemaining
        => _arrange is not null && !IsArranging && OpenSheet is not null && OpenSheetParts.Any(p => p.Required > p.Placed);

    /// <summary>
    /// Rasporedi preostale količine OKO komada koji su već na limu (oni se ne diraju). <paramref name="onlyParts"/> ≠ <c>null</c>
    /// ograničava slaganje na te vrste pozicija — ostale ostaju za kasnije (u rupe i ostatak lima).
    /// </summary>
    public Task<SheetArrangeOperationOutcome> ArrangeRemainingOnOpenSheetAsync(
        IReadOnlyCollection<Guid>? onlyParts, CancellationToken cancellationToken)
    {
        _samoVrste = onlyParts is { Count: > 0 } ? [.. onlyParts] : null;
        return RasporediAsync(OpsegRasporeda.Preostalo, cancellationToken);
    }

    /// <summary>
    /// N5.11 M5: preostale količine otvorenog lima — <c>Required − Placed</c> po poziciji trake, iz stanja SADA
    /// (traka se obnavlja pri svakoj promjeni broja komada). Samo pozitivni manjci.
    /// </summary>
    private Dictionary<Guid, int> Manjak()
        => OpenSheetParts
            .Where(p => p.Required > p.Placed)
            .ToDictionary(p => p.Item.Part.Id, p => p.Required - p.Placed);

    private SheetArrangeOperationOutcome Rasporedi(OpsegRasporeda opseg)
    {
        var (rani, plan) = PripremiRaspored(opseg);
        if (plan is null)
        {
            return rani;
        }

        // N5.4 (S3): NFP strategija se NIKAD ne izvršava bez pripremljenog skupa. Sinkroni put nema
        // pripremu, pa je za nju pogrešan put u kodu — ne korisničko stanje (naredba koristi async).
        if (plan.Strategija is INfpSheetArrangeStrategy)
        {
            throw new InvalidOperationException(
                "NFP raspoređivač traži asinkroni tok s pripremom (ArrangeOpenSheetAsync); sinkroni put ga ne podržava.");
        }

        return PredajRaspored(plan, plan.Strategija.Arrange(plan.Ulaz));
    }

    /// <summary>
    /// N5.4: ASINKRONA varijanta. Životni ciklus:
    ///
    /// <code>
    /// snimka lima (UI)  →  raspoređivač na pozadinskoj dretvi  →  povratak na UI
    ///   →  prekinuto?  →  Cancelled, ništa se ne piše
    ///   →  lim se promijenio?  →  Stale, rezultat se odbacuje
    ///   →  inače  →  isti commit kao sinkrona varijanta
    /// </code>
    ///
    /// <para><b>Ograničenje, izgovoreno:</b> gabaritni <see cref="ISheetArrangeStrategy"/> nema token, pa prekid
    /// tijekom njegove pretrage odbacuje rezultat, ali ne prekida rad. NFP pretraga (N5.10) token ima: prekid je
    /// stvaran, a izračun para koji je počeo se dovrši.</para>
    ///
    /// <para><b>N5.4 NFP put</b> (<see cref="INfpSheetArrangeStrategy"/>): u istom <c>Task.Run</c>
    /// <c>ResolveVariants → CreateProvider → Arrange(input, izvor, napredak, token)</c> (N5.10: parovi na zahtjev,
    /// prekid je stvaran i tijekom pretrage). Terminalni
    /// redoslijed: Cancelled → Stale (lim) → Stale (geometrija, 2a) → InvalidGeometry (S7) → commit.</para>
    /// </summary>
    private async Task<SheetArrangeOperationOutcome> RasporediAsync(OpsegRasporeda opseg, CancellationToken cancellationToken)
    {
        var (rani, plan) = PripremiRaspored(opseg);
        if (plan is null)
        {
            return rani;
        }

        var nfp = plan.Strategija as INfpSheetArrangeStrategy;
        if (nfp is not null && _nfpBuilder is null)
        {
            throw new InvalidOperationException(
                "Razriješen je NFP raspoređivač, a producent NFP skupa nije registriran (nedosljedna DI konfiguracija).");
        }

        // Nova operacija: sve odgođene poruke prethodne (napredak, prekid) od sada su zastarjele.
        var generacija = ++_generacija;
        _prekidZatrazen = false;
        IsArranging = true;

        if (nfp is null)
        {
            _faza = FazaRasporeda.Trazenje;
            ArrangeStatus = "Raspoređivanje u tijeku…";
        }
        else
        {
            _faza = FazaRasporeda.PripremaNfp;
            ArrangeStatus = "Priprema geometrije…";
        }

        // Poruka prekida samo za NFP: tamo prekid čeka kraj tekućeg para. Row tekst ostaje kakav je bio.
        using var registracija = nfp is null
            ? default
            : cancellationToken.Register(() => NaUiDretvi(() => OznaciPrekid(generacija)));

        RadRasporeda rad;
        try
        {
            rad = await Task
                .Run(
                    () => nfp is null
                        ? RadRasporeda.Gotov(plan.Strategija.Arrange(plan.Ulaz))
                        : PripremiIRasporedi(nfp, plan, generacija, cancellationToken),
                    cancellationToken)
                .ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Prekid PRIJE starta, ili TIJEKOM NFP rada (N5.10: varijante, pretraga i izračun parova na zahtjev;
            // token se provjerava prije svakog para, pa se tekući MinkowskiDiff dovrši prije prekida).
            ZavrsiRad();
            ArrangeStatus = "Raspoređivanje je prekinuto. Lim nije promijenjen.";
            return SheetArrangeOperationOutcome.Cancelled;
        }
        catch (Exception)
        {
            // Greška ugovora (strategija, provjere) — ne guta se, ali naredba ne smije ostati „u tijeku".
            ZavrsiRad();
            throw;
        }

        // TERMINALNI TRENUTAK — točno jedan, na UI dretvi. PRVO faza u mirovanje: od sada je svaki
        // zakašnjeli izvještaj napretka ili poruka prekida odbačena zaštitom generacije i faze.
        ZavrsiRad();

        // 1. Prekid tijekom rada: strategija ga ne vidi (nema token), pa se rezultat odbacuje ovdje.
        if (cancellationToken.IsCancellationRequested)
        {
            ArrangeStatus = "Raspoređivanje je prekinuto. Lim nije promijenjen.";
            return SheetArrangeOperationOutcome.Cancelled;
        }

        // 2. ZASTARJELOST LIMA — provjera protiv RASPOREDA, ne protiv `OpenSheet`.
        //
        // `OpenSheet` je kopija koju VM drži sam i koja se osvježava lancem LoadDocument → Reprocessed →
        // Refresh; taj je lanac već jednom pukao (nalaz „undo ne radi kod zakretanja i zrcaljenja"). Raspored
        // je jedini autoritet. `NestedSheet` je nepromjenjiv zapis, pa SVAKA izmjena (ručna, Undo, Redo)
        // daje NOV objekt — i referentna jednakost je točan test „ništa se nije promijenilo".
        var sad = _job.NestingLayout?.Sheets.FirstOrDefault(s => s.Id == plan.Lim.Id);
        if (!ReferenceEquals(sad, plan.Lim) || OpenSheet?.Id != plan.Lim.Id)
        {
            ArrangeStatus = "Lim je promijenjen tijekom raspoređivanja. Rezultat je odbačen.";
            return SheetArrangeOperationOutcome.Stale;
        }

        // 3. ZASTARJELOST GEOMETRIJE (N5.4, odluka 2a) — za Row i NFP jednako. Otkazivanje ne pokriva
        //    promjenu podataka: operater ne mora ništa prekinuti, a može promijeniti dimenziju dijela.
        //    Ima prednost pred S7, jer je i zaključak „neriješeno" mogao nastati nad starom geometrijom.
        if (KontureSuPromijenjene(plan))
        {
            ArrangeStatus = "Geometrija dijela promijenjena je tijekom raspoređivanja. Rezultat je odbačen.";
            return SheetArrangeOperationOutcome.Stale;
        }

        // 4. S7 — dio bez valjane geometrijske osnove (0 vanjskih kontura ili degeneriran obris). Nije bilo
        //    NFP parova, pretrage ni izmjene rasporeda. Dio s više tijela ovdje NE stiže — on ide po okviru.
        if (rad.Nerijeseno is { } nerijeseno)
        {
            ArrangeStatus = OpisNevaljaneGeometrije(plan.Lim, nerijeseno);
            return SheetArrangeOperationOutcome.InvalidGeometry;
        }

        // 5. Commit.
        var ishod = PredajRaspored(plan, rad.Rezultat!);

        // „Presloži lim": svi komadi ne staju na ovaj lim (npr. nakon veće margine) → komplet grupe se slaže
        // ispočetka (poništi + Popuni), pa višak ide na idući lim.
        if (ishod == SheetArrangeOperationOutcome.CannotArrangeAll
            && opseg is OpsegRasporeda.Lim or OpsegRasporeda.Sve
            && !cancellationToken.IsCancellationRequested)
        {
            ishod = await PreslozGrupuUmjestoLimaAsync(ishod, cancellationToken).ConfigureAwait(true);
        }

        // Uspješno preslagivanje gasi „POTREBNO PRESLAGIVANJE". Prije toga upozorenje ne smije nestati samo zato
        // što je prikazano. Preslagivanje je prošlo i preko gatea, pa se spremnost lima preračuna.
        // NoChange = lim je već valjano presložen (raspoređivač nema što mijenjati): i to je „korisnik je preslagao".
        if (ishod is SheetArrangeOperationOutcome.Success or SheetArrangeOperationOutcome.NoChange
            && _job.RearrangeRequiredPieces > 0)
        {
            _job.RearrangeRequiredPieces = 0;
            NotifyRearrangeWarning();
            RecomputeSheetGCodeReadiness();
        }

        // Revizija N5.2: `NoChange` raspoređivača piše vlastitu poruku (`PredajRaspored`), pa privremeni tekst
        // „u tijeku" ne ostaje visjeti. Jedini `NoChange` bez poruke je nestali raspored — tada se tekst briše.
        if (ishod == SheetArrangeOperationOutcome.NoChange && ArrangeStatus != NemaPromjena)
        {
            ArrangeStatus = "";
        }

        return ishod;
    }

    // ---- N5.4: NFP priprema, faze i napredak -------------------------------------------------------------

    /// <summary>
    /// Status za <see cref="SheetArrangeOperationOutcome.InvalidGeometry"/>: PRVI placement (u poretku lima)
    /// čiji dio nema valjan obris, plus broj ostalih takvih placementa. Model se ne širi — dovoljno je da
    /// operater zna koju poziciju pogledati.
    /// </summary>
    private static string OpisNevaljaneGeometrije(NestedSheet lim, NfpVariantResolution razrjesenje)
    {
        var nerijeseni = razrjesenje.UnresolvedPartIds.ToHashSet();
        var pogodjeni = lim.Placements.Where(p => nerijeseni.Contains(p.PartId)).ToList();
        var prvi = pogodjeni[0];

        return pogodjeni.Count == 1
            ? FormattableString.Invariant(
                $"Pozicija {prvi.Id}: dio nema valjan vanjski obris za raspored. Lim nije promijenjen.")
            : FormattableString.Invariant(
                $"Pozicija {prvi.Id} i još {pogodjeni.Count - 1}: dio nema valjan vanjski obris za raspored. Lim nije promijenjen.");
    }

    /// <summary>Faza rada automatskog rasporeda. Samo UI dretva je piše.</summary>
    private enum FazaRasporeda
    {
        Mirovanje,
        PripremaNfp,
        Trazenje,
    }

    private FazaRasporeda _faza = FazaRasporeda.Mirovanje;

    /// <summary>Generacija operacije — poruke starije generacije se ignoriraju.</summary>
    private int _generacija;

    /// <summary>Operater je zatražio prekid u tekućoj generaciji — napredak više ne smije prepisati tu poruku.</summary>
    private bool _prekidZatrazen;

    /// <summary>
    /// Ishod pozadinskog rada: ili rezultat raspoređivača, ili nepotpuno razrješenje (S7 →
    /// <see cref="SheetArrangeOperationOutcome.InvalidGeometry"/>, bez ijednog NFP para). Nikad oboje.
    /// </summary>
    private sealed record RadRasporeda(SheetArrangeResult? Rezultat, NfpVariantResolution? Nerijeseno)
    {
        public static RadRasporeda Gotov(SheetArrangeResult rezultat) => new(rezultat, null);

        public static RadRasporeda NijeRijeseno(NfpVariantResolution razrjesenje) => new(null, razrjesenje);
    }

    /// <summary>
    /// POZADINSKA DRETVA — NFP put (dizajn spajanja §6.2):
    /// <c>ResolveVariants → (nepotpuno: S7) → CreateProvider → Arrange(input, izvor, napredak, token)</c> (N5.10).
    ///
    /// <para>Čita samo nepromjenjivi plan. UI stanje dira isključivo kroz dispatcher, uz zaštitu
    /// generacije i faze; bez dispatchera ga ne dira.</para>
    /// </summary>
    private RadRasporeda PripremiIRasporedi(
        INfpSheetArrangeStrategy strategija,
        PlanRasporeda plan,
        int generacija,
        CancellationToken cancellationToken)
    {
        var producent = _nfpBuilder!;

        // Paketi (dva ista nepravokutna komada „na preklop") ulaze u NFP kao sintetički komadi — isto kao u Popuni.
        var paketi = PaketiZaRaspored(plan);
        NfpVariantResolution Razrijesi() => producent.ResolveVariants(
            new NfpPreparationInput
            {
                Parts =
                [
                    .. plan.Konture.Select(k => new NfpPartContours { PartId = k.Key, Contours = k.Value }),
                    .. paketi.Values.Select(p => new NfpPartContours { PartId = p.PackageId, Contours = p.Hull }),
                ],
                RotationsDegrees = plan.Ulaz.AllowedRotationsDegrees,
                Options = plan.Opcije,
                AdditionalVariants = plan.DodatneVarijante,
            },
            cancellationToken);

        var razrjesenje = Razrijesi();
        var losiPaketi = paketi.Where(p => razrjesenje.UnresolvedPartIds.Contains(p.Value.PackageId)).Select(p => p.Key).ToList();
        if (losiPaketi.Count > 0)
        {
            foreach (var partId in losiPaketi)
            {
                paketi.Remove(partId);
            }

            razrjesenje = Razrijesi();
        }

        if (!razrjesenje.IsComplete)
        {
            return RadRasporeda.NijeRijeseno(razrjesenje);   // 0 NFP parova
        }

        // N5.10: NFP parovi se NE pripremaju unaprijed — izvor ih računa kad ih pretraga zatraži (P4b: na poslu od
        // 52 DXF-a 24,5 % parova, isti rezultat). Kompatibilnost razmaka/tolerancije i potpunost razrješenja provjerava
        // izvor na JEDNOM mjestu (`CreateProvider`), prije ijednog izračuna.
        var izvor = producent.CreateProvider(razrjesenje, plan.Opcije);

        // Ostatak lima: rupe i prazno područje izvan obrisa su nepomične prepreke (isti obris/razmak kao komadi).
        if (plan.Prepreke is { Count: > 0 } prepreke)
        {
            plan = plan with { Ulaz = plan.Ulaz with { Obstacles = producent.ResolveObstacles(prepreke, plan.Opcije) } };
        }

        // S pozadinske dretve UI se dira SAMO kroz dispatcher; bez njega (headless) faza i napredak se ne javljaju.
        _dispatcher?.Enqueue(() => UdjiUTrazenje(generacija));
        var napredak = _dispatcher is null ? null : new NapredakRasporeda(this, generacija);
        Volatile.Write(ref _uRupamaRaspored, 0);
        Volatile.Write(ref _rasporedRelocateTicks, 0);
        var mjerac = System.Diagnostics.Stopwatch.StartNew();
        var prvi = RasporediSPaketima(strategija, plan, paketi, izvor, napredak, cancellationToken);

        // NoChange = komadi su već točno gdje bi ih prolaz 1 stavio; „Komad u rupi" ih svejedno smije premjestiti.
        var osnova = prvi.Outcome == SheetArrangeOutcome.NoChange && plan.URupe
            ? SheetArrangeResult.Success(plan.Ulaz.Placements)
            : prvi;
        var gotov = plan.URupe && osnova.Outcome == SheetArrangeOutcome.Success
            ? DvoprolaznoURupe(strategija, plan, paketi, izvor, osnova, prvi, cancellationToken)
            : prvi;
        Volatile.Write(ref _rasporedTicks, mjerac.ElapsedTicks);
        return RadRasporeda.Gotov(gotov);
    }

    /// <summary>Paketi za „Presloži lim" / „Rasporedi sve": pozicije s barem dva nezrcaljena kandidata (vidi <see cref="PairBlocks"/>).</summary>
    private static Dictionary<Guid, PairBlocks.Package> PaketiZaRaspored(PlanRasporeda plan)
    {
        var paketi = new Dictionary<Guid, PairBlocks.Package>();
        var kutovi = plan.Ulaz.AllowedRotationsDegrees;
        if (!PairBlocks.ClosedUnderHalfTurn(kutovi))
        {
            return paketi;
        }

        foreach (var g in plan.Ulaz.Placements.GroupBy(p => p.PartId))
        {
            if (g.Count() < 2 || g.Any(p => p.Mirror != MirrorMode.None) || !plan.Konture.TryGetValue(g.Key, out var konture))
            {
                continue;
            }

            var gabariti = new Dictionary<(Guid PartId, double Kut), Aabb>();
            foreach (var kut in kutovi)
            {
                if (PlacementOrientation.Bounds(new Placement { PartId = g.Key, SheetId = Guid.Empty, RotationDegrees = kut }, konture) is { } b)
                {
                    gabariti[(g.Key, kut)] = b;
                }
            }

            if (PairBlocks.TryPackage(g.Key, konture, gabariti, kutovi, plan.Ulaz.SpacingBetweenPartsMm) is { } paket)
            {
                paketi[g.Key] = paket;
            }
        }

        return paketi;
    }

    /// <summary>
    /// Raspored s paketima: parovi kandidata iste pozicije postaju jedan paket (ljuska para), NFP slaže pakete i pojedinačne
    /// komade, a svaki paket se zatim raspakira u svoja DVA kandidata (zadržavaju svoj <see cref="Placement.Id"/>). Ako s
    /// paketima ne stane sve, raspored se ponavlja bez paketa (paketi se razbijaju) — nikad lošije od dosadašnjeg.
    /// </summary>
    private static SheetArrangeResult RasporediSPaketima(
        INfpSheetArrangeStrategy strategija,
        PlanRasporeda plan,
        Dictionary<Guid, PairBlocks.Package> paketi,
        INfpProvider izvor,
        IProgress<SheetArrangeProgress>? napredak,
        CancellationToken token)
    {
        if (paketi.Count == 0)
        {
            return strategija.Arrange(plan.Ulaz, izvor, napredak, token);
        }

        var kutovi = plan.Ulaz.AllowedRotationsDegrees;
        var okviri = new Dictionary<SheetArrangeOrientationKey, Aabb>(plan.Ulaz.OrientedBounds);
        var parovi = new Dictionary<Guid, (Placement A, Placement B, PairBlocks.Package Paket)>();
        var kandidati = new List<Placement>(plan.Ulaz.Placements.Count);
        foreach (var g in plan.Ulaz.Placements.GroupBy(p => p.PartId))
        {
            var lista = g.ToList();
            if (!paketi.TryGetValue(g.Key, out var paket))
            {
                kandidati.AddRange(lista);
                continue;
            }

            var i = 0;
            for (; i + 1 < lista.Count; i += 2)
            {
                var k = new Placement { PartId = paket.PackageId, SheetId = lista[i].SheetId, Position = lista[i].Position };
                foreach (var kut in kutovi)
                {
                    if (PlacementOrientation.Bounds(new Placement { PartId = paket.PackageId, SheetId = Guid.Empty, RotationDegrees = kut }, paket.Hull) is { } b)
                    {
                        okviri[new SheetArrangeOrientationKey(k.Id, kut)] = b;
                    }
                }

                parovi[k.Id] = (lista[i], lista[i + 1], paket);
                kandidati.Add(k);
            }

            if (i < lista.Count)
            {
                kandidati.Add(lista[i]);
            }
        }

        var sPaketima = strategija.Arrange(plan.Ulaz with { Placements = kandidati, OrientedBounds = okviri }, izvor, napredak, token);
        if (sPaketima.Outcome != SheetArrangeOutcome.Success)
        {
            token.ThrowIfCancellationRequested();
            return strategija.Arrange(plan.Ulaz, izvor, napredak, token);
        }

        var rezultat = new List<Placement>(plan.Ulaz.Placements.Count);
        foreach (var p in sPaketima.Placements)
        {
            if (!parovi.TryGetValue(p.Id, out var par))
            {
                rezultat.Add(p);
                continue;
            }

            var (a, b) = PairBlocks.Expand(p, par.Paket, plan.Konture[par.Paket.PartId]);
            rezultat.Add(par.A with { Position = a.Position, RotationDegrees = a.RotationDegrees, Mirror = a.Mirror, BoundingBox = a.BoundingBox });
            rezultat.Add(par.B with { Position = b.Position, RotationDegrees = b.RotationDegrees, Mirror = b.Mirror, BoundingBox = b.BoundingBox });
        }

        return SheetArrangeResult.Success(rezultat);
    }

    private int _uRupamaRaspored;

    /// <summary>Trajanje NFP rasporeda i koraka „premjesti u rupe" (Stopwatch ticks) — za prikaz u poruci statusa.</summary>
    private long _rasporedTicks;

    private long _rasporedRelocateTicks;

    private string TrajanjeRasporedaSuffix()
    {
        var ukupno = Volatile.Read(ref _rasporedTicks);
        if (ukupno <= 0)
        {
            return string.Empty;
        }

        var f = (double)System.Diagnostics.Stopwatch.Frequency;
        return FormattableString.Invariant(
            $" Trajanje: {ukupno / f:0.0} s (premještanje u rupe: {Volatile.Read(ref _rasporedRelocateTicks) / f:0.0} s).");
    }

    /// <summary>
    /// ADR-049 („Komad u rupi"), POZADINSKA DRETVA: prolaz 1 je običan raspored. Zatim se komadi premještaju u rupe,
    /// domaćini i unutarnji komadi se ZAKLJUČAJU (<see cref="SheetArrangeInput.Fixed"/>), a ostali kandidati se NFP-om
    /// slažu oko njih u oslobođeni prostor. Ponavlja se dok premještaja ima (najviše 3×). Zaključani komadi lima i
    /// komadi izvan odabira se nikad ne miču. Ako drugi prolaz ne uspije, ostaje prethodni valjani rezultat.
    /// </summary>
    private SheetArrangeResult DvoprolaznoURupe(
        INfpSheetArrangeStrategy strategija,
        PlanRasporeda plan,
        Dictionary<Guid, PairBlocks.Package> paketi,
        INfpProvider izvor,
        SheetArrangeResult prvi,
        SheetArrangeResult original,
        CancellationToken token)
    {
        var kandidatIds = plan.Ulaz.Placements.Select(p => p.Id).ToHashSet();
        var fiksniIds = plan.Ulaz.Fixed.Select(p => p.Id).ToHashSet();
        var rotacije = plan.Ulaz.AllowedRotationsDegrees;

        var trenutni = prvi;                      // posljednji VALJANI rezultat (samo kandidati)
        var zamrznuti = new HashSet<Guid>();      // domaćini + unutarnji komadi (podskup kandidata)
        var premjesteno = 0;

        for (var krug = 0; krug < 3; krug++)
        {
            token.ThrowIfCancellationRequested();

            var lim = plan.Lim with { Placements = [.. plan.Ulaz.Fixed, .. trenutni.Placements] };
            var relStart = System.Diagnostics.Stopwatch.GetTimestamp();
            var rel = PartInHoleFiller.Relocate(
                lim, plan.Konture, CapHoleRotations(rotacije), plan.URupeMinMm, plan.Ulaz.UsableSheetBounds, fiksniIds.Concat(zamrznuti).ToList());
            Interlocked.Add(ref _rasporedRelocateTicks, System.Diagnostics.Stopwatch.GetTimestamp() - relStart);
            if (rel.PlacedTotal == 0)
            {
                break;
            }

            var noviZamrznuti = zamrznuti.Concat(rel.MovedIds).Concat(rel.HostIds).Where(kandidatIds.Contains).ToHashSet();
            var fiksniSada = rel.Placements.Where(p => fiksniIds.Contains(p.Id) || noviZamrznuti.Contains(p.Id)).ToList();
            var slobodni = rel.Placements
                .Where(p => kandidatIds.Contains(p.Id) && !noviZamrznuti.Contains(p.Id))
                .Select(p => p with { Position = new Point2(-1.0e6, -1.0e6) })
                .ToList();

            // Zaključani u ugovoru moraju imati gabarit pod SVOJIM kutom.
            if (fiksniSada.Any(f => !plan.Ulaz.OrientedBounds.ContainsKey(new SheetArrangeOrientationKey(f.Id, f.RotationDegrees))))
            {
                break;
            }

            SheetArrangeResult drugi;
            if (slobodni.Count == 0)
            {
                drugi = SheetArrangeResult.Success([]);
            }
            else
            {
                // I drugi prolaz slaže u pakete (parovi trokuta ostaju parovi).
                drugi = RasporediSPaketima(
                    strategija,
                    plan with { Ulaz = plan.Ulaz with { Placements = slobodni, Fixed = fiksniSada } },
                    paketi,
                    izvor,
                    null,
                    token);
                if (drugi.Outcome != SheetArrangeOutcome.Success)
                {
                    break;   // zadrži prethodni valjani rezultat
                }
            }

            trenutni = SheetArrangeResult.Success(
            [
                .. fiksniSada.Where(p => kandidatIds.Contains(p.Id)),
                .. drugi.Placements,
            ]);
            zamrznuti = noviZamrznuti;
            premjesteno += rel.PlacedTotal;
        }

        if (premjesteno == 0)
        {
            return original;
        }

        Interlocked.Add(ref _uRupamaRaspored, premjesteno);
        return trenutni;
    }

    /// <summary>N5.10: napredak pretrage (komad k / N) ide na UI dretvu; primjenjuje se samo za tekuću generaciju i fazu.</summary>
    private sealed class NapredakRasporeda(NestingViewModel vm, int generacija) : IProgress<SheetArrangeProgress>
    {
        public void Report(SheetArrangeProgress value)
            => vm._dispatcher!.Enqueue(() => vm.PrikaziNapredak(generacija, value));
    }

    private void PrikaziNapredak(int generacija, SheetArrangeProgress napredak)
    {
        if (generacija != _generacija || _faza != FazaRasporeda.Trazenje || _prekidZatrazen)
        {
            return;
        }

        ArrangeStatus = FormattableString.Invariant(
            $"Raspoređivanje: komad {napredak.Done} / {napredak.Total}");
    }

    private void UdjiUTrazenje(int generacija)
    {
        if (generacija != _generacija || _faza != FazaRasporeda.PripremaNfp)
        {
            return;
        }

        _faza = FazaRasporeda.Trazenje;
        ArrangeStatus = _prekidZatrazen ? "Prekidam nakon trenutnog para…" : "Traženje rasporeda…";
    }

    private void OznaciPrekid(int generacija)
    {
        if (generacija != _generacija || _faza == FazaRasporeda.Mirovanje)
        {
            return;
        }

        // Samo NFP put registrira ovu poruku. N5.10: i tijekom pretrage se računaju parovi, a prekid čeka kraj
        // tekućeg para — u obje faze tekst je isti i točan.
        _prekidZatrazen = true;
        ArrangeStatus = "Prekidam nakon trenutnog para…";
    }

    /// <summary>Kraj rada: faza u mirovanje PRIJE terminalnog statusa, da zakašnjele poruke ne prođu.</summary>
    private void ZavrsiRad()
    {
        _faza = FazaRasporeda.Mirovanje;
        IsArranging = false;
    }

    /// <summary>
    /// Za pozive koji dolaze s dretve koja pokreće prekid (naredba „Prekini" — UI dretva). Bez dispatchera
    /// izvršava se odmah.
    /// </summary>
    private void NaUiDretvi(Action akcija)
    {
        if (_dispatcher is null)
        {
            akcija();
            return;
        }

        _dispatcher.Enqueue(akcija);
    }

    /// <summary>
    /// N5.4 (2a): je li se geometrija ijednog dijela na limu promijenila od snimke. Referentno, kao i lim:
    /// nepromijenjen dio iz keša zadržava istu listu kontura, a svaka ponovna obrada daje novu.
    /// </summary>
    private bool KontureSuPromijenjene(PlanRasporeda plan)
    {
        var items = _job.Parts.ToDictionary(p => p.Part.Id);
        foreach (var (partId, konture) in plan.Konture)
        {
            if (!items.TryGetValue(partId, out var item) || !ReferenceEquals(item.PreviewScene.Contours, konture))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Sve što raspoređivaču treba, sastavljeno na UI dretvi i nepromjenjivo nakon toga.</summary>
    private sealed record PlanRasporeda(
        NestedSheet Lim,
        ISheetArrangeStrategy Strategija,
        SheetArrangeInput Ulaz,
        NestingGeometryOptions Opcije,
        IReadOnlyDictionary<Guid, IReadOnlyList<Contour>> Konture,
        IReadOnlyList<NfpVariantKey> DodatneVarijante,
        OpsegRasporeda Opseg,
        IReadOnlyList<Placement> Novi,
        bool URupe = false,
        double URupeMinMm = 20.0,
        IReadOnlyList<IReadOnlyList<Point2>>? Prepreke = null);

    /// <summary>Naziv dijela komada (novog ili već na limu) za poruku operateru; <c>null</c> ako se ne može razriješiti.</summary>
    private string? NazivPozicije(PlanRasporeda plan, Guid? placementId)
    {
        if (placementId is not { } id)
        {
            return null;
        }

        var komad = plan.Novi.FirstOrDefault(n => n.Id == id) ?? plan.Lim.Placements.FirstOrDefault(p => p.Id == id);
        return komad is null ? null : _job.Parts.FirstOrDefault(p => p.Part.Id == komad.PartId)?.Part.Name;
    }

    /// <summary>
    /// Priprema na UI dretvi: domenske provjere prije raspoređivača i sastavljanje ulaza.
    ///
    /// <para>Vraća ili rani ishod (bez plana), ili plan. Sve što ovdje nastaje je nepromjenjivo, pa ga
    /// pozadinska dretva smije čitati bez sinkronizacije.</para>
    /// </summary>
    private (SheetArrangeOperationOutcome Rani, PlanRasporeda? Plan) PripremiRaspored(OpsegRasporeda opseg)
    {
        // Briše se na POČETKU, ne u ishodu `NoChange`: tako `NoChange` ne postavlja ništa (kako je
        // zaključano), a stara poruka o neuspjehu ne preživi sljedeće pokretanje. Bez ovoga bi operater
        // popravio lim, ponovno pokrenuo, dobio `NoChange` — i gledao staru grešku kao da još vrijedi.
        ArrangeStatus = "";

        if (_arrange is null || OpenSheet is not { } open || _job.NestingLayout is not { } layout)
        {
            return (SheetArrangeOperationOutcome.NoChange, null);
        }

        // SNIMKA IZ RASPOREDA, ne iz `OpenSheet`.
        //
        // Commit i provjera zastarjelosti čitaju raspored, pa i snimka mora doći odande — isti autoritet na
        // oba kraja. `OpenSheet` je VM kopija koju `[ObservableProperty]` NE zamijeni kad je nova vrijednost
        // strukturno jednaka, pa smije držati stariju referencu istog sadržaja. Snimka iz nje bi tada na kraju
        // pala na `ReferenceEquals` iako se ništa nije promijenilo — lažni `Stale` na svakom pokretanju.
        // `OpenSheet` ovdje služi samo da kaže KOJI je lim otvoren.
        var sheet = layout.Sheets.FirstOrDefault(s => s.Id == open.Id);
        if (sheet is null)
        {
            return (SheetArrangeOperationOutcome.NoChange, null);
        }

        // N5.11 M5: NOVI komadi za preostale količine — postoje samo u ulazu raspoređivača; upisuju se tek uz uspjeh.
        // Privremeni položaj je DALEKO izvan svakog lima: raspoređivači ga ne koriste (slažu iz gabarita), a rezultat
        // se tako nikad ne može slučajno poklopiti s ulazom i pasti u „NoChange" (što bi izgubilo nove komade).
        var vrste = opseg == OpsegRasporeda.Preostalo ? _samoVrste : null;
        var novi = opseg is OpsegRasporeda.Sve or OpsegRasporeda.Preostalo
            ? Manjak()
                .Where(m => vrste is null || vrste.Contains(m.Key))
                .SelectMany(m => Enumerable.Range(0, m.Value).Select(_ => new Placement
                {
                    PartId = m.Key,
                    SheetId = sheet.Id,
                    Position = new Point2(-1.0e6, -1.0e6),
                }))
                .ToList()
            : [];

        if (sheet.Placements.Count == 0 && novi.Count == 0)
        {
            return (SheetArrangeOperationOutcome.NoChange, null);
        }

        // N5.11 M3 („Presloži lim"): kandidati = NEzaključani, fiksni = zaključani. M4 („Rasporedi odabrano"):
        // kandidati = odabrani ∩ nezaključani, fiksni = svi ostali. Odabir se snima SADA — tijekom rada se smije
        // mijenjati. Oba popisa čuvaju poredak lima. Bez zaključanih je „Presloži lim" isti kao prije.
        var odabrani = opseg == OpsegRasporeda.Odabrano ? new HashSet<Guid>(_selected) : null;
        var noviIds = novi.Select(n => n.Id).ToHashSet();

        // „Preostalo": postojeći komadi su SVI fiksni (kao zaključani); kandidati su samo novi komadi preostalih količina.
        bool JeKandidat(Placement p)
            => noviIds.Contains(p.Id)
            || (opseg != OpsegRasporeda.Preostalo && !p.LockedByUser && (odabrani is null || odabrani.Contains(p.Id)));

        var kandidati = sheet.Placements.Where(JeKandidat).Concat(novi).ToList();
        var fiksni = sheet.Placements.Where(p => !JeKandidat(p)).ToList();
        if (kandidati.Count == 0)
        {
            return (SheetArrangeOperationOutcome.NoChange, null);   // nema što pomaknuti (sve zaključano / ništa odabrano)
        }

        var profile = _job.NestingProfile;

        // KORISNA PLOHA: ploha lima umanjena za marginu PO STRANI. Margina ulazi u geometriju ovdje i samo
        // ovdje — raspoređivač je više ne vidi, pa je ne može ni zaboraviti ni primijeniti dvaput.
        if (OpenSheetBounds is not { } sheetBox)
        {
            return (SheetArrangeOperationOutcome.InvalidSheet, null);   // zaliha obrisana → nema plohe
        }

        // N6.0: margina i razmak su svojstvo LIMA (autoritet nakon materijalizacije), ne profila posla.
        var margin = Math.Max(0.0, sheet.EdgeMarginMm);
        var usable = new Aabb(
            sheetBox.MinX + margin, sheetBox.MinY + margin,
            sheetBox.MaxX - margin, sheetBox.MaxY - margin);

        // Lim manji od dvostruke margine je LEGITIMNO korisničko stanje, ne greška koda — pa ishod, a ne
        // iznimka. Otkriva se PRIJE sastavljanja ulaza, da raspoređivač nikad ne vidi neispravnu plohu.
        if (usable.Width <= 0.0 || usable.Height <= 0.0)
        {
            ArrangeStatus = "Margina od ruba je prevelika za ovaj lim - nema korisne plohe.";
            return (SheetArrangeOperationOutcome.InvalidSheet, null);
        }

        var rotations = CanonicalRotations(profile.AllowedRotations);
        var items = _job.Parts.ToDictionary(p => p.Part.Id);
        var bounds = new Dictionary<SheetArrangeOrientationKey, Aabb>(sheet.Placements.Count * rotations.Count);

        // N5.4 (2a): referenca kontura svakog dijela na limu. ISTA mapa ide NFP producentu i provjeri
        // zastarjelosti — ono što se računa je točno ono što se na kraju uspoređuje.
        var konture = new Dictionary<Guid, IReadOnlyList<Contour>>();

        foreach (var placement in sheet.Placements.Concat(novi))
        {
            if (!items.TryGetValue(placement.PartId, out var item))
            {
                // Pozicija je nadživjela svoj dio (dio obrisan iz posla). Komad bez geometrije se ne može
                // smjestiti, a ispuštanje bi razbilo invariant identiteta — pa operacija staje i pokazuje NA
                // KOJI komad. Dijeli ishod s „ne stane", ali NE i tekst: enum ne razlikuje ta dva uzroka, a
                // operater mora. Kandidat za vlastiti ishod kad se pokaže da treba.
                ArrangeStatus = FormattableString.Invariant(
                    $"Pozicija {placement.Id} nema geometriju (dio je obrisan iz posla).");
                return (SheetArrangeOperationOutcome.PieceDoesNotFit, null);
            }

            konture.TryAdd(placement.PartId, item.PreviewScene.Contours);

            // N5.11 M3: fiksni treba gabarit samo pod SVOJIM kutom (ne miče se); kandidat pod svakim dopuštenim.
            // Proba zadržava zrcaljenje — isti lanac (PlacementTransform) kao crtanje i NFP varijanta.
            IReadOnlyList<double> kutovi = JeKandidat(placement) ? rotations : [placement.RotationDegrees];
            foreach (var rotation in kutovi)
            {
                // Gabarit u ORIJENTIRANIM LOKALNIM koordinatama: `Position = (0,0)`. Odatle raspoređivač
                // dobiva i veličinu i `Min` za izvod položaja.
                var probe = placement with { Position = new Point2(0.0, 0.0), RotationDegrees = rotation };
                if (PlacementOrientation.Bounds(probe, item.PreviewScene.Contours) is not { } box)
                {
                    ArrangeStatus = FormattableString.Invariant(
                        $"Pozicija {placement.Id} nema mjerljivu geometriju.");
                    return (SheetArrangeOperationOutcome.PieceDoesNotFit, null);
                }

                bounds[new SheetArrangeOrientationKey(placement.Id, rotation)] = box;
            }
        }

        // N5.11 M3: neispravan fiksni (izvan lima, preklop s drugim zaključanim, nepodržan kut) je greška ULAZA —
        // otkriva se OVDJE, prije raspoređivača i prije bilo kakve promjene: bez rezultata, bez koraka povijesti.
        if (ProvjeriFiksne(sheet, fiksni, items, sheetBox) is { } greska)
        {
            ArrangeStatus = greska;
            return (SheetArrangeOperationOutcome.InvalidFixedPlacement, null);
        }

        var strategija = _arrange
            .Resolve(ArrangeStrategyIdOf(profile));

        var razmak = Math.Max(0.0, sheet.PartSpacingMm);
        var ulaz = new SheetArrangeInput
        {
            UsableSheetBounds = usable,
            SpacingBetweenPartsMm = razmak,
            AllowedRotationsDegrees = rotations,
            Placements = kandidati,
            Fixed = fiksni,
            OrientedBounds = bounds,
        };

        // N5.4 (S2): opcije geometrije IZRIČITO — razmak iz istog izraza kao ulaz, tolerancija iz jedinog
        // imenovanog izvora. Producent ništa ne nagađa; VM ih provjerava nad pripremljenim skupom.
        var opcije = new NestingGeometryOptions
        {
            SpacingBetweenPartsMm = razmak,
            TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
        };

        return (
            SheetArrangeOperationOutcome.NoChange,
            new PlanRasporeda(
                sheet, strategija, ulaz, opcije, konture, DodatneVarijante(kandidati, fiksni, rotations), opseg, novi,
                PartInHoleSettings.IsEnabled(profile), PartInHoleSettings.MinSizeMm(profile),
                _job.Sheets.FirstOrDefault(z => z.Id == sheet.SheetStockId) is { IsRemnant: true } ostatak
                    ? RemnantObstacles.For(ostatak)
                    : null));
    }

    /// <summary>
    /// N5.11 M3: NFP varijante izvan osnovnih (dio × dopušteni kut, bez zrcaljenja): fiksni u STVARNOJ orijentaciji i
    /// ZRCALJENI kandidati pod svakim dopuštenim kutom sa svojim zrcaljenjem (odluka a). Bez ičega od toga — prazno, pa je
    /// razrješenje isto kao prije.
    /// </summary>
    private static List<NfpVariantKey> DodatneVarijante(
        List<Placement> kandidati, List<Placement> fiksni, List<double> rotations)
    {
        var kljucevi = fiksni
            .Select(f => new NfpVariantKey(f.PartId, f.RotationDegrees) { Mirror = f.Mirror })
            .Concat(kandidati
                .Where(k => k.Mirror != MirrorMode.None)
                .SelectMany(k => rotations.Select(kut => new NfpVariantKey(k.PartId, kut) { Mirror = k.Mirror })));

        return [.. kljucevi.Distinct()];
    }

    /// <summary>
    /// N5.11 M3: provjera zaključanih komada prije raspoređivača. Vraća poruku za operatera ili <c>null</c>.
    ///
    /// <list type="bullet">
    ///   <item>kut koji nije višekratnik 90° — raspoređivač ga kao prepreku ne podržava (ugovor fiksnih, M2);</item>
    ///   <item>izvan lima — ista mjera kao oznaka <c>IsOutsideSheet</c> (gabarit metala prema rubu LIMA, ne korisne plohe:
    ///     fiksni u pojasu margine NIJE greška);</item>
    ///   <item>metalni preklop s drugim zaključanim — <see cref="PlacedMetal.Overlaps"/>, dodir uključen (H3).</item>
    /// </list>
    ///
    /// Komadi se imenuju REDNIM BROJEM rezanja — taj broj operater vidi na limu, uz lokot.
    /// </summary>
    private static string? ProvjeriFiksne(
        NestedSheet sheet, List<Placement> fiksni, Dictionary<Guid, PartItemViewModel> items, Aabb sheetBox)
    {
        if (fiksni.Count == 0)
        {
            return null;
        }

        var redni = new Dictionary<Guid, int>(sheet.Placements.Count);
        for (var i = 0; i < sheet.Placements.Count; i++)
        {
            redni[sheet.Placements[i].Id] = i + 1;
        }

        var metali = new List<(Placement Komad, PlacedMetal Metal)>(fiksni.Count);
        foreach (var f in fiksni)
        {
            var kvocijent = f.RotationDegrees / 90.0;
            if (f.RotationDegrees < 0.0 || f.RotationDegrees >= 360.0 || Math.Abs(kvocijent - Math.Round(kvocijent)) > 1e-9)
            {
                return FormattableString.Invariant(
                    $"{Fiksni(f)} {redni[f.Id]} je pod kutom {f.RotationDegrees}° - kao prepreka je podržan samo višekratnik 90°. Lim nije promijenjen.");
            }

            var metal = PlacedMetal.From(f, items[f.PartId].PreviewScene.Contours);
            if (!sheetBox.Contains(metal.Bounds))
            {
                return f.LockedByUser
                    ? FormattableString.Invariant(
                        $"Zaključani komad {redni[f.Id]} je izvan lima. Pomakni ga ili otključaj. Lim nije promijenjen.")
                    : FormattableString.Invariant(
                        $"Neodabrani komad {redni[f.Id]} je izvan lima. Pomakni ga ili ga dodaj u odabir. Lim nije promijenjen.");
            }

            metali.Add((f, metal));
        }

        for (var i = 0; i < metali.Count; i++)
        {
            for (var j = i + 1; j < metali.Count; j++)
            {
                if (metali[i].Metal.Overlaps(metali[j].Metal))
                {
                    var (a, b) = (metali[i].Komad, metali[j].Komad);
                    return a.LockedByUser && b.LockedByUser
                        ? FormattableString.Invariant(
                            $"Zaključani komadi {redni[a.Id]} i {redni[b.Id]} se preklapaju. Razmakni ih ili otključaj jedan. Lim nije promijenjen.")
                        : FormattableString.Invariant(
                            $"Komadi {redni[a.Id]} i {redni[b.Id]}, koji ostaju na mjestu, se preklapaju. Razmakni ih ili dodaj u odabir. Lim nije promijenjen.");
                }
            }
        }

        return null;

        static string Fiksni(Placement p) => p.LockedByUser ? "Zaključani komad" : "Neodabrani komad";
    }

    /// <summary>
    /// Commit na UI dretvi: prevođenje ishoda raspoređivača, invariant identiteta i upis.
    ///
    /// <para>Upisuje u TRENUTNI raspored, ne u snimku s početka: drugi limovi su se u međuvremenu mogli
    /// promijeniti i ne smiju se vratiti na staro. Asinkrona varijanta prije poziva provjerava da je SAM
    /// ovaj lim nepromijenjen.</para>
    /// </summary>
    private SheetArrangeOperationOutcome PredajRaspored(PlanRasporeda plan, SheetArrangeResult result)
    {
        var sheet = plan.Lim;
        switch (result.Outcome)
        {
            case SheetArrangeOutcome.NoChange:
                // Ni commit, ni korak povijesti. Poruka DA (revizija N5.2, odluka Ivana): uz skočni status bez
                // poruke bi operacija samo „nestala", a operater ne bi znao je li uopće išta napravljeno.
                ArrangeStatus = NemaPromjena;
                return SheetArrangeOperationOutcome.NoChange;

            case SheetArrangeOutcome.PieceDoesNotFit:
                // `FailedPlacementId` se NE gubi samo zato što je javni ishod enum — poruka nosi NAZIV pozicije, i za
                // novi komad i za komad koji već leži na limu (operateru Id ne znači ništa). Bez naziva (dio obrisan)
                // → općenita poruka; Id se nikad ne prikazuje.
                ArrangeStatus = NazivPozicije(plan, result.FailedPlacementId) is { } naziv
                    ? FormattableString.Invariant(
                        $"Pozicija {naziv} ne stane na korisnu plohu ni u jednoj dopuštenoj orijentaciji.")
                    : "Jedan komad ne stane na korisnu plohu ni u jednoj dopuštenoj orijentaciji.";
                return SheetArrangeOperationOutcome.PieceDoesNotFit;

            case SheetArrangeOutcome.CannotArrangeAll:
                ArrangeStatus = "Komadi pojedinačno stanu, ali ne svi zajedno na ovaj lim.";
                return SheetArrangeOperationOutcome.CannotArrangeAll;

            default:
                break;
        }

        // INVARIANT IDENTITETA — jedina provjera koju radi ViewModel, i jedina koja mu i pripada.
        //
        // `Count` + `SetEquals` JEST provjera multiseta, jer je `Placement.Id` jedinstven po limu. Geometrijska
        // valjanost ostaje na raspoređivaču: druga, slabija vlast nad istim rezultatom tiho bi prihvaćala ono
        // što je jača odbila (`HasCollision` ne zna ni za razmak ni za marginu).
        //
        // N5.11 M3: usporedba je s KANDIDATIMA (ulaz raspoređivača), ne s cijelim limom — fiksni se ne vraćaju.
        var kandidati = plan.Ulaz.Placements;
        if (result.Placements.Count != kandidati.Count
            || !result.Placements.Select(p => p.Id).ToHashSet().SetEquals(kandidati.Select(p => p.Id)))
        {
            // Formulirano kao greška programa, ne kao uputa operateru: on tu ništa ne može popraviti.
            ArrangeStatus = "Greška raspoređivača: vratio je drukčiji skup komada. Raspored nije promijenjen.";
            return SheetArrangeOperationOutcome.StrategyContractViolation;
        }

        if (_job.NestingLayout is not { } layout)
        {
            return SheetArrangeOperationOutcome.NoChange;
        }

        // N5.11 M5: količine su se mogle promijeniti dok je raspored trajao (npr. smanjena količina pozicije). Novi
        // komadi smiju popuniti samo manjak koji i SADA postoji — inače bi lim imao više komada nego što posao traži.
        if (plan.Novi.Count > 0)
        {
            var sadaManjak = Manjak();
            var prekoracenje = plan.Novi
                .GroupBy(p => p.PartId)
                .Any(g => !sadaManjak.TryGetValue(g.Key, out var m) || g.Count() > m);
            if (prekoracenje)
            {
                ArrangeStatus = "Količine su promijenjene tijekom raspoređivanja. Rezultat je odbačen.";
                return SheetArrangeOperationOutcome.Stale;
            }
        }

        // N5.11 M3: upis PO ID-u u poretku lima — kandidat dobiva novi položaj i kut, zaključani ostaje kakav jest,
        // mjesto u listi (redoslijed rezanja) se ne mijenja. Bez zaključanih je to isto što i cijela lista rezultata.
        // M5: novi komadi idu na KRAJ liste, u poretku u kojem su nastali.
        var rezultat = result.Placements.ToDictionary(p => p.Id);
        var novaPloca = sheet with
        {
            Placements =
            [
                .. sheet.Placements.Select(p => rezultat.TryGetValue(p.Id, out var r) ? r : p),
                .. plan.Novi.Select(n => rezultat[n.Id]),
            ],
        };
        int uRupama;
        if (plan.Strategija is INfpSheetArrangeStrategy)
        {
            // NFP put je komade u rupe već smjestio dvoprolazno (DvoprolaznoURupe) — bez dodatnog premještanja.
            uRupama = Volatile.Read(ref _uRupamaRaspored);
        }
        else
        {
            novaPloca = RelocateIntoHoles(novaPloca, OpenSheet?.Id == sheet.Id ? OpenSheetBounds : null, out uRupama);
        }

        if (plan.URupe && uRupama > 0)
        {
            // Unutarnji komad se reže prije komada u čijoj je rupi.
            novaPloca = novaPloca with { Placements = [.. PartInHoleFiller.InnerBeforeHost(novaPloca, plan.Konture)] };
        }

        // Prazni limovi iste grupe (npr. lim s kojeg su obrisani svi komadi) nestaju s rasporedom — inače brojač „2/2"
        // pokazuje lim na kojem nema ničega. Raspoređivani lim ostaje uvijek.
        layout = BezPraznihLimova(layout, sheet.Id, out var uklonjeniLimovi);
        ReplaceSheet(
            layout,
            novaPloca,
            countsChanged: plan.Novi.Count > 0 || uklonjeniLimovi > 0,
            description: plan.Opseg switch
            {
                OpsegRasporeda.Odabrano => "Raspored odabranih",
                OpsegRasporeda.Sve => "Rasporedi sve",
                OpsegRasporeda.Preostalo => "Rasporedi preostale",
                _ => "Automatski raspored lima",
            });

        WritePocketReport(novaPloca, OpenSheet?.Id == sheet.Id ? OpenSheetBounds : null);

        var naMjestu = sheet.Placements.Count + plan.Novi.Count - kandidati.Count;
        if (plan.Opseg == OpsegRasporeda.Preostalo)
        {
            ArrangeStatus = FormattableString.Invariant(
                $"Raspoređeno preostalo: {plan.Novi.Count} novih komada, {naMjestu} ostaje na mjestu.")
                + RelocatedSuffix(uRupama) + (plan.Strategija is INfpSheetArrangeStrategy ? TrajanjeRasporedaSuffix() : string.Empty);
            return SheetArrangeOperationOutcome.Success;
        }

        if (plan.Opseg == OpsegRasporeda.Sve)
        {
            ArrangeStatus = FormattableString.Invariant(
                $"Raspoređeno sve: {result.Placements.Count} komada, od toga {plan.Novi.Count} novih, {naMjestu} zaključanih na mjestu.")
                + RelocatedSuffix(uRupama) + (plan.Strategija is INfpSheetArrangeStrategy ? TrajanjeRasporedaSuffix() : string.Empty);
            return SheetArrangeOperationOutcome.Success;
        }

        ArrangeStatus = plan.Opseg == OpsegRasporeda.Odabrano
            ? FormattableString.Invariant(
                $"Odabrani komadi su raspoređeni ({result.Placements.Count} komada, {naMjestu} ostaje na mjestu).")
            : naMjestu == 0
                ? FormattableString.Invariant($"Lim je automatski raspoređen ({result.Placements.Count} komada).")
                : FormattableString.Invariant(
                    $"Lim je automatski raspoređen ({result.Placements.Count} komada, {naMjestu} zaključanih na mjestu).");
        ArrangeStatus += RelocatedSuffix(uRupama) + (plan.Strategija is INfpSheetArrangeStrategy ? TrajanjeRasporedaSuffix() : string.Empty);
        return SheetArrangeOperationOutcome.Success;
    }

    /// <summary>
    /// Dopuštene rotacije u kanonskom obliku: normalizirane u [0°, 360°), bez duplikata, U ZATEČENOM
    /// POREDAKU — poredak u profilu je poredak preferencije, pa se ne sortira.
    ///
    /// <para>Prazan skup daje samo 0°: raspoređivač bez ijedne dopuštene orijentacije ne bi mogao ništa
    /// smjestiti, a to bi bio neprozirni `PieceDoesNotFit` umjesto očekivanog ponašanja.</para>
    /// </summary>
    private static List<double> CanonicalRotations(IReadOnlyList<int> allowed)
    {
        var result = new List<double>(allowed.Count);
        foreach (var degrees in allowed)
        {
            var normalized = ((degrees % 360) + 360) % 360;
            if (!result.Contains(normalized))
            {
                result.Add(normalized);
            }
        }

        if (result.Count == 0)
        {
            result.Add(0.0);
        }

        return result;
    }

    /// <summary>Primjena po Id-u — javno radi testova i budućih pozivatelja (npr. kontekstni izbornik).</summary>
    public void ApplyCutOrderStrategy(string strategyId)
    {
        if (_cutOrder is null || OpenSheet is not { } sheet || _job.NestingLayout is not { } layout)
        {
            return;
        }

        var strategy = _cutOrder.Resolve(strategyId);
        var ordered = strategy.Order(BuildCutOrderInput(sheet));

        // Obrana u dubinu: strategija smije samo PRESLOŽITI. Da vrati drukčiji skup, tiho bismo izgubili ili
        // udvostručili komad — pa se tada ne mijenja ništa.
        if (ordered.Count != sheet.Placements.Count
            || !ordered.Select(p => p.Id).ToHashSet().SetEquals(sheet.Placements.Select(p => p.Id)))
        {
            return;
        }

        ReplaceSheet(
            layout,
            sheet with { Placements = [.. ordered], CutOrderStrategyId = strategy.Id },
            countsChanged: false,
            description: FormattableString.Invariant($"Preslagivanje: {strategy.DisplayName}"));

        NotifyOrderChanged();
        OnPropertyChanged(nameof(AppliedCutOrderStrategyId));
        RaiseStrategyFlags();
    }

    /// <summary>
    /// Ulaz za strategiju: SVJEŽI gabariti i, kad je putanja dostupna, stvarne ulazne/izlazne točke.
    ///
    /// Gabariti se uzimaju iz <see cref="OpenSheetPlacements"/> jer su ondje preračunati iz kontura;
    /// <c>Placement.BoundingBox</c> u modelu zna biti zastario (N2d nalaz) i namjerno se ne čita.
    /// </summary>
    private SheetCutOrderInput BuildCutOrderInput(NestedSheet sheet)
    {
        var bounds = new Dictionary<Guid, Aabb>(OpenSheetPlacements.Count);
        foreach (var placed in OpenSheetPlacements)
        {
            bounds[placed.Placement.Id] = placed.Placement.BoundingBox;
        }

        return new SheetCutOrderInput
        {
            Placements = sheet.Placements,
            Bounds = bounds,
            PathEnds = BuildPathEnds(sheet),
        };
    }

    /// <summary>
    /// Stvarne ulazne/izlazne točke po komadu, iz VEĆ TRANSFORMIRANIH sekvenci (<c>SheetProgram</c>).
    ///
    /// Prazno kad lim nije spreman za G-kod: <c>Compose</c> tada ne može dati sekvence (baca na placementu bez
    /// rezultata), pa `nearest-neighbor` radije ostavlja red nepromijenjen nego da ga složi po izmišljenim
    /// točkama.
    /// </summary>
    private Dictionary<Guid, PlacementPathEnds> BuildPathEnds(NestedSheet sheet)
    {
        var ends = new Dictionary<Guid, PlacementPathEnds>();
        if (_composer is null || _sheetReadiness is not { Ready: true })
        {
            return ends;
        }

        var programs = _composer.Compose(new NestingLayout { Sheets = [sheet] }, CollectResults());
        if (programs.Count != 1)
        {
            return ends;
        }

        foreach (var operation in programs[0].Operations.OfType<PlacementOperation>())
        {
            var sequences = operation.Toolpath.Sequences;
            if (sequences.Count > 0)
            {
                ends[operation.PlacementId] =
                    new PlacementPathEnds(sequences[0].PiercePoint, sequences[^1].EndPoint);
            }
        }

        return ends;
    }

    // ---- A2.1: orijentacija postavljenog komada (rotacija i zrcaljenje) ------------------------------

    /// <summary>Ima li što rotirati/zrcaliti — barem jedan odabran komad na otvorenom limu.</summary>
    public bool CanOrientSelection => _selected.Count > 0 && OpenSheet is not null;

    /// <summary>A2.1: zakreni odabrane komade 90° ULIJEVO (suprotno od kazaljke).</summary>
    [RelayCommand(CanExecute = nameof(CanOrientSelection))]
    private void RotateSelectionLeft()
        => OrientSelection((p, c) => PlacementOrientation.Rotate(p, c, 90), "Zakretanje 90° ulijevo");

    /// <summary>A2.1: zakreni odabrane komade 90° UDESNO.</summary>
    [RelayCommand(CanExecute = nameof(CanOrientSelection))]
    private void RotateSelectionRight()
        => OrientSelection((p, c) => PlacementOrientation.Rotate(p, c, -90), "Zakretanje 90° udesno");

    /// <summary>A2.1: okreni odabrane komade za 180°.</summary>
    [RelayCommand(CanExecute = nameof(CanOrientSelection))]
    private void RotateSelectionHalfTurn()
        => OrientSelection((p, c) => PlacementOrientation.Rotate(p, c, 180), "Okretanje za 180°");

    /// <summary>A2.1: zrcali odabrane komade VODORAVNO (toggle prema nezrcaljenom).</summary>
    [RelayCommand(CanExecute = nameof(CanOrientSelection))]
    private void MirrorSelectionHorizontal()
        => OrientSelection((p, c) => PlacementOrientation.ToggleMirror(p, c, MirrorMode.Horizontal), "Zrcaljenje vodoravno");

    /// <summary>A2.1: zrcali odabrane komade OKOMITO (toggle prema nezrcaljenom).</summary>
    [RelayCommand(CanExecute = nameof(CanOrientSelection))]
    private void MirrorSelectionVertical()
        => OrientSelection((p, c) => PlacementOrientation.ToggleMirror(p, c, MirrorMode.Vertical), "Zrcaljenje okomito");

    /// <summary>
    /// Primijeni promjenu orijentacije na SVE odabrane komade — svaki oko SVOG središta (odluka Ivana).
    ///
    /// Nema „pivota grupe": razmaci i raspored selekcije ostaju kakvi jesu, a svaki komad se zavrti na svom
    /// mjestu. To je i ono što operater vidi kod Lanteka, i ne traži nikakav novi geometrijski pojam.
    ///
    /// REDOSLIJED SE NE DIRA. Lista se prolazi u zatečenom poretku i vraća jednako duga, pa N3 redni brojevi i
    /// <c>CutOrderStrategyId</c> ostaju netaknuti — rotacija je promjena GEOMETRIJE, ne odluke o redoslijedu.
    ///
    /// Sve u JEDNOM <see cref="ReplaceSheet"/>: jedan klik = jedan korak povijesti, jedna obnova scene, jedno
    /// preračunavanje putanje.
    /// </summary>
    private void OrientSelection(Func<Placement, IReadOnlyList<Contour>, Placement> change, string description)
    {
        if (_selected.Count == 0 || OpenSheet is not { } sheet || _job.NestingLayout is not { } layout)
        {
            return;
        }

        var items = _job.Parts.ToDictionary(p => p.Part.Id);
        var updated = new List<Placement>(sheet.Placements.Count);
        var touched = false;

        foreach (var placement in sheet.Placements)
        {
            if (_selected.Contains(placement.Id) && items.TryGetValue(placement.PartId, out var item))
            {
                updated.Add(change(placement, item.PreviewScene.Contours));
                touched = true;
                continue;
            }

            updated.Add(placement);
        }

        if (!touched)
        {
            return;   // selekcija nije na ovom limu (ili su dijelovi u međuvremenu obrisani)
        }

        ReplaceSheet(layout, sheet with { Placements = updated }, countsChanged: false, description: description);
    }

    // ---- N5.11 M3: zaključavanje komada --------------------------------------------------------------

    /// <summary>
    /// Zaključaj odabrane komade: automatski raspoređivači ih od sada ne miču. Trajno svojstvo
    /// (<c>Placement.LockedByUser</c>, sprema se u projekt). Jedan korak povijesti; bez promjene ako su svi već
    /// zaključani. Omogućenost dijeli s orijentacijom (ima li odabira), pa ne može zaostati za stanjem nakon Undo.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanOrientSelection))]
    private void LockSelection() => SetSelectionLock(locked: true, "Zaključavanje");

    /// <summary>Otključaj odabrane komade. Jedan korak povijesti; bez promjene ako nijedan nije zaključan.</summary>
    [RelayCommand(CanExecute = nameof(CanOrientSelection))]
    private void UnlockSelection() => SetSelectionLock(locked: false, "Otključavanje");

    /// <summary>
    /// Postavi zaključanost odabranih komada. Lista i poredak (redoslijed rezanja) se ne diraju, položaj i kut
    /// također — mijenja se samo zastavica. Sve u JEDNOM <see cref="ReplaceSheet"/>.
    /// </summary>
    private void SetSelectionLock(bool locked, string description)
    {
        if (_selected.Count == 0 || OpenSheet is not { } sheet || _job.NestingLayout is not { } layout)
        {
            return;
        }

        var promijenjeno = 0;
        var updated = new List<Placement>(sheet.Placements.Count);
        foreach (var placement in sheet.Placements)
        {
            if (_selected.Contains(placement.Id) && placement.LockedByUser != locked)
            {
                updated.Add(placement with { LockedByUser = locked });
                promijenjeno++;
                continue;
            }

            updated.Add(placement);
        }

        if (promijenjeno == 0)
        {
            return;   // ništa za promijeniti — ni korak povijesti
        }

        ReplaceSheet(
            layout,
            sheet with { Placements = updated },
            countsChanged: false,
            description: promijenjeno > 1 ? FormattableString.Invariant($"{description} ({promijenjeno})") : description);

        // „Presloži lim" traži barem jedan nezaključan komad.
        NotifyOrderChanged();
    }

    // ---- C: nul-točka lima ---------------------------------------------------------------------------

    /// <summary>
    /// C: nul-točka otvorenog lima — točka koju stroj vidi kao <c>X0 Y0</c>. <c>null</c> kad lim nije otvoren.
    ///
    /// Cijeli nesting model ostaje u koordinatama lima; ova točka djeluje ISKLJUČIVO pri emisiji G-koda.
    /// </summary>
    public Point2? SheetWorkOrigin => OpenSheet?.WorkOrigin;

    /// <summary>Ponuda sidara — 9 pozicija na okviru lima. Prazno kad lim nije otvoren.</summary>
    public IReadOnlyList<OriginAnchor> WorkOriginAnchors => HasOpenSheet ? AllAnchors : [];

    private static readonly OriginAnchor[] AllAnchors = Enum.GetValues<OriginAnchor>();

    public bool CanSetWorkOrigin => OpenSheet is not null && OpenSheetBounds is not null;

    /// <summary>
    /// C: postavi nul-točku na jedno od 9 sidara STVARNOG okvira lima.
    ///
    /// Okvir je lim (<see cref="OpenSheetBounds"/>), ne gabarit reza: nul-točka opisuje gdje operater
    /// postavlja X0/Y0 na fizičkom komadu lima, a ne koliko ga raspored troši.
    ///
    /// Jedan poziv = jedan <see cref="ReplaceSheet"/> = jedan korak povijesti. Putanja, gabarit reza,
    /// redoslijed i pozicije se NE mijenjaju — mijenja se samo ono što izlazi prema stroju.
    /// </summary>
    public void SetWorkOriginAnchor(OriginAnchor anchor)
    {
        if (OpenSheet is not { } sheet
            || _job.NestingLayout is not { } layout
            || OpenSheetBounds is not { } bounds)
        {
            return;
        }

        // Nova nul-točka počinje s rotacijom 0° (X udesno, Y gore); rotaciju operater zatim bira izričito.
        ApplyWorkOrigin(layout, sheet, OriginAnchorService.AnchorPoint(bounds, anchor), 0);
    }

    /// <summary>
    /// Rotacija koordinatnog sustava stroja otvorenog lima: kut osi X stroja od osi X lima suprotno od kazaljke (0/90/180/270).
    /// Zadano 0 (X udesno, Y gore). Kao i nul-točka djeluje ISKLJUČIVO pri emisiji G-koda i na crtež osi — raspored se ne mijenja.
    /// </summary>
    public int SheetWorkRotationDegrees => OpenSheet?.WorkRotationDegrees ?? 0;

    /// <summary>Dopuštene rotacije sustava stroja (ponuda u izborniku nul-točke).</summary>
    public IReadOnlyList<int> WorkRotationChoices { get; } = [0, 90, 180, 270];

    /// <summary>
    /// Postavi rotaciju sustava stroja, uz ZADRŽANU nul-točku. Jedan poziv = jedan korak povijesti. Vrijednost se svodi na 0/90/180/270
    /// (npr. −90 → 270); sve drugo se ignorira.
    /// </summary>
    public void SetWorkRotation(int degrees)
    {
        if (degrees % 90 != 0
            || OpenSheet is not { } sheet
            || _job.NestingLayout is not { } layout)
        {
            return;
        }

        ApplyWorkOrigin(layout, sheet, sheet.WorkOrigin, ((degrees % 360) + 360) % 360);
    }

    /// <summary>C: vrati nul-točku u donji lijevi kut lima i sustav stroja u zadani položaj (X udesno, Y gore).</summary>
    [RelayCommand(CanExecute = nameof(CanSetWorkOrigin))]
    private void ResetWorkOrigin()
    {
        if (OpenSheet is { } sheet && _job.NestingLayout is { } layout)
        {
            ApplyWorkOrigin(layout, sheet, Point2.Origin, 0);
        }
    }

    private void ApplyWorkOrigin(NestingLayout layout, NestedSheet sheet, Point2 origin, int rotationDegrees)
    {
        if (sheet.WorkOrigin == origin && sheet.WorkRotationDegrees == rotationDegrees)
        {
            return;   // ista točka i rotacija → nema promjene, nema koraka povijesti
        }

        // `countsChanged: false` — broj komada se ne dira. Putanja se preračunava jer prolazi kroz
        // `RebuildPlacements`, ali REZULTAT joj je identičan: nul-točka ni rotacija ne ulaze ni u jedan njezin ulaz.
        ReplaceSheet(
            layout, sheet with { WorkOrigin = origin, WorkRotationDegrees = rotationDegrees }, countsChanged: false, description: "Nul-točka lima");
        OnPropertyChanged(nameof(SheetWorkOrigin));
        OnPropertyChanged(nameof(SheetWorkRotationDegrees));
        OnPropertyChanged(nameof(WorkOriginLabel));
        OnPropertyChanged(nameof(SelectedWorkOriginAnchor));
    }

    /// <summary>
    /// KOJE je sidro trenutno aktivno, ili <c>null</c> ako nula ne leži ni na jednom (npr. ručno upisana
    /// koordinata, ili lim nije otvoren).
    ///
    /// Postoji zbog rastera 3×3 u sučelju: tekstualni izbornik nije morao znati što je odabrano, mreža mora —
    /// inače operater vidi devet jednakih točaka i nijednu oznaku gdje mu je nula.
    ///
    /// Usporedba ide preko <see cref="OriginAnchorService.AnchorPoint"/>, dakle po ISTOJ funkciji kojom je
    /// točka i postavljena. Zato ovdje nema tolerancije: vrijednost je nastala tom funkcijom ili nije.
    /// </summary>
    public OriginAnchor? SelectedWorkOriginAnchor
    {
        get
        {
            if (SheetWorkOrigin is not { } origin || OpenSheetBounds is not { } bounds)
            {
                return null;
            }

            foreach (var anchor in AllAnchors)
            {
                if (OriginAnchorService.AnchorPoint(bounds, anchor) == origin)
                {
                    return anchor;
                }
            }

            return null;
        }
    }

    /// <summary>
    /// Gdje je nula, za prikaz.
    ///
    /// <para>U ishodištu piše „Default (donji lijevi kut)", a ne puka „0, 0" ni raniji „Kut lima" (odluka
    /// Ivana): operater treba vidjeti da je to ZATEČENO stanje koje nije birao, i istodobno GDJE ta nula
    /// fizički leži. „Kut lima" je govorio drugo bez prvog — izgledalo je kao ravnopravan izbor među devet
    /// sidara, iako je riječ o polaznoj vrijednosti.</para>
    /// </summary>
    public string WorkOriginLabel => SheetWorkOrigin is { } o
        ? o == Point2.Origin && SheetWorkRotationDegrees == 0
            ? "Default (donji lijevi kut)"
            : "0,0"   // nova nula je baza: piše samo 0,0, a smjer osi X/Y vidi se na crtežu
        : "";

    // ---- N6.0: margina i razmak LIMA ----------------------------------------------------------------

    /// <summary>
    /// N6.0 (D3/D4): margina od ruba i razmak komada OTVORENOG lima, kao tekst za flyout uz Nul-točku. Tekst, ne
    /// broj: polje prima „5,5" i prazno; parsira se u naredbi (isti obrazac kao A2.2).
    /// </summary>
    [ObservableProperty]
    private string _sheetEdgeMarginText = "";

    /// <inheritdoc cref="SheetEdgeMarginText"/>
    [ObservableProperty]
    private string _sheetPartSpacingText = "";

    /// <summary>Razmak unutar rupe/udubine kao postotak razmaka komada (0 do 100).</summary>
    [ObservableProperty]
    private string _sheetHoleSpacingText = "";

    /// <summary>
    /// Kvačica „Za sve limove isto": promjena margine, razmaka i razmaka u rupi vrijedi za SVE limove rasporeda (jedan korak
    /// povijesti), a novi lim pri otvaranju preuzima ručno postavljeno pravilo. Isključeno = samo otvoreni lim.
    /// </summary>
    [ObservableProperty]
    private bool _sheetApplyToAll = true;

    /// <summary>Uređivanje traži otvoren lim i da raspored ne traje.</summary>
    public bool CanEditSheetSpacing => OpenSheet is not null && !IsArranging;

    /// <summary>Sadržaj gumba na traci, npr. „Margina 10 · Razmak 5". Prazno kad lim nije otvoren.</summary>
    public string SheetSpacingLabel => OpenSheet is { } s
        ? FormattableString.Invariant($"Margina {s.EdgeMarginMm:0.##} · Razmak {s.PartSpacingMm:0.##}")
        : "";

    /// <summary>Neto metal postavljenih komada (vanjske konture minus rupe) [mm²]. Rupe se ne broje kao iskorištene.</summary>
    public double OpenSheetMetalAreaMm2 => OpenSheetPlacements.Sum(p => SheetMetalArea.Net(p.Item.PreviewScene.Contours));

    /// <summary>Neto iskoristivost otvorenog lima, npr. „Iskoristivost 61,3 % (bruto 74,8 %)". Prazno kad lim nije otvoren ili nema zalihe.</summary>
    public string OpenSheetUtilizationLabel
    {
        get
        {
            if (OpenSheetBounds is not { } sheet || OpenSheetPlacements.Count == 0)
            {
                return "";
            }

            var net = SheetMetalArea.Utilization(OpenSheetMetalAreaMm2, sheet.Width, sheet.Height);

            // Gabarit = okvir reza (kao zeleni okvir na platnu); bez putanje: okvir svih postavljenih komada.
            var okvir = SheetCutBounds ?? new Aabb(
                OpenSheetPlacements.Min(p => p.Placement.BoundingBox.MinX),
                OpenSheetPlacements.Min(p => p.Placement.BoundingBox.MinY),
                OpenSheetPlacements.Max(p => p.Placement.BoundingBox.MaxX),
                OpenSheetPlacements.Max(p => p.Placement.BoundingBox.MaxY));
            var gross = SheetMetalArea.Utilization(okvir.Width * okvir.Height, sheet.Width, sheet.Height);
            return string.Create(CultureInfo.InvariantCulture, $"Iskoristivost {net * 100.0:0.0} % (gabarit {gross * 100.0:0.0} %)");
        }
    }

    /// <summary>Izvor margine za prikaz (D4: sprema se izvor, tekst se izvodi).</summary>
    public string SheetEdgeMarginSourceText => OpenSheet is { } s ? IzvorTekst(s.EdgeMarginSource) : "";

    /// <summary>Izvor razmaka za prikaz.</summary>
    public string SheetPartSpacingSourceText => OpenSheet is { } s ? IzvorTekst(s.PartSpacingSource) : "";

    private static string IzvorTekst(NestingValueSource izvor) => izvor switch
    {
        NestingValueSource.Technology => "iz tehnologije",
        NestingValueSource.Manual => "ručno",
        _ => "zadano (profil posla)",
    };

    /// <summary>
    /// N6.0: postavi marginu i razmak OTVORENOG lima. Vrijednost koja se promijenila dobiva izvor <c>Manual</c>;
    /// nepromijenjena zadržava svoj izvor. Jedan poziv = jedan korak povijesti; bez promjene nema koraka.
    ///
    /// <para>M5: komadi se NE pomiču — obnova samo preračuna S1 (amber) s novim razmakom. Novi razmak ulazi u
    /// sljedeći raspored / ručni smještaj; NFP ključ nosi razmak, pa se keš različitih razmaka nikad ne miješa.</para>
    /// </summary>
    public void SetOpenSheetSpacing(double edgeMarginMm, double partSpacingMm, double? holeSpacingPercent = null)
    {
        if (!CanEditSheetSpacing || OpenSheet is not { } sheet || _job.NestingLayout is not { } layout)
        {
            return;
        }

        if (!double.IsFinite(edgeMarginMm) || edgeMarginMm < 0.0 || !double.IsFinite(partSpacingMm) || partSpacingMm < 0.0)
        {
            RefreshSheetSpacing();   // neispravna vrijednost → prikaz se vraća na stvarno stanje, bez promjene
            return;
        }

        if (holeSpacingPercent is { } postotak && (!double.IsFinite(postotak) || postotak < 0.0 || postotak > 100.0))
        {
            RefreshSheetSpacing();
            return;
        }

        var updated = sheet with
        {
            HoleSpacingPercent = holeSpacingPercent ?? sheet.HoleSpacingPercent,
            EdgeMarginMm = edgeMarginMm,
            EdgeMarginSource = edgeMarginMm == sheet.EdgeMarginMm ? sheet.EdgeMarginSource : NestingValueSource.Manual,
            PartSpacingMm = partSpacingMm,
            PartSpacingSource = partSpacingMm == sheet.PartSpacingMm ? sheet.PartSpacingSource : NestingValueSource.Manual,
        };

        ApplySheetSpacing(layout, sheet, updated, "Margina i razmak lima", SheetApplyToAll);
    }

    /// <summary>Primijeni upisane vrijednosti bez zatvaranja flyouta (gumb Primijeni ili Enter).</summary>
    [RelayCommand(CanExecute = nameof(CanEditSheetSpacing))]
    private void ApplySheetSpacing() => CommitSheetSpacingEdit();

    /// <summary>
    /// N6.0 (odluka A): otvaranje flyouta — polja se UVIJEK pune stvarnim vrijednostima lima. Polja su samo
    /// privremeni editor; autoritet je <see cref="NestedSheet"/>.
    /// </summary>
    public void BeginSheetSpacingEdit() => RefreshSheetSpacing();

    /// <summary>
    /// N6.0 (odluka A): zatvaranje flyouta (i Primijeni / Enter). Valjan i promijenjen unos se primjenjuje kao JEDAN
    /// korak povijesti; nevaljan se odbacuje; bez promjene nema koraka. U SVAKOM slučaju polja nakon poziva prikazuju
    /// točno vrijednosti lima — invarijanta: nakon zatvaranja UI ne može pokazivati ništa drugo od <see cref="NestedSheet"/>.
    /// </summary>
    public void CommitSheetSpacingEdit()
    {
        if (CanEditSheetSpacing
            && TryParseCoordinate(SheetEdgeMarginText, out var margina)
            && TryParseCoordinate(SheetPartSpacingText, out var razmak))
        {
            double? postotakRupe = TryParseCoordinate(SheetHoleSpacingText, out var p) ? p : null;
            SetOpenSheetSpacing(margina, razmak, postotakRupe);
        }

        RefreshSheetSpacing();
    }

    /// <summary>
    /// N6.0 (D4): „Vrati na tehnologiju" — ponovno primijeni TRENUTNU zadanu vrijednost (tehnologija za materijal +
    /// debljinu grupe lima, inače profil posla). Jedini put kojim se lim nakon materijalizacije ponovno puni iz
    /// tehnologije — i to samo na izričit zahtjev operatera.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanEditSheetSpacing))]
    private void ResetSheetSpacingToTechnology()
    {
        if (!CanEditSheetSpacing
            || OpenSheet is not { } sheet
            || _job.NestingLayout is not { } layout
            || OpenSheetGroupKey is not { } key)
        {
            return;
        }

        var updated = SheetNestingDefaults.Apply(sheet, _job.Technologies, key.Material, key.ThicknessMm, _job.NestingProfile);
        ApplySheetSpacing(layout, sheet, updated, "Margina i razmak lima (tehnologija)", false);
    }

    private static NestedSheet SaPravilom(NestedSheet target, NestedSheet rule) => target with
    {
        EdgeMarginMm = rule.EdgeMarginMm,
        EdgeMarginSource = rule.EdgeMarginSource,
        PartSpacingMm = rule.PartSpacingMm,
        PartSpacingSource = rule.PartSpacingSource,
        HoleSpacingPercent = rule.HoleSpacingPercent,
    };

    private void ApplySheetSpacing(NestingLayout layout, NestedSheet sheet, NestedSheet updated, string description, bool toAll)
    {
        var drugiRazlicito = toAll && layout.Sheets.Any(s => s.Id != sheet.Id
            && (s.EdgeMarginMm != updated.EdgeMarginMm || s.PartSpacingMm != updated.PartSpacingMm
                || s.HoleSpacingPercent != updated.HoleSpacingPercent));
        if (!drugiRazlicito
            && updated.EdgeMarginMm == sheet.EdgeMarginMm
            && updated.EdgeMarginSource == sheet.EdgeMarginSource
            && updated.PartSpacingMm == sheet.PartSpacingMm
            && updated.PartSpacingSource == sheet.PartSpacingSource
            && updated.HoleSpacingPercent == sheet.HoleSpacingPercent)
        {
            RefreshSheetSpacing();   // ništa novo → nema koraka povijesti
            return;
        }

        if (toAll)
        {
            layout = layout with { Sheets = [.. layout.Sheets.Select(s => s.Id == sheet.Id ? s : SaPravilom(s, updated))] };
        }

        // `countsChanged: false` — broj komada se ne mijenja; obnova preračuna S1 s razmakom LIMA (M5: bez pomaka).
        _spacingEditedSheets.Add(sheet.Id);
        ReplaceSheet(layout, updated, countsChanged: false, description: description);
        RefreshSheetSpacing();

        // Komadi se ne pomiču sami: ako ne zadovoljavaju nove vrijednosti, operater to mora vidjeti i G-kod je blokiran.
        if (_layoutViolationCount > 0)
        {
            ArrangeStatus = "Margina/razmak su promijenjeni: "
                + _layoutViolationCount.ToString(CultureInfo.InvariantCulture)
                + " komada ne zadovoljava nove vrijednosti. Presložite lim (G-kod do tada nije dostupan).";
        }
        else
        {
            _spacingEditedSheets.Remove(sheet.Id);
        }
    }

    /// <summary>Polja i oznake flyouta iz stvarnog stanja lima (otvaranje, izmjena, Undo, zatvaranje).</summary>
    private void RefreshSheetSpacing()
    {
        if (OpenSheet is { } s)
        {
            SheetEdgeMarginText = s.EdgeMarginMm.ToString("0.###", CultureInfo.InvariantCulture);
            SheetPartSpacingText = s.PartSpacingMm.ToString("0.###", CultureInfo.InvariantCulture);
            SheetHoleSpacingText = s.HoleSpacingPercent.ToString("0.###", CultureInfo.InvariantCulture);
        }
        else
        {
            SheetEdgeMarginText = "";
            SheetPartSpacingText = "";
            SheetHoleSpacingText = "";
        }

        OnPropertyChanged(nameof(SheetSpacingLabel));
        OnPropertyChanged(nameof(SheetEdgeMarginSourceText));
        OnPropertyChanged(nameof(SheetPartSpacingSourceText));
        NotifySheetSpacingAvailability();
    }

    private void NotifySheetSpacingAvailability()
    {
        OnPropertyChanged(nameof(CanEditSheetSpacing));
        ApplySheetSpacingCommand.NotifyCanExecuteChanged();
        ResetSheetSpacingToTechnologyCommand.NotifyCanExecuteChanged();
    }

    // ---- A2.2: numerički unos pozicije --------------------------------------------------------------

    /// <summary>
    /// A2.2: koordinate DONJEG LIJEVOG KUTA gabarita odabranog komada (odluka Ivana).
    ///
    /// Namjerno NE <c>Placement.Position</c>: to je translacija ishodišta DIJELA, koje kod DXF-a zna ležati
    /// daleko izvan geometrije — operater bi upisao 100 i vidio komad na 600. Kut gabarita je ono što se mjeri
    /// na limu.
    ///
    /// Tekst, ne broj: polje mora primiti i „-5" i „5,5" i prazno, kao u Single Partu. Parsira se u naredbi.
    /// </summary>
    [ObservableProperty]
    private string _positionXText = "";

    /// <inheritdoc cref="PositionXText"/>
    [ObservableProperty]
    private string _positionYText = "";

    /// <summary>
    /// Unos pozicije traži TOČNO JEDAN odabran komad: jedna koordinata za više komada nema značenje, a
    /// „premjesti sve na isto mjesto" bi ih naslagalo jedan na drugi.
    /// </summary>
    public bool CanApplyPosition => _selected.Count == 1 && OpenSheet is not null;

    /// <summary>Uputa u prozorčiću „Premjesti poziciju" dok nije odabrana točno jedna pozicija; inače prazno.</summary>
    public string PositionHint => CanApplyPosition ? string.Empty : "Odaberi jednu poziciju na limu, pa upiši koordinate.";

    /// <summary>A2.2: premjesti odabrani komad tako da mu kut gabarita padne na upisane koordinate.</summary>
    [RelayCommand(CanExecute = nameof(CanApplyPosition))]
    private void ApplyPosition()
    {
        if (!TryParseCoordinate(PositionXText, out var x) || !TryParseCoordinate(PositionYText, out var y))
        {
            RefreshPositionText();   // neispravan unos → vrati prikaz na stvarno stanje, bez pomaka
            return;
        }

        OrientSelection((p, c) => PlacementOrientation.MoveTo(p, c, new Point2(x, y)), "Pomak pozicije");
    }

    /// <summary>
    /// Osvježi polja iz stvarnog stanja. Zove se pri svakoj promjeni selekcije i rasporeda, pa prikaz ne može
    /// zaostati za onim što je na limu — uključujući i nakon rotacije, koja kut gabarita pomiče.
    /// </summary>
    private void RefreshPositionText()
    {
        if (_selected.Count != 1
            || OpenSheetPlacements.FirstOrDefault(p => _selected.Contains(p.Placement.Id)) is not { } placed)
        {
            PositionXText = "";
            PositionYText = "";
            return;
        }

        var box = placed.Placement.BoundingBox;
        PositionXText = box.MinX.ToString("0.###", CultureInfo.InvariantCulture);
        PositionYText = box.MinY.ToString("0.###", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Prima „-5", „5.5" i „5,5"; prazno polje NIJE 0 nego neispravan unos — za razliku od Single Parta, gdje
    /// prazno znači „bez pomaka". Ovdje je koordinata apsolutna, pa prazno ne znači ništa smisleno.
    /// </summary>
    private static bool TryParseCoordinate(string? text, out double value)
    {
        value = 0.0;
        return !string.IsNullOrWhiteSpace(text)
            && double.TryParse(
                text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            && double.IsFinite(value);
    }

    // ---- N3: redoslijed rezanja među komadima na limu ------------------------------------------------

    /// <summary>Može li se selekcija pomaknuti prema RANIJEM rezanju (manji redni broj).</summary>
    public bool CanMoveSelectionForward => CanMove(-1);

    /// <summary>Može li se selekcija pomaknuti prema KASNIJEM rezanju (veći redni broj).</summary>
    public bool CanMoveSelectionBackward => CanMove(1);

    /// <summary>N3: pomakni odabrane komade jedno mjesto RANIJE u redoslijedu rezanja.</summary>
    [RelayCommand(CanExecute = nameof(CanMoveSelectionForward))]
    private void MoveSelectionForward() => MoveSelection(-1);

    /// <summary>N3: pomakni odabrane komade jedno mjesto KASNIJE u redoslijedu rezanja.</summary>
    [RelayCommand(CanExecute = nameof(CanMoveSelectionBackward))]
    private void MoveSelectionBackward() => MoveSelection(1);

    /// <summary>
    /// Smije li se pomak izvesti. ATOMARNO: ako bi BILO KOJI odabrani komad prešao granicu, ne miče se
    /// nijedan. Djelomičan pomak bi tiho promijenio međusobni poredak odabranih — a upravo je njegova
    /// očuvanost ono što ovu gestu čini predvidivom.
    /// </summary>
    private bool CanMove(int direction)
    {
        if (_selected.Count == 0 || OpenSheet is not { } sheet)
        {
            return false;
        }

        var indices = SelectedIndices(sheet);
        if (indices.Count == 0)
        {
            return false;
        }

        var target = direction < 0 ? indices[0] - 1 : indices[^1] + 1;
        return target >= 0 && target < sheet.Placements.Count;
    }

    /// <summary>
    /// MODEL 1 — stabilan pomak po elementu (odluka Ivana). Svaki odabrani komad ide TOČNO JEDNO mjesto;
    /// međusobni poredak odabranih ostaje; neodabrani popunjavaju ostatak u svom poretku.
    ///
    /// Zašto ne „skupi pa pomakni": taj model bi kod nesusjednog odabira na PRVI klik odnio komad za dva
    /// mjesta i ne bi bio poništiv vlastitom suprotnošću. Budući da N3 namjerno NEMA undo (redoslijed se
    /// mijenja kao i svaka druga radnja na limu), reverzibilnost geste je jedina zaštita operatera:
    /// „naprijed" mora uvijek poništiti „natrag".
    ///
    /// Primjer: <c>A B C D</c>, odabrani {A, C} → natrag → <c>B A D C</c> → naprijed → <c>A B C D</c>.
    /// </summary>
    private void MoveSelection(int direction)
    {
        if (!CanMove(direction) || OpenSheet is not { } sheet || _job.NestingLayout is not { } layout)
        {
            return;
        }

        var placements = sheet.Placements;
        var moved = new Placement?[placements.Count];

        // 1. Odabrani sjedaju na svoja nova mjesta. Obilazak ide od kraja kad se pomiče prema kraju, da
        //    zauzimanje mjesta ne pregazi susjeda iz iste selekcije.
        var indices = SelectedIndices(sheet);
        var order = direction < 0 ? indices : Enumerable.Reverse(indices).ToList();
        foreach (var index in order)
        {
            moved[index + direction] = placements[index];
        }

        // 2. Neodabrani popunjavaju preostala mjesta, u svom zatečenom poretku.
        var free = 0;
        foreach (var placement in placements)
        {
            if (_selected.Contains(placement.Id))
            {
                continue;
            }

            while (moved[free] is not null)
            {
                free++;
            }

            moved[free] = placement;
        }

        // Redoslijed NE mijenja broj postavljenih komada → traka se ne dira.
        //
        // N4c: ručni pomak poništava oznaku strategije. Red više nije ono što je strategija proizvela, pa bi
        // natpis „Cik-cak" nad njim bio netočan — oznaka opisuje STANJE liste, ne povijest klikova.
        ReplaceSheet(
            layout,
            sheet with
            {
                Placements = [.. moved.Select(p => p!)],
                CutOrderStrategyId = ManualSheetCutOrderStrategy.StrategyId,
            },
            countsChanged: false,
            description: direction > 0 ? "Reži kasnije" : "Reži ranije");

        NotifyOrderChanged();
        OnPropertyChanged(nameof(AppliedCutOrderStrategyId));
        RaiseStrategyFlags();
    }

    /// <summary>Položaji odabranih komada u <c>Placements</c>, uzlazno. Prazno ako odabir nije na ovom limu.</summary>
    private List<int> SelectedIndices(NestedSheet sheet)
    {
        var indices = new List<int>(_selected.Count);
        for (var i = 0; i < sheet.Placements.Count; i++)
        {
            if (_selected.Contains(sheet.Placements[i].Id))
            {
                indices.Add(i);
            }
        }

        return indices;
    }

    /// <summary>Granice pomaka ovise o selekciji I o poretku, pa se javljaju nakon promjene bilo čega od toga.</summary>
    private void NotifyOrderChanged()
    {
        OnPropertyChanged(nameof(CanMoveSelectionForward));
        OnPropertyChanged(nameof(CanMoveSelectionBackward));
        MoveSelectionForwardCommand.NotifyCanExecuteChanged();
        MoveSelectionBackwardCommand.NotifyCanExecuteChanged();
        ApplyCutOrderCommand.NotifyCanExecuteChanged();   // N4c: traži barem dva komada na limu

        // N5.2b: automatski raspored traži barem jedan komad na otvorenom limu, pa prati isti signal.
        OnPropertyChanged(nameof(CanArrangeOpenSheet));
        AutoArrangeCommand.NotifyCanExecuteChanged();

        // A2.1: orijentacija traži odabran komad, pa prati isti signal kao i pomak po redoslijedu.
        OnPropertyChanged(nameof(CanOrientSelection));
        RotateSelectionLeftCommand.NotifyCanExecuteChanged();
        RotateSelectionRightCommand.NotifyCanExecuteChanged();
        RotateSelectionHalfTurnCommand.NotifyCanExecuteChanged();
        MirrorSelectionHorizontalCommand.NotifyCanExecuteChanged();
        MirrorSelectionVerticalCommand.NotifyCanExecuteChanged();

        // N5.11 M3: zaključavanje traži odabir, isti signal.
        LockSelectionCommand.NotifyCanExecuteChanged();
        UnlockSelectionCommand.NotifyCanExecuteChanged();

        // N5.11 M4: „Rasporedi odabrano" ovisi o odabiru i o zaključanosti odabranih.
        OnPropertyChanged(nameof(CanArrangeSelection));
        ArrangeSelectionCommand.NotifyCanExecuteChanged();

        // N5.11 M5: „Rasporedi sve" ovisi o zaključanosti i o preostalim količinama.
        OnPropertyChanged(nameof(CanArrangeAll));
        OnPropertyChanged(nameof(CanArrangeRemaining));
        ArrangeAllCommand.NotifyCanExecuteChanged();
        ArrangeRemainingCommand.NotifyCanExecuteChanged();

        // A2.2: polja pokazuju STVARNU poziciju, pa se osvježavaju zajedno sa svime ostalim izvedenim.
        OnPropertyChanged(nameof(CanApplyPosition));
        OnPropertyChanged(nameof(PositionHint));
        ApplyPositionCommand.NotifyCanExecuteChanged();
        RefreshPositionText();

        // C: nul-točka ovisi samo o tome je li lim otvoren, ali prati isti signal radi jednog mjesta obnove.
        OnPropertyChanged(nameof(CanSetWorkOrigin));
        OnPropertyChanged(nameof(WorkOriginAnchors));
        ResetWorkOriginCommand.NotifyCanExecuteChanged();

        // DXF lima/ostatka: ovisi o tome ima li otvoreni lim postavljenih pozicija.
        OnPropertyChanged(nameof(CanSaveSheetDrawing));
        OnPropertyChanged(nameof(CanSaveRemnantDrawing));
    }

    /// <summary>
    /// N5.3: kut okvira sljedećeg ručno dodanog komada — VM samo skuplja ulaze, odluku donosi
    /// <see cref="ManualPlacement.NextFreeCorner"/> (Core).
    ///
    /// <para>Ista geometrijska politika kao automatsko raspoređivanje: korisna ploha = lim umanjen za
    /// <c>EdgeMarginMm</c>, razmak = <c>PartSpacingMm</c> LIMA (N6.0; prije profil posla, još prije fiksnih 10 mm od kuta
    /// lima). Prepreke su STVARNI okviri postojećih komada iz geometrije (<see cref="PlacementOrientation.Bounds"/>,
    /// ista mjera kao <c>PlacedMetal.Bounds</c>), pa zastarjeli pohranjeni <c>BoundingBox</c> ne kvari odluku; dio
    /// bez geometrije zadržava pohranjeni okvir.</para>
    ///
    /// <para><b>Poznato ograničenje (N5.3b):</b> kad ni novi red ne stane u korisnu plohu, komad se svejedno
    /// postavlja; ako pritom ostane unutar lima, ali u pojasu margine, NIJE označen — <c>IsOutsideSheet</c> gleda
    /// rub lima, ne korisnu plohu.</para>
    /// </summary>
    private Point2 NextFreeCorner(NestedSheet sheet, double width, double height)
    {
        var margin = Math.Max(0.0, sheet.EdgeMarginMm);

        // Bez razriješene zalihe nema plohe: degenerirana ploha u (margina, margina) — svaki komad ide u novi red
        // i dobiva oznaku, kao i prije (tada se računalo sa širinom 0).
        var sheetBox = OpenSheetBounds ?? new Aabb(0.0, 0.0, 0.0, 0.0);
        var minX = sheetBox.MinX + margin;
        var minY = sheetBox.MinY + margin;
        var usable = new Aabb(
            minX, minY, Math.Max(minX, sheetBox.MaxX - margin), Math.Max(minY, sheetBox.MaxY - margin));

        var items = _job.Parts.ToDictionary(p => p.Part.Id);
        var obstacles = sheet.Placements
            .Select(p => items.TryGetValue(p.PartId, out var it)
                ? PlacementOrientation.Bounds(p, it.PreviewScene.Contours) ?? p.BoundingBox
                : p.BoundingBox)
            .ToList();

        return ManualPlacement.NextFreeCorner(
            usable, obstacles, width, height, Math.Max(0.0, sheet.PartSpacingMm));
    }

    /// <summary>
    /// Zamijeni otvoreni lim u rasporedu novom verzijom i osvježi izvedeno stanje.
    /// </summary>
    /// <param name="countsChanged">
    /// Je li se promijenio BROJ postavljenih komada. Pomicanje ga NE mijenja, pa se traka tada ne dira.
    ///
    /// Ovo je bio uzrok trzanja pri povlačenju: svaki pomak miša prepravljao je i traku, a njezina obnova
    /// ponovno renderira SVAKU sličicu kroz Skiju. Desetak sličica po pomaku mišem je toliko posla da se
    /// gubi i sam pomak.
    /// </param>
    /// <param name="commitPath">
    /// N4b: je li ovo POTVRĐENA promjena rasporeda (pa se putanja lima preračunava), ili samo vizualni korak
    /// unutar geste. Jedini pozivatelj s <c>false</c> je <see cref="DragTo"/> — ondje stiže jedna poruka po
    /// pomaku miša, a spljoštenje stotina sekvenci na svaku od njih vratilo bi trzanje koje je N2d riješio.
    /// Putanja tijekom povlačenja ostaje zamrznuta i osvježi se na otpuštanju.
    /// </param>
    /// <param name="description">
    /// IME KORISNIČKE GESTE za tooltip nad ↶ („Zakretanje 90° ulijevo"…). Nastaje NA MJESTU GESTE, ne ovdje
    /// (odluka Ivana): jedna gesta zna mijenjati više stvari odjednom, a `ReplaceSheet` vidi samo rezultat —
    /// iz njega se namjera ne da rekonstruirati. Ovdje se opis samo prenosi.
    /// </param>
    /// <summary>Raspored bez PRAZNIH limova grupe otvorenog lima (osim <paramref name="zadrzi"/>).</summary>
    private NestingLayout BezPraznihLimova(NestingLayout layout, Guid zadrzi, out int uklonjeno)
    {
        uklonjeno = 0;
        if (OpenSheetGroupKey is not { } key)
        {
            return layout;
        }

        var zalihe = MatchingSheets(key).Select(s => s.Id).ToHashSet();
        var ostaju = layout.Sheets
            .Where(s => s.Id == zadrzi || s.Placements.Count > 0 || s.MachineId != key.MachineId || !zalihe.Contains(s.SheetStockId))
            .ToList();
        uklonjeno = layout.Sheets.Count - ostaju.Count;
        return uklonjeno == 0 ? layout : layout with { Sheets = ostaju };
    }

    private void ReplaceSheet(
        NestingLayout layout, NestedSheet updated, bool countsChanged, string description, bool commitPath = true)
    {
        // Promjena rasporeda komada poništava izrađenu putanju (bila bi zastarjela).
        if (updated.PathCreated
            && layout.Sheets.FirstOrDefault(s => s.Id == updated.Id) is { } before
            && !ReferenceEquals(before.Placements, updated.Placements))
        {
            updated = updated with { PathCreated = false };
        }

        _job.NestingLayout = layout with
        {
            Sheets = [.. layout.Sheets.Select(s => s.Id == updated.Id ? updated : s)],
        };

        OpenSheet = updated;

        if (countsChanged)
        {
            RebuildStrip();
        }

        RebuildPlacements(commitPath);

        // N4c: JEDAN korak povijesti po POTVRĐENOJ promjeni rasporeda.
        //
        // `UndoCoordinator` snima cijeli dokument na `Reprocessed` i `EditedWithoutReprocess`, ali NE na
        // `NestingLayoutChanged` — zato placementi dosad nisu bili poništivi. Signal se šalje samo kad je
        // promjena potvrđena: `DragTo` šalje `commitPath: false` i stoga ne stvara stotine koraka po gesti,
        // a `EndDrag` javi jednom kad je pomak gotov.
        if (commitPath)
        {
            _job.NotifyEditedWithoutReprocess(description);
        }
    }

    /// <summary>
    /// Izvedeno stanje komada na limu se promijenilo. JEDNA obavijest po promjeni.
    ///
    /// Host je prije slušao <c>OpenSheetPlacements.CollectionChanged</c>, a obnova te kolekcije je Clear + N
    /// dodavanja — dakle N+1 obavijesti i N+1 punih obnova scene po jednom pomaku miša. Svaka obnova gradi
    /// AABB stablo nad svim konturama svih komada. To je bio drugi izvor trzanja.
    /// </summary>
    public event EventHandler? PlacementsChanged;

    /// <summary>Memoizirani metal pozicija + dijeljeni lokalni indeksi (korak 1+2); odbacivo, nije izvor istine.</summary>
    private readonly PlacedMetalCache _metalCache = new();

    /// <summary>Preneseni rezultati kolizije/razmaka po paru — odbacivo, nije izvor istine.</summary>
    private readonly PlacementPairCache _pairCache = new();

    /// <summary>
    /// Izvedeno stanje komada na limu: gabariti, sudari i izlazak izvan lima. Računa se iz rasporeda pri
    /// svakoj promjeni — NE sprema se, jer je čista posljedica pozicija.
    /// </summary>
    /// <param name="rebuildPath">
    /// N4b: preračunati i putanju lima. <c>false</c> samo unutar geste povlačenja — vidi <see cref="ReplaceSheet"/>.
    /// </param>
    private void RebuildPlacements(bool rebuildPath = true)
    {
        OpenSheetPlacements.Clear();

        if (OpenSheet is not { } sheet)
        {
            _metalCache.Clear();
            _pairCache.Clear();
            RecomputeSheetGCodeReadiness();
            SheetToolpath = null;
            SheetCutBounds = null;        // B: gabarit reza dijeli životni vijek s putanjom
            PlacementsChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        var items = _job.Parts.ToDictionary(p => p.Part.Id);
        var sheetBox = OpenSheetBounds;

        // GABARIT SE IZVODI IZ GEOMETRIJE, ne čita se iz rasporeda.
        //
        // `Placement.BoundingBox` je IZVEDEN podatak („za koliziju/upite"), a izvedeni podaci koji se spremaju
        // mogu zastarjeti — i jesu: rasporedi nastali prije ispravka „gabarit prati dio" nose okvir pomaknut
        // za minimum geometrije dijela. Kod je bio popravljen, podaci nisu, pa je pogađanje mišem промašivalo
        // komade koji se uredno vide. Mjereno u aplikaciji: okvir [394..594] uz crtež [294..494].
        //
        // Računanjem iz kontura pri svakoj obnovi ta klasa kvara nestaje: okvir po definiciji ne može
        // odlutati od onoga što je nacrtano, a stari projekti se sami izliječe.
        //
        // H3: metal komada (`PlacedMetal`) računa se JEDNOM po komadu po obnovi — iz istih kontura i iste
        // transformacije kojima se komad crta. Njegov `Bounds` je ista mjera kao dosadašnji gabarit iz kontura
        // (`PlacementOrientation.Bounds`); dio bez geometrije zadržava zatečeni okvir iz rasporeda.
        var corrected = new List<(Placement Placement, PartItemViewModel Item, PlacedMetal Metal)>();

        foreach (var placement in sheet.Placements)
        {
            if (!items.TryGetValue(placement.PartId, out var item))
            {
                continue; // pozicija je u međuvremenu obrisana iz posla
            }

            // Korak 1+2: nepromijenjena pozicija zadržava isti PlacedMetal (i lokalni indeks); promjena dijela, geometrije,
            // pomaka, rotacije ili zrcaljenja daje novi. Predmemorija nije izvor istine — vidi PlacedMetalCache.
            var metal = _metalCache.Get(placement, item.PreviewScene.Contours);
            corrected.Add((placement with { BoundingBox = metal.Bounds }, item, metal));
        }

        _metalCache.Prune();

        // H3: KOLIZIJA = PREKLAPANJE STVARNOG METALA (odluke H1/H2): presjek granica — dodir se računa — ili metal
        // jednog na metalu drugog; komad u rupi drugog nije kolizija. Gabarit je samo prefiltar unutar `Overlaps`.
        // Prije je kolizija bila gabaritna i bojila je crveno komade NFP rasporeda čiji se okviri preklapaju, a
        // metal ne (K: 20 od 40 → 0 od 40, `N5-9-H1-KOLIZIJA.md`). Par se računa jednom (i < j), označe se obje
        // strane — `Overlaps` je simetričan.
        // Povlačenje: ostali komadi drže ISTI PlacedMetal, pa PlacementPairCache računa samo parove s promijenjenim
        // komadom, a rezultate nepromijenjenih parova prenosi (isti pozivi, isti redoslijed argumenata kao puna petlja).
        var razmak = Math.Max(0.0, sheet.PartSpacingMm);   // N6.0: razmak otvorenog LIMA
        var (collides, spacing) = _pairCache.Analyze(
            corrected.ConvertAll(c => c.Metal),
            razmak > SpacingToleranceMm ? razmak : 0.0,
            razmak - SpacingToleranceMm,
            sheet.HoleSpacingMm - SpacingToleranceMm);

        // S1: POVREDA RAZMAKA — samo parovi BEZ kolizije (crveno ima prednost) čiji su okviri bliži od S; točna
        // udaljenost zasićena na S. Povreda ⇔ d < S − τ (τ = 0,1 mm: NFP rasporedi sami odstupaju do 0,083 mm ispod S,
        // izmjereno u S1). S = 0 → nema provjere. Ne ulazi u HasProblem ni u spremnost G-koda.
        var margina = Math.Max(0.0, sheet.EdgeMarginMm);
        var violations = 0;
        for (var i = 0; i < corrected.Count; i++)
        {
            var (placement, item, _) = corrected[i];
            if (spacing[i] || OutsideUsableArea(sheetBox, margina, placement.BoundingBox))
            {
                violations++;
            }

            OpenSheetPlacements.Add(new PlacedPartViewModel
            {
                Placement = placement,
                Item = item,
                HasCollision = collides[i],
                HasSpacingViolation = spacing[i],
                // Bez razriješene plohe (zaliha obrisana) ne tvrdimo ništa o izlasku — nema s čime usporediti.
                IsOutsideSheet = sheetBox is { } b && !b.Contains(placement.BoundingBox),

                // N3: redni broj rezanja = položaj u listi + 1. `corrected` čuva poredak `sheet.Placements`,
                // pa je prikaz uvijek u koraku s autoritetom.
                CutOrder = i + 1,
            });
        }

        _layoutViolationCount = violations;
        OnPropertyChanged(nameof(OpenSheetUtilizationLabel));
        OnPropertyChanged(nameof(OpenSheetMassLabel));
        OnPropertyChanged(nameof(OpenSheetUtilizationWithoutRemnantLabel));
        OnPropertyChanged(nameof(CanEditRemnant));

        // N4: gate se preračunava na ISTOM mjestu gdje i ostalo izvedeno stanje lima — tako ne može zaostati
        // za rasporedom ni za klasifikacijom.
        RecomputeSheetGCodeReadiness();

        // N4b: putanja PRIJE obavijesti, da host u jednoj obnovi scene dobije i komade i putanju.
        if (rebuildPath)
        {
            RebuildSheetToolpath();
        }

        // N4c: naredba traži barem dva komada; oznaka strategije prati stanje lima.
        ApplyCutOrderCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(AppliedCutOrderStrategyId));
        RaiseStrategyFlags();

        // A2.2: gabarit se upravo preračunao, pa i prikazane koordinate moraju. Bez ovoga bi polja nakon
        // rotacije ili povlačenja pokazivala mjesto na kojem komad više nije.
        RefreshPositionText();

        // C: nul-točka se mijenja s limom (otvaranje, zatvaranje, promjena zalihe), pa prati istu obnovu.
        OnPropertyChanged(nameof(SheetWorkOrigin));
        OnPropertyChanged(nameof(SheetWorkRotationDegrees));
        OnPropertyChanged(nameof(WorkOriginLabel));
        OnPropertyChanged(nameof(SelectedWorkOriginAnchor));
        OnPropertyChanged(nameof(CanSetWorkOrigin));
        OnPropertyChanged(nameof(WorkOriginAnchors));
        ResetWorkOriginCommand.NotifyCanExecuteChanged();

        // N5.11 M5: broj i zaključanost komada su se mogli promijeniti (npr. „Rasporedi sve" na praznom limu), pa
        // dostupnost operacija rasporeda prati obnovu lima — inače bi „Presloži lim" ostao siv nad punim limom.
        OnPropertyChanged(nameof(CanArrangeOpenSheet));
        OnPropertyChanged(nameof(CanArrangeSelection));
        OnPropertyChanged(nameof(CanArrangeAll));
        OnPropertyChanged(nameof(CanArrangeRemaining));
        AutoArrangeCommand.NotifyCanExecuteChanged();
        ArrangeSelectionCommand.NotifyCanExecuteChanged();
        ArrangeAllCommand.NotifyCanExecuteChanged();
        ArrangeRemainingCommand.NotifyCanExecuteChanged();

        PlacementsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Komad pod točkom — po STVARNOM OBRISU, ne po gabaritu (odluka Ivana nakon smokea).
    ///
    /// Redoslijed je zaključan:
    /// 1. <b>gabarit kao jeftini prefilter</b> — odbacuje očito promašene bez ikakvog računanja,
    /// 2. <b>stvarni obris</b> — točka mora biti na METALU: unutar vanjske konture i izvan rupa (even-odd,
    ///    isto pravilo po kojem se komad i ispunjava, pa se pogađa točno ono što je nacrtano),
    /// 3. <b>zadnji postavljeni pobjeđuje</b> kad više komada stvarno sadrži točku — deterministički i
    ///    poklapa se s onim što je vizualno „na vrhu".
    ///
    /// Heuristika „najmanji gabarit pobjeđuje" je UKLONJENA. Pomagala je kad veliki komad guta malog, ali je
    /// škodila obrnuto: klik na metal lubanje hvatao je mali kružić čiji okvir ondje slučajno prolazi.
    ///
    /// OVO JE SAMO POGAĐANJE MIŠEM. Kolizija (H3) koristi isto pravilo metala, kroz <see cref="PlacedMetal"/>.
    /// </summary>
    private Placement? HitTest(Point2 world)
    {
        Placement? best = null;

        // Redoslijed kolekcije = redoslijed postavljanja → zadnji pogodak pobjeđuje.
        foreach (var placed in OpenSheetPlacements)
        {
            if (!placed.Placement.BoundingBox.Contains(world))
            {
                continue; // 1. prefilter
            }

            if (HitsMetal(placed, world))
            {
                best = placed.Placement; // 2. + 3.
            }
        }

        return best;
    }

    /// <summary>
    /// Je li točka na METALU komada: unutar vanjske konture i izvan rupa.
    ///
    /// Even-odd preko vanjskih kontura i rupa — isto pravilo kojim <c>SceneRenderer</c> ispunjava komad, pa
    /// se pogađa točno ono što je nacrtano.
    ///
    /// ISPRAVLJENO (nalaz „Xbox se ne da uhvatiti"): raniji komentar je tvrdio da je tetiva umjesto luka
    /// „daleko ispod praga primjetnog". Mjerenje ga je oborilo — na tom dijelu tetiva odstupa do 8.95 mm, oko
    /// 14 % njegove veličine, a puni krug se sveo na točku i za hit-test nije postojao. Sada ide preko
    /// <see cref="PointInPolygon"/>, koji lukove tessellira.
    /// </summary>
    private static bool HitsMetal(PlacedPartViewModel placed, Point2 world)
    {
        var transform = new PlacementTransform(placed.Placement);
        var closed = 0;
        var inside = false;

        foreach (var contour in placed.Item.PreviewScene.Contours)
        {
            if (contour.Kind is not (ContourKind.Outer or ContourKind.Hole))
            {
                continue;
            }

            closed++;

            // Kontura se transformira na lim JEDNOM, pa se testira — ista transformacija kojom se i crta.
            if (PointInPolygon.Contains(transform.Apply(contour).Polyline, world))
            {
                inside = !inside; // EVEN-ODD
            }
        }

        // METAL = ONO ŠTO JE ISPUNJENO. `SceneRenderer.DrawFill` koristi even-odd preko istih vrsta kontura,
        // pa je ovo doslovno isti kriterij — pogađa se točno ono što operater vidi obojeno.
        //
        // Pravilo „unutar Outer i ne u Hole" je bilo POGREŠNO i mjerenje ga je oborilo: kod ugniježđenih
        // oblika (otok unutar rupe unutar vanjske) ono se razilazi s ispunom, pa je lubanja bila pogodiva
        // samo u uskom području. Vidjeti dva različita odgovora na isto pitanje „ima li ovdje metala" znači
        // da jedno od njih laže.
        //
        // FALLBACK: dio bez ijedne zatvorene konture ne bi bio pogodiv nikad, a ni ispunjen — tada vrijedi
        // gabarit, koji je prefilter već potvrdio.
        return closed > 0 ? inside : true;
    }

    /// <summary>
    /// N2b-2: pritisak lijeve tipke. DVOSTUPANJSKA gesta (odluka Ivana nakon prvog smokea):
    ///
    /// • prvi klik na komad ga samo ODABERE (naglašen vanjski obris) — gesta se NE preuzima,
    /// • drugi pritisak na VEĆ odabran komad počinje povlačenje.
    ///
    /// Zašto: jednostupanjsko povlačenje značilo je da svaki dodir komada odmah pomiče raspored, pa je i
    /// najmanji pomak miša pri kliku mijenjao poziciju. Ovako je odabir odvojen od pomicanja, a operater vidi
    /// što će pomaknuti prije nego što to pomakne.
    /// </summary>
    /// <param name="edgeTolerance">
    /// Širina pogodne zone oko ruba lima, u MILIMETRIMA. Pozivatelj je izvodi iz mjerila kamere (6 px), jer
    /// jedino on zna koliko je zumirano — vidljivi rub je tanka linija i pogađati ju na razini piksela bilo
    /// bi mučenje.
    /// </param>
    public bool BeginDrag(Point2 world, double edgeTolerance = 0.0, double bandThreshold = 0.0)
    {
        // N2d: odluka o ODABIRU se donosi tek na otpuštanju (EndDrag), jer se do tada ne zna je li gesta bila
        // klik ili razvlačenje okvira. Pritisak samo pamti polazište i, ako je pogođen već odabran komad,
        // odmah hvata grupu.
        _pressWorld = world;
        _pressEdgeTolerance = edgeTolerance;
        _bandThreshold = bandThreshold;
        _bandActive = false;
        SelectionBand = null;

        // Rub lima NE hvata odmah: da hvata, razvlačenje okvira koje počinje na rubu (ili izvan lima, gdje
        // je najprirodnije početi) otvorilo bi svojstva umjesto da označi. Rub odlučuje tek ako pomaka nema.
        if (edgeTolerance > 0.0 && IsOnSheetEdge(world, edgeTolerance))
        {
            return true; // gesta preuzeta: tek otpuštanje kaže je li klik ili okvir
        }

        var hit = HitTest(world);

        // Pogođeni komad JE u selekciji → pritisak odmah hvata CIJELU grupu (odluka Ivana). Za grupu drugi
        // klik nema smisla: selekcija je već potvrđena rubber-bandom, pa bi ga samo usporavao.
        if (hit is not null && _selected.Contains(hit.Id) && BeginGroupDrag(world))
        {
            return true;
        }

        // Sve ostalo (promašaj ili komad izvan selekcije) ostaje otvoreno do otpuštanja: iz iste točke može
        // krenuti i okvir. Gesta se svejedno preuzima — bez toga canvas ne bi javljao pomak i okvir se ne bi
        // mogao razvući.
        return true;
    }

    /// <summary>
    /// Zapamti polazišta SVIH odabranih komada. Delta se kasnije primjenjuje na svako polazište posebno, pa
    /// međusobni razmaci ostaju netaknuti — grupa se pomiče, ne preslaguje.
    /// </summary>
    private bool BeginGroupDrag(Point2 world)
    {
        if (OpenSheet is not { } sheet)
        {
            return false;
        }

        _dragOrigins = sheet.Placements
            .Where(p => _selected.Contains(p.Id))
            .ToDictionary(p => p.Id, p => p.Position);

        if (_dragOrigins.Count == 0)
        {
            return false;
        }

        _dragging = true;
        _dragAnchor = world;
        return true;
    }

    /// <summary>
    /// Pomak po DELTA-principu: nova pozicija = pozicija pri pritisku + (kursor sada − kursor pri pritisku).
    /// Hvatište time ostaje točno pod kursorom, bez obzira gdje je u dijelu uhvaćeno.
    /// </summary>
    public void DragTo(Point2 world)
    {
        // N2d: dok se komad NE vuče, pomak razvlači okvir selekcije — ali tek kad prijeđe prag. Ispod praga
        // je ovo još uvijek klik: bez toga bi i najmanje podrhtavanje ruke pretvorilo klik u okvir.
        if (!_dragging)
        {
            UpdateSelectionBand(world);
            return;
        }

        if (OpenSheet is not { } sheet || _job.NestingLayout is not { } layout)
        {
            return;
        }

        // N2d: JEDNA delta za cijelu grupu, primijenjena na ZAPAMĆENO polazište svakog komada. Kad bi se
        // računalo iz trenutne pozicije, greške bi se zbrajale kroz stotine poruka o pomaku miša i grupa bi se
        // razišla. Ovako međusobni razmaci ostaju točno onakvi kakvi su bili pri pritisku.
        var deltaX = world.X - _dragAnchor.X;
        var deltaY = world.Y - _dragAnchor.Y;

        var moved = new List<Placement>(sheet.Placements.Count);
        foreach (var placement in sheet.Placements)
        {
            if (!_dragOrigins.TryGetValue(placement.Id, out var origin))
            {
                moved.Add(placement);
                continue;
            }

            var position = new Point2(origin.X + deltaX, origin.Y + deltaY);

            // Gabarit se POMIČE ZAJEDNO s translacijom, ne preračunava iz nje: dio ne mora počinjati u
            // ishodištu svoje geometrije, pa bi „od pozicije pa širina" pomaknuo okvir u odnosu na sam dio.
            var dx = position.X - placement.Position.X;
            var dy = position.Y - placement.Position.Y;
            var box = placement.BoundingBox;

            moved.Add(placement with
            {
                Position = position,
                BoundingBox = new Aabb(box.MinX + dx, box.MinY + dy, box.MaxX + dx, box.MaxY + dy),
            });
        }

        // Pomicanje NE mijenja broj postavljenih komada → traka se ne dira (vidi ReplaceSheet).
        // N4b: `commitPath: false` — ovo je vizualni korak geste, ne potvrđena promjena. Putanja lima ostaje
        // zamrznuta do otpuštanja (vidi EndDrag); inače bi se stotine sekvenci spljoštavale na svaki pomak miša.
        ReplaceSheet(
            layout, sheet with { Placements = moved },
            countsChanged: false, description: "Pomak pozicije", commitPath: false);
    }

    /// <summary>
    /// N2d: otpuštanje lijeve tipke. ODLUKA O ODABIRU JE OVDJE, ne na pritisku — do otpuštanja se ne zna je li
    /// gesta bila klik ili razvlačenje okvira, a ista točka pritiska može roditi oboje.
    /// </summary>
    public void EndDrag(Point2 world)
    {
        var wasBand = _bandActive;
        var wasDragging = _dragging;
        var band = SelectionBand;
        var snapIds = _dragOrigins.Keys.ToHashSet();

        _dragging = false;
        _dragOrigins.Clear();
        _bandActive = false;
        SelectionBand = null;

        if (wasBand && band is not null)
        {
            ApplyBandSelection(band.Bounds, band.IsCrossing);
            return;
        }

        if (wasDragging)
        {
            // Paket C-3 (#177): povlačenje je slobodno, a pri otpuštanju se komad(i) hvata na najbliži dopušteni
            // položaj (margina ruba lima + razmak među komadima lima). Bez dopuštenog položaja u dosegu ostaje
            // gdje je otpušten i označava se kao i dosad.
            if (SnapOnRelease)
            {
                SnapDraggedToAllowed(snapIds);
            }

            // N4b: OVDJE je pomak potvrđen — pozicije su zapisane u raspored, pa se putanja lima preračunava
            // jednom, na kraju geste. Tijekom povlačenja je bila zamrznuta (vidi DragTo).
            RebuildPlacements();

            // N4c: i JEDAN korak povijesti za cijelu gestu. `DragTo` ga namjerno ne šalje.
            _job.NotifyEditedWithoutReprocess();
            return; // pomicala se grupa — odabir se ne dira
        }

        ResolveClick(world);
    }

    /// <summary>
    /// Hvatanje na najbliži dopušteni položaj pri otpuštanju (margina ruba + razmak). Uključuje ga canvas host
    /// (<c>NestingSheetHost</c>); zadano je isključeno da ViewModel bez hosta zadrži dosadašnje ponašanje
    /// (testovi koji namjerno postavljaju komad na nevaljan položaj).
    /// </summary>
    public bool SnapOnRelease { get; set; }

    /// <summary>Doseg traženja dopuštenog položaja pri otpuštanju, u mm.</summary>
    private const double SnapSearchRadiusMm = 150.0;

    /// <summary>
    /// Paket C-3: pomakni povučene komade (kao grupu, jednim pomakom) na najbliži položaj koji poštuje marginu ruba
    /// lima i razmak prema ostalim komadima lima. Nepromijenjen položaj ako je već dopušten ili ako dopuštenog
    /// nema u dosegu (tada vrijedi dosadašnji dogovor: označava se, ne brani).
    /// </summary>
    private void SnapDraggedToAllowed(HashSet<Guid> ids)
    {
        if (ids.Count == 0 || OpenSheet is not { } sheet || _job.NestingLayout is not { } layout
            || OpenSheetBounds is not { } sheetBox)
        {
            return;
        }

        var items = _job.Parts.ToDictionary(p => p.Part.Id);
        var margin = Math.Max(0.0, sheet.EdgeMarginMm);
        var spacing = Math.Max(0.0, sheet.PartSpacingMm);
        var usable = new Aabb(
            sheetBox.MinX + margin, sheetBox.MinY + margin, sheetBox.MaxX - margin, sheetBox.MaxY - margin);

        var movedPlacements = sheet.Placements.Where(p => ids.Contains(p.Id) && items.ContainsKey(p.PartId)).ToList();
        if (movedPlacements.Count == 0 || usable.MaxX <= usable.MinX || usable.MaxY <= usable.MinY)
        {
            return;
        }

        var others = new List<PlacedMetal>();
        foreach (var p in sheet.Placements)
        {
            if (!ids.Contains(p.Id) && items.TryGetValue(p.PartId, out var it))
            {
                others.Add(_metalCache.Get(p, it.PreviewScene.Contours));
            }
        }

        PlacedMetal[] MetalsAt(double dx, double dy) => [.. movedPlacements.Select(p =>
        {
            var moved = p with
            {
                Position = new Point2(p.Position.X + dx, p.Position.Y + dy),
                BoundingBox = new Aabb(
                    p.BoundingBox.MinX + dx, p.BoundingBox.MinY + dy, p.BoundingBox.MaxX + dx, p.BoundingBox.MaxY + dy),
            };
            return PlacedMetal.From(moved, items[p.PartId].PreviewScene.Contours);
        })];

        bool Allowed(PlacedMetal[] metals)
        {
            foreach (var m in metals)
            {
                var b = m.Bounds;
                if (b.MinX < usable.MinX - SpacingToleranceMm || b.MinY < usable.MinY - SpacingToleranceMm
                    || b.MaxX > usable.MaxX + SpacingToleranceMm || b.MaxY > usable.MaxY + SpacingToleranceMm)
                {
                    return false;
                }

                var reach = b.Inflate(spacing + SpacingToleranceMm);
                foreach (var o in others)
                {
                    if (!reach.Intersects(o.Bounds, 0.0))
                    {
                        continue;
                    }

                    // Komad unutar gabarita drugog (u rupi): vrijedi razmak u rupi; inače puni razmak lima.
                    var najmanjiRazmak = b.Contains(o.Bounds) || o.Bounds.Contains(b) ? sheet.HoleSpacingMm : spacing;
                    if (m.Overlaps(o)
                        || (spacing > SpacingToleranceMm
                            && m.MinimumDistance(o, spacing) < najmanjiRazmak - SpacingToleranceMm))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        var current = MetalsAt(0.0, 0.0);
        if (Allowed(current))
        {
            return;
        }

        // 1) Uvlačenje u korisnu plohu (margina ruba) — grupa kao cjelina.
        var minX = current.Min(m => m.Bounds.MinX);
        var minY = current.Min(m => m.Bounds.MinY);
        var maxX = current.Max(m => m.Bounds.MaxX);
        var maxY = current.Max(m => m.Bounds.MaxY);
        var cx = maxX - minX > usable.MaxX - usable.MinX ? 0.0
            : minX < usable.MinX ? usable.MinX - minX : maxX > usable.MaxX ? usable.MaxX - maxX : 0.0;
        var cy = maxY - minY > usable.MaxY - usable.MinY ? 0.0
            : minY < usable.MinY ? usable.MinY - minY : maxY > usable.MaxY ? usable.MaxY - maxY : 0.0;

        double? bestDx = null, bestDy = null;
        if ((cx != 0.0 || cy != 0.0) && Allowed(MetalsAt(cx, cy)))
        {
            bestDx = cx;
            bestDy = cy;
        }

        // 2) Prstenovi oko (uvučenog) položaja: prvi dopušteni najbliži.
        if (bestDx is null)
        {
            const int directions = 24;
            for (var r = 1.0; r <= SnapSearchRadiusMm && bestDx is null; r += 1.0)
            {
                for (var i = 0; i < directions; i++)
                {
                    var angle = 2.0 * Math.PI * i / directions;
                    var dx = cx + (r * Math.Cos(angle));
                    var dy = cy + (r * Math.Sin(angle));
                    if (Allowed(MetalsAt(dx, dy)))
                    {
                        bestDx = dx;
                        bestDy = dy;
                        break;
                    }
                }
            }
        }

        if (bestDx is not { } fx || bestDy is not { } fy)
        {
            return;
        }

        var snapped = new List<Placement>(sheet.Placements.Count);
        foreach (var p in sheet.Placements)
        {
            snapped.Add(ids.Contains(p.Id)
                ? p with
                {
                    Position = new Point2(p.Position.X + fx, p.Position.Y + fy),
                    BoundingBox = new Aabb(
                        p.BoundingBox.MinX + fx, p.BoundingBox.MinY + fy, p.BoundingBox.MaxX + fx, p.BoundingBox.MaxY + fy),
                }
                : p);
        }

        ReplaceSheet(layout, sheet with { Placements = snapped }, countsChanged: false,
            description: "Pomak pozicije", commitPath: false);
    }

    /// <summary>Zadržano radi kompatibilnosti poziva bez točke (zatvaranje lima, prekid geste).</summary>
    public void EndDrag() => EndDrag(_pressWorld);

    /// <summary>
    /// Klik bez pomaka: rub lima → svojstva; komad → postaje jedina selekcija; praznina → poništi.
    /// Ovo je doslovno ponašanje koje je do N2d živjelo u <see cref="BeginDrag"/>.
    /// </summary>
    private void ResolveClick(Point2 world)
    {
        // RUB LIMA IMA PREDNOST pred komadom (odluka Ivana): inače bi komad uz rub povremeno ukrao klik
        // namijenjen svojstvima lima, i to nepredvidivo — ovisno o tome gdje je slučajno postavljen.
        if (_pressEdgeTolerance > 0.0 && IsOnSheetEdge(world, _pressEdgeTolerance))
        {
            SetSelection(null);
            SetSheetSelected(true);
            SheetPropertiesRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        SetSheetSelected(false);

        var hit = HitTest(world);
        SetSelection(hit is null ? null : [hit.Id]);
    }

    /// <summary>
    /// Desni klik na komad: pripremi selekciju za kontekstni izbornik i javi smije li se izbornik otvoriti.
    ///
    /// <para>Pravilo je ono na koje je operater navikao svugdje drugdje: ako je pogođeni komad VEĆ u selekciji,
    /// selekcija se NE dira. Bez toga bi desni klik na jedan od pet odabranih komada tiho sveo naredbu na taj
    /// jedan — i „Zakreni 90°" bi zavrtjelo jedan umjesto pet, bez ikakve poruke da se selekcija promijenila.</para>
    ///
    /// <para><c>false</c> = kliknuto je na prazno; pozivatelj tada NE otvara izbornik, nego pušta desnu tipku
    /// njezinoj dosadašnjoj ulozi (pan). Rub lima se ovdje NE obrađuje: on nema operacija u ovom izborniku,
    /// pa bi selekcija lima samo ugasila komad koji je operater imao odabran.</para>
    /// </summary>
    public bool PrepareContextMenu(Point2 world)
    {
        if (HitTest(world) is not { } hit)
        {
            return false;
        }

        if (!_selected.Contains(hit.Id))
        {
            SetSheetSelected(false);
            SetSelection([hit.Id]);
        }

        return true;
    }

    /// <summary>
    /// Razvlačenje okvira. Smjer se određuje po UKUPNOM pomaku od točke pritiska, ne po zadnjem pomaku miša —
    /// inače bi se Window i Crossing izmjenjivali svaki put kad se ruka malo vrati unatrag.
    /// </summary>
    private void UpdateSelectionBand(Point2 world)
    {
        var dx = world.X - _pressWorld.X;
        var dy = world.Y - _pressWorld.Y;

        if (!_bandActive)
        {
            if (_bandThreshold <= 0.0 || (dx * dx) + (dy * dy) < _bandThreshold * _bandThreshold)
            {
                return; // još uvijek klik
            }

            _bandActive = true;
        }

        SelectionBand = new SelectionBandState(
            new Aabb(
                Math.Min(_pressWorld.X, world.X), Math.Min(_pressWorld.Y, world.Y),
                Math.Max(_pressWorld.X, world.X), Math.Max(_pressWorld.Y, world.Y)),
            IsCrossing: dx < 0.0);
    }

    /// <summary>
    /// AutoCAD pravilo, na GABARITIMA (odluka Ivana — namjerno drukčije od pojedinačnog klika, koji ide po
    /// stvarnom obrisu): Window hvata samo ono što je cijelo unutra, Crossing i ono što okvir dodirne.
    /// </summary>
    private void ApplyBandSelection(Aabb band, bool isCrossing)
    {
        SetSheetSelected(false);

        var hits = OpenSheetPlacements
            .Where(p => isCrossing
                ? p.Placement.BoundingBox.Intersects(band)
                : band.Contains(p.Placement.BoundingBox))
            .Select(p => p.Placement.Id)
            .ToList();

        SetSelection(hits);
    }

    private void SetSheetSelected(bool value)
    {
        if (IsSheetSelected != value)
        {
            IsSheetSelected = value;
            OnPropertyChanged(nameof(IsSheetSelected));
        }
    }

    /// <summary>
    /// Je li točka na rubnoj VRPCI lima — unutar <paramref name="tolerance"/> od obruba, s obje strane.
    /// Sredina lima nije rub: klik ondje mora i dalje ići prema komadima i praznini.
    /// </summary>
    private bool IsOnSheetEdge(Point2 world, double tolerance)
    {
        if (OpenSheetBounds is not { } sheet)
        {
            return false;
        }

        var outer = sheet.Inflate(tolerance);
        var inner = sheet.Inflate(-tolerance);

        // Unutar vanjskog obruba, ali izvan unutarnjeg → točka je na vrpci. Kod vrlo uskog lima unutarnji
        // pravokutnik se izvrne; tada je cijeli lim rub, što je i točno.
        return outer.Contains(world)
            && (inner.Width <= 0 || inner.Height <= 0 || !inner.Contains(world));
    }

    /// <summary>
    /// N2c: primijeni nove dimenzije i količinu na ZALIHU otvorenog lima. Promjena je trajna i vrijedi za
    /// svaki lim te zalihe — to je i smisao: mijenja se sirovina, ne pojedini komad lima.
    ///
    /// SPAJANJE (odluka Ivana): ako nove dimenzije već postoje kao zasebna zaliha istog materijala i debljine,
    /// zapisi se spajaju i količine zbrajaju — isto pravilo kao pri dodavanju. Preživi ZATEČENI zapis, jer na
    /// njega mogu pokazivati već materijalizirani limovi u rasporedu.
    /// </summary>
    public SheetPropertiesOutcome ApplySheetProperties(SheetDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        if (OpenSheetStock is not { } current)
        {
            return SheetPropertiesOutcome.NotApplied;
        }

        var index = _job.Sheets.IndexOf(current);
        if (index < 0)
        {
            return SheetPropertiesOutcome.NotApplied;
        }

        var twinIndex = _job.Sheets.ToList().FindIndex(s =>
            s.Id != current.Id
            && string.Equals(s.Material.Trim(), current.Material.Trim(), StringComparison.Ordinal)
            && s.ThicknessMm.Equals(current.ThicknessMm)
            && s.Width.Equals(definition.Width)
            && s.Height.Equals(definition.Height));

        if (twinIndex >= 0)
        {
            return MergeStock(current, index, _job.Sheets[twinIndex], twinIndex, definition);
        }

        _job.Sheets[index] = current with
        {
            Width = definition.Width,
            Height = definition.Height,
            Quantity = definition.Quantity,
        };

        Refresh();
        NotifyOpenSheetChanged();
        return SheetPropertiesOutcome.Applied;
    }

    /// <summary>
    /// N2c correction: spajanje zalihe <paramref name="current"/> u <paramref name="twin"/>.
    ///
    /// INVARIJANTA KOJU OVO ČUVA: par <c>(SheetStockId, MachineId)</c> je jedinstven među limovima rasporeda, a
    /// svaki <c>SheetStockId</c> postoji među zalihama.
    ///
    /// BUG KOJI JE OVO ZAMIJENILO (izmjereno u stvarnom projektu: 2 duplikata, 4 lima bez zalihe): prijašnja
    /// izvedba brisala je zalihu A, a prespajala SAMO otvoreni lim. Zalihu A može koristiti VIŠE limova — po
    /// jedan za svaki stroj — pa su ostali ostajali pokazivati na zapis kojeg više nema. A prespojeni lim
    /// mogao je na zalihi B zateći lim istog stroja i time udvostručiti par.
    ///
    /// CHECK-BEFORE-MUTATE: prvo se provjere SVI parovi, pa se tek onda išta mijenja. Da se provjeravalo usput,
    /// odbijanje bi zateklo pola posla napravljenog — a upravo je netaknuto stanje ono što ovdje štitimo.
    /// </summary>
    private SheetPropertiesOutcome MergeStock(
        SheetStock current, int index, SheetStock twin, int twinIndex, SheetDefinition definition)
    {
        var layout = _job.NestingLayout;
        var sheetsOfA = (layout?.Sheets ?? []).Where(s => s.SheetStockId == current.Id).ToList();
        var sheetsOfB = (layout?.Sheets ?? []).Where(s => s.SheetStockId == twin.Id).ToList();

        // ---- 1. PROVJERA, bez ijedne izmjene -----------------------------------------------------------
        foreach (var a in sheetsOfA)
        {
            var b = sheetsOfB.FirstOrDefault(s => s.MachineId == a.MachineId);
            if (b is not null && a.Placements.Count > 0 && b.Placements.Count > 0)
            {
                // Oba lima istog stroja nose komade. Spojiti ih značilo bi spojiti dva rasporeda (nove
                // kolizije) ili zadržati dva lima s istim parom (razbijena invarijanta). Ni jedno se ne smije
                // dogoditi bez odluke operatera — pa se ne mijenja NIŠTA.
                return SheetPropertiesOutcome.RejectedSheetsInUse;
            }
        }

        // ---- 2. IZMJENA, tek kad je provjera prošla ----------------------------------------------------
        if (layout is not null)
        {
            var removed = new HashSet<Guid>();
            var repointed = new Dictionary<Guid, NestedSheet>();

            foreach (var a in sheetsOfA)
            {
                var b = sheetsOfB.FirstOrDefault(s => s.MachineId == a.MachineId);
                if (b is null)
                {
                    repointed[a.Id] = a with { SheetStockId = twin.Id };   // nema para → samo prespoji
                    continue;
                }

                // Par istog stroja, najviše jedan s komadima (provjera iznad): PRAZAN odlazi, PUN ostaje.
                if (a.Placements.Count > 0)
                {
                    removed.Add(b.Id);
                    repointed[a.Id] = a with { SheetStockId = twin.Id };
                }
                else
                {
                    removed.Add(a.Id);   // a je prazan (b prazan ili pun) → b ostaje kakav jest
                }
            }

            _job.NestingLayout = layout with
            {
                Sheets =
                [
                    .. layout.Sheets
                        .Where(s => !removed.Contains(s.Id))
                        .Select(s => repointed.TryGetValue(s.Id, out var moved) ? moved : s),
                ],
            };

            // Otvoreni lim je mogao biti prespojen ILI uklonjen — u drugom slučaju preuzima ga preživjeli
            // lim istog stroja, jer operater i dalje gleda isti fizički lim.
            if (OpenSheet is { } open)
            {
                OpenSheet = repointed.TryGetValue(open.Id, out var movedOpen)
                    ? movedOpen
                    : removed.Contains(open.Id)
                        ? sheetsOfB.FirstOrDefault(s => s.MachineId == open.MachineId)
                        : open;
            }
        }

        // Quantity 0 = neograničeno; spojeno s bilo čim ostaje neograničeno (nema većeg od beskonačnog).
        var mergedQuantity = twin.Quantity <= 0 || definition.Quantity <= 0
            ? 0
            : twin.Quantity + definition.Quantity;

        _job.Sheets[twinIndex] = twin with { Quantity = mergedQuantity };
        _job.Sheets.RemoveAt(index);

        Refresh();
        NotifyOpenSheetChanged();
        return SheetPropertiesOutcome.Merged;
    }

    /// <summary>
    /// Dimenzije otvorenog lima su se promijenile. Ploha i naslov su IZVEDENI iz zalihe, pa ih ništa ne bi
    /// osvježilo samo od sebe — canvas sluša <see cref="PlacementsChanged"/>, jer je to njegov jedini
    /// signal „presloži scenu" (isti kanal kao pomak komada, bez novog mehanizma).
    /// </summary>
    private void NotifyOpenSheetChanged()
    {
        OnPropertyChanged(nameof(OpenSheetTitle));
        OnPropertyChanged(nameof(OpenSheetBounds));
        OnPropertyChanged(nameof(OpenSheetStock));
        PlacementsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// N2b-1 (varijanta A): otvori lim iz zalihe, U KONTEKSTU GRUPE iz koje je kliknut.
    ///
    /// MATERIJALIZACIJA: <see cref="SheetStock"/> je ZALIHA, <see cref="NestedSheet"/> je STVARNI lim u
    /// rasporedu. Otvaranje stvara <c>NestedSheet</c> ako ga za tu kombinaciju još nema — inače raspored ne bi
    /// imao što sadržavati, pa ni što spremiti, a N2b-2 ne bi imao kamo spuštati pozicije.
    ///
    /// Ključ materijalizacije je <c>(SheetStockId, MachineId)</c>, ne samo zaliha. Zaliha nema stroj, pa isti
    /// fizički lim otvoren iz dvije strojne grupe daje DVA lima u rasporedu — to je cijena varijante A i
    /// izravna posljedica pravila da na jednom limu smiju biti pozicije samo jednog stroja.
    ///
    /// Idempotentno: ponovno otvaranje iste kombinacije vraća postojeći lim. Jedan lim po kombinaciji, bez
    /// obzira na <c>Quantity</c> — drugi fizički lim otvara se tek kad pozicije prestanu stajati (N2b-2).
    /// </summary>
    public void OpenSheetFor(NestingGroupViewModel group, SheetStock stock)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(stock);

        var layout = _job.NestingLayout ?? new NestingLayout();
        var existing = layout.Sheets.FirstOrDefault(
            s => s.SheetStockId == stock.Id && s.MachineId == group.Key.MachineId);

        var materialized = existing is null;
        if (existing is null)
        {
            // N2c, odluka A1: dimenzije se NE kopiraju — autoritet je zaliha, a kopija bi bila drugi izvor
            // iste istine koji zastari čim operater promijeni lim.
            // N6.0 (D1): margina i razmak se upisuju SAMO OVDJE, pri stvaranju — tehnologija za materijal + debljinu
            // grupe, inače profil posla (Fallback). Poslije je lim jedini autoritet; ništa ih implicitno ne računa ponovno.
            existing = SheetNestingDefaults.Apply(
                new NestedSheet
                {
                    SheetStockId = stock.Id,
                    MachineId = group.Key.MachineId,
                },
                _job.Technologies,
                group.Key.Material,
                group.Key.ThicknessMm,
                _job.NestingProfile);

            // „Za sve limove isto": novi lim preuzima pravilo koje je operater ručno postavio na postojećem limu.
            if (SheetApplyToAll
                && layout.Sheets.FirstOrDefault(JeRucnoPravilo) is { } pravilo)
            {
                existing = SaPravilom(existing, pravilo);
            }

            _job.NestingLayout = layout with { Sheets = [.. layout.Sheets, existing] };
        }

        OpenSheetGroupKey = group.Key;
        OpenSheet = existing;
        SetSelection(null);

        // A1: NOVI lim mijenja potrošnju zalihe, a ona živi u grupama — koje su nepromjenjive i obnavljaju se
        // samo u Refresh(). Bez ovoga bi upozorenje o prekoračenju stiglo tek na sljedeću nepovezanu promjenu.
        // Materijalizacija je rijetka (samo prvo otvaranje lima u toj grupi), pa puna obnova nije trošak.
        if (materialized)
        {
            Refresh();
            AnnounceSheetSeries();
            return;
        }

        RebuildStrip();
        RebuildPlacements();
        AnnounceSheetSeries();
    }

    /// <summary>
    /// N6.1 §14: „← Natrag" s canvasa na popis grupa — zatvori lim pa IZNOVA izračunaj sve što grupe prikazuju
    /// (čipovi s rednim brojem, zaliha, površina, upozorenja). Uređivanje lima ne zove <see cref="Refresh"/>, pa bi
    /// popis grupa inače ostao zastario do sljedeće nepovezane obnove.
    /// <para><see cref="CloseSheet"/> ostaje čisto zatvaranje i NE zove <see cref="Refresh"/>: <c>Refresh</c> sam zove
    /// <c>CloseSheet</c> kad lim nestane, pa bi obrnuto bila petlja.</para>
    /// </summary>
    [RelayCommand]
    public void BackToGroups()
    {
        CloseSheet();
        Refresh();
    }

    /// <summary>Zatvaranje prikaza lima. Raspored ostaje — zatvaranje ništa ne briše. Ne obnavlja grupe (vidi <see cref="BackToGroups"/>).</summary>
    [RelayCommand]
    private void CloseSheet()
    {
        OpenSheet = null;
        OpenSheetGroupKey = null;
        OpenSheetParts.Clear();
        OpenSheetPlacements.Clear();
        SetSelection(null);
        _dragging = false;
        _dragOrigins.Clear();
        RecomputeSheetGCodeReadiness();   // N4: zatvaranje gasi i naredbu, inače bi ostala omogućena bez lima
        SheetToolpath = null;             // N4b: nema lima, nema putanje
        SheetCutBounds = null;            // B: ni gabarita reza
        OnPropertyChanged(nameof(CanResetOpenGroup));
    }

    /// <summary>
    /// Traka: pozicije grupe otvorenog lima, s brojkom „traženo / postavljeno".
    ///
    /// POSTAVLJENO SE BROJI PO GRUPI, ne po limu (odluka Ivana): operatera zanima koliko mu je još ostalo, a
    /// ne koliko stoji na limu koji trenutno gleda. Do N2b-2 je taj broj uvijek 0 — nema placementa.
    /// </summary>
    private void RebuildStrip()
    {
        OpenSheetParts.Clear();

        if (OpenSheetGroupKey is not { } key)
        {
            SetUnplaced("", "");
            return;
        }

        var group = Groups.FirstOrDefault(g => g.Key == key);
        if (group is null)
        {
            SetUnplaced("", "");
            return;
        }

        // Limovi TE grupe = isti stroj + zaliha istog materijala i debljine.
        var stockIds = _job.Sheets
            .Where(s => string.Equals(s.Material.Trim(), key.Material, StringComparison.Ordinal)
                && s.ThicknessMm.Equals(key.ThicknessMm))
            .Select(s => s.Id)
            .ToHashSet();

        var placements = (_job.NestingLayout?.Sheets ?? [])
            .Where(s => s.MachineId == key.MachineId && stockIds.Contains(s.SheetStockId))
            .SelectMany(s => s.Placements)
            .GroupBy(p => p.PartId)
            .ToDictionary(g => g.Key, g => g.Count());

        foreach (var part in group.Parts)
        {
            OpenSheetParts.Add(new SheetStripItemViewModel
            {
                Item = part.Item,

                // `Part.Quantity` (domena, int), NE `QuantityValue` (uređiva UI vrijednost, double i može
                // biti NaN usred unosa). Brojka „traženo/postavljeno" je brojanje komada, a ne polje forme.
                Required = part.Item.Part.Quantity,
                Placed = placements.TryGetValue(part.Item.Part.Id, out var n) ? n : 0,
            });
        }

        UpdateUnplacedWarning(group, key);

        // N5.11 M5: preostale količine su se možda promijenile.
        OnPropertyChanged(nameof(CanArrangeAll));
        OnPropertyChanged(nameof(CanArrangeRemaining));
        ArrangeAllCommand.NotifyCanExecuteChanged();
        ArrangeRemainingCommand.NotifyCanExecuteChanged();
        PlaceInHolesCommand.NotifyCanExecuteChanged();   // ADR-049

        // N6.1 §13: raspored se mogao promijeniti (Popuni, Undo, novi lim) — traka limova grupe prati.
        RebuildSheetTabs();
    }

    /// <summary>
    /// Kratka crvena poruka (gore desno na limu) dok god neka pozicija grupe otvorenog lima nije složena do kraja;
    /// prazno = sve je složeno. Prva pozicija s razlogom + „(+N drugih)".
    /// </summary>
    public string UnplacedWarning { get; private set; } = "";

    /// <summary>Cijeli popis nesloženih pozicija s razlogom (tooltip crvene poruke).</summary>
    public string UnplacedDetails { get; private set; } = "";

    private void SetUnplaced(string warning, string details)
    {
        if (string.Equals(warning, UnplacedWarning, StringComparison.Ordinal) && string.Equals(details, UnplacedDetails, StringComparison.Ordinal))
        {
            return;
        }

        UnplacedWarning = warning;
        UnplacedDetails = details;
        OnPropertyChanged(nameof(UnplacedDetails));
        OnPropertyChanged(nameof(UnplacedWarning));
    }

    /// <summary>
    /// Razlog po poziciji: nema lima tog materijala/debljine, komad veći od svakog lima (i zakrenut), stane samo zakrenut,
    /// potrošena ograničena količina limova, ili jednostavno još nije složeno (Presloži/Popuni).
    /// </summary>
    private void UpdateUnplacedWarning(NestingGroupViewModel group, ManufacturingGroupKey key)
    {
        var lines = new List<string>();
        foreach (var strip in OpenSheetParts.Where(p => p.Required > p.Placed))
        {
            var missing = strip.Required - strip.Placed;
            var name = strip.Item.Name;
            string reason;
            if (group.Sheets.Count == 0)
            {
                reason = string.Create(CultureInfo.InvariantCulture, $"nema lima {key.Material} {key.ThicknessMm:0.##} mm — dodaj lim");
            }
            else if (!strip.Item.HasGeometry)
            {
                reason = "pozicija nema geometriju";
            }
            else
            {
                var b = strip.Item.PreviewScene.Bounds;
                double w = b.Width, h = b.Height;
                bool Fits(SheetStock s, double a, double c) => a <= s.Width + 1e-6 && c <= s.Height + 1e-6;
                var straight = group.Sheets.Any(s => Fits(s, w, h));
                var rotated = group.Sheets.Any(s => Fits(s, h, w));
                var biggest = group.Sheets.OrderByDescending(s => s.Width * s.Height).First();
                var limited = group.Sheets.All(s => s.Quantity > 0)
                    && group.Sheets.All(s => (_job.NestingLayout?.Sheets ?? []).Count(n => n.SheetStockId == s.Id && n.MachineId == key.MachineId) >= s.Quantity);
                reason = !straight && !rotated
                    ? string.Create(CultureInfo.InvariantCulture, $"veći od lima {biggest.Width:0.#} × {biggest.Height:0.#} (komad {w:0.#} × {h:0.#} mm)")
                    : !straight
                        ? "stane samo zakrenut za 90° (uključi 90°)"
                        : limited
                            ? "nema više limova (sve količine potrošene) — povećaj količinu ili dodaj lim"
                            : "nije složeno — Presloži ili Popuni";
            }

            lines.Add(string.Create(CultureInfo.InvariantCulture, $"{missing} kom — {name}: {reason}"));
        }

        if (lines.Count == 0)
        {
            SetUnplaced("", "");
            return;
        }

        var total = OpenSheetParts.Sum(p => Math.Max(0, p.Required - p.Placed));
        var head = string.Create(CultureInfo.InvariantCulture, $"Nije složeno: {lines[0]}");
        if (lines.Count > 1)
        {
            head += string.Create(CultureInfo.InvariantCulture, $" (+{lines.Count - 1} drugih, ukupno {total} kom)");
        }

        SetUnplaced(head, "Nije složeno na limove:" + Environment.NewLine + string.Join(Environment.NewLine, lines));
    }

    /// <summary>
    /// Limovi koji odgovaraju materijalu i debljini grupe. Usporedba debljine je TOČNA (bez tolerancije),
    /// namjerno ista kao u <see cref="ManufacturingGroupKey"/>: i grupa i lim dobivaju debljinu iz istog
    /// izbora u sučelju, pa bi tolerancija ovdje samo sakrila neslaganje koje grupiranje već razlikuje.
    /// </summary>
    private IReadOnlyList<SheetStock> MatchingSheets(ManufacturingGroupKey key)
        => [.. _job.Sheets.Where(s =>
            string.Equals(s.Material.Trim(), key.Material, StringComparison.Ordinal)
            && s.ThicknessMm.Equals(key.ThicknessMm))];

    /// <summary>
    /// N2a: dodaj lim u grupu. Materijal i debljina NISU na izbor — dolaze iz grupe, jer lim koji im ne
    /// odgovara toj grupi ionako ne bi mogao poslužiti. Operater upisuje samo dimenzije i količinu.
    ///
    /// Piše u <c>JobViewModel.Sheets</c>, koji već ide u dokument kroz <c>ToDocument()</c> — nema nove
    /// persistencije. Osvježavanje ide kroz postojeći <c>Sheets.CollectionChanged</c>.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanAddSheet))]
    private async Task AddSheetAsync(NestingGroupViewModel? group)
    {
        if (group is null || _sheetDialog is null)
        {
            return;
        }

        var definition = await _sheetDialog.AskAsync(group.Material, group.ThicknessMm).ConfigureAwait(true);
        if (definition is null)
        {
            return;
        }

        AddSheetStock(group, definition.Width, definition.Height, definition.Quantity, "Dodaj lim", isRemnant: false);
    }

    /// <summary>
    /// Uvoz iz DXF-a ostatka lima: <paramref name="isRemnant"/> = false (naziv samo ŠxVxdebljina) je obična zaliha, +1 kom
    /// (spaja se s istim dimenzijama); true (naziv nosi i postotak, lim s rupama) je zaseban lim „Ostatak" koji se nikad ne spaja.
    /// </summary>
    public void AddRemnantSheet(
        NestingGroupViewModel group, double width, double height, bool isRemnant,
        IReadOnlyList<IReadOnlyList<double>>? cutouts = null, IReadOnlyList<double>? outline = null)
    {
        ArgumentNullException.ThrowIfNull(group);
        if (!(width > 0.0) || !(height > 0.0))
        {
            return;
        }

        AddSheetStock(group, Math.Round(width, 1), Math.Round(height, 1), 1, "Dodaj ostatak lima", isRemnant || outline is { Count: > 0 }, cutouts, outline);
    }

    private void AddSheetStock(
        NestingGroupViewModel group, double width, double height, int quantity, string historyStep, bool isRemnant,
        IReadOnlyList<IReadOnlyList<double>>? cutouts = null, IReadOnlyList<double>? outline = null)
    {
        var definition = (Width: width, Height: height, Quantity: quantity);

        // SPAJANJE ISTIH DIMENZIJA: lim istog materijala, debljine i dimenzija nije novi lim nego još komada
        // POSTOJEĆEG. Bez ovoga bi zaliha rasla u duple retke („2000 × 1000 · 1 kom" dvaput) koje operater
        // mora zbrajati pogledom. Identitet zaliha (`Id`) se ČUVA — materijalizirani `NestedSheet` iz N2b-1
        // pokazuje na njega, pa bi zamjena novim Id-om osirotila raspored.
        var existingIndex = _job.Sheets.ToList().FindIndex(s =>
            string.Equals(s.Material.Trim(), group.Material, StringComparison.Ordinal)
            && s.ThicknessMm.Equals(group.ThicknessMm)
            && s.Width.Equals(definition.Width)
            && s.Height.Equals(definition.Height)
            && !s.IsRemnant);

        // Ostatak (lim s rupama) nikad se ne spaja sa zalihom: uvijek je zaseban lim.
        if (existingIndex >= 0 && !isRemnant)
        {
            var existing = _job.Sheets[existingIndex];

            // Quantity 0 = neograničeno; spojeno s bilo čim ostaje neograničeno (nema većeg od beskonačnog).
            var merged = existing.Quantity <= 0 || definition.Quantity <= 0
                ? 0
                : existing.Quantity + definition.Quantity;

            _job.Sheets[existingIndex] = existing with { Quantity = merged };
            _job.NotifyEditedWithoutReprocess(historyStep);
            return;
        }

        _job.Sheets.Add(new SheetStock
        {
            Material = group.Material,
            ThicknessMm = group.ThicknessMm,
            Width = definition.Width,
            Height = definition.Height,
            Quantity = definition.Quantity,
            IsRemnant = isRemnant,
            Cutouts = cutouts ?? [],
            Outline = outline ?? [],
        });

        // N6.1: vlastiti korak povijesti. Bez njega bi snimka „prije" sljedećeg koraka (npr. Obriši zalihu) bila
        // stanje BEZ ovog lima, pa bi Undo te izmjene tiho izgubio i dodani lim.
        _job.NotifyEditedWithoutReprocess(historyStep);
    }

    private bool CanAddSheet(NestingGroupViewModel? group) => group is not null && _sheetDialog is not null;

    /// <summary>Kratak sažetak stanja — koliko grupa i koliko pozicija čeka klasifikaciju.</summary>
    public string Summary
    {
        get
        {
            var groups = string.Create(CultureInfo.InvariantCulture,
                $"{Groups.Count} {CroatianPlural.Of(Groups.Count, "grupa", "grupe", "grupa")}");

            return Unclassified.Count == 0
                ? groups
                : string.Create(CultureInfo.InvariantCulture,
                    $"{groups} · {Unclassified.Count} {CroatianPlural.Of(Unclassified.Count, "pozicija", "pozicije", "pozicija")} nije za nesting");
        }
    }
}
