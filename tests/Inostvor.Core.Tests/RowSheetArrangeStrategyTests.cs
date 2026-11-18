using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// N5.2a — ugovor raspoređivača po redovima, TEST-FIRST.
///
/// <para>Svi testovi izlaze izravno iz zaključanog ugovora
/// (docs/design/N5-2-AUTOMATSKI-RASPORED.md, docs/design/N5-2-ARRANGE-INPUT.md, inventar N5.2a).
/// Nijedan ne opisuje izvedbu — opisuju što izvedba smije i ne smije.</para>
///
/// <para><b>Geometrija dijela NAMJERNO ne počinje u (0,0)</b>, i to s RAZLIČITIM pomakom za 0° i 90°.
/// Bez toga bi test prošao i izvedbi koja tretira <c>Position</c> kao kut gabarita — upravo grešku
/// koju <c>ShelfNestingStrategy</c> ima, a ručni smještaj ju je već morao popravljati.</para>
/// </summary>
public sealed class RowSheetArrangeStrategyTests
{
    private const double Spacing = 5.0;

    // Pomaci lokalne geometrije. Različiti po orijentaciji i jedan negativan — da se ne može
    // slučajno pogoditi pretpostavkom „min je nenegativan".
    private const double Min0X = 17.0;
    private const double Min0Y = 23.0;
    private const double Min90X = -41.0;
    private const double Min90Y = 5.0;

    private static readonly double[] Rot0 = [0.0];
    private static readonly double[] Rot0Then90 = [0.0, 90.0];
    private static readonly double[] Rot90Then0 = [90.0, 0.0];

    private static RowSheetArrangeStrategy Strategija() => new();

    // ---- Ugovor: ishodi -----------------------------------------------------------------------------

    [Fact]
    public void SviStanu_VracaSuccess()
    {
        var input = Ulaz(Lim(300, 200), Rot0, (new Dio(40, 30), 0.0), (new Dio(40, 30), 0.0));

        var rezultat = Strategija().Arrange(input);

        rezultat.Outcome.ShouldBe(SheetArrangeOutcome.Success);
        rezultat.Placements.Count.ShouldBe(2);
        rezultat.FailedPlacementId.ShouldBeNull();
    }

    [Fact]
    public void KomadNeStaneNiSam_PieceDoesNotFit_STocnimId()
    {
        // 200 × 10 na limu 100 × 50: pri 0° preširok, pri 90° previsok.
        var input = Ulaz(Lim(100, 50), Rot0Then90, (new Dio(20, 20), 0.0), (new Dio(200, 10), 0.0));
        var problematican = input.Placements[1].Id;

        var rezultat = Strategija().Arrange(input);

        rezultat.Outcome.ShouldBe(SheetArrangeOutcome.PieceDoesNotFit);
        rezultat.FailedPlacementId.ShouldBe(problematican);
    }

    [Fact]
    public void SviPojedinacnoStanu_AliNeZajedno_CannotArrangeAll()
    {
        // Tri komada 60 × 60 na limu 100 × 100: svaki stane sam, nijedna dva ne stanu jedan uz drugi.
        var input = Ulaz(Lim(100, 100), Rot0, (new Dio(60, 60), 0.0), (new Dio(60, 60), 0.0), (new Dio(60, 60), 0.0));

        var rezultat = Strategija().Arrange(input);

        rezultat.Outcome.ShouldBe(SheetArrangeOutcome.CannotArrangeAll);
        rezultat.FailedPlacementId.ShouldBeNull("uzrok je kolektivan — jedan krivac bio bi izmišljen");
    }

    [Fact]
    public void Neuspjeh_NeVracaDjelomicanRaspored()
    {
        var input = Ulaz(Lim(100, 50), Rot0, (new Dio(20, 20), 0.0), (new Dio(200, 10), 0.0));

        var rezultat = Strategija().Arrange(input);

        rezultat.Outcome.ShouldNotBe(SheetArrangeOutcome.Success);
        rezultat.Placements.ShouldBeEmpty("all-or-nothing: djelomičan raspored nije blaža varijanta nego greška");
    }

    [Fact]
    public void PonovnoPokretanje_NadVlastitimRezultatom_NoChange()
    {
        var prvi = Ulaz(Lim(300, 200), Rot0, (new Dio(40, 30), 0.0), (new Dio(50, 20), 0.0));

        var jedan = Strategija().Arrange(prvi);
        jedan.Outcome.ShouldBe(SheetArrangeOutcome.Success);

        // Isti ulaz, ali s već razmještenim placementima — raspored je već optimalan za ovu heuristiku.
        var drugi = prvi with { Placements = jedan.Placements };

        Strategija().Arrange(drugi).Outcome.ShouldBe(SheetArrangeOutcome.NoChange);
    }

    // ---- Ugovor: identitet i redoslijed -------------------------------------------------------------

    [Fact]
    public void IdentitetniMultiset_JeOcuvan()
    {
        var input = Ulaz(Lim(300, 200), Rot0, (new Dio(40, 30), 0.0), (new Dio(50, 20), 0.0), (new Dio(20, 60), 0.0));

        var rezultat = Strategija().Arrange(input);

        rezultat.Placements.Count.ShouldBe(input.Placements.Count);
        rezultat.Placements.Select(p => p.Id).ToHashSet()
            .SetEquals(input.Placements.Select(p => p.Id)).ShouldBeTrue();
    }

    /// <summary>
    /// NALAZ 1 iz inventara: FFD poredak je samo heuristika, a izlazna lista je autoritet redoslijeda
    /// rezanja. Ulaz je zato namjerno u OBRNUTOM poretku od FFD prioriteta.
    /// </summary>
    [Fact]
    public void IzlazniRedoslijed_JeORIGINALNI_NeFfd()
    {
        // Rastuće po veličini = točno obrnuto od FFD (maxSide ↓).
        var input = Ulaz(
            Lim(400, 300), Rot0,
            (new Dio(20, 10), 0.0),
            (new Dio(60, 30), 0.0),
            (new Dio(120, 40), 0.0));

        var ocekivani = input.Placements.Select(p => p.Id).ToList();

        var rezultat = Strategija().Arrange(input);

        rezultat.Outcome.ShouldBe(SheetArrangeOutcome.Success);
        rezultat.Placements.Select(p => p.Id).ShouldBe(
            ocekivani,
            "raspoređivanje ne smije tiho prekrojiti redoslijed rezanja");
    }

    [Fact]
    public void PoljaIzvanDopustenih_OstajuNetaknuta()
    {
        var input = Ulaz(Lim(300, 200), Rot0, (new Dio(40, 30), 0.0));
        var prije = input.Placements[0];

        var poslije = Strategija().Arrange(input).Placements[0];

        poslije.Id.ShouldBe(prije.Id);
        poslije.PartId.ShouldBe(prije.PartId);
        poslije.SheetId.ShouldBe(prije.SheetId);
        poslije.Status.ShouldBe(prije.Status);
        poslije.LockedByUser.ShouldBe(prije.LockedByUser);
    }

    // ---- Ugovor: geometrija -------------------------------------------------------------------------

    /// <summary>
    /// §6 ugovora: <c>Position = željeniKut − OrientedBounds.Min</c>. Provjerava se posredno i
    /// najstrože — gabarit u koordinatama lima mora se poklopiti s onim što izvedba tvrdi.
    /// </summary>
    [Fact]
    public void Position_JeIzvedenIzOrientedBoundsMin()
    {
        var input = Ulaz(Lim(300, 200), Rot0, (new Dio(40, 30), 0.0));

        var p = Strategija().Arrange(input).Placements[0];
        var lokalni = input.OrientedBounds[new SheetArrangeOrientationKey(p.Id, p.RotationDegrees)];

        // Prvi komad u prvom redu ide u donji lijevi kut korisne plohe.
        var kut = new Point2(input.UsableSheetBounds.MinX, input.UsableSheetBounds.MinY);

        p.Position.X.ShouldBe(kut.X - lokalni.MinX, 1e-9);
        p.Position.Y.ShouldBe(kut.Y - lokalni.MinY, 1e-9);
    }

    [Fact]
    public void SviKomadi_OstajuUnutarUsableSheetBounds()
    {
        var input = Ulaz(
            Lim(200, 150), Rot0,
            (new Dio(80, 40), 0.0), (new Dio(80, 40), 0.0), (new Dio(80, 40), 0.0), (new Dio(80, 40), 0.0));

        var rezultat = Strategija().Arrange(input);
        rezultat.Outcome.ShouldBe(SheetArrangeOutcome.Success);

        foreach (var box in Okviri(input, rezultat))
        {
            input.UsableSheetBounds.Contains(box).ShouldBeTrue(
                FormattableString.Invariant($"komad izvan korisne plohe: {box.MinX}..{box.MaxX} × {box.MinY}..{box.MaxY}"));
        }
    }

    [Fact]
    public void MedjusobniRazmak_ZadovoljavaEuklidskuFormulu()
    {
        var input = Ulaz(
            Lim(200, 150), Rot0,
            (new Dio(60, 40), 0.0), (new Dio(60, 40), 0.0), (new Dio(60, 25), 0.0), (new Dio(30, 30), 0.0));

        var rezultat = Strategija().Arrange(input);
        rezultat.Outcome.ShouldBe(SheetArrangeOutcome.Success);

        var okviri = Okviri(input, rezultat).ToList();
        for (var i = 0; i < okviri.Count; i++)
        {
            for (var j = i + 1; j < okviri.Count; j++)
            {
                Udaljenost(okviri[i], okviri[j]).ShouldBeGreaterThanOrEqualTo(
                    Spacing - 1e-9,
                    FormattableString.Invariant($"okviri {i} i {j} su bliže od {Spacing} mm"));
            }
        }
    }

    /// <summary>
    /// Novi red ide iznad SVEGA postavljenog, ne samo iznad zadnjeg komada. Lim je namjerno uzak, pa
    /// se red mora prelomiti, a visine su različite — upravo slučaj u kojem se redovi preklapaju ako
    /// se gleda samo zadnji.
    /// </summary>
    [Fact]
    public void RazliciteVisine_NoviRedIznadSvihPostavljenih()
    {
        var input = Ulaz(
            Lim(150, 300), Rot0,
            (new Dio(60, 80), 0.0), (new Dio(60, 10), 0.0), (new Dio(60, 70), 0.0), (new Dio(60, 20), 0.0));

        var rezultat = Strategija().Arrange(input);
        rezultat.Outcome.ShouldBe(SheetArrangeOutcome.Success);

        var okviri = Okviri(input, rezultat).ToList();
        for (var i = 0; i < okviri.Count; i++)
        {
            for (var j = i + 1; j < okviri.Count; j++)
            {
                Udaljenost(okviri[i], okviri[j]).ShouldBeGreaterThanOrEqualTo(Spacing - 1e-9);
            }
        }
    }

    // ---- Ugovor: rotacije ---------------------------------------------------------------------------

    [Fact]
    public void Rotacija_SamoIzDopustenogSkupa_IakoJePostojeca180()
    {
        // Zatečeno stanje je 180°, profil dopušta samo 0 i 90 → 180 ne smije preživjeti.
        var input = Ulaz(Lim(300, 200), Rot0Then90, (new Dio(40, 30), 180.0));

        var rezultat = Strategija().Arrange(input);

        rezultat.Outcome.ShouldBe(SheetArrangeOutcome.Success);
        Rot0Then90.ShouldContain(rezultat.Placements[0].RotationDegrees);
    }

    [Fact]
    public void Rotacije_SeIspitujuTOCNOredomIzProfila()
    {
        // Komad stane i nezakrenut i zakrenut; odlučuje isključivo poredak u profilu.
        var prvi = Ulaz(Lim(300, 200), Rot0Then90, (new Dio(40, 30), 0.0));
        var drugi = Ulaz(Lim(300, 200), Rot90Then0, (new Dio(40, 30), 0.0));

        Strategija().Arrange(prvi).Placements[0].RotationDegrees.ShouldBe(0.0);
        Strategija().Arrange(drugi).Placements[0].RotationDegrees.ShouldBe(90.0);
    }

    // ---- Ugovor: determinizam -----------------------------------------------------------------------

    [Fact]
    public void FfdRazlaz_JeDeterministickiPoPlacementId()
    {
        // Dva identična komada: razlikuju se SAMO po Id-u, pa poredak slaganja odlučuje tie-break.
        var maliId = new Guid("11111111-1111-1111-1111-111111111111");
        var velikiId = new Guid("22222222-2222-2222-2222-222222222222");

        var a = Ulaz(Lim(300, 100), Rot0, (new Dio(40, 30), 0.0, maliId), (new Dio(40, 30), 0.0, velikiId));
        var b = Ulaz(Lim(300, 100), Rot0, (new Dio(40, 30), 0.0, velikiId), (new Dio(40, 30), 0.0, maliId));

        var izA = Strategija().Arrange(a).Placements.ToDictionary(p => p.Id, p => p.Position);
        var izB = Strategija().Arrange(b).Placements.ToDictionary(p => p.Id, p => p.Position);

        // Isti komad dobiva isto mjesto bez obzira na poredak u ulaznoj listi.
        izA[maliId].ShouldBe(izB[maliId]);
        izA[velikiId].ShouldBe(izB[velikiId]);
        izA[maliId].ShouldNotBe(izA[velikiId]);
    }

    [Fact]
    public void DvaPokretanja_DajuIdenticanRezultat()
    {
        var input = Ulaz(Lim(200, 150), Rot0Then90, (new Dio(60, 40), 0.0), (new Dio(30, 70), 0.0), (new Dio(50, 50), 0.0));

        var prvi = Strategija().Arrange(input);
        var drugi = Strategija().Arrange(input);

        prvi.Outcome.ShouldBe(drugi.Outcome);
        prvi.Placements.Select(p => (p.Id, p.Position, p.RotationDegrees))
            .ShouldBe(drugi.Placements.Select(p => (p.Id, p.Position, p.RotationDegrees)));
    }

    // ---- N5.11 M1: fiksni komadi ---------------------------------------------------------------------

    /// <summary>Ulaz + jedan FIKSNI komad pod 0°, s donjim lijevim kutom okvira u <paramref name="kut"/>.</summary>
    private static SheetArrangeInput SFiksnim(SheetArrangeInput ulaz, Dio dio, Point2 kut, double rotacija = 0.0, MirrorMode zrcaljenje = MirrorMode.None, Guid? id = null)
    {
        var lokalni = Lokalni(dio, rotacija);
        var fiksni = new Placement
        {
            Id = id ?? Guid.NewGuid(),
            PartId = Guid.NewGuid(),
            SheetId = Guid.NewGuid(),
            Position = new Point2(kut.X - lokalni.MinX, kut.Y - lokalni.MinY),
            RotationDegrees = rotacija,
            Mirror = zrcaljenje,
        };

        var okviri = new Dictionary<SheetArrangeOrientationKey, Aabb>(ulaz.OrientedBounds)
        {
            [new SheetArrangeOrientationKey(fiksni.Id, rotacija)] = lokalni,
        };

        return ulaz with { Fixed = [.. ulaz.Fixed, fiksni], OrientedBounds = okviri };
    }

    private static Aabb OkvirFiksnog(SheetArrangeInput ulaz, Placement f)
    {
        var l = ulaz.OrientedBounds[new SheetArrangeOrientationKey(f.Id, f.RotationDegrees)];
        return new Aabb(l.MinX + f.Position.X, l.MinY + f.Position.Y, l.MaxX + f.Position.X, l.MaxY + f.Position.Y);
    }

    /// <summary>N5.11: kandidati se slažu oko fiksnog — ne preklapaju ga (razmak), ostaju u plohi; fiksni se ne vraća.</summary>
    [Fact]
    public void Fiksni_KandidatiGaObilaze_FiksniSeNeVraca()
    {
        var ulaz = SFiksnim(
            Ulaz(Lim(300, 200), Rot0, (new Dio(40, 30), 0.0), (new Dio(40, 30), 0.0), (new Dio(40, 30), 0.0)),
            new Dio(100, 100), new Point2(0, 0));

        var rezultat = Strategija().Arrange(ulaz);

        rezultat.Outcome.ShouldBe(SheetArrangeOutcome.Success);
        rezultat.Placements.Select(p => p.Id).ShouldBe(ulaz.Placements.Select(p => p.Id), "samo kandidati, ulaznim poretkom");
        var fiksni = OkvirFiksnog(ulaz, ulaz.Fixed[0]);
        foreach (var okvir in Okviri(ulaz, rezultat))
        {
            Udaljenost(okvir, fiksni).ShouldBeGreaterThanOrEqualTo(Spacing - 1e-9);
            Lim(300, 200).Contains(okvir).ShouldBeTrue();
        }
    }

    /// <summary>N5.11: u tekućem redu zauzeto se preskače udesno — na desni rub fiksnog + razmak.</summary>
    [Fact]
    public void Fiksni_UTekucemRedu_PreskaceUdesno()
    {
        var ulaz = SFiksnim(
            Ulaz(Lim(300, 200), Rot0, (new Dio(40, 30), 0.0), (new Dio(40, 30), 0.0)),
            new Dio(50, 50), new Point2(60, 0));

        var rezultat = Strategija().Arrange(ulaz);

        rezultat.Outcome.ShouldBe(SheetArrangeOutcome.Success);
        Okviri(ulaz, rezultat).Select(o => (o.MinX, o.MinY)).OrderBy(t => t.MinX)
            .ShouldBe(new[] { (0.0, 0.0), (115.0, 0.0) });
    }

    /// <summary>N5.11: novi red nastaje iznad komada koji SIJEKU tekući red, ne iznad svega na limu.</summary>
    [Fact]
    public void Fiksni_NoviRedIznadPresijecajucih_NeIznadSvih()
    {
        var ulaz = SFiksnim(
            SFiksnim(Ulaz(Lim(200, 300), Rot0, (new Dio(100, 40), 0.0)), new Dio(150, 50), new Point2(0, 0)),
            new Dio(30, 30), new Point2(0, 250));

        var rezultat = Strategija().Arrange(ulaz);

        rezultat.Outcome.ShouldBe(SheetArrangeOutcome.Success);
        var okvir = Okviri(ulaz, rezultat).Single();
        okvir.MinX.ShouldBe(0.0, 1e-9);
        okvir.MinY.ShouldBe(55.0, 1e-9, "iznad širokog fiksnog (50 + razmak), ne iznad visokog na 250");
    }

    // ---- N5.12 R1: novi red na najnižoj stepenici (docs/design/N5-12-ANALIZA-ZAKLJUCANE-PREPREKE.md) -------------

    /// <summary>
    /// P1: zaključana PREČKA preko cijele visine. Red 1 ide s obje strane prečke (5 komada); red 2 mora krenuti iznad
    /// komada reda 1, ne iznad prečke. Prije R1: „ne stane" iako stanu dva reda po 5.
    /// </summary>
    [Fact]
    public void P1_PreckaPrekoCijeleVisine_SviKomadiStanu()
    {
        var komadi = Enumerable.Range(0, 10).Select(_ => (new Dio(150, 150), 0.0)).ToArray();
        var ulaz = SFiksnim(Ulaz(Lim(980, 580), Rot0, komadi), new Dio(100, 580), new Point2(390, 0));

        var rezultat = Strategija().Arrange(ulaz);

        rezultat.Outcome.ShouldBe(SheetArrangeOutcome.Success);
        var okviri = Okviri(ulaz, rezultat).ToList();
        okviri.Count.ShouldBe(10);
        // Dva reda: 0 i iznad reda 1 (150 + razmak). Pojedinačno — Shouldly za double nema preopterećenje s porukom.
        var razine = okviri.Select(o => o.MinY).Distinct().Order().ToList();
        razine.Count.ShouldBe(2);
        razine[0].ShouldBe(0.0, 1e-9);
        razine[1].ShouldBe(155.0, 1e-9);
        var precka = OkvirFiksnog(ulaz, ulaz.Fixed[0]);
        foreach (var okvir in okviri)
        {
            Udaljenost(okvir, precka).ShouldBeGreaterThanOrEqualTo(Spacing - 1e-9);
            Lim(980, 580).Contains(okvir).ShouldBeTrue();
        }

        okviri.Count(o => o.MaxX <= 390).ShouldBeGreaterThan(0, "lijevo od prečke");
        okviri.Count(o => o.MinX >= 490).ShouldBeGreaterThan(0, "desno od prečke");
    }

    /// <summary>
    /// P2: zaključani BLOK usred lima, viši od reda. Nakon reda koji siječe blok sljedeći red ide na najnižu stepenicu
    /// (vrh tog reda + razmak) i puni traku POKRAJ bloka — ne skače na vrh bloka.
    /// </summary>
    [Fact]
    public void P2_BlokUsredLima_TrakaPokrajBlokaSePuni()
    {
        var komadi = Enumerable.Range(0, 40).Select(_ => (new Dio(100, 100), 0.0)).ToArray();
        var ulaz = SFiksnim(Ulaz(Lim(1000, 1000), Rot0, komadi), new Dio(300, 300), new Point2(350, 350));

        var rezultat = Strategija().Arrange(ulaz);

        rezultat.Outcome.ShouldBe(SheetArrangeOutcome.Success);
        var okviri = Okviri(ulaz, rezultat).ToList();
        var blok = OkvirFiksnog(ulaz, ulaz.Fixed[0]);
        okviri.ShouldAllBe(o => Udaljenost(o, blok) >= Spacing - 1e-9);

        // Traka pokraj bloka: komad čiji je cijeli raspon visine unutar visine bloka i koji počinje iznad reda koji
        // siječe donji rub bloka (red na y = 315 → sljedeća stepenica 420).
        okviri.Count(o => o.MinY >= 420.0 - 1e-9 && o.MaxY <= blok.MaxY && (o.MaxX <= blok.MinX || o.MinX >= blok.MaxX))
            .ShouldBeGreaterThan(0, "traka pokraj bloka se puni");
    }

    // ---- N5.13 R1b: s fiksnima svaki kandidat traži od dna po razinama (docs/design/N5-13-ANALIZA-R1B.md) ---------

    /// <summary>C: očekivane pozicije (MinX, MinY) četiriju komada, sortirano.</summary>
    private static readonly (double, double)[] OcekivanoC = [(0.0, 0.0), (0.0, 105.0), (305.0, 0.0), (305.0, 105.0)];

    /// <summary>
    /// A: prečka 100 × 400 od dna + preširok komad (mora iznad prečke) + 8 malih. Mali ponovno koriste zonu UZ prečku
    /// koju kursor (R1) više ne doseže — prije R1b svih 8 je završilo iznad prečke.
    /// </summary>
    [Fact]
    public void R1b_A_MaliPunePrazninuUzPrecku()
    {
        var komadi = new List<(Dio, double)> { (new Dio(600, 150), 0.0) };
        komadi.AddRange(Enumerable.Range(0, 8).Select(_ => (new Dio(100, 100), 0.0)));
        var ulaz = SFiksnim(Ulaz(Lim(980, 580), Rot0, [.. komadi]), new Dio(100, 400), new Point2(390, 0));

        var rezultat = Strategija().Arrange(ulaz);

        rezultat.Outcome.ShouldBe(SheetArrangeOutcome.Success);
        var okviri = Okviri(ulaz, rezultat).ToList();
        var siroki = okviri.Single(o => o.Width > 500);
        siroki.MinX.ShouldBe(0.0, 1e-9);
        siroki.MinY.ShouldBe(405.0, 1e-9, "iznad prečke (400 + razmak) — uz nju ne stane ni lijevo ni desno");
        okviri.Where(o => o.Width < 500).ShouldAllBe(o => o.MaxY <= 400.0 + 1e-9, "svi mali uz prečku, ne iznad nje");
    }

    /// <summary>
    /// B (FUNKCIONALNI dokaz): dvije prepreke različitih visina + širok komad iznad više prepreke + 12 malih. Uz R1 je
    /// kursor ostao gore i javio lažni „ne stane"; R1b mora složiti svih 12, i to i u prostor IZMEĐU prepreka.
    /// </summary>
    [Fact]
    public void R1b_B_DvijePrepreke_NemaLaznogNeStane()
    {
        var komadi = new List<(Dio, double)> { (new Dio(700, 100), 0.0) };
        komadi.AddRange(Enumerable.Range(0, 12).Select(_ => (new Dio(90, 90), 0.0)));
        var ulaz = SFiksnim(
            SFiksnim(Ulaz(Lim(1000, 600), Rot0, [.. komadi]), new Dio(100, 200), new Point2(300, 0)),
            new Dio(100, 450), new Point2(600, 0));

        var rezultat = Strategija().Arrange(ulaz);

        rezultat.Outcome.ShouldBe(SheetArrangeOutcome.Success);
        var okviri = Okviri(ulaz, rezultat).ToList();
        okviri.Count.ShouldBe(13);
        okviri.Count(o => o.Width < 100 && o.MinX >= 405.0 - 1e-9 && o.MaxX <= 595.0 + 1e-9)
            .ShouldBeGreaterThanOrEqualTo(2, "prostor između prepreka je iskorišten");
        foreach (var fiksni in ulaz.Fixed.Select(f => OkvirFiksnog(ulaz, f)))
        {
            okviri.ShouldAllBe(o => Udaljenost(o, fiksni) >= Spacing - 1e-9);
        }
    }

    /// <summary>
    /// C (NAMJERNA promjena Row-a s fiksnima, odluka korisnika): prepreka nevažna za raspored. Kasniji manji komadi
    /// ulaze u prazninu na kraju ranijeg reda — najviši MaxY 205 umjesto 310 (R1). Valjano i niže.
    /// </summary>
    [Fact]
    public void R1b_C_NevaznaPrepreka_NizeIValjano()
    {
        var ulaz = SFiksnim(
            Ulaz(Lim(500, 500), Rot0,
                (new Dio(300, 100), 0.0), (new Dio(300, 100), 0.0), (new Dio(150, 100), 0.0), (new Dio(150, 100), 0.0)),
            new Dio(50, 50), new Point2(450, 450));

        var rezultat = Strategija().Arrange(ulaz);

        rezultat.Outcome.ShouldBe(SheetArrangeOutcome.Success);
        var okviri = Okviri(ulaz, rezultat).ToList();
        okviri.Select(o => (o.MinX, o.MinY)).Order().ShouldBe(OcekivanoC);
        okviri.Max(o => o.MaxY).ShouldBe(205.0, 1e-9);
    }

    /// <summary>R1b: fiksni se ne vraćaju i ne pomiču; rezultat u ULAZNOM poretku kandidata (isti Id-jevi).</summary>
    [Fact]
    public void R1b_RedoslijedIIdentitetiNepromijenjeni()
    {
        var komadi = new List<(Dio, double)> { (new Dio(600, 150), 0.0) };
        komadi.AddRange(Enumerable.Range(0, 8).Select(_ => (new Dio(100, 100), 0.0)));
        var ulaz = SFiksnim(Ulaz(Lim(980, 580), Rot0, [.. komadi]), new Dio(100, 400), new Point2(390, 0));

        var rezultat = Strategija().Arrange(ulaz);

        rezultat.Placements.Select(p => p.Id).ShouldBe(ulaz.Placements.Select(p => p.Id));
        rezultat.Placements.ShouldAllBe(p => p.Id != ulaz.Fixed[0].Id);
    }

    /// <summary>
    /// R1b MJERENJE (informativno, bez praga): 400 kvadrata + 1 fiksni, vrijeme Row rasporeda. Zapisuje
    /// <c>artifacts/nfp-spike/N5-13-R1B-VRIJEME.md</c>.
    /// </summary>
    [Fact]
    [Trait("Kategorija", "Mjerenje")]
    public void R1b_Mjerenje_400Kvadrata()
    {
        var komadi = Enumerable.Range(0, 400).Select(_ => (new Dio(100, 100), 0.0)).ToArray();
        var ulaz = SFiksnim(Ulaz(Lim(3000, 3000), Rot0, komadi), new Dio(100, 2000), new Point2(1450, 0));
        var bezFiksnih = Ulaz(Lim(3000, 3000), Rot0, komadi);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var s = Strategija().Arrange(ulaz);
        var msS = sw.Elapsed.TotalMilliseconds;
        sw.Restart();
        var b = Strategija().Arrange(bezFiksnih);
        var msB = sw.Elapsed.TotalMilliseconds;

        var korijen = new DirectoryInfo(AppContext.BaseDirectory);
        while (korijen is not null && !File.Exists(Path.Combine(korijen.FullName, "Inostvor.sln")))
        {
            korijen = korijen.Parent;
        }

        korijen.ShouldNotBeNull("korijen repozitorija nije pronađen");
        var dir = Path.Combine(korijen.FullName, "artifacts", "nfp-spike");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "N5-13-R1B-VRIJEME.md"), FormattableString.Invariant(
            $"# N5.13 R1b — vrijeme Row rasporeda (informativno)\n\n| slučaj | ishod | vrijeme [ms] |\n|---|---|---|\n| 400 × 100 × 100 + prečka 100 × 2000 (R1b, razine) | {s.Outcome} | {msS:0.0} |\n| 400 × 100 × 100 bez fiksnih (kursor, nepromijenjen) | {b.Outcome} | {msB:0.0} |\n"));
    }

    /// <summary>N5.11: oko fiksnih nema mjesta → CannotArrangeAll (sve ili ništa).</summary>
    [Fact]
    public void Fiksni_NemaMjesta_CannotArrangeAll()
    {
        var ulaz = SFiksnim(Ulaz(Lim(300, 200), Rot0, (new Dio(40, 30), 0.0)), new Dio(300, 200), new Point2(0, 0));

        var rezultat = Strategija().Arrange(ulaz);

        rezultat.Outcome.ShouldBe(SheetArrangeOutcome.CannotArrangeAll);
        rezultat.Placements.ShouldBeEmpty();
    }

    /// <summary>
    /// N5.11 (SVJESNO PROMIJENJENO u M2, kategorija A): zrcaljen fiksni i fiksni pod kutom izvan dopuštenih više NISU
    /// greška (M2 — stvarna orijentacija). Greška ostaju: kut koji nije višekratnik 90° i fiksni koji je ujedno kandidat.
    /// </summary>
    [Fact]
    public void Fiksni_IzvanUgovora_Baca()
    {
        var osnova = Ulaz(Lim(300, 200), Rot0, (new Dio(40, 30), 0.0));

        Should.Throw<InvalidOperationException>(
            () => Strategija().Arrange(SFiksnim(osnova, new Dio(50, 50), new Point2(100, 0), rotacija: 45.0)));
        Should.Throw<InvalidOperationException>(
            () => Strategija().Arrange(SFiksnim(osnova, new Dio(50, 50), new Point2(100, 0), id: osnova.Placements[0].Id)));
    }

    /// <summary>N5.11 M2: zrcaljen fiksni pod kutom koji kandidatima nije dopušten je valjana prepreka (Row radi s okvirom).</summary>
    [Fact]
    public void Fiksni_ZrcaljenIPodNedopustenimKutom_Prihvacen()
    {
        var ulaz = SFiksnim(
            Ulaz(Lim(300, 200), Rot0, (new Dio(40, 30), 0.0), (new Dio(40, 30), 0.0)),
            new Dio(50, 80), new Point2(0, 0), rotacija: 90.0, zrcaljenje: MirrorMode.Horizontal);

        var rezultat = Strategija().Arrange(ulaz);

        rezultat.Outcome.ShouldBe(SheetArrangeOutcome.Success);
        var fiksni = OkvirFiksnog(ulaz, ulaz.Fixed[0]);
        foreach (var okvir in Okviri(ulaz, rezultat))
        {
            Udaljenost(okvir, fiksni).ShouldBeGreaterThanOrEqualTo(Spacing - 1e-9);
        }
    }

    // ---- Graditelji ---------------------------------------------------------------------------------

    private readonly record struct Dio(double Sirina, double Visina);

    private static Aabb Lim(double w, double h) => new(0.0, 0.0, w, h);

    /// <summary>Lokalni gabarit uz <c>Position = 0</c>; 90° zamjenjuje stranice i ima drugi pomak.</summary>
    private static Aabb Lokalni(Dio dio, double rotacija)
        => rotacija == 0.0 || rotacija == 180.0
            ? new Aabb(Min0X, Min0Y, Min0X + dio.Sirina, Min0Y + dio.Visina)
            : new Aabb(Min90X, Min90Y, Min90X + dio.Visina, Min90Y + dio.Sirina);

    private static SheetArrangeInput Ulaz(
        Aabb korisnaPloha,
        double[] rotacije,
        params (Dio Dio, double Rotacija, Guid? Id)[] komadi)
    {
        var sheetId = Guid.NewGuid();
        var placements = new List<Placement>(komadi.Length);
        var bounds = new Dictionary<SheetArrangeOrientationKey, Aabb>();
        var partIdPoDiju = new Dictionary<Dio, Guid>();   // jednaki Dio = kopije ISTOG dijela (isti PartId, različiti Id)

        foreach (var (dio, rotacija, id) in komadi)
        {
            if (!partIdPoDiju.TryGetValue(dio, out var partId))
            {
                partId = Guid.NewGuid();
                partIdPoDiju[dio] = partId;
            }

            var placement = new Placement
            {
                Id = id ?? Guid.NewGuid(),
                PartId = partId,
                SheetId = sheetId,
                Position = new Point2(0.0, 0.0),
                RotationDegrees = rotacija,
                Mirror = MirrorMode.None,
                BoundingBox = new Aabb(0.0, 0.0, 1.0, 1.0),
                Status = PlacementStatus.Placed,
            };

            placements.Add(placement);

            // Ugovor: unos za SVAKU dopuštenu rotaciju. Zatečena rotacija nije nužno dopuštena, pa se
            // NE dodaje — inače test ne bi hvatao normalizaciju na dopušteni skup.
            foreach (var r in rotacije)
            {
                bounds[new SheetArrangeOrientationKey(placement.Id, r)] = Lokalni(dio, r);
            }
        }

        return new SheetArrangeInput
        {
            UsableSheetBounds = korisnaPloha,
            SpacingBetweenPartsMm = Spacing,
            AllowedRotationsDegrees = rotacije,
            Placements = placements,
            OrientedBounds = bounds,
        };
    }

    private static SheetArrangeInput Ulaz(
        Aabb korisnaPloha,
        double[] rotacije,
        params (Dio Dio, double Rotacija)[] komadi)
        => Ulaz(korisnaPloha, rotacije, [.. komadi.Select(k => (k.Dio, k.Rotacija, (Guid?)null))]);

    /// <summary>Gabarit u koordinatama lima = lokalni gabarit + <c>Position</c>.</summary>
    private static IEnumerable<Aabb> Okviri(SheetArrangeInput input, SheetArrangeResult rezultat)
    {
        foreach (var p in rezultat.Placements)
        {
            var lokalni = input.OrientedBounds[new SheetArrangeOrientationKey(p.Id, p.RotationDegrees)];
            yield return new Aabb(
                lokalni.MinX + p.Position.X,
                lokalni.MinY + p.Position.Y,
                lokalni.MaxX + p.Position.X,
                lokalni.MaxY + p.Position.Y);
        }
    }

    /// <summary>Euklidska udaljenost između dva osno poravnana okvira (0 kad se preklapaju).</summary>
    private static double Udaljenost(Aabb a, Aabb b)
    {
        var gapX = Math.Max(a.MinX - b.MaxX, b.MinX - a.MaxX);
        var gapY = Math.Max(a.MinY - b.MaxY, b.MinY - a.MaxY);
        var dx = Math.Max(gapX, 0.0);
        var dy = Math.Max(gapY, 0.0);
        return Math.Sqrt((dx * dx) + (dy * dy));
    }
}
