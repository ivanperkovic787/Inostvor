using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels;

/// <summary>N6.1: ishod operacije <c>Popuni</c> (grupa) — za testove i App; poruku za operatera nosi status.</summary>
public enum FillGroupOutcome
{
    /// <summary>Sve preostale količine su raspoređene; jedan korak povijesti.</summary>
    AllPlaced = 0,

    /// <summary>Dio raspoređen, dio preostao (s razlogom); jedan korak povijesti.</summary>
    Partial = 1,

    /// <summary>Ništa nije stalo; 0 promjena.</summary>
    NothingPlaced = 2,

    /// <summary>Grupa nema preostalih količina; 0 promjena.</summary>
    NothingToFill = 3,

    /// <summary>Operater je prekinuo; 0 promjena.</summary>
    Cancelled = 4,

    /// <summary>Raspored, zaliha, geometrija ili količine promijenjeni tijekom rada; rezultat odbačen, 0 promjena.</summary>
    Stale = 5,

    /// <summary>Dio bez valjane geometrije (D5); 0 promjena.</summary>
    InvalidGeometry = 6,

    /// <summary>Naredba nije dostupna (raspored u tijeku, nema raspoređivača ili ne podržava popunjavanje).</summary>
    Unavailable = 7,
}

/// <summary>
/// N6.1 §13: jedan lim grupe otvorenog lima u traci ispod alatne trake — „600 × 600 mm · <b>1</b>". Broj je redni broj
/// lima unutar ISTE zalihe, redom rasporeda; <see cref="IsActive"/> = lim prikazan na platnu.
/// </summary>
/// <remarks>Klasa s get-only svojstvima, NE record: tip je <c>x:DataType</c> u XAML-u, a predlošci u App sloju koriste
/// isključivo obične klase (isti obrazac kao <c>NestingSheetChip</c>).</remarks>
public sealed class NestingSheetTab(Guid sheetId, string sizeLabel, int number, bool isActive)
{
    public Guid SheetId { get; } = sheetId;

    public string SizeLabel { get; } = sizeLabel;

    public int Number { get; } = number;

    public bool IsActive { get; } = isActive;

    public string NumberText => Number.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// N6.1 korak 3 (<c>docs/design/N6-1-MINIPLAN-POPUNI.md</c> §4–5): operacija <c>Popuni</c> nad GRUPOM i otvaranje
/// lima po <c>Id</c>.
///
/// <para><b>Tok:</b> snimka na UI dretvi → <see cref="SheetFillPlanner"/> u pozadini (isti mehanizam generacije, faze i
/// „Prekini" kao Presloži lim) → terminalni redoslijed Cancelled → Stale → InvalidGeometry → NothingPlaced → commit.
/// Prva četiri ne diraju projekt ni povijest. Commit = JEDNA dodjela rasporeda + JEDAN korak povijesti.</para>
///
/// <para><c>NestingLayout.Unplaced</c> se ne piše (D3): preostalo + razlog postoje samo u rezultatu i poruci.</para>
/// </summary>
public sealed partial class NestingViewModel
{
    /// <summary>Redni broj lima koji se upravo puni — za poruku napretka (samo UI dretva).</summary>
    private int _popuniLim;

    /// <summary>
    /// <c>Popuni</c> je dostupan kad postoji raspoređivač koji podržava popunjavanje (<see cref="ISheetFillStrategy"/>) i
    /// kad nijedan raspored ne traje. Ne ovisi o otvorenom limu — operacija je nad GRUPOM.
    /// </summary>
    public bool CanFillGroup(NestingGroupViewModel? group)
        => group is not null
        && _arrange is not null
        && !IsArranging
        && _arrange.Resolve(ArrangeStrategyIdOf(_job.NestingProfile)) is ISheetFillStrategy
        && !GroupHasPlacements(group);

    /// <summary>
    /// N6.1 (odluka korisnika nakon smokea): Popuni se pokreće SAMO nad grupom čiji su limovi potpuno prazni — nakon Popuni
    /// više se ne može pokrenuti dok se limovi ne isprazne (Undo ili uklanjanje komada). Pojedini lim se preslaže
    /// naredbom Presloži lim (samo komadi tog lima). PRIJELAZNO rješenje — konačna semantika ponovnog Popuni dolazi kasnije.
    /// </summary>
    private bool GroupHasPlacements(NestingGroupViewModel group)
    {
        var zalihe = MatchingSheets(group.Key).Select(s => s.Id).ToHashSet();
        return (_job.NestingLayout?.Sheets ?? [])
            .Any(s => s.MachineId == group.Key.MachineId && zalihe.Contains(s.SheetStockId) && s.Placements.Count > 0);
    }

    // ---- §13: Popuni s trake otvorenog lima i traka limova grupe -------------------------------------------

    /// <summary>§13: limovi grupe OTVORENOG lima (redom rasporeda), za traku ispod alatne trake.</summary>
    public ObservableCollection<NestingSheetTab> OpenGroupSheets { get; } = [];

    public bool HasOpenGroupSheets => OpenGroupSheets.Count > 0;

    /// <summary>Grupa otvorenog lima u aktualnom popisu grupa (<c>null</c> kad lim nije otvoren ili grupe više nema).</summary>
    private NestingGroupViewModel? OpenGroup()
        => OpenSheetGroupKey is { } key ? Groups.FirstOrDefault(g => g.Key == key) : null;

    /// <summary>§13: Popuni s trake lima je dostupan pod istim uvjetima kao za grupu — za grupu otvorenog lima.</summary>
    public bool CanFillOpenGroup() => OpenGroup() is { } group && CanFillGroup(group);

    /// <summary>
    /// §13: Popuni grupu OTVORENOG lima (traka lima). Semantika je ista kao <see cref="FillGroupAsync"/> — O1 od prve
    /// zalihe, ne od otvorenog lima.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanFillOpenGroup), IncludeCancelCommand = true)]
    private async Task FillOpenGroupAsync(CancellationToken cancellationToken)
    {
        if (OpenGroup() is { } group)
        {
            await FillGroupAsync(group, cancellationToken).ConfigureAwait(true);
        }
    }

    /// <summary>
    /// §13: obnova trake limova — iz RASPOREDA (autoritet), grupa = stroj + zaliha istog materijala i debljine. Broj se
    /// broji po zalihi; aktivni je otvoreni lim. Zove se pri promjeni otvorenog lima i pri obnovi trake pozicija.
    /// </summary>
    private void RebuildSheetTabs()
    {
        OpenGroupSheets.Clear();
        if (OpenSheet is { } open && OpenSheetGroupKey is { } key && _job.NestingLayout is { } layout)
        {
            var zalihe = MatchingSheets(key).ToDictionary(s => s.Id);
            var brojac = new Dictionary<Guid, int>();
            foreach (var lim in layout.Sheets.Where(s => s.MachineId == key.MachineId && zalihe.ContainsKey(s.SheetStockId)))
            {
                var broj = brojac[lim.SheetStockId] = brojac.GetValueOrDefault(lim.SheetStockId) + 1;
                var zaliha = zalihe[lim.SheetStockId];
                OpenGroupSheets.Add(new NestingSheetTab(
                    lim.Id,
                    string.Create(CultureInfo.InvariantCulture, $"{(zaliha.IsRemnant ? "Ostatak " : "")}{zaliha.Width:0.#} × {zaliha.Height:0.#} mm"),
                    broj,
                    lim.Id == open.Id));
            }
        }

        OnPropertyChanged(nameof(HasOpenGroupSheets));
        OnPropertyChanged(nameof(CanResetOpenGroup));
        FillOpenGroupCommand.NotifyCanExecuteChanged();
        FillCommand.NotifyCanExecuteChanged();   // N6.1: Popuni ovisi i o tome jesu li limovi grupe prazni
    }

    /// <summary>N6.1: naredba s generiranim prekidom (<c>FillCancelCommand</c>), isti obrazac kao Presloži lim.</summary>
    [RelayCommand(CanExecute = nameof(CanFillGroup), IncludeCancelCommand = true)]
    private async Task FillAsync(NestingGroupViewModel? group, CancellationToken cancellationToken)
    {
        if (group is not null)
        {
            await FillGroupAsync(group, cancellationToken).ConfigureAwait(true);
        }
    }

    /// <summary>N6.1: popuni grupu — preostale količine na postojeće prazne pa nove limove, svi formati redom (O1).</summary>
    public async Task<FillGroupOutcome> FillGroupAsync(NestingGroupViewModel group, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArrangeStatus = "";

        if (!CanFillGroup(group))
        {
            if (!IsArranging && GroupHasPlacements(group))
            {
                ArrangeStatus = "Popuni je moguć samo dok su limovi grupe prazni. Pojedini lim preslaži naredbom Presloži lim.";
            }

            return FillGroupOutcome.Unavailable;
        }

        var (rani, plan) = PripremiPopunu(group);
        if (plan is null)
        {
            return rani;
        }

        var nfp = plan.Strategija is INfpSheetFillStrategy;
        if (nfp && _nfpBuilder is null)
        {
            throw new InvalidOperationException(
                "Razriješen je NFP raspoređivač, a producent NFP skupa nije registriran (nedosljedna DI konfiguracija).");
        }

        NfpArrangeStats.Reset();
        var generacija = ++_generacija;
        _prekidZatrazen = false;
        _optimizacijaSazetak = "";
        _popuniLim = 0;
        Volatile.Write(ref _uRupamaPopuna, 0);
        Volatile.Write(ref _relocateTicksPopuna, 0);
        Volatile.Write(ref _naRanijiLimPopuna, 0);
        Volatile.Write(ref _obrisanoLimovaPopuna, 0);
        Volatile.Write(ref _zbijenZadnjiPopuna, 0);
        _ispraznjeniPostojeci = [];
        var ukupnoMjerac = System.Diagnostics.Stopwatch.StartNew();
        IsArranging = true;
        _faza = FazaRasporeda.Trazenje;
        ArrangeStatus = "Popunjavanje u tijeku…";

        using var registracija = nfp
            ? cancellationToken.Register(() => NaUiDretvi(() => OznaciPrekid(generacija)))
            : default;

        RadPopune rad;
        try
        {
            rad = await Task.Run(() => IzracunajPopunu(plan, generacija, cancellationToken), cancellationToken)
                .ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            ZavrsiRad();
            ArrangeStatus = "Popunjavanje je prekinuto. Ništa nije promijenjeno.";
            return FillGroupOutcome.Cancelled;
        }
        catch (Exception)
        {
            // Greška = 0 promjena: ništa nije upisano prije ove točke. Ne guta se.
            ZavrsiRad();
            throw;
        }

        // TERMINALNI TRENUTAK — na UI dretvi, jednom.
        ZavrsiRad();

        // 1. Prekid koji je stigao nakon zadnje provjere tokena. Prekid u fazi optimizacije NIJE otkazivanje:
        // najbolji dosad nađeni raspored je potpun i valjan, pa se primjenjuje.
        if (cancellationToken.IsCancellationRequested && !rad.OptimizacijaPrekinuta)
        {
            ArrangeStatus = "Popunjavanje je prekinuto. Ništa nije promijenjeno.";
            return FillGroupOutcome.Cancelled;
        }

        // 2. Zastarjelost: raspored i zaliha (referentno), konture i tražene količine grupe.
        if (JePopunaZastarjela(plan))
        {
            ArrangeStatus = "Raspored, zaliha ili pozicije promijenjeni su tijekom popunjavanja. Rezultat je odbačen.";
            return FillGroupOutcome.Stale;
        }

        // 3. D5: dio bez valjane geometrije za NFP — greška ulaza, ne proizvodni ishod.
        if (rad.NevaljaniDio is { } nevaljan)
        {
            ArrangeStatus = FormattableString.Invariant(
                $"Pozicija {NazivDijela(nevaljan)}: dio nema valjan vanjski obris za raspored. Ništa nije promijenjeno.");
            return FillGroupOutcome.InvalidGeometry;
        }

        var rezultat = rad.Rezultat!;

        // 4. Ništa nije stalo — 0 promjena, poruka s razlozima.
        if (rezultat.Outcome == FillOperationOutcome.NothingPlaced)
        {
            ArrangeStatus = PorukaPopune(rezultat);
            return FillGroupOutcome.NothingPlaced;
        }

        // 5. Commit: JEDNA dodjela rasporeda, JEDAN korak povijesti.
        var raspored = plan.Raspored ?? new NestingLayout();
        var uRupama = Volatile.Read(ref _uRupamaPopuna);   // dvoprolazno premještanje je već u rezultatu planera
        var popunjeni = rezultat.FilledSheets.ToDictionary(s => s.Id);
        _job.NestingLayout = raspored with
        {
            Sheets =
            [
                .. raspored.Sheets
                    .Where(s => !_ispraznjeniPostojeci.Contains(s.Id))
                    .Select(s => popunjeni.TryGetValue(s.Id, out var f) ? f : s),
                .. rezultat.NewSheets,
            ],
        };
        _job.NotifyEditedWithoutReprocess("Popuni");

        var prvi = rezultat.NewSheets.Count > 0 ? rezultat.NewSheets[0]
            : rezultat.FilledSheets.Count > 0 ? rezultat.FilledSheets[0]
            : null;

        // Nakon nestinga na više limova uvijek se prikazuje lim broj 1 grupe (ne nasumični novi/popunjeni lim).
        if (prvi is not null)
        {
            prvi = FirstSheetOfGroup(prvi);
        }

        // Lim se otvara odmah nakon osvježavanja, a OpenSheetById sam gradi traku i izvedeno stanje lima — pa Refresh to
        // preskače (prije se ista kolizijska/razmaci/gate obnova radila dvaput za isti raspored). Ako otvaranje ne uspije,
        // izvedeno stanje se gradi ovdje, kao i prije.
        RefreshCore(otvoriLimNakon: prvi is not null);
        if (prvi is not null && !OpenSheetById(prvi.Id))
        {
            RebuildOpenSheetView();
        }

        // Dijagnostika za SVE limove rezultata (ne samo prvi): komad koji nije stao u rupu mogao je ostati na bilo kojem limu.
        foreach (var lim in rezultat.FilledSheets.Concat(rezultat.NewSheets))
        {
            WritePocketReport(lim, OpenSheet?.Id == lim.Id ? OpenSheetBounds : null);
        }

        var premjestanjeS = Volatile.Read(ref _relocateTicksPopuna) / (double)System.Diagnostics.Stopwatch.Frequency;
        ArrangeStatus = PorukaPopune(rezultat) + RelocatedSuffix(uRupama) + PrelazakSuffix() + SavjetKutova(plan)
            + string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $" Trajanje: {ukupnoMjerac.Elapsed.TotalSeconds:0.0} s (premještanje u rupe: {premjestanjeS:0.0} s).")
            + _optimizacijaSazetak
            + (rad.OptimizacijaPrekinuta ? " Optimizacija je prekinuta; primijenjen je najbolji dosad nađeni raspored." : "");
        return rezultat.Outcome == FillOperationOutcome.AllPlaced ? FillGroupOutcome.AllPlaced : FillGroupOutcome.Partial;
    }

    /// <summary>
    /// N6.1 (D6): otvori postojeći lim po njegovom STABILNOM <c>Id</c> (više limova iste zalihe i stroja). Grupa se izvodi
    /// iz stroja i zalihe lima. <c>false</c> kad lim ili njegova grupa ne postoje. <see cref="OpenSheetFor"/> se ne mijenja.
    /// </summary>
    public bool OpenSheetById(Guid sheetId)
    {
        if (_job.NestingLayout?.Sheets.FirstOrDefault(s => s.Id == sheetId) is not { } sheet)
        {
            return false;
        }

        var group = Groups.FirstOrDefault(g => g.Key.MachineId == sheet.MachineId && g.Sheets.Any(s => s.Id == sheet.SheetStockId));
        if (group is null)
        {
            return false;
        }

        OpenSheetGroupKey = group.Key;
        OpenSheet = sheet;
        SetSelection(null);
        RebuildStrip();
        RebuildPlacements();
        AnnounceSheetSeries();
        return true;
    }

    // ---- Priprema (UI dretva) -----------------------------------------------------------------------------

    /// <summary>Snimka svega što pozadinski rad treba — nepromjenjiva nakon sastavljanja.</summary>
    private sealed record PlanPopune(
        ManufacturingGroupKey Grupa,
        NestingLayout? Raspored,
        IReadOnlyList<SheetStock> Zaliha,
        IReadOnlyList<RemainingPart> Preostalo,
        IReadOnlyDictionary<Guid, int> Trazeno,
        IReadOnlyDictionary<Guid, IReadOnlyList<Contour>> Konture,
        IReadOnlyDictionary<(Guid PartId, double Kut), Aabb> Gabariti,
        IReadOnlyList<double> Kutovi,
        ISheetFillStrategy Strategija,
        IReadOnlyList<TechnologyEntry> Tehnologije,
        NestingProfile Profil,
        NestedSheet? Nasljedi = null,
        int OptimizacijaMs = 0);

    /// <summary>
    /// Optimizacija NAKON običnog Popuni (izbaci-umetni; najviše 30 s). Isključeno je zadano.
    /// Prekid tijekom optimizacije zadržava najbolji dosad nađeni raspored.
    /// </summary>
    public bool FillOptimize { get; set; }

    private const int OptimizacijaGranicaMs = 30_000;

    /// <summary>Sažetak optimizacije za završnu poruku (piše radna dretva, čita se nakon završetka rada).</summary>
    private string _optimizacijaSazetak = "";

    /// <summary>Ishod pozadinskog rada: rezultat planera ili dio bez valjane NFP geometrije (D5). Nikad oboje.</summary>
    private int _uRupamaPopuna;

    /// <summary>Ukupno trajanje (Stopwatch ticks) koraka „premjesti u rupe" u tekućem Popuni — za prikaz u poruci statusa.</summary>
    private long _relocateTicksPopuna;

    /// <summary>Prelazak preko limova u tekućem Popuni: komadi preseljeni na raniji lim, obrisani limovi, zbijen zadnji lim.</summary>
    private int _naRanijiLimPopuna;

    private int _obrisanoLimovaPopuna;

    /// <summary>Postojeći (prije prazni) limovi koje je Popuni napunio pa prelaskom preko limova opet ispraznio — brišu se.</summary>
    private List<Guid> _ispraznjeniPostojeci = [];

    private int _zbijenZadnjiPopuna;

    private sealed record RadPopune(FillOperationResult? Rezultat, Guid? NevaljaniDio, bool OptimizacijaPrekinuta = false);

    private (FillGroupOutcome Rani, PlanPopune? Plan) PripremiPopunu(NestingGroupViewModel group)
    {
        var key = group.Key;
        var raspored = _job.NestingLayout;
        IReadOnlyList<SheetStock> zaliha = [.. _job.Sheets];
        var zalihaGrupe = MatchingSheets(key).Select(s => s.Id).ToHashSet();

        // Placed po dijelu: komadi na SVIM limovima grupe (isti stroj + zaliha istog materijala i debljine).
        var postavljeno = (raspored?.Sheets ?? [])
            .Where(s => s.MachineId == key.MachineId && zalihaGrupe.Contains(s.SheetStockId))
            .SelectMany(s => s.Placements)
            .GroupBy(p => p.PartId)
            .ToDictionary(g => g.Key, g => g.Count());

        var trazeno = group.Parts.ToDictionary(p => p.Item.Part.Id, p => p.Item.Part.Quantity);
        var preostalo = group.Parts
            .Select(p => new RemainingPart(p.Item.Part.Id, p.Item.Part.Quantity - postavljeno.GetValueOrDefault(p.Item.Part.Id)))
            .Where(r => r.Quantity > 0)
            .ToList();

        if (preostalo.Count == 0)
        {
            ArrangeStatus = "Sve pozicije ove grupe su već raspoređene.";
            return (FillGroupOutcome.NothingToFill, null);
        }

        var profil = _job.NestingProfile;
        var kutovi = CanonicalRotations(profil.AllowedRotations);
        var dijelovi = group.Parts.ToDictionary(p => p.Item.Part.Id, p => p.Item);
        var konture = new Dictionary<Guid, IReadOnlyList<Contour>>();
        var gabariti = new Dictionary<(Guid PartId, double Kut), Aabb>();

        foreach (var r in preostalo)
        {
            var item = dijelovi[r.PartId];
            konture[r.PartId] = item.PreviewScene.Contours;
            foreach (var kut in kutovi)
            {
                // Gabarit u ORIJENTIRANIM LOKALNIM koordinatama (Position = 0) — isti izraz kao Presloži lim.
                var proba = new Placement { PartId = r.PartId, SheetId = Guid.Empty, RotationDegrees = kut };
                if (PlacementOrientation.Bounds(proba, item.PreviewScene.Contours) is not { } okvir)
                {
                    ArrangeStatus = FormattableString.Invariant(
                        $"Pozicija {item.Part.Name}: dio nema mjerljivu geometriju. Ništa nije promijenjeno.");
                    return (FillGroupOutcome.InvalidGeometry, null);
                }

                gabariti[(r.PartId, kut)] = okvir;
            }
        }

        var strategija = (ISheetFillStrategy)_arrange!.Resolve(ArrangeStrategyIdOf(profil));

        // „Za sve limove isto": limovi koje Popuni tek stvara preuzimaju ručno postavljenu marginu/razmak/razmak u rupi
        // postojećeg lima iste grupe (inače bi dobili zadano iz tehnologije, a samo prvi lim imao operaterove vrijednosti).
        // Presloži ima prednost jer već postavlja vlastitog nasljednika.
        var nasljedni = _nasljedniLim
            ?? (SheetApplyToAll
                ? (raspored?.Sheets ?? []).FirstOrDefault(
                    s => s.MachineId == key.MachineId && zalihaGrupe.Contains(s.SheetStockId) && JeRucnoPravilo(s))
                : null);

        return (
            FillGroupOutcome.NothingToFill,
            new PlanPopune(key, raspored, zaliha, preostalo, trazeno, konture, gabariti, kutovi, strategija, _job.Technologies, profil, nasljedni,
                FillOptimize ? OptimizacijaGranicaMs : 0));
    }

    /// <summary>Lim nosi operaterovo pravilo: ručna margina ili razmak, ili razmak u rupi različit od zadanog.</summary>
    private static bool JeRucnoPravilo(NestedSheet s)
        => s.EdgeMarginSource == NestingValueSource.Manual
            || s.PartSpacingSource == NestingValueSource.Manual
            || s.HoleSpacingPercent != new NestedSheet { SheetStockId = Guid.Empty }.HoleSpacingPercent;

    // ---- Rad (pozadinska dretva) -------------------------------------------------------------------------

    private RadPopune IzracunajPopunu(PlanPopune plan, int generacija, CancellationToken operaterToken)
    {
        // D5: nepotpuno NFP razrješenje zaustavlja planer kroz VLASTITI (povezani) token — bez posebne iznimke; operaterov
        // prekid ostaje razlučiv jer tada `nevaljan` nije postavljen.
        using var zaustavi = CancellationTokenSource.CreateLinkedTokenSource(operaterToken);
        var cancellationToken = zaustavi.Token;
        Guid? nevaljan = null;
        var izvori = new Dictionary<double, INfpProvider>();

        // Paketi (dva ista komada „na preklop" kao jedan sintetički komad za NFP) — po razmaku lima, jer pomak para ovisi o razmaku.
        var paketiPoRazmaku = new Dictionary<double, Dictionary<Guid, PairBlocks.Package>>();
        var gabaritiSvi = new Dictionary<(Guid PartId, double Kut), Aabb>(plan.Gabariti);

        // „Domaćin prvi": komad s velikom rupom/udubinom (okvir, prsten) + komadi koji u njega stanu = jedan kruti blok za NFP.
        // Cijeli Popuni se radi i s blokovima i bez njih; zadržava se bolji (nema pogoršanja).
        // ZADANO ISKLJUČENO: na stvarnom poslu nije uštedio nijedan lim, a udvostručio je vrijeme izračuna.
        // Uključuje se samo eksperimentalno: INOSTVOR_HOST_BLOCKS=1.
        var blokoviUkljuceni = string.Equals(
            Environment.GetEnvironmentVariable("INOSTVOR_HOST_BLOCKS"), "1", StringComparison.Ordinal);
        var bezBlokova = !blokoviUkljuceni;
        var pravokutniBlokUkljucen = string.Equals(
            Environment.GetEnvironmentVariable("INOSTVOR_RECT_BLOCK"), "1", StringComparison.Ordinal);
        var blokovaUpotrijebljeno = 0;

        // Pokus s drukčijim redoslijedom obrade (koji komadi dijele lim); null = uobičajeni FFD. Vidi ProbajRedoslijede.
        IReadOnlyDictionary<Guid, int>? prioritet = null;
        var optimizacijaPrekinuta = false;   // operater je prekinuo optimizaciju; rezultat je najbolji dosad (valjan)
        FillOperationResult? najboljiDosad = null;
        Action? vratiNajbolji = null;

        var blokoviPoRazmaku = new Dictionary<double, List<PairBlocks.HostBlock>>();
        List<PairBlocks.HostBlock> bezBlokovaPrazno = [];

        // DIJAGNOSTIKA (samo uz INOSTVOR_POCKET_REPORT=1): %TEMP%\inostvor-block-report.txt
        void Dnevnik(string redak)
        {
            if (!string.Equals(Environment.GetEnvironmentVariable("INOSTVOR_POCKET_REPORT"), "1", StringComparison.Ordinal))
            {
                return;
            }

            try
            {
                System.IO.File.AppendAllText(
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "inostvor-block-report.txt"),
                    FormattableString.Invariant($"[{DateTime.Now:HH:mm:ss}] {redak}{Environment.NewLine}"),
                    System.Text.Encoding.UTF8);
            }
            catch (IOException)
            {
            }
        }

        string Oznaka(Guid partId)
        {
            var kut = plan.Kutovi.Count > 0 ? plan.Kutovi[0] : 0.0;
            var okvir = plan.Gabariti.TryGetValue((partId, kut), out var b) ? $"{b.Width:0}x{b.Height:0}" : "?";
            return $"{partId.ToString("N")[..6]}({okvir})";
        }

        double OkvirPovrsina(Guid partId)
            => plan.Kutovi
                .Where(k => plan.Gabariti.ContainsKey((partId, k)))
                .Select(k => plan.Gabariti[(partId, k)])
                .Select(b => b.Width * b.Height)
                .DefaultIfEmpty(0.0)
                .Min();

        bool StaneNaBarJedanLim(Guid partId)
            => plan.Zaliha.Any(z => KorisnaPloha(Predlozak(z), plan.Zaliha) is { } ploha
                && SheetFit.FitsAlone(ploha, plan.Kutovi.Where(k => plan.Gabariti.ContainsKey((partId, k))).Select(k => plan.Gabariti[(partId, k)])));

        List<PairBlocks.HostBlock> Blokovi(double razmak)
        {
            if (bezBlokova || plan.Strategija is not INfpSheetFillStrategy || !PartInHoleSettings.IsEnabled(plan.Profil))
            {
                return bezBlokovaPrazno;
            }

            if (blokoviPoRazmaku.TryGetValue(razmak, out var postojeci))
            {
                return postojeci;
            }

            var blokovi = new List<PairBlocks.HostBlock>();
            var minMm = PartInHoleSettings.MinSizeMm(plan.Profil);
            var rupeKutovi = CapHoleRotations(plan.Kutovi);
            var postotak = plan.Nasljedi?.HoleSpacingPercent ?? new NestedSheet { SheetStockId = Guid.Empty }.HoleSpacingPercent;
            var preostalo = plan.Preostalo.Where(r => r.Quantity > 0).ToDictionary(r => r.PartId, r => r.Quantity);

            // Najveći domaćin prvi (najveće rupe); gosti koje je blok potrošio nisu dostupni sljedećim domaćinima.
            foreach (var domacin in preostalo.Keys.OrderByDescending(OkvirPovrsina).ThenBy(k => k).ToList())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!plan.Konture.ContainsKey(domacin) || !StaneNaBarJedanLim(domacin))
                {
                    Dnevnik($"domaćin {Oznaka(domacin)}: ne staje na lim ili nema geometriju — preskočen");
                    continue;
                }

                // Isti domaćin može dobiti više vrsta blokova: kad gosti prvog bloka nestanu (npr. samo 4 komada tipa X za
                // 6 prstenova), preostali domaćini dobivaju blok s gostima koji su ostali.
                for (var iteracija = 0; iteracija < 3; iteracija++)
                {
                    var kolicina = preostalo[domacin];
                    if (kolicina <= 0)
                    {
                        break;
                    }

                    var poBloku = preostalo
                        .Where(p => p.Key != domacin && p.Value > 0)
                        .ToDictionary(p => p.Key, p => (int)Math.Ceiling(p.Value / (double)kolicina));
                    if (PairBlocks.TryHostBlock(domacin, plan.Konture, poBloku, rupeKutovi, plan.Kutovi, razmak, postotak, minMm) is not { } blok)
                    {
                        Dnevnik($"domaćin {Oznaka(domacin)} x{kolicina}: bez bloka");
                        break;
                    }

                    var okviri = plan.Kutovi
                        .Select(kut => (kut, okvir: PlacementOrientation.Bounds(
                            new Placement { PartId = blok.BlockId, SheetId = Guid.Empty, RotationDegrees = kut }, blok.Hull)))
                        .ToList();
                    if (okviri.Any(o => o.okvir is null))
                    {
                        break;
                    }

                    var broj = kolicina;
                    foreach (var (partId, n) in blok.GuestCounts)
                    {
                        broj = Math.Min(broj, preostalo.GetValueOrDefault(partId) / n);
                    }

                    Dnevnik($"domaćin {Oznaka(domacin)} x{kolicina}: gosti [{string.Join(", ", blok.Guests.Select(g => $"{Oznaka(g.PartId)}@{g.RotationDegrees:0}"))}], blokova {broj}");
                    if (broj <= 0)
                    {
                        break;
                    }

                    foreach (var (kut, okvir) in okviri)
                    {
                        gabaritiSvi[(blok.BlockId, kut)] = okvir!.Value;
                    }

                    preostalo[domacin] -= broj;
                    foreach (var (partId, n) in blok.GuestCounts)
                    {
                        preostalo[partId] -= broj * n;
                    }

                    blokovi.Add(blok);
                }
            }

            blokoviPoRazmaku[razmak] = blokovi;
            return blokovi;
        }

        Dictionary<Guid, PairBlocks.Package> Paketi(double razmak)
        {
            if (paketiPoRazmaku.TryGetValue(razmak, out var postojeci))
            {
                return postojeci;
            }

            var paketi = new Dictionary<Guid, PairBlocks.Package>();
            foreach (var r in plan.Preostalo.Where(r => r.Quantity >= 2))
            {
                if (plan.Konture.TryGetValue(r.PartId, out var c)
                    && PairBlocks.TryPackage(r.PartId, c, plan.Gabariti, plan.Kutovi, razmak) is { } paket)
                {
                    var okviriPaketa = plan.Kutovi
                        .Select(kut => (kut, okvir: PlacementOrientation.Bounds(
                            new Placement { PartId = paket.PackageId, SheetId = Guid.Empty, RotationDegrees = kut }, paket.Hull)))
                        .ToList();
                    if (okviriPaketa.All(o => o.okvir is not null))
                    {
                        foreach (var (kut, okvir) in okviriPaketa)
                        {
                            gabaritiSvi[(paket.PackageId, kut)] = okvir!.Value;
                        }

                        paketi[r.PartId] = paket;
                    }
                }
            }

            paketiPoRazmaku[razmak] = paketi;
            return paketi;
        }

        INfpProvider Izvor(double razmak)
        {
            if (izvori.TryGetValue(razmak, out var postojeci))
            {
                return postojeci;
            }

            var opcije = new NestingGeometryOptions
            {
                SpacingBetweenPartsMm = razmak,
                TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
            };
            var paketi = Paketi(razmak);
            var blokovi = Blokovi(razmak);
            NfpVariantResolution Razrijesi() => _nfpBuilder!.ResolveVariants(
                new NfpPreparationInput
                {
                    Parts =
                    [
                        .. plan.Konture.Select(k => new NfpPartContours { PartId = k.Key, Contours = k.Value }),
                        .. paketi.Values.Select(p => new NfpPartContours { PartId = p.PackageId, Contours = p.Hull }),
                        .. blokovi.Select(b => new NfpPartContours { PartId = b.BlockId, Contours = b.Hull }),
                    ],
                    RotationsDegrees = plan.Kutovi,
                    Options = opcije,
                },
                cancellationToken);
            var razrjesenje = Razrijesi();

            // Paket koji NFP ne može pripremiti jednostavno otpada (komadi idu pojedinačno) — nije greška ulaza.
            var losiPaketi = paketi.Where(p => razrjesenje.UnresolvedPartIds.Contains(p.Value.PackageId)).Select(p => p.Key).ToList();
            var losiBlokovi = blokovi.Where(b => razrjesenje.UnresolvedPartIds.Contains(b.BlockId)).ToList();
            if (losiPaketi.Count > 0 || losiBlokovi.Count > 0)
            {
                foreach (var partId in losiPaketi)
                {
                    paketi.Remove(partId);
                }

                foreach (var blok in losiBlokovi)
                {
                    blokovi.Remove(blok);
                    Dnevnik($"NFP odbio blok domaćina {Oznaka(blok.HostId)} (ljuska nepodobna) — blok uklonjen");
                }

                razrjesenje = Razrijesi();
            }

            if (!razrjesenje.IsComplete)
            {
                nevaljan = razrjesenje.UnresolvedPartIds[0];
                zaustavi.Cancel();
                cancellationToken.ThrowIfCancellationRequested();
            }

            // N5.10: parovi na zahtjev; isti razmak → isti izvor i keš za sve limove (M1: različit razmak nikad ne dijeli).
            var izvor = _nfpBuilder!.CreateProvider(razrjesenje, opcije);
            izvori[razmak] = izvor;
            return izvor;
        }

        double? granicaY = null;

        // Samo za mješovito zbijanje zadnjeg lima: privremeno suženi kutovi i okomit komad plohe (lijevo/desno od podjele).
        IReadOnlyList<double>? kutoviZbij = null;
        Aabb? obrezZbij = null;
        IReadOnlyList<double> Kutovi() => kutoviZbij ?? plan.Kutovi;

        // Zbijanje zadnjeg lima pokušava i BEZ paketa: ljuska para (npr. dvije okrugle prirubnice ukoso) zna ostaviti praznine
        // koje pojedinačni komadi popune — zadrži se niži od dva rasporeda.
        var bezPaketa = false;
        var bezPaketaPrazno = new Dictionary<Guid, PairBlocks.Package>();
        Dictionary<Guid, PairBlocks.Package> PaketiZa(double razmak) => bezPaketa ? bezPaketaPrazno : Paketi(razmak);

        // „Rijetke" pozicije (I/H profili, otvoreni prsteni…: malo metala u velikom gabaritu) FFD stavlja rano jer im je gabarit
        // velik, pa zauzmu lim koji bi gušće popunile druge pozicije (nalaz s probe). Kad na limu ionako sve ne stane, lim se
        // složi još jednom BEZ rijetkih pozicija i zadrži se raspored s VIŠE metala; rijetke tada idu na sljedeći lim.
        const double RijetkaGustoca = 0.4;
        double Gustoca(Guid partId)
        {
            var okvir = plan.Kutovi
                .Where(k => plan.Gabariti.ContainsKey((partId, k)))
                .Select(k => plan.Gabariti[(partId, k)])
                .Select(b => b.Width * b.Height)
                .DefaultIfEmpty(0.0)
                .Min();
            return okvir <= 0.0 ? 1.0 : Povrsina(partId) / okvir;
        }

        SheetFillResult Popuni(NestedSheet lim, IReadOnlyList<RemainingPart> trazeno, CancellationToken token)
        {
            var prvi = PopuniJedan(lim, trazeno, token);
            if (plan.Strategija is not INfpSheetFillStrategy || prvi.Remaining.All(r => r.Quantity <= 0))
            {
                return prvi;   // sve stane (npr. zadnji lim) — nema razloga ništa odgađati
            }

            var rijetke = trazeno.Where(t => Gustoca(t.PartId) < RijetkaGustoca).Select(t => t.PartId).ToHashSet();
            if (rijetke.Count == 0 || !prvi.Placements.Any(p => rijetke.Contains(p.PartId)))
            {
                return prvi;
            }

            var guste = trazeno.Where(t => !rijetke.Contains(t.PartId)).ToList();
            if (guste.Count == 0)
            {
                return prvi;
            }

            token.ThrowIfCancellationRequested();
            var drugi = PopuniJedan(lim, guste, token);
            double Metal(IEnumerable<Placement> placements) => placements.Sum(p => Povrsina(p.PartId));
            if (Metal(drugi.Placements) <= Metal(prvi.Placements) * 1.02)
            {
                return prvi;
            }

            var ostatak = drugi.Remaining
                .Concat(trazeno.Where(t => rijetke.Contains(t.PartId)))
                .Where(r => r.Quantity > 0)
                .GroupBy(r => r.PartId)
                .Select(g => new RemainingPart(g.Key, g.Sum(r => r.Quantity)))
                .ToList();
            return SheetFillResult.Create(drugi.Placements, ostatak);
        }

        SheetFillResult PopuniJedan(NestedSheet lim, IReadOnlyList<RemainingPart> trazeno, CancellationToken token)
        {
            if (KorisnaPloha(lim, plan.Zaliha) is not { } punaPloha)
            {
                return SheetFillResult.Create([], trazeno);
            }

            // Zbijanje zadnjeg lima: privremeno niža ploha (gornja granica Y) — sve što stane, stane i na cijeli lim.
            var ploha = granicaY is { } gy && gy < punaPloha.MaxY
                ? new Aabb(punaPloha.MinX, punaPloha.MinY, punaPloha.MaxX, Math.Max(punaPloha.MinY + 1.0, gy))
                : punaPloha;
            if (obrezZbij is { } obrez)
            {
                ploha = new Aabb(Math.Max(ploha.MinX, obrez.MinX), ploha.MinY, Math.Min(ploha.MaxX, obrez.MaxX), ploha.MaxY);
                if (ploha.MaxX - ploha.MinX < 1.0)
                {
                    return SheetFillResult.Create([], trazeno);
                }
            }

            var kandidati = trazeno
                .SelectMany(r => Enumerable.Range(0, r.Quantity).Select(_ => new Placement
                {
                    PartId = r.PartId,
                    SheetId = lim.Id,
                    Position = new Point2(-1.0e6, -1.0e6),
                }))
                .ToList();
            var okviri = new Dictionary<SheetArrangeOrientationKey, Aabb>(kandidati.Count * Kutovi().Count);
            foreach (var k in kandidati)
            {
                foreach (var kut in Kutovi())
                {
                    okviri[new SheetArrangeOrientationKey(k.Id, kut)] = plan.Gabariti[(k.PartId, kut)];
                }
            }

            var razmak = Math.Max(0.0, lim.PartSpacingMm);
            var ulaz = new SheetArrangeInput
            {
                UsableSheetBounds = ploha,
                SpacingBetweenPartsMm = razmak,
                AllowedRotationsDegrees = Kutovi(),
                Placements = kandidati,
                OrientedBounds = okviri,
            };

            if (plan.Strategija is INfpSheetFillStrategy nfp)
            {
                var napredak = _dispatcher is null ? null : new NapredakPopune(this, generacija);
                var izvor = Izvor(razmak);

                // Isti pravokutni komadi (≥ 4 kom) najprije u uredan blok redova uz donji rub; ostalo NFP slaže oko njih.
                // Kad za lim postoje blokovi „domaćin + gosti", pravokutni blok se preskače: inače isti pravokutni komadi (npr.
                // 12 ploča) popune lim prije NFP-a, domaćini nemaju gdje stati, a ploče više nisu dostupne kao gosti.
                // Varijanta bez blokova (usporedba na kraju) zadržava pravokutni blok.
                // ZADANO ISKLJUČENO (mjereno na hollywood-2: s blokom 859 mm, bez njega 830 mm, uz prag izduženosti 3:1 791 mm,
                // a vrijeme isto ili kraće); INOSTVOR_RECT_BLOCK=1 ga ponovno uključuje.
                var blok = Blokovi(razmak).Count > 0 || !pravokutniBlokUkljucen
                    ? new List<Placement>()
                    : RectangularBlocks.Build(lim.Id, ploha, razmak, trazeno, plan.Konture, plan.Gabariti, Kutovi());
                var prvi = NfpSPaketima(lim, ploha, razmak, nfp, izvor, PaketiZa(razmak), trazeno, blok, napredak, token);

                return PartInHoleSettings.IsEnabled(plan.Profil)
                    ? DvoprolaznoURupe(lim, ploha, nfp, izvor, prvi, token)
                    : prvi;
            }

            return plan.Strategija.Fill(ulaz);
        }

        // Paketi: isti nepravokutni komadi (rebra, ušice, trokuti…) idu u NFP PO DVA kao jedan sintetički komad (konveksna ljuska
        // para „na preklop"), pa NFP slaže pakete gdje god ima mjesta (ne samo u redove). Nakon slaganja svaki paket postaje dva
        // prava komada. Paketi koji nisu stali RAZBIJAJU se: njihovi komadi idu pojedinačno u NFP oko već složenog, na ISTI lim,
        // prije nego što se otvori novi.
        SheetFillResult NfpSPaketima(
            NestedSheet lim,
            Aabb ploha,
            double razmak,
            INfpSheetFillStrategy nfp,
            INfpProvider izvor,
            Dictionary<Guid, PairBlocks.Package> paketi,
            IReadOnlyList<RemainingPart> trazeno,
            List<Placement> blok,
            IProgress<SheetArrangeProgress>? napredak,
            CancellationToken token)
        {
            Placement Kandidat(Guid partId) => new() { PartId = partId, SheetId = lim.Id, Position = new Point2(-1.0e6, -1.0e6) };

            var paketPoId = paketi.Values.ToDictionary(p => p.PackageId);
            var kandidati = new List<Placement>();

            // „Domaćin prvi": blokovi (domaćin + gosti u njegovoj rupi) idu u NFP kao jedan komad; ostatak ide uobičajenim putem.
            var blokoviLima = Blokovi(razmak);
            var blokPoId = blokoviLima.ToDictionary(b => b.BlockId);
            var kolicine = new Dictionary<Guid, int>();
            foreach (var t in trazeno)
            {
                var slobodno = t.Quantity - blok.Count(b => b.PartId == t.PartId);
                if (slobodno > 0)
                {
                    kolicine[t.PartId] = slobodno;
                }
            }

            foreach (var b in blokoviLima)
            {
                var broj = kolicine.GetValueOrDefault(b.HostId);
                foreach (var (partId, n) in b.GuestCounts)
                {
                    broj = Math.Min(broj, kolicine.GetValueOrDefault(partId) / n);
                }

                if (broj <= 0)
                {
                    continue;
                }

                kolicine[b.HostId] -= broj;
                foreach (var (partId, n) in b.GuestCounts)
                {
                    kolicine[partId] -= broj * n;
                }

                kandidati.AddRange(Enumerable.Range(0, broj).Select(_ => Kandidat(b.BlockId)));
                Interlocked.Add(ref blokovaUpotrijebljeno, broj);
            }

            foreach (var t in trazeno)
            {
                var kolicina = kolicine.GetValueOrDefault(t.PartId);
                if (kolicina <= 0)
                {
                    continue;
                }

                if (paketi.TryGetValue(t.PartId, out var paket) && kolicina >= 2)
                {
                    kandidati.AddRange(Enumerable.Range(0, kolicina / 2).Select(_ => Kandidat(paket.PackageId)));
                    kolicina %= 2;
                }

                kandidati.AddRange(Enumerable.Range(0, kolicina).Select(_ => Kandidat(t.PartId)));
            }

            Dictionary<SheetArrangeOrientationKey, Aabb> Okviri(IEnumerable<Placement> slobodni, IEnumerable<Placement> fiksni)
            {
                var okviri = new Dictionary<SheetArrangeOrientationKey, Aabb>();
                foreach (var k in slobodni)
                {
                    foreach (var kut in Kutovi())
                    {
                        okviri[new SheetArrangeOrientationKey(k.Id, kut)] = gabaritiSvi[(k.PartId, kut)];
                    }
                }

                foreach (var f in fiksni)
                {
                    if (gabaritiSvi.TryGetValue((f.PartId, f.RotationDegrees), out var okvir))
                    {
                        okviri[new SheetArrangeOrientationKey(f.Id, f.RotationDegrees)] = okvir;
                    }
                }

                return okviri;
            }

            // Ostatak lima: rupe i prazno područje izvan obrisa su nepomične prepreke (jednom po limu, isti razmak kao komadi).
            IReadOnlyList<NestingPolygon> prepreke = plan.Zaliha.FirstOrDefault(z => z.Id == lim.SheetStockId) is { IsRemnant: true } ostatakZaliha
                ? _nfpBuilder!.ResolveObstacles(
                    RemnantObstacles.For(ostatakZaliha),
                    new NestingGeometryOptions
                    {
                        SpacingBetweenPartsMm = razmak,
                        TessellationToleranceMm = NestingGeometryOptions.DefaultTessellationToleranceMm,
                    })
                : [];

            SheetArrangeInput Ulaz(List<Placement> slobodni, List<Placement> fiksni) => new()
            {
                UsableSheetBounds = ploha,
                SpacingBetweenPartsMm = razmak,
                AllowedRotationsDegrees = Kutovi(),
                Placements = slobodni,
                OrientedBounds = Okviri(slobodni, fiksni),
                Fixed = fiksni,
                PartPriority = prioritet,
                Obstacles = prepreke,
            };

            var prvi = kandidati.Count == 0
                ? SheetFillResult.Create([], [])
                : nfp.Fill(Ulaz(kandidati, blok), izvor, napredak, token);

            if (blokPoId.Count > 0)
            {
                var slozeniBlokovi = prvi.Placements.Count(p => blokPoId.ContainsKey(p.PartId));
                var kandidataBlokova = kandidati.Count(k => blokPoId.ContainsKey(k.PartId));
                var neslozeni = prvi.Remaining.Where(r => blokPoId.ContainsKey(r.PartId)).Sum(r => r.Quantity);
                Dnevnik($"lim {lim.Id.ToString("N")[..6]}: blokova kandidata {kandidataBlokova}, složeno {slozeniBlokovi}, nesloženo {neslozeni}");
            }

            // Paket → dva prava komada; nesloženi paket → dva pojedinačna komada.
            var slozeno = new List<Placement>(blok);
            var ostatak = new Dictionary<Guid, int>();
            var razbijeno = false;
            foreach (var p in prvi.Placements)
            {
                if (paketPoId.TryGetValue(p.PartId, out var paket))
                {
                    var (a, b) = PairBlocks.Expand(p, paket, plan.Konture[paket.PartId]);
                    slozeno.Add(a);
                    slozeno.Add(b);
                }
                else if (blokPoId.TryGetValue(p.PartId, out var domacinBlok))
                {
                    slozeno.AddRange(PairBlocks.ExpandBlock(p, domacinBlok, plan.Konture, out var vraceni));
                    foreach (var gost in vraceni)
                    {
                        ostatak[gost.PartId] = ostatak.GetValueOrDefault(gost.PartId) + 1;
                        razbijeno = true;
                    }
                }
                else
                {
                    slozeno.Add(p);
                }
            }

            foreach (var r in prvi.Remaining)
            {
                if (paketPoId.TryGetValue(r.PartId, out var paket))
                {
                    ostatak[paket.PartId] = ostatak.GetValueOrDefault(paket.PartId) + (2 * r.Quantity);
                    razbijeno = true;
                }
                else if (blokPoId.TryGetValue(r.PartId, out var neslozenBlok))
                {
                    ostatak[neslozenBlok.HostId] = ostatak.GetValueOrDefault(neslozenBlok.HostId) + r.Quantity;
                    foreach (var (partId, n) in neslozenBlok.GuestCounts)
                    {
                        ostatak[partId] = ostatak.GetValueOrDefault(partId) + (n * r.Quantity);
                    }

                    razbijeno = true;
                }
                else
                {
                    ostatak[r.PartId] = ostatak.GetValueOrDefault(r.PartId) + r.Quantity;
                }
            }

            if (razbijeno && ostatak.Count > 0)
            {
                token.ThrowIfCancellationRequested();
                var pojedinacni = ostatak.SelectMany(o => Enumerable.Range(0, o.Value).Select(_ => Kandidat(o.Key))).ToList();
                var drugi = nfp.Fill(Ulaz(pojedinacni, slozeno), izvor, null, token);
                slozeno.AddRange(drugi.Placements);
                ostatak = drugi.Remaining.Where(r => r.Quantity > 0).GroupBy(r => r.PartId).ToDictionary(g => g.Key, g => g.Sum(r => r.Quantity));
            }

            return SheetFillResult.Create(slozeno, [.. ostatak.Where(o => o.Value > 0).Select(o => new RemainingPart(o.Key, o.Value))]);
        }

        // ADR-049: „Komad u rupi" — prolaz 1 je običan NFP Popuni. Zatim se komadi premještaju u rupe domaćina, domaćini i
        // unutarnji komadi se ZAKLJUČAJU (Fixed), a svi ostali (i dosad nesmješteni) se NFP-om slažu oko njih u oslobođeni
        // prostor. Ponavlja se dok premještaja ima (najviše 3×). Rezultat se prihvaća samo ako ne smješta MANJE komada.
        SheetFillResult DvoprolaznoURupe(
            NestedSheet lim,
            Aabb ploha,
            INfpSheetFillStrategy nfp,
            INfpProvider izvor,
            SheetFillResult prvi,
            CancellationToken token)
        {
            var minMm = PartInHoleSettings.MinSizeMm(plan.Profil);
            var razmak = Math.Max(0.0, lim.PartSpacingMm);
            var fiksni = new List<Placement>();
            var slobodni = prvi.Placements.ToList();
            var ostalo = prvi.Remaining;
            var premjesteno = 0;

            for (var krug = 0; krug < 3; krug++)
            {
                token.ThrowIfCancellationRequested();
                if (fiksni.Count + slobodni.Count < 2)
                {
                    break;
                }

                var trenutniLim = lim with { Placements = [.. fiksni, .. slobodni] };
                var relocateStart = System.Diagnostics.Stopwatch.GetTimestamp();
                var rel = PartInHoleFiller.Relocate(trenutniLim, plan.Konture, CapHoleRotations(plan.Kutovi), minMm, ploha);
                var relocateTicks = System.Diagnostics.Stopwatch.GetTimestamp() - relocateStart;
                NfpArrangeStats.AddRelocate(relocateTicks);
                Interlocked.Add(ref _relocateTicksPopuna, relocateTicks);
                if (rel.PlacedTotal == 0)
                {
                    break;
                }

                var zamrznuti = fiksni.Select(f => f.Id).Concat(rel.MovedIds).Concat(rel.HostIds).ToHashSet();
                var noviFiksni = rel.Placements.Where(p => zamrznuti.Contains(p.Id)).ToList();
                var kandidati = rel.Placements
                    .Where(p => !zamrznuti.Contains(p.Id))
                    .Select(p => p with { Position = new Point2(-1.0e6, -1.0e6) })
                    .Concat(ostalo.SelectMany(r => Enumerable.Range(0, r.Quantity).Select(_ => new Placement
                    {
                        PartId = r.PartId,
                        SheetId = lim.Id,
                        Position = new Point2(-1.0e6, -1.0e6),
                    })))
                    .ToList();

                if (noviFiksni.Any(f => !plan.Gabariti.ContainsKey((f.PartId, f.RotationDegrees))))
                {
                    break;
                }

                // Drugi prolaz također slaže u PAKETE (inače bi „Komad u rupi" rastavio parove trokuta u pojedinačne komade).
                var trazenoDrugi = kandidati.Concat(noviFiksni)
                    .GroupBy(p => p.PartId)
                    .Select(g => new RemainingPart(g.Key, g.Count()))
                    .ToList();
                var drugiSve = NfpSPaketima(lim, ploha, razmak, nfp, izvor, PaketiZa(razmak), trazenoDrugi, [.. noviFiksni], null, token);
                var drugi = SheetFillResult.Create([.. drugiSve.Placements.Skip(noviFiksni.Count)], drugiSve.Remaining);

                if (noviFiksni.Count + drugi.Placements.Count < fiksni.Count + slobodni.Count)
                {
                    break;   // slabiji rezultat — zadrži prethodno stanje
                }

                fiksni = noviFiksni;
                slobodni = [.. drugi.Placements];
                ostalo = drugi.Remaining;
                premjesteno += rel.PlacedTotal;
            }

            if (premjesteno == 0)
            {
                return prvi;
            }

            Interlocked.Add(ref _uRupamaPopuna, premjesteno);
            return SheetFillResult.Create([.. fiksni, .. slobodni], ostalo);
        }

        // Prelazak preko limova (prioritet = ušteda materijala): komadi s KASNIJIH limova sele se u rupe i praznine RANIJIH
        // (od zadnjeg lima prema prvom); lim koji ostane prazan se briše. Zatim se ZADNJI lim zbija — njegovi komadi se slažu
        // ispočetka i novi raspored se prihvaća samo ako stane sve i zauzima manje (veći uporabivi ostatak).
        var povrsine = new Dictionary<Guid, double>();
        double Povrsina(Guid partId)
        {
            if (!povrsine.TryGetValue(partId, out var a))
            {
                a = plan.Konture.TryGetValue(partId, out var c)
                    ? c.Where(k => k.Kind == ContourKind.Outer).Select(k => Math.Abs(Shoelace(k))).DefaultIfEmpty(0.0).Max()
                      - c.Where(k => k.Kind == ContourKind.Hole).Sum(k => Math.Abs(Shoelace(k)))
                    : 0.0;
                povrsine[partId] = a;
            }

            return a;
        }

        FillOperationResult Konsolidiraj(FillOperationResult r, CancellationToken token)
        {
            var limovi = r.FilledSheets.Concat(r.NewSheets).ToList();
            if (limovi.Count == 0 || plan.Strategija is not INfpSheetFillStrategy)
            {
                return r;
            }

            // Bez „Komad u rupi" rupe se ne koriste (prevelika minimalna rupa), samo praznine između komada.
            var minMm = PartInHoleSettings.IsEnabled(plan.Profil) ? PartInHoleSettings.MinSizeMm(plan.Profil) : 1.0e9;
            var promijenjeni = new HashSet<Guid>();
            var nfp = (INfpSheetFillStrategy)plan.Strategija;

            // Slobodan prostor ranijeg lima: NFP slaže komade kasnijeg lima OKO svih komada ranijeg (fiksni) — pouzdanije od
            // pretrage praznina po rešetki, koja je na punom limu znala stati na granici provjera (nalaz s probe: 3 komada
            // ostala na limu 2 iako je na limu 1 bilo mjesta).
            IReadOnlyList<Placement> NfpOko(NestedSheet lim, IReadOnlyList<RemainingPart> trazeno)
            {
                token.ThrowIfCancellationRequested();
                if (KorisnaPloha(lim, plan.Zaliha) is not { } ploha)
                {
                    return [];
                }

                if (lim.Placements.Any(f => f.Mirror != MirrorMode.None || !gabaritiSvi.ContainsKey((f.PartId, f.RotationDegrees))))
                {
                    return [];
                }

                // I ovdje u PAKETIMA (inače preseljeni trokuti stižu pojedinačno i ne leže hipotenuza uz hipotenuzu).
                var razmak = Math.Max(0.0, lim.PartSpacingMm);
                var sTrazenim = trazeno
                    .Concat(lim.Placements.GroupBy(f => f.PartId).Select(g => new RemainingPart(g.Key, g.Count())))
                    .GroupBy(r => r.PartId)
                    .Select(g => new RemainingPart(g.Key, g.Sum(r => r.Quantity)))
                    .ToList();
                var fiksni = lim.Placements.ToList();
                var oko = NfpSPaketima(lim, ploha, razmak, nfp, Izvor(razmak), PaketiZa(razmak), sTrazenim, fiksni, null, token);
                return [.. oko.Placements.Skip(fiksni.Count)];
            }

            var premjesteno = CrossSheetMove.Run(
                limovi, plan.Konture, CapHoleRotations(plan.Kutovi), minMm, l => KorisnaPloha(l, plan.Zaliha), Povrsina, promijenjeni, token, NfpOko);

            var zadnji = limovi.FindLastIndex(l => l.Placements.Count > 0);
            var zbijeno = false;
            if (zadnji >= 0 && Zbij(limovi[zadnji], token) is { } zbijen)
            {
                limovi[zadnji] = zbijen;
                zbijeno = true;
            }

            var obrisano = limovi.Count(l => l.Placements.Count == 0);
            Interlocked.Add(ref _naRanijiLimPopuna, premjesteno);
            Interlocked.Add(ref _obrisanoLimovaPopuna, obrisano);
            if (zbijeno)
            {
                Interlocked.Exchange(ref _zbijenZadnjiPopuna, 1);
            }

            var poId = limovi.ToDictionary(l => l.Id);
            _ispraznjeniPostojeci = [.. r.FilledSheets.Where(f => poId[f.Id].Placements.Count == 0).Select(f => f.Id)];
            return r with
            {
                FilledSheets = [.. r.FilledSheets.Select(s => poId[s.Id]).Where(s => s.Placements.Count > 0)],
                NewSheets = [.. r.NewSheets.Select(s => poId[s.Id]).Where(s => s.Placements.Count > 0)],
            };
        }

        // Zbijanje zadnjeg lima: isti komadi ispočetka na sve nižoj plohi; null kad nije niže ili nešto ne stane.
        NestedSheet? Zbij(NestedSheet lim, CancellationToken token)
        {
            if (lim.Placements.Any(p => p.LockedByUser || p.Mirror != MirrorMode.None))
            {
                return null;
            }

            if (KorisnaPloha(lim, plan.Zaliha) is not { } ploha || lim.Placements.Count == 0)
            {
                return null;
            }

            // Cilj: što NIŽI zauzeti dio lima = što veći ostatak gore. Bisekcija po gornjoj granici plohe: svaki pokušaj je
            // cijeli Popuni (blokovi, paketi, NFP, rupe) na sniženoj plohi; prihvaća se najniži raspored u kojem stane SVE.
            token.ThrowIfCancellationRequested();
            var trazeno = lim.Placements.GroupBy(p => p.PartId).Select(g => new RemainingPart(g.Key, g.Count())).ToList();
            static double Vrh(IEnumerable<Placement> placements) => placements.Max(p => p.BoundingBox.MaxY);
            var najbolji = lim.Placements;
            var hi = Vrh(najbolji);
            var metal = trazeno.Sum(t => Povrsina(t.PartId) * t.Quantity);
            var lo = Math.Min(hi, ploha.MinY + (metal / Math.Max(1.0, ploha.Width)));
            var donja = lo;
            var bezBlokovaPrije = bezBlokova;

            // Vremenski proračun zbijanja: svaki pokušaj je cijeli Popuni, a na velikim limovima (stotinjak komada) traje
            // desetak sekundi i najčešće ne spusti vrh ni za centimetar. Kad se proračun potroši, ne započinje se novi pokušaj.
            const double ProracunZbijanjaSek = 4.0;
            var satZbijanja = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                foreach (var varijanta in new[] { false, true })
                {
                    bezPaketa = varijanta;

                    // Varijanta bez paketa najprije bez granice (može odmah biti niža), pa bisekcija ispod dosad najboljeg vrha.
                    if (varijanta && satZbijanja.Elapsed.TotalSeconds > ProracunZbijanjaSek)
                    {
                        break;
                    }

                    if (varijanta)
                    {
                        granicaY = null;
                        var slobodno = PopuniJedan(lim with { Placements = [] }, trazeno, token);
                        if (slobodno.Remaining.All(r => r.Quantity <= 0) && slobodno.Placements.Count > 0 && Vrh(slobodno.Placements) < hi)
                        {
                            najbolji = slobodno.Placements;
                            hi = Vrh(najbolji);
                        }
                    }

                    lo = donja;
                    for (var korak = 0; korak < 6 && hi - lo > 10.0 && satZbijanja.Elapsed.TotalSeconds <= ProracunZbijanjaSek; korak++)
                    {
                        token.ThrowIfCancellationRequested();
                        var sredina = (lo + hi) / 2.0;
                        granicaY = sredina;
                        var pokusaj = PopuniJedan(lim with { Placements = [] }, trazeno, token);
                        if (pokusaj.Remaining.All(r => r.Quantity <= 0) && pokusaj.Placements.Count > 0)
                        {
                            najbolji = pokusaj.Placements;
                            hi = Math.Min(sredina, Vrh(najbolji));
                        }
                        else
                        {
                            lo = sredina;
                        }
                    }
                }

                // Mješoviti raspored: lim se okomito dijeli u dva dijela; lijevi se puni samo kutom A, desni ostatkom samo kutom B
                // (A i B su međusobno za 90°). Pohlepni raspoređivač sam ne miješa orijentacije, a tako se često dobije niži vrh.
                // Samo za manje zadnje limove (≤ 24 komada) i uz vremenski proračun, da veliki poslovi ne bi sporili.
                var razmakZ = Math.Max(0.0, lim.PartSpacingMm);
                static double N360(double k) => (((k % 360.0) + 360.0) % 360.0);
                var parovi = lim.Placements.Count > 24
                    ? new List<(double A, double B)>()
                    : plan.Kutovi
                        .Where(a => N360(a) < 180.0)
                        .Select(a => (A: a, B: plan.Kutovi.Cast<double?>().FirstOrDefault(b => Math.Abs(N360(b!.Value) - N360(a + 90.0)) < 1e-6)))
                        .Where(p => p.B is not null)
                        .Select(p => (p.A, B: p.B!.Value))
                        .ToList();

                List<Placement>? Mjesovito(double strop, double podjela, double kutA, double kutB)
                {
                    token.ThrowIfCancellationRequested();
                    granicaY = strop;
                    bezPaketa = true;
                    bezBlokova = true;
                    try
                    {
                        kutoviZbij = [kutA];
                        obrezZbij = new Aabb(ploha.MinX, ploha.MinY, podjela, ploha.MaxY);
                        var lijevo = PopuniJedan(lim with { Placements = [] }, trazeno, token);
                        var zaDesno = lijevo.Remaining.Where(r => r.Quantity > 0).ToList();
                        if (lijevo.Placements.Count == 0 || zaDesno.Count == 0)
                        {
                            return null;   // jednorodni rasporedi su već pokriveni običnom bisekcijom
                        }

                        kutoviZbij = [kutB];
                        obrezZbij = new Aabb(podjela + razmakZ, ploha.MinY, ploha.MaxX, ploha.MaxY);
                        var desno = PopuniJedan(lim with { Placements = [] }, zaDesno, token);
                        if (desno.Remaining.Any(r => r.Quantity > 0))
                        {
                            return null;
                        }

                        var sve = new List<Placement>(lijevo.Placements);
                        sve.AddRange(desno.Placements);
                        return sve;
                    }
                    finally
                    {
                        kutoviZbij = null;
                        obrezZbij = null;
                    }
                }

                var sat = System.Diagnostics.Stopwatch.StartNew();
                foreach (var (kutA, kutB) in parovi)
                {
                    var sirine = trazeno
                        .Where(t => plan.Gabariti.ContainsKey((t.PartId, kutA)))
                        .Select(t => Math.Round(plan.Gabariti[(t.PartId, kutA)].Width, 1))
                        .Distinct()
                        .Take(3)
                        .ToList();
                    foreach (var sirina in sirine)
                    {
                        for (var j = 1; j <= 6; j++)
                        {
                            var podjela = ploha.MinX + (j * sirina) + ((j - 1) * razmakZ);
                            if (podjela + razmakZ + 1.0 >= ploha.MaxX || sat.Elapsed.TotalSeconds > 2.0 || satZbijanja.Elapsed.TotalSeconds > ProracunZbijanjaSek)
                            {
                                break;
                            }

                            var strop = hi - 1.0;
                            if (strop <= donja || Mjesovito(strop, podjela, kutA, kutB) is not { } prviMjesoviti)
                            {
                                continue;
                            }

                            najbolji = prviMjesoviti;
                            hi = Math.Min(strop, Vrh(najbolji));
                            var niski = donja;
                            for (var korak = 0; korak < 5 && hi - niski > 10.0; korak++)
                            {
                                var sredina = (niski + hi) / 2.0;
                                if (Mjesovito(sredina, podjela, kutA, kutB) is { } bolji)
                                {
                                    najbolji = bolji;
                                    hi = Math.Min(sredina, Vrh(najbolji));
                                }
                                else
                                {
                                    niski = sredina;
                                }
                            }
                        }
                    }
                }
            }
            finally
            {
                granicaY = null;
                bezPaketa = false;
                kutoviZbij = null;
                obrezZbij = null;
                bezBlokova = bezBlokovaPrije;
            }

            return Vrh(najbolji) < Vrh(lim.Placements) - 1.0 ? lim with { Placements = najbolji } : null;
        }

        bool StaneSam(NestedSheet lim, Guid partId)
            => KorisnaPloha(lim, plan.Zaliha) is { } ploha
            && SheetFit.FitsAlone(ploha, plan.Kutovi.Select(kut => plan.Gabariti[(partId, kut)]));

        NestedSheet Predlozak(SheetStock zaliha)
        {
            var osnova = SheetNestingDefaults.Apply(
                new NestedSheet { SheetStockId = zaliha.Id, MachineId = plan.Grupa.MachineId },
                plan.Tehnologije,
                plan.Grupa.Material,
                plan.Grupa.ThicknessMm,
                plan.Profil);
            return plan.Nasljedi is { } n
                ? osnova with
                {
                    EdgeMarginMm = n.EdgeMarginMm,
                    EdgeMarginSource = n.EdgeMarginSource,
                    PartSpacingMm = n.PartSpacingMm,
                    PartSpacingSource = n.PartSpacingSource,
                    HoleSpacingPercent = n.HoleSpacingPercent,
                }
                : osnova;
        }

        try
        {
            var limNapredak = _dispatcher is null ? null : new NapredakLima(this, generacija);

            FillOperationResult Pokreni(bool sBlokovima)
            {
                bezBlokova = !sBlokovima || !blokoviUkljuceni;
                Volatile.Write(ref _uRupamaPopuna, 0);
                Volatile.Write(ref _relocateTicksPopuna, 0);
                Volatile.Write(ref _naRanijiLimPopuna, 0);
                Volatile.Write(ref _obrisanoLimovaPopuna, 0);
                Volatile.Write(ref _zbijenZadnjiPopuna, 0);
                _ispraznjeniPostojeci = [];
                try
                {
                    var r = SheetFillPlanner.Plan(
                        plan.Grupa, plan.Raspored, plan.Zaliha, plan.Preostalo, Predlozak, Popuni, StaneSam,
                        progress: limNapredak, cancellationToken: cancellationToken);
                    return Konsolidiraj(r, cancellationToken);
                }
                finally
                {
                    bezBlokova = !blokoviUkljuceni;
                }
            }

            // DIJAGNOSTIKA (samo uz INOSTVOR_POCKET_REPORT=1, ne mijenja raspored): koliko bi komada s RANIJIH limova još stalo u
            // rupe i udubine (prstenovi, okviri) svakog kasnijeg lima. Prijenos ide samo kasniji→raniji, pa ove rupe ostaju prazne.
            void DijagnostikaRupa(FillOperationResult r)
            {
                if (!string.Equals(Environment.GetEnvironmentVariable("INOSTVOR_POCKET_REPORT"), "1", StringComparison.Ordinal))
                {
                    return;
                }

                var limovi = r.FilledSheets.Concat(r.NewSheets).Where(s => s.Placements.Count > 0).ToList();
                var minMm = PartInHoleSettings.MinSizeMm(plan.Profil);
                for (var k = 1; k < limovi.Count; k++)
                {
                    if (KorisnaPloha(limovi[k], plan.Zaliha) is not { } ploha)
                    {
                        continue;
                    }

                    var ranije = limovi.Take(k)
                        .SelectMany(s => s.Placements)
                        .Where(p => !p.LockedByUser && p.Mirror == MirrorMode.None && plan.Konture.ContainsKey(p.PartId))
                        .GroupBy(p => p.PartId)
                        .Select(g => new PartInHoleCandidate(g.Key, plan.Konture[g.Key], g.Count()))
                        .ToList();
                    var sonda = PartInHoleFiller.Fill(limovi[k], plan.Konture, ranije, CapHoleRotations(plan.Kutovi), minMm, ploha);
                    var popis = string.Join(", ", sonda.PlacedByPart.Where(e => e.Value > 0).Select(e => $"{Oznaka(e.Key)}×{e.Value}"));
                    Dnevnik($"rupe lim {k + 1}: iz ranijih limova bi stalo {sonda.PlacedTotal} kom"
                        + (sonda.BudgetExhausted ? " (proračun iscrpljen)" : string.Empty)
                        + (popis.Length > 0 ? $" — {popis}" : string.Empty));
                }
            }

            // DIJAGNOSTIKA 2 (isti uvjet): svaki domaćin ZASEBNO, prazne rupe/udubine; koliko komada stane (a) svih gostiju, najveći
            // prvi, (b) samo malih (površina ≤ 10 % okvira domaćina). Pokazuje što bi bilo kad bi male komade dobio prsten, a ne prirubnica.
            void DijagnostikaDomacina(FillOperationResult r)
            {
                if (!string.Equals(Environment.GetEnvironmentVariable("INOSTVOR_POCKET_REPORT"), "1", StringComparison.Ordinal))
                {
                    return;
                }

                var limovi = r.FilledSheets.Concat(r.NewSheets).Where(s => s.Placements.Count > 0).ToList();
                if (limovi.Count == 0)
                {
                    return;
                }

                var dostupno = limovi.SelectMany(s => s.Placements).GroupBy(p => p.PartId).ToDictionary(g => g.Key, g => g.Count());
                var minMm = PartInHoleSettings.MinSizeMm(plan.Profil);
                var rotacije = CapHoleRotations(plan.Kutovi);
                foreach (var domacinId in dostupno.Keys)
                {
                    if (!plan.Konture.TryGetValue(domacinId, out var domacinKonture))
                    {
                        continue;
                    }

                    var okvir = OkvirPovrsina(domacinId);
                    foreach (var samoMali in new[] { false, true })
                    {
                        var kandidati = dostupno
                            .Where(a => a.Key != domacinId && plan.Konture.ContainsKey(a.Key) && (!samoMali || Povrsina(a.Key) <= 0.10 * okvir))
                            .Select(a => new PartInHoleCandidate(a.Key, plan.Konture[a.Key], a.Value))
                            .ToList();
                        if (kandidati.Count == 0)
                        {
                            continue;
                        }

                        var domacin = new Placement { PartId = domacinId, SheetId = Guid.Empty, Position = default };
                        var lim = limovi[0] with { Placements = [domacin] };
                        var sonda = PartInHoleFiller.Fill(
                            lim,
                            new Dictionary<Guid, IReadOnlyList<Contour>> { [domacinId] = domacinKonture },
                            kandidati,
                            rotacije,
                            minMm,
                            null);
                        if (sonda.PlacedTotal == 0)
                        {
                            continue;
                        }

                        var popis = string.Join(", ", sonda.PlacedByPart.Where(e => e.Value > 0).Select(e => $"{Oznaka(e.Key)}×{e.Value}"));
                        Dnevnik($"domaćin {Oznaka(domacinId)} ({(samoMali ? "samo mali" : "svi gosti")}): {sonda.PlacedTotal} kom — {popis}");
                    }
                }
            }

            // POKUS REDOSLIJEDA (samo uz INOSTVOR_ORDER_TRIES=1): ako je limova više nego što daje donja granica po površini, isprobava
            // se nekoliko drukčijih redoslijeda obrade (koji komadi dijele lim) i zadržava najbolji (manje neslaganih, manje limova,
            // niži zadnji lim). Strože od običnog FFD-a samo ako je STROGO bolji, pa nema pogoršanja; trošak je jedan Popuni po varijanti.
            FillOperationResult ProbajRedoslijede(FillOperationResult osnovniPk)
            {
                // Trajanje optimizacije (Slaganje → Optimizacija; 0 = isključena). Okolišna varijabla se ne koristi.
                var optimizacijaMs = plan.OptimizacijaMs;
                if (optimizacijaMs <= 0
                    && !string.Equals(Environment.GetEnvironmentVariable("INOSTVOR_ORDER_TRIES"), "1", StringComparison.Ordinal))
                {
                    return osnovniPk;
                }

                var limoviPk = osnovniPk.FilledSheets.Concat(osnovniPk.NewSheets).Where(s => s.Placements.Count > 0).ToList();
                if (limoviPk.Count < 2 || KorisnaPloha(limoviPk[0], plan.Zaliha) is not { } plohaPk)
                {
                    return osnovniPk;
                }

                var povrsinaPk = limoviPk.SelectMany(s => s.Placements).Sum(pl => Povrsina(pl.PartId));
                var donjaGranica = (int)Math.Ceiling(povrsinaPk / (plohaPk.Width * plohaPk.Height));
                if (limoviPk.Count <= donjaGranica)
                {
                    if (optimizacijaMs > 0)
                    {
                        _optimizacijaSazetak = " Optimizacija nije potrebna: broj limova je na donjoj granici po površini.";
                    }

                    Dnevnik($"redoslijed: {limoviPk.Count} limova, donja granica po površini {donjaGranica} — bez pokusa");
                    return osnovniPk;
                }

                var izbSazetak = string.Empty;
                if (optimizacijaMs > 0)
                {
                    // Dok traje optimizacija prekid zadržava ono što je do tada nađeno (na početku: osnovni raspored).
                    najboljiDosad = osnovniPk;
                    vratiNajbolji = static () => { };
                    NaUiDretvi(() =>
                    {
                        if (generacija == _generacija && _faza == FazaRasporeda.Trazenje && !_prekidZatrazen)
                        {
                            ArrangeStatus = "Optimizacija: komadi zadnjeg lima u rupe ranijih limova…";
                        }
                    });
                    var izb = IzbaciUmetni(osnovniPk, limoviPk);
                    var polazni = osnovniPk;
                    if (izb is { } uspjeh)
                    {
                        polazni = uspjeh.R;
                        _ispraznjeniPostojeci = uspjeh.Ispraznjeni;
                        najboljiDosad = polazni;
                        var ispr = uspjeh.Ispraznjeni;
                        vratiNajbolji = () => _ispraznjeniPostojeci = ispr;
                    }

                    if (string.IsNullOrEmpty(izbSazetak))
                    {
                        izbSazetak = " Optimizacija: nije bilo primjene (premalo limova ili nesloženi komadi).";
                    }

                    _optimizacijaSazetak = izbSazetak;
                    return polazni;
                }

                // IZBACI PA UMETNI (optimizacija): komad zadnjeg lima ide u rupu komada na BILO KOJEM ranijem limu; sitni gosti koji tu rupu
                // zauzimaju privremeno se izvade i ponovno slože u praznine istog lima (rupe + praznine, PartInHoleFiller). Valjanost svakog
                // smještaja odlučuje PartInHoleFiller (pravi oblik + razmak prema svim komadima). SVE-ILI-NIŠTA: prihvaća se samo ako se
                // zadnji lim potpuno isprazni (manje limova); inače se ništa ne mijenja. Mijenja ranije limove (izričito odobreno).
                IReadOnlyList<Placement> NfpOkoIu(NestedSheet lim, IReadOnlyList<RemainingPart> trazeno)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (plan.Strategija is not INfpSheetFillStrategy nfpIu || KorisnaPloha(lim, plan.Zaliha) is not { } plohaN)
                    {
                        return [];
                    }

                    if (lim.Placements.Any(f => f.Mirror != MirrorMode.None || !gabaritiSvi.ContainsKey((f.PartId, f.RotationDegrees))))
                    {
                        return [];
                    }

                    var razmak = Math.Max(0.0, lim.PartSpacingMm);
                    var sTrazenim = trazeno
                        .Concat(lim.Placements.GroupBy(f => f.PartId).Select(g => new RemainingPart(g.Key, g.Count())))
                        .GroupBy(r => r.PartId)
                        .Select(g => new RemainingPart(g.Key, g.Sum(r => r.Quantity)))
                        .ToList();
                    var fiksni = lim.Placements.ToList();
                    var oko = NfpSPaketima(lim, plohaN, razmak, nfpIu, Izvor(razmak), PaketiZa(razmak), sTrazenim, fiksni, null, cancellationToken);
                    return [.. oko.Placements.Skip(fiksni.Count)];
                }

                (FillOperationResult R, List<Guid> Ispraznjeni)? IzbaciUmetni(FillOperationResult osnovni, List<NestedSheet> limovi)
                {
                    var satIu = System.Diagnostics.Stopwatch.StartNew();
                    var brojLimova = limovi.Count;
                    if (brojLimova < 2 || osnovni.Remaining.Any(r => r.Reason != FillRemainderReason.DoesNotFitAnyFormat))
                    {
                        return null;
                    }

                    var zadnjiLim = limovi[^1];
                    if (zadnjiLim.Placements.Any(x => x.LockedByUser || x.Mirror != MirrorMode.None))
                    {
                        return null;
                    }

                    var rotacijeIu = CapHoleRotations(plan.Kutovi);
                    var minMmIu = PartInHoleSettings.MinSizeMm(plan.Profil);
                    var rad = new List<NestedSheet>(limovi);
                    var pokusajaIu = 0;
                    var neuspjehUmetni = 0;
                    var neuspjehGosti = 0;
                    var premjesteno = 0;
                    var granicaMs = optimizacijaMs;   // ukupna gornja granica optimizacije (30 s); korak obično traje sekundu-dvije

                    static bool Unutar(Aabb a, Aabb b)
                        => a.MinX >= b.MinX && a.MinY >= b.MinY && a.MaxX <= b.MaxX && a.MaxY <= b.MaxY;

                    var prije = limovi.SelectMany(l => l.Placements).GroupBy(x => x.PartId).ToDictionary(g => g.Key, g => g.Count());
                    var uspjelo = true;

                    // FAZA A (obrnuti smjer): sitni pomični komadi s RANIJIH limova sele se u rupe i džepove velikih komada KASNIJIH
                    // limova (npr. prirubnice u prazne prstenove) — time se oslobađa prostor na ranijim limovima.
                    var premjestenoUnatrag = 0;
                    for (var j = brojLimova - 2; j >= 1 && satIu.ElapsedMilliseconds < granicaMs; j--)
                    {
                        if (KorisnaPloha(rad[j], plan.Zaliha) is not { } plohaJ)
                        {
                            continue;
                        }

                        var najveciOkvir = rad[j].Placements.Select(x => OkvirPovrsina(x.PartId)).DefaultIfEmpty(0.0).Max();
                        for (var i = 0; i < j; i++)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            var sitni = rad[i].Placements
                                .Where(x => !x.LockedByUser && x.Mirror == MirrorMode.None && plan.Konture.ContainsKey(x.PartId)
                                    && Povrsina(x.PartId) <= 0.10 * najveciOkvir)
                                .GroupBy(x => x.PartId)
                                .Select(g => new PartInHoleCandidate(g.Key, plan.Konture[g.Key], g.Count()))
                                .ToList();
                            if (sitni.Count == 0)
                            {
                                continue;
                            }

                            var unatrag = PartInHoleFiller.Fill(rad[j], plan.Konture, sitni, rotacijeIu, minMmIu, plohaJ);
                            if (unatrag.PlacedTotal == 0)
                            {
                                continue;
                            }

                            rad[j] = rad[j] with { Placements = unatrag.Placements };
                            var ukloni = new Dictionary<Guid, int>(unatrag.PlacedByPart);
                            var zadrzi = new List<Placement>(rad[i].Placements.Count);
                            for (var k = rad[i].Placements.Count - 1; k >= 0; k--)
                            {
                                var kom = rad[i].Placements[k];
                                if (!kom.LockedByUser && kom.Mirror == MirrorMode.None && ukloni.TryGetValue(kom.PartId, out var preostaloZaUkloniti)
                                    && preostaloZaUkloniti > 0)
                                {
                                    ukloni[kom.PartId] = preostaloZaUkloniti - 1;
                                    continue;
                                }

                                zadrzi.Add(kom);
                            }

                            zadrzi.Reverse();
                            rad[i] = rad[i] with { Placements = zadrzi };
                            premjestenoUnatrag += unatrag.PlacedTotal;
                        }
                    }

                    // FAZA B: postojeći prelazak preko limova (komadi kasnijih limova u rupe/praznine/NFP-prostor ranijih) nad oslobođenim prostorom.
                    Func<NestedSheet, IReadOnlyList<RemainingPart>, IReadOnlyList<Placement>>? placeAroundIu = null;
                    if (plan.Strategija is INfpSheetFillStrategy)
                    {
                        placeAroundIu = NfpOkoIu;
                    }

                    var premjestenoNaprijed = CrossSheetMove.Run(
                        rad,
                        plan.Konture,
                        rotacijeIu,
                        minMmIu,
                        l => KorisnaPloha(l, plan.Zaliha),
                        Povrsina,
                        new HashSet<Guid>(),
                        cancellationToken,
                        placeAroundIu);

                    // FAZA C: što je ostalo na zadnjem limu — komad u rupu domaćina uz izvlačenje gostiju.
                    foreach (var pl in rad[^1].Placements.OrderByDescending(x => Povrsina(x.PartId)).ToList())
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (!plan.Konture.TryGetValue(pl.PartId, out var kontP) || satIu.ElapsedMilliseconds >= granicaMs)
                        {
                            uspjelo = false;
                            break;
                        }

                        var smjesten = false;
                        for (var i = 0; i < brojLimova - 1 && !smjesten; i++)
                        {
                            if (KorisnaPloha(rad[i], plan.Zaliha) is not { } ploha)
                            {
                                continue;
                            }

                            foreach (var host in rad[i].Placements.OrderByDescending(x => OkvirPovrsina(x.PartId)).ToList())
                            {
                                cancellationToken.ThrowIfCancellationRequested();
                                if (satIu.ElapsedMilliseconds >= granicaMs)
                                {
                                    break;
                                }

                                if (OkvirPovrsina(host.PartId) <= Povrsina(pl.PartId))
                                {
                                    continue;   // domaćin je premalen da bi imao rupu za ovaj komad
                                }

                                var gosti = rad[i].Placements
                                    .Where(x => x.Id != host.Id && !x.LockedByUser && x.Mirror == MirrorMode.None
                                        && plan.Konture.ContainsKey(x.PartId) && Unutar(x.BoundingBox, host.BoundingBox))
                                    .ToList();
                                if (gosti.Count == 0)
                                {
                                    continue;
                                }

                                pokusajaIu++;
                                var idGostiju = gosti.Select(x => x.Id).ToHashSet();
                                var bezGostiju = rad[i] with { Placements = [.. rad[i].Placements.Where(x => !idGostiju.Contains(x.Id))] };
                                var umetnut = PartInHoleFiller.Fill(
                                    bezGostiju, plan.Konture, [new PartInHoleCandidate(pl.PartId, kontP, 1)], rotacijeIu, minMmIu, ploha);
                                if (umetnut.PlacedTotal != 1)
                                {
                                    neuspjehUmetni++;
                                    continue;
                                }

                                var s2 = bezGostiju with { Placements = umetnut.Placements };
                                var kandidatiGostiju = gosti
                                    .GroupBy(x => x.PartId)
                                    .Select(g => new PartInHoleCandidate(g.Key, plan.Konture[g.Key], g.Count()))
                                    .ToList();
                                var vraceni = PartInHoleFiller.Fill(s2, plan.Konture, kandidatiGostiju, rotacijeIu, minMmIu, ploha, includeGaps: true);
                                // Gosti koji ne stanu natrag na isti lim pokušavaju se smjestiti na ostale ranije limove (rupe + praznine).
                                var preostaliGosti = kandidatiGostiju
                                    .Select(c => new PartInHoleCandidate(c.PartId, c.Contours, c.Remaining - vraceni.PlacedByPart.GetValueOrDefault(c.PartId)))
                                    .Where(c => c.Remaining > 0)
                                    .ToList();
                                var privremeno = new Dictionary<int, NestedSheet>();
                                for (var jj = 0; jj < brojLimova - 1 && preostaliGosti.Count > 0; jj++)
                                {
                                    if (jj == i || KorisnaPloha(rad[jj], plan.Zaliha) is not { } plohaJj)
                                    {
                                        continue;
                                    }

                                    var rj = PartInHoleFiller.Fill(rad[jj], plan.Konture, preostaliGosti, rotacijeIu, minMmIu, plohaJj, includeGaps: true);
                                    if (rj.PlacedTotal == 0)
                                    {
                                        continue;
                                    }

                                    privremeno[jj] = rad[jj] with { Placements = rj.Placements };
                                    preostaliGosti = preostaliGosti
                                        .Select(c => new PartInHoleCandidate(c.PartId, c.Contours, c.Remaining - rj.PlacedByPart.GetValueOrDefault(c.PartId)))
                                        .Where(c => c.Remaining > 0)
                                        .ToList();
                                }

                                if (preostaliGosti.Count > 0)
                                {
                                    neuspjehGosti++;   // gosti nigdje ne stanu → ovaj domaćin ne dolazi u obzir
                                    continue;
                                }

                                foreach (var (idxJ, limJ) in privremeno)
                                {
                                    rad[idxJ] = limJ;
                                }

                                rad[i] = s2 with { Placements = vraceni.Placements };
                                rad[^1] = rad[^1] with { Placements = [.. rad[^1].Placements.Where(x => x.Id != pl.Id)] };
                                premjesteno++;
                                smjesten = true;
                                break;
                            }
                        }

                        if (!smjesten)
                        {
                            uspjelo = false;
                            break;
                        }
                    }

                    if (!uspjelo || rad[^1].Placements.Count != 0)
                    {
                        izbSazetak = FormattableString.Invariant(
                            $" Optimizacija (izbaci-umetni): bez smanjenja limova ({pokusajaIu} pokušaja, {satIu.Elapsed.TotalSeconds:0.0} s; komad ne stane u rupu: {neuspjehUmetni}, gosti nigdje ne stanu: {neuspjehGosti}, smješteno komada zadnjeg lima: {premjesteno} od {rad[^1].Placements.Count + premjesteno}; sitnih u prstenove kasnijih limova: {premjestenoUnatrag}; prelazak preko limova: {premjestenoNaprijed}).");
                        return null;
                    }

                    // Jamstva: isti višeskup komada, ispravan SheetId, komadi unutar korisne plohe svakog lima.
                    var poslije = rad.SelectMany(l => l.Placements).GroupBy(x => x.PartId).ToDictionary(g => g.Key, g => g.Count());
                    var valjano = poslije.Count == prije.Count && prije.All(e => poslije.GetValueOrDefault(e.Key) == e.Value);
                    for (var i = 0; valjano && i < rad.Count; i++)
                    {
                        const double Tol = 0.1;
                        valjano = rad[i].Placements.All(x => x.SheetId == rad[i].Id)
                            && (rad[i].Placements.Count == 0
                                || (KorisnaPloha(rad[i], plan.Zaliha) is { } pp
                                    && rad[i].Placements.All(x => x.BoundingBox.MinX >= pp.MinX - Tol && x.BoundingBox.MinY >= pp.MinY - Tol
                                        && x.BoundingBox.MaxX <= pp.MaxX + Tol && x.BoundingBox.MaxY <= pp.MaxY + Tol)));
                    }

                    if (!valjano)
                    {
                        izbSazetak = " Optimizacija (izbaci-umetni): rezultat nije prošao provjeru valjanosti i odbačen je.";
                        return null;
                    }

                    var postojeciIu = osnovni.FilledSheets.Select(s => s.Id).ToHashSet();
                    var ispraznjeniIu = new List<Guid>(_ispraznjeniPostojeci);
                    var prazniIds = rad.Where(l => l.Placements.Count == 0).Select(l => l.Id).ToHashSet();
                    ispraznjeniIu.AddRange(prazniIds.Where(postojeciIu.Contains));

                    var zamjene = rad.Where(l => l.Placements.Count > 0).ToDictionary(s => s.Id);
                    List<NestedSheet> Prepravi(IEnumerable<NestedSheet> src) => [.. src
                        .Where(s => !prazniIds.Contains(s.Id))
                        .Select(s => zamjene.TryGetValue(s.Id, out var z) ? z : s)];
                    var konacnoLimova = zamjene.Count;

                    izbSazetak = FormattableString.Invariant(
                        $" Optimizacija: izbaci-umetni — sitnih komada u prstenove kasnijih limova: {premjestenoUnatrag}; prelazak preko limova: {premjestenoNaprijed}; komada zadnjeg lima u rupe ranijih: {premjesteno} ({pokusajaIu} pokušaja, {satIu.Elapsed.TotalSeconds:0.0} s); limova {brojLimova} → {konacnoLimova}. Ranije limove ovaj korak mijenja.");
                    return (osnovni with { FilledSheets = Prepravi(osnovni.FilledSheets), NewSheets = Prepravi(osnovni.NewSheets) }, ispraznjeniIu);
                }

                Action Snimka()
                {
                    var rupe = Volatile.Read(ref _uRupamaPopuna);
                    var ticks = Volatile.Read(ref _relocateTicksPopuna);
                    var naRanije = Volatile.Read(ref _naRanijiLimPopuna);
                    var obrisano = Volatile.Read(ref _obrisanoLimovaPopuna);
                    var zbijen = Volatile.Read(ref _zbijenZadnjiPopuna);
                    var ispraznjeni = _ispraznjeniPostojeci;
                    return () =>
                    {
                        Volatile.Write(ref _uRupamaPopuna, rupe);
                        Volatile.Write(ref _relocateTicksPopuna, ticks);
                        Volatile.Write(ref _naRanijiLimPopuna, naRanije);
                        Volatile.Write(ref _obrisanoLimovaPopuna, obrisano);
                        Volatile.Write(ref _zbijenZadnjiPopuna, zbijen);
                        _ispraznjeniPostojeci = ispraznjeni;
                    };
                }

                double Nezgrapnost(Guid id) => Povrsina(id) > 1.0 ? OkvirPovrsina(id) / Povrsina(id) : 1.0;

                var dijelovi = limoviPk.SelectMany(s => s.Placements).Select(pl => pl.PartId).Distinct().ToList();
                var varijante = new (string Naziv, List<Guid> Redoslijed)[]
                {
                    ("okvir↓", dijelovi.OrderByDescending(OkvirPovrsina).ThenBy(id => id).ToList()),
                    ("neto↓", dijelovi.OrderByDescending(Povrsina).ThenBy(id => id).ToList()),
                    ("nezgrapni↓", dijelovi.OrderByDescending(Nezgrapnost).ThenByDescending(OkvirPovrsina).ThenBy(id => id).ToList()),
                    ("pravilni↓", dijelovi.OrderBy(Nezgrapnost).ThenByDescending(OkvirPovrsina).ThenBy(id => id).ToList()),
                };

                var najbolji = osnovniPk;
                var najboljaMjera = Mjera(osnovniPk);
                var vrati = Snimka();
                var najboljiNaziv = "FFD";
                Dnevnik($"redoslijed: FFD {najboljaMjera}, donja granica {donjaGranica}");
                foreach (var (naziv, redoslijed) in varijante)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var rang = new Dictionary<Guid, int>();
                    foreach (var id in redoslijed)
                    {
                        rang[id] = rang.Count;
                    }

                    foreach (var paketi in paketiPoRazmaku.Values)
                    {
                        foreach (var par in paketi)
                        {
                            if (rang.TryGetValue(par.Key, out var vrijednost))
                            {
                                rang[par.Value.PackageId] = vrijednost;
                            }
                        }
                    }

                    FillOperationResult rezPk;
                    prioritet = rang;
                    try
                    {
                        rezPk = Pokreni(false);
                    }
                    finally
                    {
                        prioritet = null;
                    }

                    var mjera = Mjera(rezPk);
                    Dnevnik($"redoslijed {naziv}: {mjera}");
                    var bolje = mjera.Neslozeno != najboljaMjera.Neslozeno
                        ? mjera.Neslozeno < najboljaMjera.Neslozeno
                        : mjera.Limova != najboljaMjera.Limova
                            ? mjera.Limova < najboljaMjera.Limova
                            : mjera.Vrh < najboljaMjera.Vrh - 1.0;
                    if (bolje)
                    {
                        najbolji = rezPk;
                        najboljaMjera = mjera;
                        najboljiNaziv = naziv;
                        vrati = Snimka();
                    }
                }

                vrati();
                Dnevnik($"redoslijed: odabran {najboljiNaziv} {najboljaMjera}");
                return najbolji;
            }

            // Blokovi „domaćin + gosti" i obični raspored: zadržava se bolji (manje neslaganih, manje limova, niži zadnji lim).
            var rezBlokovi = Pokreni(true);
            if (Volatile.Read(ref blokovaUpotrijebljeno) == 0)
            {
                DijagnostikaRupa(rezBlokovi);
                DijagnostikaDomacina(rezBlokovi);
                Dnevnik("nijedan blok nije bio kandidat — običan raspored");
                FillOperationResult optimiziran;
                try
                {
                    optimiziran = ProbajRedoslijede(rezBlokovi);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested && nevaljan is null && najboljiDosad is not null)
                {
                    // Operater je prekinuo optimizaciju: osnovni raspored i sve nađeno do sada su potpuni i valjani — primijeni najbolji.
                    vratiNajbolji?.Invoke();
                    optimiziran = najboljiDosad!;
                    optimizacijaPrekinuta = true;
                }

                return new RadPopune(optimiziran, null, optimizacijaPrekinuta);
            }

            var snimka = (
                Rupe: Volatile.Read(ref _uRupamaPopuna),
                Ticks: Volatile.Read(ref _relocateTicksPopuna),
                NaRanije: Volatile.Read(ref _naRanijiLimPopuna),
                Obrisano: Volatile.Read(ref _obrisanoLimovaPopuna),
                Zbijen: Volatile.Read(ref _zbijenZadnjiPopuna),
                Ispraznjeni: _ispraznjeniPostojeci);
            cancellationToken.ThrowIfCancellationRequested();
            var rezObicni = Pokreni(false);

            static (int Neslozeno, int Limova, double Vrh) Mjera(FillOperationResult rez)
            {
                var popunjeni = rez.FilledSheets.Concat(rez.NewSheets).Where(s => s.Placements.Count > 0).ToList();
                var vrh = popunjeni.Count == 0 ? 0.0 : popunjeni[^1].Placements.Max(p => p.BoundingBox.MaxY);
                return (rez.Remaining.Count, popunjeni.Count, vrh);
            }

            var mb = Mjera(rezBlokovi);
            var mo = Mjera(rezObicni);
            Dnevnik($"usporedba: blokovi {mb}, obično {mo}, kandidata bloka {Volatile.Read(ref blokovaUpotrijebljeno)}");
            var blokoviBolji = mb.Neslozeno != mo.Neslozeno
                ? mb.Neslozeno < mo.Neslozeno
                : mb.Limova != mo.Limova
                    ? mb.Limova < mo.Limova
                    : mb.Vrh <= mo.Vrh + 1.0;
            if (blokoviBolji)
            {
                Volatile.Write(ref _uRupamaPopuna, snimka.Rupe);
                Volatile.Write(ref _relocateTicksPopuna, snimka.Ticks);
                Volatile.Write(ref _naRanijiLimPopuna, snimka.NaRanije);
                Volatile.Write(ref _obrisanoLimovaPopuna, snimka.Obrisano);
                Volatile.Write(ref _zbijenZadnjiPopuna, snimka.Zbijen);
                _ispraznjeniPostojeci = snimka.Ispraznjeni;
                return new RadPopune(rezBlokovi, null);
            }

            return new RadPopune(rezObicni, null);
        }
        catch (OperationCanceledException) when (nevaljan is not null && !operaterToken.IsCancellationRequested)
        {
            return new RadPopune(null, nevaljan);
        }
    }

    /// <summary>Korisna ploha lima: lim iz zalihe umanjen za marginu LIMA (N6.0). <c>null</c> kad nije pozitivna.</summary>
    private static Aabb? KorisnaPloha(NestedSheet lim, IReadOnlyList<SheetStock> zaliha)
    {
        if (NestedSheetSize.Resolve(lim, zaliha) is not { } velicina)
        {
            return null;
        }

        var m = Math.Max(0.0, lim.EdgeMarginMm);
        var ploha = new Aabb(m, m, velicina.Width - m, velicina.Height - m);
        return ploha.Width > 0.0 && ploha.Height > 0.0 ? ploha : null;
    }

    // ---- Napredak (UI dretva kroz dispatcher) -------------------------------------------------------------

    private sealed class NapredakLima(NestingViewModel vm, int generacija) : IProgress<FillSheetProgress>
    {
        public void Report(FillSheetProgress value)
            => vm._dispatcher!.Enqueue(() => vm.PrikaziLimPopune(generacija, value));
    }

    private sealed class NapredakPopune(NestingViewModel vm, int generacija) : IProgress<SheetArrangeProgress>
    {
        public void Report(SheetArrangeProgress value)
            => vm._dispatcher!.Enqueue(() => vm.PrikaziKomadPopune(generacija, value));
    }

    private bool NapredakVrijedi(int generacija)
        => generacija == _generacija && _faza == FazaRasporeda.Trazenje && !_prekidZatrazen;

    private void PrikaziLimPopune(int generacija, FillSheetProgress napredak)
    {
        if (!NapredakVrijedi(generacija))
        {
            return;
        }

        _popuniLim = napredak.SheetNumber;
        if (!MozeNovaPorukaNapretka())
        {
            return;
        }

        ArrangeStatus = FormattableString.Invariant($"Popunjavanje: lim {napredak.SheetNumber}…");
    }

    // Poruka napretka ostaje vidljiva barem 1 s (brže izmjene se preskaču)
    private long _zadnjaPorukaNapretka;

    private bool MozeNovaPorukaNapretka()
    {
        var sad = Environment.TickCount64;
        if (sad - _zadnjaPorukaNapretka < 1000)
        {
            return false;
        }

        _zadnjaPorukaNapretka = sad;
        return true;
    }

    private void PrikaziKomadPopune(int generacija, SheetArrangeProgress napredak)
    {
        if (!NapredakVrijedi(generacija))
        {
            return;
        }

        if (!MozeNovaPorukaNapretka())
        {
            return;
        }

        ArrangeStatus = FormattableString.Invariant(
            $"Popunjavanje: lim {_popuniLim} - komad {napredak.Done} / {napredak.Total}");
    }

    // ---- Zastarjelost i poruke ----------------------------------------------------------------------------

    private bool JePopunaZastarjela(PlanPopune plan)
    {
        if (!ReferenceEquals(_job.NestingLayout, plan.Raspored) || _job.Sheets.Count != plan.Zaliha.Count)
        {
            return true;
        }

        for (var i = 0; i < plan.Zaliha.Count; i++)
        {
            if (!ReferenceEquals(_job.Sheets[i], plan.Zaliha[i]))
            {
                return true;
            }
        }

        var dijelovi = _job.Parts.ToDictionary(p => p.Part.Id);
        foreach (var (partId, kolicina) in plan.Trazeno)
        {
            if (!dijelovi.TryGetValue(partId, out var item) || item.Part.Quantity != kolicina)
            {
                return true;
            }
        }

        foreach (var (partId, konture) in plan.Konture)
        {
            if (!ReferenceEquals(dijelovi[partId].PreviewScene.Contours, konture))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Poruka prelaska preko limova (prazno kad se ništa nije dogodilo).</summary>
    private string PrelazakSuffix()
    {
        var preseljeno = Volatile.Read(ref _naRanijiLimPopuna);
        var obrisano = Volatile.Read(ref _obrisanoLimovaPopuna);
        var dijelovi = new List<string>(3);
        if (preseljeno > 0)
        {
            dijelovi.Add(string.Create(CultureInfo.InvariantCulture, $"{preseljeno} kom. preseljeno na raniji lim"));
        }

        if (obrisano > 0)
        {
            dijelovi.Add(string.Create(CultureInfo.InvariantCulture, $"{obrisano} {CroatianPlural.Of(obrisano, "lim ušteđen", "lima ušteđena", "limova ušteđeno")}"));
        }

        if (Volatile.Read(ref _zbijenZadnjiPopuna) == 1)
        {
            dijelovi.Add("zadnji lim zbijen");
        }

        return dijelovi.Count == 0 ? "" : " (" + string.Join(", ", dijelovi) + ").";
    }

    /// <summary>
    /// Savjet za kutove: paketi istih nepravokutnih komada (par „na preklop") traže da uz svaki dopušteni kut bude dopušten i
    /// kut + 180°. Kad toga nema, a ima takvih komada, predloži uključivanje kutova (ne uključuje se samo — smjer valjanja).
    /// </summary>
    private static string SavjetKutova(PlanPopune plan)
    {
        if (PairBlocks.ClosedUnderHalfTurn(plan.Kutovi)
            || !plan.Preostalo.Any(r => r.Quantity >= 2 && plan.Konture.TryGetValue(r.PartId, out var c) && !RectangularBlocks.IsRectangular(c)))
        {
            return "";
        }

        // Nedostaje upravo „k + 180°" za svaki uključeni k (npr. 0/90/180 → samo 270°).
        static double Norm(double d) => ((d % 360.0) + 360.0) % 360.0;
        var nedostaju = plan.Kutovi
            .Select(k => Norm(k + 180.0))
            .Where(k => !plan.Kutovi.Any(o => Math.Abs(Norm(o) - k) < 1e-6))
            .Distinct()
            .OrderBy(k => k)
            .Select(k => k.ToString("0.#", CultureInfo.InvariantCulture) + "°")
            .ToList();
        return nedostaju.Count == 0
            ? ""
            : " Savjet: uključi i " + string.Join(" i ", nedostaju)
                + " — isti komadi (npr. trokuti) tada se slažu u parove „na preklop” i mogu ležati u svim smjerovima.";
    }

    internal static double Shoelace(Contour contour)
    {
        var sum = 0.0;
        foreach (var s in contour.Polyline)
        {
            if (s is ArcSeg a)
            {
                // Greenov teorem po luku: ∫(x dy − y dx) = r²·Δ + r·cx·(sin a1 − sin a0) − r·cy·(cos a1 − cos a0).
                // Egzaktno i za puni krug (|sweep| = 2π, start == end).
                var a0 = a.StartAngle;
                var a1 = a.StartAngle + a.SweepAngle;
                sum += (a.Radius * a.Radius * a.SweepAngle)
                    + (a.Radius * a.Center.X * (Math.Sin(a1) - Math.Sin(a0)))
                    - (a.Radius * a.Center.Y * (Math.Cos(a1) - Math.Cos(a0)));
            }
            else
            {
                sum += (s.StartPoint.X * s.EndPoint.Y) - (s.EndPoint.X * s.StartPoint.Y);
            }
        }

        return sum / 2.0;
    }

    private string NazivDijela(Guid partId)
        => _job.Parts.FirstOrDefault(p => p.Part.Id == partId)?.Part.Name ?? partId.ToString();

    /// <summary>Poruka = projekcija rezultata; broji KOMADE (§8 (8)), razlikuje oba razloga.</summary>
    private static string PorukaPopune(FillOperationResult rezultat)
    {
        var smjesteno = rezultat.Placements.Count;
        var ukupno = smjesteno + rezultat.Remaining.Sum(r => r.Quantity);
        var nigdje = rezultat.Remaining.Where(r => r.Reason == FillRemainderReason.DoesNotFitAnyFormat).Sum(r => r.Quantity);
        var zaliha = rezultat.Remaining.Where(r => r.Reason == FillRemainderReason.StockExhausted).Sum(r => r.Quantity);

        var ostalo = new List<string>(2);
        if (nigdje > 0)
        {
            ostalo.Add(string.Create(CultureInfo.InvariantCulture, $"{nigdje} ne stane ni na jedan format"));
        }

        if (zaliha > 0)
        {
            ostalo.Add(string.Create(CultureInfo.InvariantCulture, $"{zaliha} - zaliha potrošena"));
        }

        if (rezultat.Outcome == FillOperationOutcome.NothingPlaced)
        {
            return string.Create(CultureInfo.InvariantCulture, $"Ništa nije raspoređeno ({ukupno} komada). Ostalo: {string.Join(", ", ostalo)}.");
        }

        var novi = rezultat.NewSheets.Count;
        var prazni = rezultat.FilledSheets.Count;
        var limovi = string.Create(
            CultureInfo.InvariantCulture,
            $"Popunjeno limova: {novi + prazni} ({novi} {CroatianPlural.Of(novi, "novi", "nova", "novih")}, {prazni} {CroatianPlural.Of(prazni, "prazan popunjen", "prazna popunjena", "praznih popunjeno")})");

        return rezultat.Outcome == FillOperationOutcome.AllPlaced
            ? string.Create(CultureInfo.InvariantCulture, $"{limovi} - svih {ukupno} komada.")
            : string.Create(CultureInfo.InvariantCulture, $"{limovi} - {smjesteno} od {ukupno} komada. Ostalo: {string.Join(", ", ostalo)}.");
    }
}
