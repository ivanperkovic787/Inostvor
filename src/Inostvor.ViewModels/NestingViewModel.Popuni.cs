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
                    string.Create(CultureInfo.InvariantCulture, $"{zaliha.Width:0.#} × {zaliha.Height:0.#} mm"),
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
        _popuniLim = 0;
        Volatile.Write(ref _uRupamaPopuna, 0);
        Volatile.Write(ref _relocateTicksPopuna, 0);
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

        // 1. Prekid koji je stigao nakon zadnje provjere tokena.
        if (cancellationToken.IsCancellationRequested)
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
                .. raspored.Sheets.Select(s => popunjeni.TryGetValue(s.Id, out var f) ? f : s),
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

        if (prvi is not null)
        {
            WritePocketReport(prvi, OpenSheet?.Id == prvi.Id ? OpenSheetBounds : null);
        }

        var premjestanjeS = Volatile.Read(ref _relocateTicksPopuna) / (double)System.Diagnostics.Stopwatch.Frequency;
        ArrangeStatus = PorukaPopune(rezultat) + RelocatedSuffix(uRupama)
            + string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $" Trajanje: {ukupnoMjerac.Elapsed.TotalSeconds:0.0} s (premještanje u rupe: {premjestanjeS:0.0} s).");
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
        NestedSheet? Nasljedi = null);

    /// <summary>Ishod pozadinskog rada: rezultat planera ili dio bez valjane NFP geometrije (D5). Nikad oboje.</summary>
    private int _uRupamaPopuna;

    /// <summary>Ukupno trajanje (Stopwatch ticks) koraka „premjesti u rupe" u tekućem Popuni — za prikaz u poruci statusa.</summary>
    private long _relocateTicksPopuna;

    private sealed record RadPopune(FillOperationResult? Rezultat, Guid? NevaljaniDio);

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
        return (
            FillGroupOutcome.NothingToFill,
            new PlanPopune(key, raspored, zaliha, preostalo, trazeno, konture, gabariti, kutovi, strategija, _job.Technologies, profil, _nasljedniLim));
    }

    // ---- Rad (pozadinska dretva) -------------------------------------------------------------------------

    private RadPopune IzracunajPopunu(PlanPopune plan, int generacija, CancellationToken operaterToken)
    {
        // D5: nepotpuno NFP razrješenje zaustavlja planer kroz VLASTITI (povezani) token — bez posebne iznimke; operaterov
        // prekid ostaje razlučiv jer tada `nevaljan` nije postavljen.
        using var zaustavi = CancellationTokenSource.CreateLinkedTokenSource(operaterToken);
        var cancellationToken = zaustavi.Token;
        Guid? nevaljan = null;
        var izvori = new Dictionary<double, INfpProvider>();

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
            var razrjesenje = _nfpBuilder!.ResolveVariants(
                new NfpPreparationInput
                {
                    Parts = [.. plan.Konture.Select(k => new NfpPartContours { PartId = k.Key, Contours = k.Value })],
                    RotationsDegrees = plan.Kutovi,
                    Options = opcije,
                },
                cancellationToken);
            if (!razrjesenje.IsComplete)
            {
                nevaljan = razrjesenje.UnresolvedPartIds[0];
                zaustavi.Cancel();
                cancellationToken.ThrowIfCancellationRequested();
            }

            // N5.10: parovi na zahtjev; isti razmak → isti izvor i keš za sve limove (M1: različit razmak nikad ne dijeli).
            var izvor = _nfpBuilder.CreateProvider(razrjesenje, opcije);
            izvori[razmak] = izvor;
            return izvor;
        }

        SheetFillResult Popuni(NestedSheet lim, IReadOnlyList<RemainingPart> trazeno, CancellationToken token)
        {
            if (KorisnaPloha(lim, plan.Zaliha) is not { } ploha)
            {
                return SheetFillResult.Create([], trazeno);
            }

            var kandidati = trazeno
                .SelectMany(r => Enumerable.Range(0, r.Quantity).Select(_ => new Placement
                {
                    PartId = r.PartId,
                    SheetId = lim.Id,
                    Position = new Point2(-1.0e6, -1.0e6),
                }))
                .ToList();
            var okviri = new Dictionary<SheetArrangeOrientationKey, Aabb>(kandidati.Count * plan.Kutovi.Count);
            foreach (var k in kandidati)
            {
                foreach (var kut in plan.Kutovi)
                {
                    okviri[new SheetArrangeOrientationKey(k.Id, kut)] = plan.Gabariti[(k.PartId, kut)];
                }
            }

            var razmak = Math.Max(0.0, lim.PartSpacingMm);
            var ulaz = new SheetArrangeInput
            {
                UsableSheetBounds = ploha,
                SpacingBetweenPartsMm = razmak,
                AllowedRotationsDegrees = plan.Kutovi,
                Placements = kandidati,
                OrientedBounds = okviri,
            };

            if (plan.Strategija is INfpSheetFillStrategy nfp)
            {
                var napredak = _dispatcher is null ? null : new NapredakPopune(this, generacija);
                var izvor = Izvor(razmak);

                // Isti pravokutni komadi (≥ 4 kom) najprije u uredan blok redova uz donji rub; ostalo NFP slaže oko njih.
                var blok = RectangularBlocks.Build(lim.Id, ploha, razmak, trazeno, plan.Konture, plan.Gabariti, plan.Kutovi);
                SheetFillResult prvi;
                if (blok.Count > 0)
                {
                    var uBloku = blok.GroupBy(b => b.PartId).ToDictionary(g => g.Key, g => g.Count());
                    var ostaliKandidati = new List<Placement>(kandidati.Count);
                    var preskoci = new Dictionary<Guid, int>(uBloku);
                    foreach (var k in kandidati)
                    {
                        if (preskoci.TryGetValue(k.PartId, out var n) && n > 0)
                        {
                            preskoci[k.PartId] = n - 1;
                            continue;
                        }

                        ostaliKandidati.Add(k);
                    }

                    var okviriBlok = new Dictionary<SheetArrangeOrientationKey, Aabb>(okviri);
                    foreach (var b in blok)
                    {
                        okviriBlok[new SheetArrangeOrientationKey(b.Id, b.RotationDegrees)] = plan.Gabariti[(b.PartId, b.RotationDegrees)];
                    }

                    var ostatak = ostaliKandidati.Count == 0
                        ? SheetFillResult.Create([], [])
                        : nfp.Fill(ulaz with { Placements = ostaliKandidati, OrientedBounds = okviriBlok, Fixed = blok }, izvor, napredak, token);
                    prvi = SheetFillResult.Create([.. blok, .. ostatak.Placements], ostatak.Remaining);
                }
                else
                {
                    prvi = nfp.Fill(ulaz, izvor, napredak, token);
                }

                return PartInHoleSettings.IsEnabled(plan.Profil)
                    ? DvoprolaznoURupe(lim, ploha, nfp, izvor, prvi, token)
                    : prvi;
            }

            return plan.Strategija.Fill(ulaz);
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

                var okviri = new Dictionary<SheetArrangeOrientationKey, Aabb>();
                var moguce = true;
                foreach (var k in kandidati)
                {
                    foreach (var kut in plan.Kutovi)
                    {
                        okviri[new SheetArrangeOrientationKey(k.Id, kut)] = plan.Gabariti[(k.PartId, kut)];
                    }
                }

                foreach (var f in noviFiksni)
                {
                    if (!plan.Gabariti.TryGetValue((f.PartId, f.RotationDegrees), out var okvir))
                    {
                        moguce = false;
                        break;
                    }

                    okviri[new SheetArrangeOrientationKey(f.Id, f.RotationDegrees)] = okvir;
                }

                if (!moguce)
                {
                    break;
                }

                var drugi = nfp.Fill(
                    new SheetArrangeInput
                    {
                        UsableSheetBounds = ploha,
                        SpacingBetweenPartsMm = razmak,
                        AllowedRotationsDegrees = plan.Kutovi,
                        Placements = kandidati,
                        OrientedBounds = okviri,
                        Fixed = noviFiksni,
                    },
                    izvor,
                    null,
                    token);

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
                }
                : osnova;
        }

        try
        {
            var limNapredak = _dispatcher is null ? null : new NapredakLima(this, generacija);
            var rezultat = SheetFillPlanner.Plan(
                plan.Grupa, plan.Raspored, plan.Zaliha, plan.Preostalo, Predlozak, Popuni, StaneSam,
                progress: limNapredak, cancellationToken: cancellationToken);
            return new RadPopune(rezultat, null);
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
        ArrangeStatus = FormattableString.Invariant($"Popunjavanje: lim {napredak.SheetNumber}…");
    }

    private void PrikaziKomadPopune(int generacija, SheetArrangeProgress napredak)
    {
        if (!NapredakVrijedi(generacija))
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
