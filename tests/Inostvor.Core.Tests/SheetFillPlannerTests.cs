using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// N6.1 korak 2 (<c>docs/design/N6-1-MINIPLAN-POPUNI.md</c> §3): <see cref="SheetFillPlanner"/> — čista orkestracija.
/// Geometriju zamjenjuje lažni <c>fill</c> s KAPACITETOM po zalihi (koliko komada lim te zalihe primi) i tablicom
/// „stane sam" (dio → zalihe na koje stane). Planer odlučuje samo koji lim, kojim redom i kad staje.
/// </summary>
public sealed class SheetFillPlannerTests
{
    private static readonly Guid Stroj = Id(900);
    private static readonly Guid DrugiStroj = Id(901);
    private static readonly ManufacturingGroupKey Grupa = new(Stroj, "Čelik", 5.0);

    private static readonly Guid P1 = Id(1);
    private static readonly Guid P2 = Id(2);

    // ---- 1. O1 redoslijed formata --------------------------------------------------------------------

    [Fact]
    public void Formati_RedomDokumenta()
    {
        var a = Zaliha(10, kolicina: 1);
        var b = Zaliha(11, kolicina: 5);
        var s = new Scenarij { Kapacitet = { [a.Id] = 2, [b.Id] = 2 } }.SveStajeNa(P1, a, b);

        var ab = s.Planiraj([a, b], null, [new(P1, 5)]);
        ab.NewSheets.Select(l => l.SheetStockId).ShouldBe([a.Id, b.Id, b.Id]);
        ab.Outcome.ShouldBe(FillOperationOutcome.AllPlaced);

        var ba = s.Planiraj([b, a], null, [new(P1, 5)]);
        ba.NewSheets.Select(l => l.SheetStockId).ShouldBe([b.Id, b.Id, b.Id], "B ×5 prima sve — A se ne dira");
    }

    // ---- 2. postojeći prazni prije novih -----------------------------------------------------------

    [Fact]
    public void PostojeciPrazan_PrijeNovog()
    {
        var a = Zaliha(10, kolicina: 3);
        var prazan = Lim(a, Id(500));
        var s = new Scenarij { Kapacitet = { [a.Id] = 2 } }.SveStajeNa(P1, a);

        var r = s.Planiraj([a], Raspored(prazan), [new(P1, 3)]);

        s.Pozivi[0].ShouldBe(prazan.Id);
        r.FilledSheets.ShouldHaveSingleItem().Id.ShouldBe(prazan.Id);
        r.FilledSheets[0].Placements.Count.ShouldBe(2);
        r.NewSheets.ShouldHaveSingleItem().Placements.Count.ShouldBe(1);
    }

    // ---- 3. Fill == 0 na novom limu → odbacuje se, sljedeći format ----------------------------------

    [Fact]
    public void NoviLimBezIcega_OdbacujeSe_SljedeciFormat()
    {
        var a = Zaliha(10, kolicina: 3);
        var b = Zaliha(11, kolicina: 3);
        var s = new Scenarij { Kapacitet = { [a.Id] = 5, [b.Id] = 5 } }.SveStajeNa(P1, b);   // P1 stane samo na B

        var r = s.Planiraj([a, b], null, [new(P1, 2)]);

        s.Pozivi.Count.ShouldBe(2, "jedan pokušaj na A (0) pa B");
        r.NewSheets.ShouldHaveSingleItem().SheetStockId.ShouldBe(b.Id);
        r.NewSheets.Select(l => l.Id).ShouldNotContain(s.Pozivi[0], "odbačeni lim ne ulazi u rezultat");
        r.Outcome.ShouldBe(FillOperationOutcome.AllPlaced);
    }

    // ---- 4. Quantity = 0 ---------------------------------------------------------------------------

    [Fact]
    public void KolicinaNula_Neograniceno()
    {
        var a = Zaliha(10, kolicina: 0);
        var s = new Scenarij { Kapacitet = { [a.Id] = 2 } }.SveStajeNa(P1, a);

        var r = s.Planiraj([a], null, [new(P1, 7)]);

        r.NewSheets.Count.ShouldBe(4);
        r.Placements.Count.ShouldBe(7);
        r.Remaining.ShouldBeEmpty();
    }

    [Fact]
    public void KolicinaNula_BezPrioriteta_IdeRedom()
    {
        var neogranicena = Zaliha(10, kolicina: 0);
        var b = Zaliha(11, kolicina: 1);
        var s = new Scenarij { Kapacitet = { [neogranicena.Id] = 1, [b.Id] = 1 } }.SveStajeNa(P1, neogranicena, b);

        var r = s.Planiraj([b, neogranicena], null, [new(P1, 3)]);

        r.NewSheets.Select(l => l.SheetStockId).ShouldBe([b.Id, neogranicena.Id, neogranicena.Id]);
    }

    // ---- 5. dijeljena zaliha među strojevima ----------------------------------------------------------

    [Fact]
    public void DijeljenaZaliha_DrugiStrojTrosiIstuZalihu()
    {
        var a = Zaliha(10, kolicina: 2);
        var tudji = Lim(a, Id(600), DrugiStroj, komada: 1);
        var s = new Scenarij { Kapacitet = { [a.Id] = 1 } }.SveStajeNa(P1, a);

        var r = s.Planiraj([a], Raspored(tudji), [new(P1, 3)]);

        r.NewSheets.Count.ShouldBe(1, "zaliha 2, jedan lim već troši drugi stroj");
        r.Remaining.ShouldBe([new FillRemainder(P1, 2, FillRemainderReason.StockExhausted)]);
        s.Pozivi.ShouldNotContain(tudji.Id, "lim drugog stroja se ne puni");
    }

    // ---- 6. Available i prekoračenje -------------------------------------------------------------------

    [Fact]
    public void PrekoracenaZaliha_NulaNovih()
    {
        var a = Zaliha(10, kolicina: 1);
        var raspored = Raspored(Lim(a, Id(600), DrugiStroj, komada: 1), Lim(a, Id(601), DrugiStroj, komada: 1));
        var s = new Scenarij { Kapacitet = { [a.Id] = 5 } }.SveStajeNa(P1, a);

        var r = s.Planiraj([a], raspored, [new(P1, 2)]);

        s.Pozivi.ShouldBeEmpty();
        r.Outcome.ShouldBe(FillOperationOutcome.NothingPlaced);
        r.Remaining.ShouldBe([new FillRemainder(P1, 2, FillRemainderReason.StockExhausted)]);
    }

    [Fact]
    public void KonacnaZaliha_PostujeBrojLimova()
    {
        var a = Zaliha(10, kolicina: 2);
        var s = new Scenarij { Kapacitet = { [a.Id] = 1 } }.SveStajeNa(P1, a);

        var r = s.Planiraj([a], null, [new(P1, 5)]);

        r.NewSheets.Count.ShouldBe(2);
        r.Remaining.ShouldBe([new FillRemainder(P1, 3, FillRemainderReason.StockExhausted)]);
        r.Outcome.ShouldBe(FillOperationOutcome.Partial);
    }

    // ---- 7. prijelaz bez povratka ----------------------------------------------------------------------

    [Fact]
    public void PrijelazFormata_BezPovratka()
    {
        var a = Zaliha(10, kolicina: 1);
        var b = Zaliha(11, kolicina: 1);
        var s = new Scenarij { Kapacitet = { [a.Id] = 1, [b.Id] = 1 } }.SveStajeNa(P1, a, b);

        var r = s.Planiraj([a, b], null, [new(P1, 4)]);

        s.PoziviPoZalihi.ShouldBe([a.Id, b.Id]);
        r.Remaining.ShouldBe([new FillRemainder(P1, 2, FillRemainderReason.StockExhausted)]);
    }

    // ---- 8. iscrpljen format ipak daje StockExhausted -------------------------------------------------

    [Fact]
    public void IscrpljenFormat_UlaziUKlasifikaciju_StockExhausted()
    {
        var a = Zaliha(10, kolicina: 1);
        var b = Zaliha(11, kolicina: 5);
        var raspored = Raspored(Lim(a, Id(600), DrugiStroj, komada: 1));   // A potrošena drugim strojem
        var s = new Scenarij { Kapacitet = { [a.Id] = 5, [b.Id] = 5 } }.SveStajeNa(P1, a);   // stane samo na A

        var r = s.Planiraj([a, b], raspored, [new(P1, 2)]);

        r.Remaining.ShouldBe([new FillRemainder(P1, 2, FillRemainderReason.StockExhausted)]);
        r.NewSheets.ShouldBeEmpty("B novi lim ne prima ništa i odbacuje se");
    }

    [Fact]
    public void IscrpljenFormat_PostojeciPrazanSeIpakPuni()
    {
        var a = Zaliha(10, kolicina: 1);
        var prazan = Lim(a, Id(500));   // jedini lim zalihe — zaliha je iskorištena, ali lim postoji
        var s = new Scenarij { Kapacitet = { [a.Id] = 2 } }.SveStajeNa(P1, a);

        var r = s.Planiraj([a], Raspored(prazan), [new(P1, 3)]);

        r.FilledSheets.ShouldHaveSingleItem().Placements.Count.ShouldBe(2);
        r.NewSheets.ShouldBeEmpty();
        r.Remaining.ShouldBe([new FillRemainder(P1, 1, FillRemainderReason.StockExhausted)]);
    }

    // ---- 9. DoesNotFitAnyFormat -------------------------------------------------------------------------

    [Fact]
    public void NeStaneNiNaJedanFormat()
    {
        var a = Zaliha(10, kolicina: 0);
        var b = Zaliha(11, kolicina: 0);
        var s = new Scenarij { Kapacitet = { [a.Id] = 5, [b.Id] = 5 } }.SveStajeNa(P1, a);   // P2 ne stane nigdje

        var r = s.Planiraj([a, b], null, [new(P1, 2), new(P2, 3)]);

        r.Placements.Count.ShouldBe(2);
        r.Remaining.ShouldBe([new FillRemainder(P2, 3, FillRemainderReason.DoesNotFitAnyFormat)]);
        r.Outcome.ShouldBe(FillOperationOutcome.Partial);
    }

    [Fact]
    public void Razlog_PostojeciPrazanSVlastitomPlohom_RacunaSe()
    {
        var a = Zaliha(10, kolicina: 1);
        var prazan = Lim(a, Id(500)) with { EdgeMarginMm = 0.0 };   // vlastita (manja) margina
        var s = new Scenarij { Kapacitet = { [a.Id] = 0 } };          // lim ne prima ništa
        s.StaneSam = (lim, _) => lim.EdgeMarginMm == 0.0;              // stane samo na plohu tog lima

        var r = s.Planiraj([a], Raspored(prazan), [new(P1, 1)]);

        r.FilledSheets.ShouldBeEmpty("prazan lim koji ne primi ništa ostaje kakav jest");
        r.Remaining.ShouldBe([new FillRemainder(P1, 1, FillRemainderReason.StockExhausted)]);
    }

    // ---- 10. postojeći prazan zadržava identitet --------------------------------------------------------

    [Fact]
    public void PostojeciPrazan_ZadrzavaIdOriginMarginuRazmak()
    {
        var a = Zaliha(10, kolicina: 1);
        var prazan = Lim(a, Id(500)) with
        {
            WorkOrigin = new Point2(100, 50),
            EdgeMarginMm = 25.0,
            EdgeMarginSource = NestingValueSource.Manual,
            PartSpacingMm = 3.0,
            PartSpacingSource = NestingValueSource.Manual,
            CutOrderStrategyId = "nearest-neighbor",
        };
        var s = new Scenarij { Kapacitet = { [a.Id] = 5 } }.SveStajeNa(P1, a);

        var r = s.Planiraj([a], Raspored(prazan), [new(P1, 2)]);

        var popunjen = r.FilledSheets.ShouldHaveSingleItem();
        popunjen.Id.ShouldBe(prazan.Id);
        popunjen.SheetStockId.ShouldBe(prazan.SheetStockId);
        popunjen.MachineId.ShouldBe(prazan.MachineId);
        popunjen.WorkOrigin.ShouldBe(prazan.WorkOrigin);
        popunjen.EdgeMarginMm.ShouldBe(25.0);
        popunjen.EdgeMarginSource.ShouldBe(NestingValueSource.Manual);
        popunjen.PartSpacingMm.ShouldBe(3.0);
        popunjen.PartSpacingSource.ShouldBe(NestingValueSource.Manual);
        popunjen.CutOrderStrategyId.ShouldBe("nearest-neighbor");
        popunjen.Placements.Count.ShouldBe(2);
        s.Limovi[0].EdgeMarginMm.ShouldBe(25.0, "fill vidi vlastitu marginu lima (M6)");
    }

    [Fact]
    public void PostojeciPrazanBezIcega_NijeURezultatu()
    {
        var a = Zaliha(10, kolicina: 0);
        var b = Zaliha(11, kolicina: 0);
        var prazanA = Lim(a, Id(500));
        var s = new Scenarij { Kapacitet = { [a.Id] = 5, [b.Id] = 5 } }.SveStajeNa(P1, b);

        var r = s.Planiraj([a, b], Raspored(prazanA), [new(P1, 1)]);

        r.FilledSheets.ShouldBeEmpty();
        r.NewSheets.ShouldHaveSingleItem().SheetStockId.ShouldBe(b.Id);
    }

    // ---- 11. lim s komadima netaknut ------------------------------------------------------------------

    [Fact]
    public void LimSKomadima_NeDiraSe()
    {
        var a = Zaliha(10, kolicina: 0);
        var pun = Lim(a, Id(500), komada: 1);
        var s = new Scenarij { Kapacitet = { [a.Id] = 5 } }.SveStajeNa(P1, a);

        var r = s.Planiraj([a], Raspored(pun), [new(P1, 2)]);

        s.Pozivi.ShouldNotContain(pun.Id);
        r.FilledSheets.ShouldBeEmpty();
        r.NewSheets.ShouldHaveSingleItem().Id.ShouldNotBe(pun.Id);
    }

    // ---- 12. determinizam -----------------------------------------------------------------------------

    [Fact]
    public void Deterministicki()
    {
        var a = Zaliha(10, kolicina: 2);
        var b = Zaliha(11, kolicina: 0);
        RemainingPart[] trazeno = [new(P1, 5), new(P2, 4)];
        var raspored = Raspored(Lim(a, Id(500)), Lim(b, Id(600), DrugiStroj, komada: 2));

        string Otisak()
        {
            var s = new Scenarij { Kapacitet = { [a.Id] = 2, [b.Id] = 3 } }.SveStajeNa(P1, a, b).SveStajeNa(P2, b);
            var r = s.Planiraj([a, b], raspored, trazeno);
            return string.Join("|", r.FilledSheets.Concat(r.NewSheets)
                    .Select(l => FormattableString.Invariant($"{l.Id}:{l.SheetStockId}:{string.Join(",", l.Placements.Select(p => $"{p.Id}/{p.PartId}"))}")))
                + "#" + string.Join(",", r.Remaining.Select(x => FormattableString.Invariant($"{x.PartId}:{x.Quantity}:{x.Reason}")));
        }

        Otisak().ShouldBe(Otisak());
    }

    // ---- ugovor i prekid --------------------------------------------------------------------------------

    [Fact]
    public void NistaZaRasporediti_AllPlacedBezLimova()
    {
        var a = Zaliha(10, kolicina: 0);
        var s = new Scenarij { Kapacitet = { [a.Id] = 5 } }.SveStajeNa(P1, a);

        var r = s.Planiraj([a], null, []);

        r.Outcome.ShouldBe(FillOperationOutcome.AllPlaced);
        s.Pozivi.ShouldBeEmpty();
    }

    [Fact]
    public void FillKrsiUgovor_Baca()
    {
        var a = Zaliha(10, kolicina: 0);

        Should.Throw<InvalidOperationException>(() => SheetFillPlanner.Plan(
            Grupa, null, [a], [new(P1, 2)],
            z => new NestedSheet { SheetStockId = z.Id },
            (lim, trazeno, _) => SheetFillResult.Create([new Placement { PartId = P1, SheetId = lim.Id }], []),   // 1 + 0 ≠ 2
            (_, _) => true));
    }

    [Fact]
    public void OtkazanToken_BacaPrijePrvogLima()
    {
        var a = Zaliha(10, kolicina: 0);
        var s = new Scenarij { Kapacitet = { [a.Id] = 5 } }.SveStajeNa(P1, a);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Should.Throw<OperationCanceledException>(() => s.Planiraj([a], null, [new(P1, 1)], token: cts.Token));
        s.Pozivi.ShouldBeEmpty();
    }

    [Fact]
    public void Napredak_RedniBrojINovost()
    {
        var a = Zaliha(10, kolicina: 0);
        var prazan = Lim(a, Id(500));
        var s = new Scenarij { Kapacitet = { [a.Id] = 1 } }.SveStajeNa(P1, a);
        var napredak = new List<FillSheetProgress>();

        s.Planiraj([a], Raspored(prazan), [new(P1, 2)], napredak: new SinkroniNapredak(napredak));

        napredak.ShouldBe([new FillSheetProgress(1, false), new FillSheetProgress(2, true)]);
    }

    // ---- Lažni fill i graditelji --------------------------------------------------------------------------

    private sealed class Scenarij
    {
        private int _sljedeciLim = 1000;
        private int _sljedeciKomad = 5000;

        /// <summary>Koliko komada lim te zalihe primi (ukupno, bez obzira na dio).</summary>
        public Dictionary<Guid, int> Kapacitet { get; } = new();

        /// <summary>Dio → zalihe na koje stane sam.</summary>
        public Dictionary<Guid, HashSet<Guid>> Stane { get; } = new();

        public Func<NestedSheet, Guid, bool>? StaneSam { get; set; }

        public List<Guid> Pozivi { get; } = [];

        public List<Guid> PoziviPoZalihi { get; } = [];

        public List<NestedSheet> Limovi { get; } = [];

        public Scenarij SveStajeNa(Guid partId, params SheetStock[] zalihe)
        {
            Stane[partId] = [.. zalihe.Select(z => z.Id)];
            return this;
        }

        public FillOperationResult Planiraj(
            IReadOnlyList<SheetStock> zaliha,
            NestingLayout? raspored,
            IReadOnlyList<RemainingPart> trazeno,
            IProgress<FillSheetProgress>? napredak = null,
            CancellationToken token = default)
            => SheetFillPlanner.Plan(
                Grupa,
                raspored,
                zaliha,
                trazeno,
                z => new NestedSheet { SheetStockId = z.Id, EdgeMarginMm = 10.0, PartSpacingMm = 5.0 },
                Fill,
                StaneSam ?? ((lim, partId) => Stane.TryGetValue(partId, out var z) && z.Contains(lim.SheetStockId)),
                () => Id(_sljedeciLim++),
                napredak,
                token);

        private SheetFillResult Fill(NestedSheet lim, IReadOnlyList<RemainingPart> trazeno, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Pozivi.Add(lim.Id);
            PoziviPoZalihi.Add(lim.SheetStockId);
            Limovi.Add(lim);

            var mjesta = Kapacitet.GetValueOrDefault(lim.SheetStockId);
            var smjesteni = new List<Placement>();
            var ostalo = new List<RemainingPart>();
            foreach (var t in trazeno)
            {
                var stane = Stane.TryGetValue(t.PartId, out var z) && z.Contains(lim.SheetStockId);
                var n = stane ? Math.Min(mjesta, t.Quantity) : 0;
                mjesta -= n;
                for (var i = 0; i < n; i++)
                {
                    smjesteni.Add(new Placement { Id = Id(_sljedeciKomad++), PartId = t.PartId, SheetId = lim.Id });
                }

                if (t.Quantity - n > 0)
                {
                    ostalo.Add(new RemainingPart(t.PartId, t.Quantity - n));
                }
            }

            return SheetFillResult.Create(smjesteni, ostalo);
        }
    }

    private sealed class SinkroniNapredak(List<FillSheetProgress> lista) : IProgress<FillSheetProgress>
    {
        public void Report(FillSheetProgress value) => lista.Add(value);
    }

    private static SheetStock Zaliha(int n, int kolicina)
        => new() { Id = Id(n), Material = "Čelik", ThicknessMm = 5.0, Width = 1000, Height = 1000, Quantity = kolicina };

    private static NestedSheet Lim(SheetStock zaliha, Guid id, Guid? stroj = null, int komada = 0)
        => new()
        {
            Id = id,
            SheetStockId = zaliha.Id,
            MachineId = stroj ?? Stroj,
            Placements = [.. Enumerable.Range(0, komada).Select(_ => new Placement { PartId = Id(777), SheetId = id })],
        };

    private static NestingLayout Raspored(params NestedSheet[] limovi) => new() { Sheets = limovi };

    private static Guid Id(int n) => new(FormattableString.Invariant($"00000000-0000-0000-0000-{n:D12}"));
}
