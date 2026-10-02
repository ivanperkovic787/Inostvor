using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Inostvor.Geometry.Contours;
using Inostvor.Kernel.Primitives;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// N5.11 M3 — zaključavanje komada i „Presloži lim" (kandidati = nezaključani, fiksni = zaključani), Row put.
///
/// <para>Bez zaključanih komada ponašanje je zaključano postojećim testovima (<c>NestingAutoArrangeTests</c>) —
/// oni se ne mijenjaju. Ovdje: zaključani se ne miče, lista i redoslijed ostaju, neispravan zaključani je greška
/// ulaza BEZ promjene i bez koraka povijesti, ručno povlačenje zaključanog je dopušteno.</para>
///
/// <para>Geometrija: kvadrat 100 × 100 s donjim lijevim kutom u (40, 40) — kao u <c>NestingAutoArrangeTests</c>.
/// Lim 2000 × 2000, margina 10, razmak 5 (zadano u profilu).</para>
/// </summary>
public sealed class NestingLockTests
{
    private static readonly MachineProfile Plazma =
        new() { Name = "Plazma", PostProcessorId = "inostvor.post.uccnc" };

    /// <summary>Zaključan samo drugi od tri komada (CA1861: konstantni niz kao polje).</summary>
    private static readonly bool[] SamoDrugi = [false, true, false];

    // ---- Naredbe zaključavanja --------------------------------------------------------------------------

    [Fact]
    public void Zakljucaj_PostavljaZastavicu_JedanKorakPovijesti()
    {
        var (job, nesting) = Build(komada: 3);
        Select(nesting, 1);
        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;
        var prije = nesting.OpenSheet!.Placements.Select(p => (p.Id, p.Position, p.RotationDegrees)).ToList();

        nesting.LockSelectionCommand.Execute(null);

        promjena.ShouldBe(1);
        nesting.OpenSheet!.Placements.Select(p => p.LockedByUser).ShouldBe(SamoDrugi);
        nesting.OpenSheetPlacements.Select(p => p.IsLocked).ShouldBe(SamoDrugi);
        nesting.OpenSheet!.Placements.Select(p => (p.Id, p.Position, p.RotationDegrees))
            .ShouldBe(prije, "zaključavanje mijenja samo zastavicu, ne položaj ni redoslijed");
    }

    [Fact]
    public void ZakljucajVecZakljucanog_BezPromjeneIBezKoraka()
    {
        var (job, nesting) = Build(komada: 2);
        Select(nesting, 0);
        nesting.LockSelectionCommand.Execute(null);
        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        nesting.LockSelectionCommand.Execute(null);

        promjena.ShouldBe(0);
    }

    [Fact]
    public void Otkljucaj_VracaZastavicu()
    {
        var (_, nesting) = Build(komada: 2);
        Select(nesting, 0);
        nesting.LockSelectionCommand.Execute(null);

        nesting.UnlockSelectionCommand.Execute(null);

        nesting.OpenSheet!.Placements.ShouldAllBe(p => !p.LockedByUser);
    }

    [Fact]
    public void BezOdabira_NaredbeZakljucavanjaOnemogucene()
    {
        var (_, nesting) = Build(komada: 2);

        nesting.LockSelectionCommand.CanExecute(null).ShouldBeFalse();
        nesting.UnlockSelectionCommand.CanExecute(null).ShouldBeFalse();
    }

    // ---- Presloži lim ---------------------------------------------------------------------------------

    [Fact]
    public void Zakljucani_OstajeNaMjestu_OstaliSeSlazu_RedoslijedIsti()
    {
        var (job, nesting) = Build(komada: 3);
        Select(nesting, 1);
        nesting.LockSelectionCommand.Execute(null);
        var prije = nesting.OpenSheet!.Placements.ToList();
        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        nesting.ArrangeOpenSheet().ShouldBe(SheetArrangeOperationOutcome.Success);

        promjena.ShouldBe(1, "jedno preslagivanje = jedan korak povijesti");
        var poslije = nesting.OpenSheet!.Placements;
        poslije.Select(p => p.Id).ShouldBe(prije.Select(p => p.Id), "redoslijed rezanja i identiteti nepromijenjeni");
        poslije[1].ShouldBe(prije[1], "zaključani je netaknut (položaj, kut, zastavica)");
        (poslije[0].Position != prije[0].Position || poslije[2].Position != prije[2].Position)
            .ShouldBeTrue("nezaključani su preslagani");
        nesting.OpenSheetPlacements.ShouldAllBe(p => !p.HasProblem, "kandidati obilaze zaključani");
        nesting.ArrangeStatus.ShouldContain("1 zaključanih na mjestu");
    }

    [Fact]
    public void SveZakljucano_NaredbaNedostupna_NoChange()
    {
        var (job, nesting) = Build(komada: 2);
        SelectAll(nesting);
        nesting.LockSelectionCommand.Execute(null);
        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        nesting.CanArrangeOpenSheet.ShouldBeFalse();
        nesting.ArrangeOpenSheet().ShouldBe(SheetArrangeOperationOutcome.NoChange);
        promjena.ShouldBe(0);

        nesting.UnlockSelectionCommand.Execute(null);
        nesting.CanArrangeOpenSheet.ShouldBeTrue();
    }

    // ---- Neispravan zaključani = greška ulaza, bez promjene ---------------------------------------------

    [Fact]
    public void ZakljucaniIzvanLima_InvalidFixedPlacement_BezPromjeneIBezKoraka()
    {
        var (job, nesting) = Build(komada: 3);
        Promijeni(job, nesting, 2, p => p with { Position = new Point2(5000.0, 0.0), LockedByUser = true });
        var prije = nesting.OpenSheet!.Placements.ToList();
        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        nesting.ArrangeOpenSheet().ShouldBe(SheetArrangeOperationOutcome.InvalidFixedPlacement);

        nesting.OpenSheet!.Placements.ShouldBe(prije);
        promjena.ShouldBe(0);
        nesting.ArrangeStatus.ShouldContain("Zaključani komad 3 je izvan lima");
    }

    /// <summary>Preklop metala i DODIR (zajednički brid) dvaju zaključanih — oboje je greška ulaza (H3).</summary>
    [Theory]
    [InlineData(50.0)]    // preklop
    [InlineData(100.0)]   // dodir: kvadrati 100 dijele brid
    public void DvaZakljucanaSePreklapajuIliDodiruju_InvalidFixedPlacement(double razmakX)
    {
        var (job, nesting) = Build(komada: 3);
        Promijeni(job, nesting, 0, p => p with { Position = new Point2(500.0, 500.0), LockedByUser = true });
        Promijeni(job, nesting, 1, p => p with { Position = new Point2(500.0 + razmakX, 500.0), LockedByUser = true });
        var prije = nesting.OpenSheet!.Placements.ToList();
        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        nesting.ArrangeOpenSheet().ShouldBe(SheetArrangeOperationOutcome.InvalidFixedPlacement);

        nesting.OpenSheet!.Placements.ShouldBe(prije);
        promjena.ShouldBe(0);
        nesting.ArrangeStatus.ShouldContain("Zaključani komadi 1 i 2 se preklapaju");
    }

    /// <summary>Zaključani u pojasu MARGINE (unutar lima, izvan korisne plohe) NIJE greška — dogovoreno ponašanje.</summary>
    [Fact]
    public void ZakljucaniUPojasuMargine_NijeGreska()
    {
        var (job, nesting) = Build(komada: 3);

        // Kvadrat počinje u (40, 40) lokalno → okvir na limu (3, 3)–(103, 103): unutar lima, u margini 10.
        Promijeni(job, nesting, 0, p => p with { Position = new Point2(-37.0, -37.0), LockedByUser = true });

        nesting.ArrangeOpenSheet().ShouldBe(SheetArrangeOperationOutcome.Success);
        nesting.OpenSheet!.Placements[0].Position.ShouldBe(new Point2(-37.0, -37.0));
    }

    // ---- Skočni status: zatvaranje ---------------------------------------------------------------------

    /// <summary>× briše samo poruku — raspored i povijest se ne diraju.</summary>
    [Fact]
    public void ZatvaranjePoruke_BriseSamoTekst()
    {
        var (job, nesting) = Build(komada: 3);
        Promijeni(job, nesting, 2, p => p with { Position = new Point2(5000.0, 0.0), LockedByUser = true });
        nesting.ArrangeOpenSheet().ShouldBe(SheetArrangeOperationOutcome.InvalidFixedPlacement);
        nesting.ArrangeStatus.ShouldNotBeEmpty();
        var prije = nesting.OpenSheet!.Placements.ToList();
        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        nesting.DismissArrangeStatusCommand.Execute(null);

        nesting.ArrangeStatus.ShouldBeEmpty();
        nesting.OpenSheet!.Placements.ShouldBe(prije);
        promjena.ShouldBe(0);
    }

    /// <summary>
    /// Revizija N5.2 (odluka Ivana): raspored bez promjene više nije tih — skočni status kaže da nema promjena,
    /// umjesto da samo nestane. I dalje bez commita i bez koraka povijesti.
    /// </summary>
    [Fact]
    public void NoChange_PiseKratkuPoruku_BezKoraka()
    {
        var (job, nesting) = Build(komada: 3);
        nesting.ArrangeOpenSheet().ShouldBe(SheetArrangeOperationOutcome.Success);
        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        nesting.ArrangeOpenSheet().ShouldBe(SheetArrangeOperationOutcome.NoChange);

        nesting.ArrangeStatus.ShouldBe("Raspored je već takav - nema promjena.");
        promjena.ShouldBe(0);
    }

    /// <summary>Poruka pripada limu: povratak na popis (Natrag) je briše.</summary>
    [Fact]
    public void ZatvaranjeLima_BrisePoruku()
    {
        var (job, nesting) = Build(komada: 3);
        Promijeni(job, nesting, 2, p => p with { Position = new Point2(5000.0, 0.0), LockedByUser = true });
        nesting.ArrangeOpenSheet().ShouldBe(SheetArrangeOperationOutcome.InvalidFixedPlacement);
        nesting.ArrangeStatus.ShouldNotBeEmpty();

        nesting.CloseSheetCommand.Execute(null);

        nesting.ArrangeStatus.ShouldBeEmpty();
    }

    // ---- Ručno povlačenje -----------------------------------------------------------------------------

    /// <summary>Zaključavanje ograničava SAMO automatske raspoređivače — ručno povlačenje je dopušteno.</summary>
    [Fact]
    public void ZakljucaniSeMozePovuci()
    {
        var (_, nesting) = Build(komada: 2);
        Select(nesting, 0);
        nesting.LockSelectionCommand.Execute(null);
        var prije = nesting.OpenSheet!.Placements[0].Position;
        var centar = nesting.OpenSheetPlacements[0].Placement.BoundingBox.Center;
        var cilj = new Point2(centar.X + 300.0, centar.Y + 200.0);

        nesting.BeginDrag(centar);
        nesting.DragTo(cilj);
        nesting.EndDrag(cilj);

        var poslije = nesting.OpenSheet!.Placements[0];
        poslije.Position.ShouldBe(new Point2(prije.X + 300.0, prije.Y + 200.0));
        poslije.LockedByUser.ShouldBeTrue("povlačenje ne otključava");
    }

    // ---- M4: Rasporedi odabrano -----------------------------------------------------------------------

    /// <summary>Četiri komada; 2 i 3 (indeksi) odmaknuti daleko, da ih raspoređivač sigurno pomakne.</summary>
    private static (JobViewModel Job, NestingViewModel Nesting) CetiriSDalekima()
    {
        var (job, nesting) = Build(komada: 4);
        Promijeni(job, nesting, 2, p => p with { Position = new Point2(1200.0, 1200.0) });
        Promijeni(job, nesting, 3, p => p with { Position = new Point2(1400.0, 1200.0) });
        return (job, nesting);
    }

    [Fact]
    public void Odabrano_SamoOdabraniSeMicu_RedoslijedIOdabirIsti()
    {
        var (job, nesting) = CetiriSDalekima();
        SelectBand(nesting, 2, 3);
        var odabir = nesting.SelectedPlacementIds.ToHashSet();
        var prije = nesting.OpenSheet!.Placements.ToList();
        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        nesting.CanArrangeSelection.ShouldBeTrue();
        nesting.ArrangeSelectionOnOpenSheet().ShouldBe(SheetArrangeOperationOutcome.Success);

        var poslije = nesting.OpenSheet!.Placements;
        poslije.Select(p => p.Id).ShouldBe(prije.Select(p => p.Id), "redoslijed rezanja i identiteti nepromijenjeni");
        poslije[0].ShouldBe(prije[0], "neodabrani se ne miče");
        poslije[1].ShouldBe(prije[1], "neodabrani se ne miče");
        poslije[2].Position.ShouldNotBe(prije[2].Position);
        poslije[3].Position.ShouldNotBe(prije[3].Position);
        nesting.OpenSheetPlacements.ShouldAllBe(p => !p.HasProblem, "odabrani obilaze neodabrane");
        nesting.SelectedPlacementIds.ToHashSet().SetEquals(odabir).ShouldBeTrue("odabir ostaje na istim komadima");
        promjena.ShouldBe(1);
        nesting.ArrangeStatus.ShouldBe("Odabrani komadi su raspoređeni (2 komada, 2 ostaje na mjestu).");
    }

    /// <summary>Zaključavanje ima prednost pred odabirom: odabrani zaključani se ne miče.</summary>
    [Fact]
    public void Odabrano_ZakljucaniOdabraniSeNeMice()
    {
        var (job, nesting) = CetiriSDalekima();
        Promijeni(job, nesting, 3, p => p with { LockedByUser = true });
        SelectBand(nesting, 2, 3);
        var prije = nesting.OpenSheet!.Placements.ToList();

        nesting.ArrangeSelectionOnOpenSheet().ShouldBe(SheetArrangeOperationOutcome.Success);

        var poslije = nesting.OpenSheet!.Placements;
        poslije[3].ShouldBe(prije[3], "zaključani odabrani je fiksan");
        poslije[2].Position.ShouldNotBe(prije[2].Position);
        poslije[0].ShouldBe(prije[0]);
        poslije[1].ShouldBe(prije[1]);
    }

    [Fact]
    public void Odabrano_BezNezakljucanogOdabira_Nedostupno()
    {
        var (job, nesting) = CetiriSDalekima();
        nesting.CanArrangeSelection.ShouldBeFalse("ništa nije odabrano");

        Promijeni(job, nesting, 2, p => p with { LockedByUser = true });
        Select(nesting, 2);
        nesting.CanArrangeSelection.ShouldBeFalse("odabran je samo zaključani");

        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;
        nesting.ArrangeSelectionOnOpenSheet().ShouldBe(SheetArrangeOperationOutcome.NoChange);
        promjena.ShouldBe(0);
    }

    /// <summary>Neodabrani izvan lima je neispravan FIKSNI: greška ulaza, bez promjene i bez koraka povijesti.</summary>
    [Fact]
    public void Odabrano_NeodabraniIzvanLima_InvalidFixedPlacement_BezPromjene()
    {
        var (job, nesting) = CetiriSDalekima();
        Promijeni(job, nesting, 0, p => p with { Position = new Point2(5000.0, 0.0) });
        SelectBand(nesting, 2, 3);
        var prije = nesting.OpenSheet!.Placements.ToList();
        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        nesting.ArrangeSelectionOnOpenSheet().ShouldBe(SheetArrangeOperationOutcome.InvalidFixedPlacement);

        nesting.OpenSheet!.Placements.ShouldBe(prije);
        promjena.ShouldBe(0);
        nesting.ArrangeStatus.ShouldContain("Neodabrani komad 1 je izvan lima");
    }

    /// <summary>Dva neodabrana u preklopu: greška ulaza (fiksni × fiksni, H3), bez promjene.</summary>
    [Fact]
    public void Odabrano_NeodabraniSePreklapaju_InvalidFixedPlacement()
    {
        var (job, nesting) = CetiriSDalekima();
        Promijeni(job, nesting, 1, p => p with { Position = nesting.OpenSheet!.Placements[0].Position });
        SelectBand(nesting, 2, 3);
        var prije = nesting.OpenSheet!.Placements.ToList();

        nesting.ArrangeSelectionOnOpenSheet().ShouldBe(SheetArrangeOperationOutcome.InvalidFixedPlacement);

        nesting.OpenSheet!.Placements.ShouldBe(prije);
        nesting.ArrangeStatus.ShouldContain("Komadi 1 i 2, koji ostaju na mjestu, se preklapaju");
    }

    /// <summary>Pojas (Window) oko zadanih komada — odabire točno njih (komadi su međusobno razmaknuti).</summary>
    private static void SelectBand(NestingViewModel nesting, params int[] indeksi)
    {
        var okvir = indeksi
            .Select(i => nesting.OpenSheetPlacements[i].Placement.BoundingBox)
            .Aggregate((a, b) => a.Union(b))
            .Inflate(1.0);

        nesting.BeginDrag(new Point2(okvir.MinX, okvir.MinY), bandThreshold: 0.5);
        nesting.DragTo(new Point2(okvir.MaxX, okvir.MaxY));
        nesting.EndDrag(new Point2(okvir.MaxX, okvir.MaxY));
        nesting.SelectedPlacementIds.ToHashSet()
            .SetEquals(indeksi.Select(i => nesting.OpenSheet!.Placements[i].Id))
            .ShouldBeTrue("pojas mora odabrati točno zadane komade");
    }

    // ---- M5: Rasporedi sve -------------------------------------------------------------------------------

    [Fact]
    public void Sve_PrazanLim_PostavljaPreostaleKolicine()
    {
        var (job, nesting) = Build(komada: 5, postavljeno: 0);
        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        nesting.CanArrangeAll.ShouldBeTrue("prazan lim, ali ima preostalih količina");
        nesting.ArrangeAllOnOpenSheet().ShouldBe(SheetArrangeOperationOutcome.Success);

        nesting.OpenSheet!.Placements.Count.ShouldBe(5);
        nesting.OpenSheetParts[0].Placed.ShouldBe(5);
        nesting.OpenSheetParts[0].Required.ShouldBe(5);
        nesting.OpenSheetPlacements.ShouldAllBe(p => !p.HasProblem);
        promjena.ShouldBe(1, "jedan korak povijesti");
        nesting.ArrangeStatus.ShouldBe("Raspoređeno sve: 5 komada, od toga 5 novih, 0 zaključanih na mjestu.");
    }

    /// <summary>Postojeći zadržavaju Id i indeks, novi su na kraju; ukupno točno `Required` (ne više).</summary>
    [Fact]
    public void Sve_PostojeciZadrzavajuIdIIndeks_NoviNaKraju()
    {
        var (_, nesting) = Build(komada: 5, postavljeno: 2);
        var postojeci = nesting.OpenSheet!.Placements.Select(p => p.Id).ToList();

        nesting.ArrangeAllOnOpenSheet().ShouldBe(SheetArrangeOperationOutcome.Success);

        var poslije = nesting.OpenSheet!.Placements;
        poslije.Count.ShouldBe(5, "manjak je bio 3 — ni jedan više");
        poslije.Take(2).Select(p => p.Id).ShouldBe(postojeci);
        poslije.Skip(2).Select(p => p.Id).ShouldAllBe(id => !postojeci.Contains(id));
        nesting.OpenSheetParts[0].Placed.ShouldBe(nesting.OpenSheetParts[0].Required);
        nesting.CanArrangeAll.ShouldBeTrue("i dalje ima nezaključanih komada za preslagivanje");
    }

    [Fact]
    public void Sve_ZakljucaniSeNeMice()
    {
        var (job, nesting) = Build(komada: 5, postavljeno: 3);
        Promijeni(job, nesting, 1, p => p with { LockedByUser = true });
        var zakljucani = nesting.OpenSheet!.Placements[1];

        nesting.ArrangeAllOnOpenSheet().ShouldBe(SheetArrangeOperationOutcome.Success);

        nesting.OpenSheet!.Placements[1].ShouldBe(zakljucani);
        nesting.OpenSheet!.Placements.Count.ShouldBe(5);
        nesting.OpenSheetPlacements.ShouldAllBe(p => !p.HasProblem);
    }

    /// <summary>Ne stane sve: ni jedan novi komad se ne upisuje, traka i lim nepromijenjeni, bez koraka povijesti.</summary>
    [Fact]
    public void Sve_NeStaneSve_BezIkakvePromjene()
    {
        // Kvadrati 100 uz razmak 5 na korisnoj plohi 1980 × 1980: stane ih 18 × 18 = 324, traži se 400.
        var (job, nesting) = Build(komada: 400, postavljeno: 1);
        var prije = nesting.OpenSheet!.Placements.ToList();
        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        nesting.ArrangeAllOnOpenSheet().ShouldBe(SheetArrangeOperationOutcome.CannotArrangeAll);

        nesting.OpenSheet!.Placements.ShouldBe(prije);
        nesting.OpenSheetParts[0].Placed.ShouldBe(1);
        promjena.ShouldBe(0);
    }

    /// <summary>
    /// Nalaz smokea: nakon „Rasporedi sve" na praznom limu „Presloži lim" je ostao siv — dostupnost se nije
    /// javljala kad se broj komada promijeni. Sada se javlja pri obnovi lima.
    /// </summary>
    [Fact]
    public void Sve_NaPraznomLimu_PreslozLimPostajeDostupan()
    {
        var (_, nesting) = Build(komada: 3, postavljeno: 0);
        nesting.AutoArrangeCommand.CanExecute(null).ShouldBeFalse("prazan lim");
        var javljeno = false;
        nesting.AutoArrangeCommand.CanExecuteChanged += (_, _) => javljeno = true;

        nesting.ArrangeAllOnOpenSheet().ShouldBe(SheetArrangeOperationOutcome.Success);

        javljeno.ShouldBeTrue("naredba mora javiti promjenu dostupnosti");
        nesting.AutoArrangeCommand.CanExecute(null).ShouldBeTrue();
    }

    /// <summary>Dostupnost: barem jedan nezaključani postojeći ILI barem jedna preostala količina.</summary>
    [Fact]
    public void Sve_Dostupnost()
    {
        var (job, nesting) = Build(komada: 2);
        Promijeni(job, nesting, 0, p => p with { LockedByUser = true });
        Promijeni(job, nesting, 1, p => p with { LockedByUser = true });
        nesting.CanArrangeAll.ShouldBeFalse("sve zaključano, ništa ne preostaje");

        Promijeni(job, nesting, 1, p => p with { LockedByUser = false });
        nesting.CanArrangeAll.ShouldBeTrue("jedan nezaključan");

        var (_, s2) = Build(komada: 3, postavljeno: 3);
        s2.CanArrangeAll.ShouldBeTrue("ništa ne preostaje, ali ima nezaključanih");
    }

    // ---- Graditelji -----------------------------------------------------------------------------------

    private static void Select(NestingViewModel nesting, int index)
    {
        var centar = nesting.OpenSheetPlacements[index].Placement.BoundingBox.Center;
        nesting.BeginDrag(centar);
        nesting.EndDrag(centar);
        nesting.SelectedPlacementIds.ShouldBe(new[] { nesting.OpenSheet!.Placements[index].Id });
    }

    /// <summary>Pojas preko cijelog lima (Window) — odabire sve komade.</summary>
    private static void SelectAll(NestingViewModel nesting)
    {
        nesting.BeginDrag(new Point2(1.0, 1.0), bandThreshold: 0.5);
        nesting.DragTo(new Point2(1999.0, 1999.0));
        nesting.EndDrag(new Point2(1999.0, 1999.0));
        nesting.SelectedPlacementCount.ShouldBe(nesting.OpenSheet!.Placements.Count);
    }

    /// <summary>Izmijeni jedan placement izravno u rasporedu posla (autoritet), pa osvježi VM.</summary>
    private static void Promijeni(JobViewModel job, NestingViewModel nesting, int index, Func<Placement, Placement> izmjena)
    {
        var layout = job.NestingLayout!;
        var open = nesting.OpenSheet!;
        var id = open.Placements[index].Id;

        job.NestingLayout = layout with
        {
            Sheets = [.. layout.Sheets.Select(s => s.Id != open.Id ? s : s with
            {
                Placements = [.. s.Placements.Select(p => p.Id == id ? izmjena(p) : p)],
            })],
        };
        nesting.Refresh();
    }

    /// <summary>Kvadrat stranice <paramref name="side"/> s donjim lijevim kutom u (40,40).</summary>
    private static IReadOnlyList<Contour> Kvadrat(double side)
    {
        const double O = 40.0;
        var entities = new[]
        {
            new ImportedEntity(
            [
                new LineSeg(new Point2(O, O), new Point2(O + side, O)),
                new LineSeg(new Point2(O + side, O), new Point2(O + side, O + side)),
                new LineSeg(new Point2(O + side, O + side), new Point2(O, O + side)),
                new LineSeg(new Point2(O, O + side), new Point2(O, O)),
            ], "0", "TEST", null),
        };

        return new ContourClassifier().Classify(
            new ContourBuilder().Build(entities, ContourBuildSettings.Default).Contours);
    }

    /// <summary>
    /// Lim 2000 × 2000, <paramref name="komada"/> kvadrata 100 postavljenih ručno, pa pomaknutih (+40, +30) da ih
    /// raspoređivač stvarno mijenja (isti razlog kao u <c>NestingAutoArrangeTests</c>).
    /// </summary>
    private static (JobViewModel Job, NestingViewModel Nesting) Build(int komada, int? postavljeno = null)
    {
        var stock = new SheetStock
        {
            Material = "Čelik", ThicknessMm = 5.0, Width = 2000, Height = 2000, Quantity = 1,
        };

        var part = new Part
        {
            Name = "Kvadrat",
            Source = PartSource.FromDxf(Guid.NewGuid()),
            Machine = Plazma,
            Material = "Čelik",
            ThicknessMm = 5.0,
            Quantity = komada,
        };

        var processor = Substitute.For<IJobProcessor>();
        processor.Process(Arg.Any<ProjectDocument>()).Returns(ci => new JobResult
        {
            Parts = ci.Arg<ProjectDocument>().Parts
                .Select(p => new JobPartResult
                {
                    Part = p,
                    Result = new PartResult
                    {
                        PartId = p.Id,
                        Validation = new ValidationReport([]),
                        Contours = Kvadrat(100),
                        Review = [],
                        Toolpaths = [],
                    },
                })
                .ToList(),
        });

        var catalog = Substitute.For<IShapeTemplateCatalog>();
        catalog.Templates.Returns([]);
        var technologies = Substitute.For<ITechnologyRepository>();
        technologies.GetAll().Returns([]);
        var report = Substitute.For<IManufacturingReportBuilder>();
        report.Build(Arg.Any<ReportContext>()).Returns(new ManufacturingReport { Scope = ReportScope.Job });

        var job = new JobViewModel(
            processor, catalog, technologies, report,
            Substitute.For<IFileHashService>(), new PartStageResolver());

        job.LoadDocument(new ProjectDocument { Name = "T", Parts = [part], Sheets = [stock] });

        var nesting = new NestingViewModel(job, arrange: new SheetArrangeStrategyProvider([new RowSheetArrangeStrategy()]));
        nesting.OpenSheetFor(nesting.Groups[0], stock);

        // M5: `postavljeno` < `komada` ostavlja preostalu količinu u traci (zadano: sve postavljeno, kao prije).
        var naLimu = postavljeno ?? komada;
        for (var i = 0; i < naLimu; i++)
        {
            nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        }

        for (var i = 0; i < naLimu; i++)
        {
            Promijeni(job, nesting, i, p => p with { Position = new Point2(p.Position.X + 40.0, p.Position.Y + 30.0) });
        }

        return (job, nesting);
    }
}
