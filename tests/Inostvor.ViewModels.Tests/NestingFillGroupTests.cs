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
/// N6.1 korak 3 (<c>docs/design/N6-1-MINIPLAN-POPUNI.md</c> §4–5): VM operacija <c>Popuni</c> (grupa) — snimka,
/// pozadinski rad, terminalni redoslijed, JEDAN commit i korak povijesti, 0 promjena za prekid / zastarjelost /
/// nevaljanu geometriju / ništa smješteno; otvaranje lima po <c>Id</c>; <c>Unplaced</c> se ne piše.
/// </summary>
public sealed class NestingFillGroupTests
{
    private static readonly MachineProfile Plazma = new() { Name = "Plazma", PostProcessorId = "inostvor.post.mach3" };

    // ---- Uspjeh i commit -----------------------------------------------------------------------------

    [Fact]
    public async Task SveStane_JedanNoviLim_JedanKorakPovijesti_OtvorenNoviLim()
    {
        var h = Harness.Build([Zaliha(600, 600, kolicina: 0)], ("A", 100, 100, 6));

        var ishod = await h.Nesting.FillGroupAsync(h.Nesting.Groups[0], CancellationToken.None);

        ishod.ShouldBe(FillGroupOutcome.AllPlaced);
        var lim = h.Job.NestingLayout!.Sheets.ShouldHaveSingleItem();
        lim.Placements.Count.ShouldBe(6);
        h.Koraci.ShouldBe(1, "jedan Popuni = jedan korak povijesti");
        h.Nesting.OpenSheet!.Id.ShouldBe(lim.Id);
        h.Nesting.ArrangeStatus.ShouldContain("svih 6 komada");
        h.Job.NestingLayout.Unplaced.ShouldBeEmpty("D3: Unplaced se ne piše");
    }

    [Fact]
    public async Task Commit_IzvedenoStanjeLimaSeGradiTocnoJednom_ProzorskiPrikazUskladen()
    {
        // F6: Refresh + otvaranje lima nekad su izvedeno stanje otvorenog lima (kolizije, razmaci, gate) gradili dvaput za isti
        // raspored. Sada jednom — a prikaz mora ostati potpun: otvoreni lim je novi lim, komadi i traka usklađeni s rasporedom.
        var h = Harness.Build([Zaliha(600, 600, kolicina: 0)], ("A", 100, 100, 6));
        var promjena = 0;
        h.Nesting.PlacementsChanged += (_, _) => promjena++;

        (await h.Nesting.FillGroupAsync(h.Nesting.Groups[0], CancellationToken.None)).ShouldBe(FillGroupOutcome.AllPlaced);

        promjena.ShouldBe(1, "obnova izvedenog stanja lima jednom po commitu");
        var lim = h.Job.NestingLayout!.Sheets.ShouldHaveSingleItem();
        h.Nesting.OpenSheet!.Id.ShouldBe(lim.Id);
        h.Nesting.OpenSheetPlacements.Count.ShouldBe(6);
        h.Nesting.OpenSheetParts.ShouldHaveSingleItem().Placed.ShouldBe(6);
    }

    [Fact]
    public async Task Djelomicno_OBaRazloga_UPoruci_UnplacedNePise()
    {
        // 300 × 300, margina 10 → ploha 280: komad 100 × 100 uz razmak 5 → 4 po limu; zaliha 1 lim.
        var h = Harness.Build([Zaliha(300, 300, kolicina: 1)], ("Mali", 100, 100, 10), ("Veliki", 1000, 1000, 1));

        var ishod = await h.Nesting.FillGroupAsync(h.Nesting.Groups[0], CancellationToken.None);

        ishod.ShouldBe(FillGroupOutcome.Partial);
        h.Job.NestingLayout!.Sheets.ShouldHaveSingleItem().Placements.Count.ShouldBe(4);
        h.Nesting.ArrangeStatus.ShouldContain("4 od 11 komada");
        h.Nesting.ArrangeStatus.ShouldContain("1 ne stane ni na jedan format");
        h.Nesting.ArrangeStatus.ShouldContain("6 - zaliha potrošena");
        h.Job.NestingLayout.Unplaced.ShouldBeEmpty();
        h.Koraci.ShouldBe(1);
    }

    [Fact]
    public async Task PrelazakFormata_RedomDokumenta()
    {
        var a = Zaliha(300, 300, kolicina: 1);
        var b = Zaliha(600, 600, kolicina: 0);
        var h = Harness.Build([a, b], ("Mali", 100, 100, 10));

        (await h.Nesting.FillGroupAsync(h.Nesting.Groups[0], CancellationToken.None)).ShouldBe(FillGroupOutcome.AllPlaced);

        var limovi = h.Job.NestingLayout!.Sheets;
        limovi[0].SheetStockId.ShouldBe(a.Id);
        limovi[0].Placements.Count.ShouldBe(4);
        limovi.Skip(1).ShouldAllBe(l => l.SheetStockId == b.Id);
        limovi.Sum(l => l.Placements.Count).ShouldBe(10);
    }

    // ---- Postojeći limovi ----------------------------------------------------------------------------

    [Fact]
    public async Task LimSKomadima_PopuniNedostupan()
    {
        // A (prijelazno pravilo): Popuni samo dok su limovi grupe potpuno prazni.
        var zaliha = Zaliha(600, 600, kolicina: 0);
        var h = Harness.Build([zaliha], ("A", 100, 100, 5));
        h.Nesting.OpenSheetFor(h.Nesting.Groups[0], zaliha);
        h.Nesting.PlaceOnOpenSheet(h.Nesting.OpenSheetParts[0]);
        var prije = h.Job.NestingLayout;

        h.Nesting.CanFillGroup(h.Nesting.Groups[0]).ShouldBeFalse();
        h.Nesting.CanFillOpenGroup().ShouldBeFalse();
        (await h.Nesting.FillGroupAsync(h.Nesting.Groups[0], CancellationToken.None)).ShouldBe(FillGroupOutcome.Unavailable);

        h.Job.NestingLayout.ShouldBeSameAs(prije);
        h.Nesting.ArrangeStatus.ShouldContain("Presloži lim");
    }

    [Fact]
    public async Task NakonPraznjenja_PopuniPonovnoDostupan()
    {
        var h = Harness.Build([Zaliha(600, 600, kolicina: 0)], ("A", 100, 100, 2));
        (await h.Nesting.FillGroupAsync(h.Nesting.Groups[0], CancellationToken.None)).ShouldBe(FillGroupOutcome.AllPlaced);
        h.Nesting.CanFillGroup(h.Nesting.Groups[0]).ShouldBeFalse();

        h.Job.NestingLayout = null;

        h.Nesting.CanFillGroup(h.Nesting.Groups[0]).ShouldBeTrue();
    }

    [Fact]
    public async Task PostojeciPrazan_SePuni_ZadrzavaIdINulTocku()
    {
        var zaliha = Zaliha(600, 600, kolicina: 0);
        var h = Harness.Build([zaliha], ("A", 100, 100, 3));
        h.Nesting.OpenSheetFor(h.Nesting.Groups[0], zaliha);
        h.Nesting.SetWorkOriginAnchor(OriginAnchor.Center);
        var prazan = h.Job.NestingLayout!.Sheets.ShouldHaveSingleItem();
        prazan.Placements.ShouldBeEmpty();

        (await h.Nesting.FillGroupAsync(h.Nesting.Groups[0], CancellationToken.None)).ShouldBe(FillGroupOutcome.AllPlaced);

        var lim = h.Job.NestingLayout!.Sheets.ShouldHaveSingleItem();
        lim.Id.ShouldBe(prazan.Id);
        lim.WorkOrigin.ShouldBe(prazan.WorkOrigin);
        lim.Placements.Count.ShouldBe(3);
    }

    // ---- 0 promjena --------------------------------------------------------------------------------

    [Fact]
    public async Task Prekid_NistaSeNeMijenja()
    {
        var h = Harness.Build([Zaliha(600, 600, kolicina: 0)], ("A", 100, 100, 6));
        var prije = h.Job.NestingLayout;
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        (await h.Nesting.FillGroupAsync(h.Nesting.Groups[0], cts.Token)).ShouldBe(FillGroupOutcome.Cancelled);

        h.Job.NestingLayout.ShouldBeSameAs(prije);
        h.Koraci.ShouldBe(0);
        h.Nesting.IsArranging.ShouldBeFalse();
    }

    [Fact]
    public async Task Zastarjelost_IzmjenaRasporedaTijekomRada_Odbacuje()
    {
        using var blok = new BlokirajucaStrategija();
        var h = Harness.Build([Zaliha(600, 600, kolicina: 0)], [("A", 100, 100, 6)], blok);

        var zadatak = h.Nesting.FillGroupAsync(h.Nesting.Groups[0], CancellationToken.None);
        blok.Usla.Wait(TimeSpan.FromSeconds(10)).ShouldBeTrue("preduvjet: rad je počeo");
        h.Nesting.IsArranging.ShouldBeTrue();
        var izmijenjen = new NestingLayout();
        h.Job.NestingLayout = izmijenjen;   // izmjena tijekom rada
        blok.Pusti.Set();

        (await zadatak).ShouldBe(FillGroupOutcome.Stale);
        h.Job.NestingLayout.ShouldBeSameAs(izmijenjen, "rezultat odbačen");
        h.Koraci.ShouldBe(0);
    }

    [Fact]
    public async Task ZastarjelostKolicine_Odbacuje()
    {
        using var blok = new BlokirajucaStrategija();
        var h = Harness.Build([Zaliha(600, 600, kolicina: 0)], [("A", 100, 100, 6)], blok);

        var zadatak = h.Nesting.FillGroupAsync(h.Nesting.Groups[0], CancellationToken.None);
        blok.Usla.Wait(TimeSpan.FromSeconds(10)).ShouldBeTrue();
        h.Job.Parts[0].QuantityValue = 2;   // količina promijenjena tijekom rada
        blok.Pusti.Set();

        (await zadatak).ShouldBe(FillGroupOutcome.Stale);
        h.Job.NestingLayout.ShouldBeNull();
    }

    [Fact]
    public async Task NistaNeStane_NothingPlaced_BezPromjene()
    {
        var h = Harness.Build([Zaliha(300, 300, kolicina: 0)], ("Veliki", 1000, 1000, 2));

        (await h.Nesting.FillGroupAsync(h.Nesting.Groups[0], CancellationToken.None)).ShouldBe(FillGroupOutcome.NothingPlaced);

        h.Job.NestingLayout.ShouldBeNull();
        h.Koraci.ShouldBe(0);
        h.Nesting.ArrangeStatus.ShouldContain("Ništa nije raspoređeno (2 komada)");
        h.Nesting.ArrangeStatus.ShouldContain("2 ne stane ni na jedan format");
    }

    [Fact]
    public async Task NevaljanaGeometrija_BezPromjene()
    {
        var h = Harness.Build([Zaliha(600, 600, kolicina: 0)], ("Prazan", 0, 0, 2));

        (await h.Nesting.FillGroupAsync(h.Nesting.Groups[0], CancellationToken.None)).ShouldBe(FillGroupOutcome.InvalidGeometry);

        h.Job.NestingLayout.ShouldBeNull();
        h.Koraci.ShouldBe(0);
    }

    [Fact]
    public async Task SveVecRasporedeno_DrugoPokretanjeNedostupno()
    {
        // A (prijelazno pravilo): nakon Popuni limovi nisu prazni → drugo pokretanje nedostupno.
        var h = Harness.Build([Zaliha(600, 600, kolicina: 0)], ("A", 100, 100, 2));
        await h.Nesting.FillGroupAsync(h.Nesting.Groups[0], CancellationToken.None);
        var prije = h.Job.NestingLayout;

        (await h.Nesting.FillGroupAsync(h.Nesting.Groups[0], CancellationToken.None)).ShouldBe(FillGroupOutcome.Unavailable);

        h.Job.NestingLayout.ShouldBeSameAs(prije);
    }

    // ---- Brisanje zalihe ---------------------------------------------------------------------------

    [Fact]
    public async Task ObrisiZalihu_BriseNjeneLimove_KomadiCekajuRaspored()
    {
        var mala = Zaliha(300, 300, kolicina: 1);
        var velika = Zaliha(2000, 1000, kolicina: 0);
        var h = Harness.Build([mala, velika], ("A", 100, 100, 12));
        (await h.Nesting.FillGroupAsync(h.Nesting.Groups[0], CancellationToken.None)).ShouldBe(FillGroupOutcome.AllPlaced);
        var naMaloj = h.Job.NestingLayout!.Sheets.Where(s => s.SheetStockId == mala.Id).Sum(s => s.Placements.Count);
        naMaloj.ShouldBeGreaterThan(0);
        h.Nesting.OpenSheetById(h.Job.NestingLayout.Sheets.First(s => s.SheetStockId == mala.Id).Id).ShouldBeTrue();

        var upozorenje = h.Nesting.SheetStockRemovalWarning(mala.Id);
        upozorenje.ShouldNotBeNull();
        upozorenje.ShouldContain("300 × 300 mm (1 kom)");
        upozorenje.ShouldContain($"Uklonit će se 1 nestani lim s {naMaloj} komada, u 1 grupi.");

        h.Nesting.RemoveSheetStock(mala.Id).ShouldBeTrue();

        h.Job.Sheets.ShouldNotContain(s => s.Id == mala.Id);
        h.Job.NestingLayout!.Sheets.ShouldNotContain(s => s.SheetStockId == mala.Id);
        h.Job.NestingLayout.Sheets.Where(s => s.SheetStockId == velika.Id).Sum(s => s.Placements.Count)
            .ShouldBe(12 - naMaloj, "limovi druge zalihe se ne diraju");
        h.Nesting.OpenSheet.ShouldBeNull("otvoreni lim obrisane zalihe se zatvara");
    }

    [Fact]
    public async Task ObrisiZalihu_SviLimoviGrupe_PopuniPonovnoDostupan()
    {
        var zaliha = Zaliha(600, 600, kolicina: 0);
        var druga = Zaliha(1000, 1000, kolicina: 0);
        var h = Harness.Build([zaliha, druga], ("A", 100, 100, 3));
        await h.Nesting.FillGroupAsync(h.Nesting.Groups[0], CancellationToken.None);
        h.Nesting.CanFillGroup(h.Nesting.Groups[0]).ShouldBeFalse();

        h.Nesting.RemoveSheetStock(zaliha.Id).ShouldBeTrue();

        h.Nesting.CanFillGroup(h.Nesting.Groups[0]).ShouldBeTrue("komadi čekaju raspored na novi lim");
    }

    [Fact]
    public async Task ObrisiZalihu_DokRadTraje_Nedostupno()
    {
        using var blok = new BlokirajucaStrategija();
        var zaliha = Zaliha(600, 600, kolicina: 0);
        var h = Harness.Build([zaliha], [("A", 100, 100, 6)], blok);

        var zadatak = h.Nesting.FillGroupAsync(h.Nesting.Groups[0], CancellationToken.None);
        blok.Usla.Wait(TimeSpan.FromSeconds(10)).ShouldBeTrue();

        h.Nesting.CanRemoveSheetStock(zaliha.Id).ShouldBeFalse();
        h.Nesting.RemoveSheetStock(zaliha.Id).ShouldBeFalse();
        h.Nesting.SheetStockRemovalWarning(zaliha.Id).ShouldBeNull();

        blok.Pusti.Set();
        await zadatak;
        h.Job.Sheets.ShouldContain(s => s.Id == zaliha.Id);
    }

    [Fact]
    public void ObrisiZalihu_BezLimova_UpozorenjeKazeDaNemaLimova()
    {
        var zaliha = Zaliha(600, 600, kolicina: 2);
        var h = Harness.Build([zaliha], ("A", 100, 100, 1));

        h.Nesting.SheetStockRemovalWarning(zaliha.Id)!.ShouldContain("nema nestanih limova");
        h.Nesting.RemoveSheetStock(zaliha.Id).ShouldBeTrue();
        h.Job.Sheets.ShouldBeEmpty();
    }

    [Fact]
    public async Task UkloniLim_SamoTajLim_ZalihaIOstaliOstaju()
    {
        var zaliha = Zaliha(300, 300, kolicina: 0);
        var h = Harness.Build([zaliha], ("A", 100, 100, 8));
        await h.Nesting.FillGroupAsync(h.Nesting.Groups[0], CancellationToken.None);
        var limovi = h.Job.NestingLayout!.Sheets;
        limovi.Count.ShouldBe(2);
        var drugi = limovi[1];
        var prvi = limovi[0];
        h.Nesting.OpenSheetById(drugi.Id).ShouldBeTrue();

        h.Nesting.SheetNumberInGroup(drugi.Id).ShouldBe(2);
        var upozorenje = h.Nesting.NestedSheetRemovalWarning(drugi.Id);
        upozorenje.ShouldNotBeNull();
        upozorenje.ShouldStartWith("Ukloniti lim 2 (300 × 300 mm) iz rasporeda?");
        upozorenje.ShouldContain($"{drugi.Placements.Count} raspoređen");

        h.Nesting.RemoveNestedSheet(drugi.Id).ShouldBeTrue();

        h.Job.Sheets.ShouldContain(s => s.Id == zaliha.Id, "zaliha ostaje");
        h.Job.NestingLayout!.Sheets.ShouldHaveSingleItem().ShouldBeSameAs(prvi, "ostali limovi se ne diraju");
        h.Nesting.OpenSheet.ShouldBeNull("otvoreni lim je uklonjen");
    }

    [Fact]
    public async Task UkloniLim_NepostojeciLim_Nedostupno()
    {
        var zaliha = Zaliha(600, 600, kolicina: 0);
        var h = Harness.Build([zaliha], ("A", 100, 100, 2));
        await h.Nesting.FillGroupAsync(h.Nesting.Groups[0], CancellationToken.None);
        var lim = h.Job.NestingLayout!.Sheets[0];

        h.Nesting.CanRemoveNestedSheet(lim.Id).ShouldBeTrue();
        h.Nesting.CanRemoveNestedSheet(Guid.NewGuid()).ShouldBeFalse("nepostojeći lim");
        h.Nesting.NestedSheetRemovalWarning(Guid.NewGuid()).ShouldBeNull();
    }

    // ---- §14: povratak na grupe ---------------------------------------------------------------------

    [Fact]
    public void BackToGroups_ZatvaraLimIObnavljaGrupe()
    {
        var zaliha = Zaliha(600, 600, kolicina: 3);
        var h = Harness.Build([zaliha], ("A", 100, 100, 5));
        h.Nesting.OpenSheetFor(h.Nesting.Groups[0], zaliha);
        h.Nesting.PlaceOnOpenSheet(h.Nesting.OpenSheetParts[0]);
        var prije = h.Nesting.Groups[0];

        h.Nesting.BackToGroups();

        h.Nesting.OpenSheet.ShouldBeNull();
        var poslije = h.Nesting.Groups.ShouldHaveSingleItem();
        poslije.ShouldNotBeSameAs(prije, "grupa se izračunava iznova nad izmijenjenim stanjem");
        var lim = h.Job.NestingLayout!.Sheets.ShouldHaveSingleItem();
        lim.Placements.Count.ShouldBe(1);
        var potrosnja = poslije.StockUsage.ShouldHaveSingleItem();
        potrosnja.StockId.ShouldBe(zaliha.Id);
        potrosnja.Materialized.ShouldBe(1);
        potrosnja.Available.ShouldBe(3);
        poslije.TotalQuantity.ShouldBe(5);
        h.Nesting.SheetNumberInGroup(lim.Id).ShouldBe(1, "lim s komadom nosi redni broj čim smo na grupama");
    }

    // ---- Dostupnost ----------------------------------------------------------------------------------

    [Fact]
    public async Task BezRasporedivaca_Nedostupno()
    {
        var h = Harness.Build([Zaliha(600, 600, kolicina: 0)], [("A", 100, 100, 2)], arrange: null, bezProvidera: true);

        h.Nesting.CanFillGroup(h.Nesting.Groups[0]).ShouldBeFalse();
        (await h.Nesting.FillGroupAsync(h.Nesting.Groups[0], CancellationToken.None)).ShouldBe(FillGroupOutcome.Unavailable);
    }

    [Fact]
    public async Task DokRadTraje_DrugoPokretanjeIPresloziNedostupni()
    {
        using var blok = new BlokirajucaStrategija();
        var h = Harness.Build([Zaliha(600, 600, kolicina: 0)], [("A", 100, 100, 6)], blok);

        var zadatak = h.Nesting.FillGroupAsync(h.Nesting.Groups[0], CancellationToken.None);
        blok.Usla.Wait(TimeSpan.FromSeconds(10)).ShouldBeTrue();

        h.Nesting.CanFillGroup(h.Nesting.Groups[0]).ShouldBeFalse();
        h.Nesting.CanArrangeOpenSheet.ShouldBeFalse();
        (await h.Nesting.FillGroupAsync(h.Nesting.Groups[0], CancellationToken.None)).ShouldBe(FillGroupOutcome.Unavailable);

        blok.Pusti.Set();
        (await zadatak).ShouldBe(FillGroupOutcome.AllPlaced);
        h.Nesting.CanFillGroup(h.Nesting.Groups[0]).ShouldBeFalse("A: nakon Popuni limovi nisu prazni");
    }

    // ---- Otvaranje po Id -----------------------------------------------------------------------------

    [Fact]
    public async Task OtvaranjePoId_DrugiLimIsteZalihe()
    {
        var zaliha = Zaliha(300, 300, kolicina: 0);
        var h = Harness.Build([zaliha], ("Mali", 100, 100, 8));
        await h.Nesting.FillGroupAsync(h.Nesting.Groups[0], CancellationToken.None);
        var limovi = h.Job.NestingLayout!.Sheets;
        limovi.Count.ShouldBe(2, "preduvjet: dva lima iste zalihe");

        h.Nesting.OpenSheetById(limovi[1].Id).ShouldBeTrue();
        h.Nesting.OpenSheet!.Id.ShouldBe(limovi[1].Id);
        h.Nesting.OpenSheetPlacements.Count.ShouldBe(4);

        h.Nesting.OpenSheetById(Guid.NewGuid()).ShouldBeFalse();
        h.Nesting.OpenSheet!.Id.ShouldBe(limovi[1].Id, "nepostojeći Id ne mijenja otvoreni lim");
    }

    // ---- §13: traka limova grupe i Popuni s trake lima -------------------------------------------------

    [Fact]
    public async Task TrakaLimova_BrojPoZalihi_RedomRasporeda_AktivniJeOtvoreni()
    {
        var a = Zaliha(300, 300, kolicina: 1);
        var b = Zaliha(600, 600, kolicina: 0);
        var h = Harness.Build([a, b], ("Mali", 100, 100, 30));
        await h.Nesting.FillGroupAsync(h.Nesting.Groups[0], CancellationToken.None);

        var tabs = h.Nesting.OpenGroupSheets;
        tabs.Select(t => (t.SizeLabel, t.Number)).ShouldBe([("300 × 300 mm", 1), ("600 × 600 mm", 1), ("600 × 600 mm", 2)]);
        tabs.Select(t => t.SheetId).ShouldBe(h.Job.NestingLayout!.Sheets.Select(s => s.Id));
        tabs.Count(t => t.IsActive).ShouldBe(1);
        tabs.Single(t => t.IsActive).SheetId.ShouldBe(h.Nesting.OpenSheet!.Id);

        h.Nesting.OpenSheetById(tabs[2].SheetId).ShouldBeTrue();
        h.Nesting.OpenGroupSheets.Single(t => t.IsActive).SheetId.ShouldBe(tabs[2].SheetId);
        h.Nesting.OpenGroupSheets[2].NumberText.ShouldBe("2");
    }

    [Fact]
    public async Task PopuniSTrakeLima_PuniGrupuOtvorenogLima()
    {
        var zaliha = Zaliha(600, 600, kolicina: 0);
        var h = Harness.Build([zaliha], ("A", 100, 100, 4));
        h.Nesting.CanFillOpenGroup().ShouldBeFalse("bez otvorenog lima");
        h.Nesting.OpenSheetFor(h.Nesting.Groups[0], zaliha);   // materijalizira prazan lim
        h.Nesting.CanFillOpenGroup().ShouldBeTrue();

        await h.Nesting.FillOpenGroupCommand.ExecuteAsync(null);

        h.Job.NestingLayout!.Sheets.ShouldHaveSingleItem().Placements.Count.ShouldBe(4);
        h.Nesting.HasOpenGroupSheets.ShouldBeTrue();
        h.Nesting.OpenGroupSheets.ShouldHaveSingleItem().IsActive.ShouldBeTrue();
    }

    [Fact]
    public async Task ZaSveLimoveIsto_NoviLimoviIzPopuniPreuzimajuRucnoPostavljeneVrijednosti()
    {
        var zaliha = Zaliha(300, 300, kolicina: 0);
        var h = Harness.Build([zaliha], ("Mali", 100, 100, 12));
        h.Nesting.SheetApplyToAll = true;
        h.Nesting.OpenSheetFor(h.Nesting.Groups[0], zaliha);   // jedan prazan lim, operater mu mijenja vrijednosti
        h.Nesting.SetOpenSheetSpacing(0.0, 5.0, 50.0);

        await h.Nesting.FillGroupAsync(h.Nesting.Groups[0], CancellationToken.None);

        var limovi = h.Job.NestingLayout!.Sheets;
        limovi.Count.ShouldBeGreaterThan(1, "preduvjet: Popuni je stvorio nove limove");
        limovi.ShouldAllBe(l => l.EdgeMarginMm == 0.0 && l.PartSpacingMm == 5.0 && l.HoleSpacingPercent == 50.0);
    }

    [Fact]
    public async Task TrakaLimova_PratiRaspored_NakonVracanja()
    {
        var h = Harness.Build([Zaliha(300, 300, kolicina: 0)], ("Mali", 100, 100, 8));
        await h.Nesting.FillGroupAsync(h.Nesting.Groups[0], CancellationToken.None);
        h.Nesting.OpenGroupSheets.Count.ShouldBe(2);

        h.Job.NestingLayout = null;   // kao Undo na stanje bez limova
        h.Nesting.Refresh();

        h.Nesting.OpenGroupSheets.ShouldBeEmpty();
        h.Nesting.HasOpenGroupSheets.ShouldBeFalse();
    }

    // ---- Optimizacija: lokalno preslagivanje zadnja dva lima ----------------------------------------

    [Fact]
    public async Task Optimizacija_ZadnjaDvaLima_PrviNepromijenjeni_KomadiOcuvani_NikadViseLimova()
    {
        (string, double, double, int)[] dijelovi = [("A", 200, 200, 2), ("B", 150, 150, 2), ("C", 120, 120, 2), ("D", 60, 60, 3)];

        var osnovni = Harness.Build([Zaliha(300, 300, kolicina: 0)], dijelovi);
        (await osnovni.Nesting.FillGroupAsync(osnovni.Nesting.Groups[0], CancellationToken.None)).ShouldBe(FillGroupOutcome.AllPlaced);
        var prije = osnovni.Job.NestingLayout!.Sheets;

        var optimiziran = Harness.Build([Zaliha(300, 300, kolicina: 0)], dijelovi);
        optimiziran.Nesting.FillOptimize = true;
        (await optimiziran.Nesting.FillGroupAsync(optimiziran.Nesting.Groups[0], CancellationToken.None)).ShouldBe(FillGroupOutcome.AllPlaced);
        var poslije = optimiziran.Job.NestingLayout!.Sheets;

        poslije.Count.ShouldBeLessThanOrEqualTo(prije.Count, "optimizacija nikad ne povećava broj limova");
        poslije.Sum(l => l.Placements.Count).ShouldBe(prije.Sum(l => l.Placements.Count), "svi komadi ostaju raspoređeni");
        for (var i = 0; i < poslije.Count - 2; i++)
        {
            Pozicije(poslije[i]).ShouldBe(
                Pozicije(prije[i]),
                $"lim {i + 1} izvan zadnja dva mora ostati nepromijenjen");
        }

        optimiziran.Nesting.ArrangeStatus.ShouldContain("Optimizacija");
    }

    [Fact]
    public async Task Optimizacija_NaDonjojGranici_NistaSeNeMijenja()
    {
        var osnovni = Harness.Build([Zaliha(300, 300, kolicina: 0)], ("A", 100, 100, 8));
        await osnovni.Nesting.FillGroupAsync(osnovni.Nesting.Groups[0], CancellationToken.None);
        var prije = osnovni.Job.NestingLayout!.Sheets;

        var optimiziran = Harness.Build([Zaliha(300, 300, kolicina: 0)], ("A", 100, 100, 8));
        optimiziran.Nesting.FillOptimize = true;
        await optimiziran.Nesting.FillGroupAsync(optimiziran.Nesting.Groups[0], CancellationToken.None);
        var poslije = optimiziran.Job.NestingLayout!.Sheets;

        poslije.Count.ShouldBe(prije.Count);
        poslije.Select(Pozicije).ShouldBe(prije.Select(Pozicije));
    }

    /// <summary>Sortirane pozicije lima (PartId se razlikuje među harnessima, a poredak unutar lima nije bitan).</summary>
    private static List<(double X, double Y)> Pozicije(NestedSheet lim)
        => [.. lim.Placements.Select(p => (p.Position.X, p.Position.Y)).OrderBy(t => t.X).ThenBy(t => t.Y)];

    // ---- Harness -------------------------------------------------------------------------------------

    private static SheetStock Zaliha(double w, double h, int kolicina)
        => new() { Material = "Čelik", ThicknessMm = 5.0, Width = w, Height = h, Quantity = kolicina };

    /// <summary>Row koji u <c>Fill</c> javi ulazak i čeka signal — za zastarjelost i isključivost tijekom rada.</summary>
    private sealed class BlokirajucaStrategija : ISheetArrangeStrategy, ISheetFillStrategy, IDisposable
    {
        private readonly RowSheetArrangeStrategy _row = new();

        public ManualResetEventSlim Usla { get; } = new();

        public ManualResetEventSlim Pusti { get; } = new();

        public string Id => "test.blok";

        public string DisplayName => "Blok";

        public SheetArrangeResult Arrange(SheetArrangeInput input) => _row.Arrange(input);

        public SheetFillResult Fill(SheetArrangeInput input)
        {
            Usla.Set();
            Pusti.Wait(TimeSpan.FromSeconds(10));
            return _row.Fill(input);
        }

        public void Dispose()
        {
            Usla.Dispose();
            Pusti.Dispose();
        }
    }

    private sealed class Harness
    {
        public required JobViewModel Job { get; init; }

        public required NestingViewModel Nesting { get; init; }

        public int Koraci { get; set; }

        public static Harness Build(IReadOnlyList<SheetStock> zaliha, params (string Naziv, double W, double H, int Kolicina)[] dijelovi)
            => Build(zaliha, dijelovi, arrange: null);

        public static Harness Build(
            IReadOnlyList<SheetStock> zaliha,
            (string Naziv, double W, double H, int Kolicina)[] dijelovi,
            ISheetArrangeStrategy? arrange,
            bool bezProvidera = false)
        {
            var parts = dijelovi.Select(d => new Part
            {
                Name = d.Naziv,
                Source = PartSource.FromDxf(Guid.NewGuid()),
                Machine = Plazma,
                Material = "Čelik",
                ThicknessMm = 5.0,
                Quantity = d.Kolicina,
            }).ToList();
            var konture = dijelovi.ToDictionary(d => d.Naziv, d => d.W > 0 ? Pravokutnik(d.W, d.H) : [], StringComparer.Ordinal);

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
                            Contours = konture[p.Name],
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

            var job = new JobViewModel(processor, catalog, technologies, report, Substitute.For<IFileHashService>(), new PartStageResolver());
            job.LoadDocument(new ProjectDocument { Name = "T", Parts = parts, Sheets = [.. zaliha] });

            var provider = bezProvidera
                ? null
                : new SheetArrangeStrategyProvider([arrange ?? new RowSheetArrangeStrategy()]);
            var nesting = new NestingViewModel(job, arrange: provider);
            var harness = new Harness { Job = job, Nesting = nesting };
            job.EditedWithoutReprocess += (_, _) => harness.Koraci++;
            return harness;
        }

        private static IReadOnlyList<Contour> Pravokutnik(double w, double h)
        {
            LineSeg[] bridovi =
            [
                new(new Point2(0, 0), new Point2(w, 0)),
                new(new Point2(w, 0), new Point2(w, h)),
                new(new Point2(w, h), new Point2(0, h)),
                new(new Point2(0, h), new Point2(0, 0)),
            ];
            var entities = new[] { new ImportedEntity(bridovi, "0", "TEST", null) };
            return new ContourClassifier().Classify(new ContourBuilder().Build(entities, ContourBuildSettings.Default).Contours);
        }
    }
}
