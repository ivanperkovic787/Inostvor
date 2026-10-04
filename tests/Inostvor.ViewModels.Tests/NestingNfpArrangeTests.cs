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
/// N5.4 korak 4.3 — VM tok za NFP raspoređivač: DI, plan, faze, napredak, zastarjelost geometrije (2a),
/// sinkroni put (S3) i privremeni S7 mehanizam. N5.10: VM predaje izvor NFP-ova na zahtjev (ne pripremljeni
/// skup); napredak je komad k / N; prekid tijekom pretrage je stvaran.
///
/// <para>Stvarna NFP pretraga NE postoji (korak 4.4). Testna NFP strategija provjerava ugovor
/// (<see cref="NfpArrangeContract"/>) i rezultat daje PRAVI gabaritni raspoređivač, pa uspješan slučaj
/// prolazi isti commit kao u produkciji. Producent je stvaran, nad lažnom geometrijom i kolizijom.</para>
/// </summary>
public sealed class NestingNfpArrangeTests
{
    private static readonly MachineProfile Plazma =
        new() { Name = "Plazma", PostProcessorId = "inostvor.post.uccnc" };

    private static readonly TimeSpan Rok = TimeSpan.FromSeconds(10);

    // ---- 1. Sinkroni put (S3) ------------------------------------------------------------------------

    [Fact]
    public void SinkroniPut_NfpStrategija_Baca()
    {
        using var strategija = new NfpStrategija();
        var (_, nesting, _) = Build(strategija);

        Should.Throw<InvalidOperationException>(() => nesting.ArrangeOpenSheet());
        strategija.Poziva.ShouldBe(0);
    }

    // ---- 2. Uspjeh ------------------------------------------------------------------------------------

    /// <summary>
    /// SVJESNO PROMIJENJENO (N5.10, kategorija A): VM predaje IZVOR NFP-ova, ne pripremljeni skup. Unaprijed se ne
    /// računa NIJEDAN par (prije: 4 = 2 varijante²); testna strategija ne traži parove, pa ih je 0. Izvor nosi razmak
    /// plana (tolerancija se provjerava u <c>CreateProvider</c>, Core test). Jedan commit.
    /// </summary>
    [Fact]
    public async Task NfpUspjeh_JedanArrangeSIzvorom_JedanCommit()
    {
        using var strategija = new NfpStrategija();
        var (job, nesting, kolizija) = Build(strategija);
        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        (await nesting.ArrangeOpenSheetAsync(CancellationToken.None).WaitAsync(Rok))
            .ShouldBe(SheetArrangeOperationOutcome.Success);

        strategija.Poziva.ShouldBe(1);
        strategija.ZadnjiIzvor!.SpacingMm.ShouldBe(job.NestingProfile.SpacingBetweenParts);
        kolizija.Poziva.ShouldBe(0, "N5.10: ništa se ne računa unaprijed");
        promjena.ShouldBe(1);
        nesting.IsArranging.ShouldBeFalse();
    }

    /// <summary>N6.0: NFP izvor nosi razmak LIMA — ručno promijenjen razmak lima, ne profil posla.</summary>
    [Fact]
    public async Task Nfp_IzvorNosiRazmakLima()
    {
        using var strategija = new NfpStrategija();
        var (job, nesting, _) = Build(strategija);
        nesting.SetOpenSheetSpacing(nesting.OpenSheet!.EdgeMarginMm, 7.0);
        job.NestingProfile.SpacingBetweenParts.ShouldNotBe(7.0, "preduvjet: lim i profil se razlikuju");

        (await nesting.ArrangeOpenSheetAsync(CancellationToken.None).WaitAsync(Rok))
            .ShouldBe(SheetArrangeOperationOutcome.Success);

        strategija.ZadnjiIzvor!.SpacingMm.ShouldBe(7.0);
    }

    // ---- N5.11 M3: zrcaljeni kandidat i zaključani komad na NFP putu --------------------------------------

    /// <summary>
    /// N5.11 M3 (odluka a): zrcaljeni NEzaključani komad zadržava zrcaljenje; VM traži njegovu zrcaljenu varijantu pod
    /// SVAKIM dopuštenim kutom, pa ugovor (<see cref="NfpArrangeContract"/>, koji testna strategija zove) prolazi. Prije M3
    /// bi pretraga koristila nezrcaljeni obris.
    /// </summary>
    [Fact]
    public async Task ZrcaljeniKandidat_IzvorImaZrcaljeneVarijante_Success()
    {
        using var strategija = new NfpStrategija();
        var (job, nesting, _) = Build(strategija);
        Promijeni(job, nesting, 0, p => p with { Mirror = MirrorMode.Horizontal });

        (await nesting.ArrangeOpenSheetAsync(CancellationToken.None).WaitAsync(Rok))
            .ShouldBe(SheetArrangeOperationOutcome.Success);

        var dio = nesting.OpenSheet!.Placements[0].PartId;
        var izvor = strategija.ZadnjiIzvor!;
        foreach (var kut in izvor.Rotations)
        {
            izvor.Variants.ShouldContain(new NfpVariantKey(dio, kut) { Mirror = MirrorMode.Horizontal });
        }

        nesting.OpenSheet!.Placements[0].Mirror.ShouldBe(MirrorMode.Horizontal, "zrcaljenje se ne gubi");
    }

    /// <summary>
    /// N5.11 M3: zaključani komad pod 180° i zrcaljen ulazi kao FIKSNI u stvarnoj orijentaciji — izvor ima njegovu
    /// varijantu, raspoređivač dobiva samo nezaključane kao kandidate, a zaključani ostaje netaknut.
    /// </summary>
    [Fact]
    public async Task ZakljucaniZrcaljen180_FiksniUStvarnojOrijentaciji()
    {
        using var strategija = new NfpStrategija();
        var (job, nesting, _) = Build(strategija);

        // Kvadrat (40..140) pod V-zrcaljenjem + 180° → x (−140..−40), y (40..140); pomak (700, 500) ga drži na limu.
        Promijeni(job, nesting, 0, p => p with
        {
            Position = new Point2(700.0, 500.0), RotationDegrees = 180.0, Mirror = MirrorMode.Vertical, LockedByUser = true,
        });
        var zakljucani = nesting.OpenSheet!.Placements[0];

        (await nesting.ArrangeOpenSheetAsync(CancellationToken.None).WaitAsync(Rok))
            .ShouldBe(SheetArrangeOperationOutcome.Success);

        strategija.ZadnjiIzvor!.Variants
            .ShouldContain(new NfpVariantKey(zakljucani.PartId, 180.0) { Mirror = MirrorMode.Vertical });
        nesting.OpenSheet!.Placements[0].ShouldBe(zakljucani);
        nesting.OpenSheetPlacements.ShouldAllBe(p => !p.HasProblem);
    }

    /// <summary>
    /// N5.11 M3: neispravan zaključani (izvan lima) zaustavlja operaciju PRIJE ikakvog rada — nema pripreme varijanti,
    /// pretrage, izmjene ni koraka povijesti; naredba ne ostaje „u tijeku".
    /// </summary>
    [Fact]
    public async Task ZakljucaniIzvanLima_InvalidFixedPlacement_BezPretrage()
    {
        using var strategija = new NfpStrategija();
        var (job, nesting, kolizija) = Build(strategija);
        Promijeni(job, nesting, 1, p => p with { Position = new Point2(9000.0, 0.0), LockedByUser = true });
        var prije = Polozaji(nesting);
        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        (await nesting.ArrangeOpenSheetAsync(CancellationToken.None).WaitAsync(Rok))
            .ShouldBe(SheetArrangeOperationOutcome.InvalidFixedPlacement);

        strategija.Poziva.ShouldBe(0);
        kolizija.Poziva.ShouldBe(0);
        Polozaji(nesting).ShouldBe(prije);
        promjena.ShouldBe(0);
        nesting.IsArranging.ShouldBeFalse();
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

    // ---- 3. Neriješen dio — S7 → InvalidGeometry -------------------------------------------------------

    /// <summary>
    /// SVJESNO PROMIJENJENO (N5.4 4.4c): privremena <c>NotSupportedException</c> zamijenjena je ishodom
    /// <see cref="SheetArrangeOperationOutcome.InvalidGeometry"/>. Ostale tvrdnje nepromijenjene: nema NFP
    /// parova, pretrage, izmjene rasporeda ni koraka povijesti.
    /// </summary>
    [Fact]
    public async Task NerijesenDio_InvalidGeometry_BezParovaBezPretrageBezIzmjene()
    {
        using var strategija = new NfpStrategija();
        var (job, nesting, kolizija) = Build(strategija, bezObrisa: true);
        var prije = Polozaji(nesting);
        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        (await nesting.ArrangeOpenSheetAsync(CancellationToken.None).WaitAsync(Rok))
            .ShouldBe(SheetArrangeOperationOutcome.InvalidGeometry);

        kolizija.Poziva.ShouldBe(0);
        strategija.Poziva.ShouldBe(0);
        promjena.ShouldBe(0);
        Polozaji(nesting).ShouldBe(prije);
        nesting.IsArranging.ShouldBeFalse();
        nesting.ArrangeStatus.ShouldContain("nema valjan vanjski obris");
    }

    /// <summary>
    /// Dio s VIŠE tijela ne završava u <c>InvalidGeometry</c>: dobiva okvirnu varijantu i raspored se
    /// normalno upisuje (S7: „ostaje na okviru — lošije, ali ispravno"). SVJESNO PROMIJENJENO (N5.10, A):
    /// parova unaprijed 4 → 0.
    /// </summary>
    [Fact]
    public async Task DioPoOkviru_NijeInvalidGeometry_NormalanCommit()
    {
        using var strategija = new NfpStrategija();
        var (job, nesting, kolizija) = Build(strategija, poOkviru: true);
        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        (await nesting.ArrangeOpenSheetAsync(CancellationToken.None).WaitAsync(Rok))
            .ShouldBe(SheetArrangeOperationOutcome.Success);

        strategija.Poziva.ShouldBe(1);
        kolizija.Poziva.ShouldBe(0);
        promjena.ShouldBe(1);
    }

    // ---- 4. Zastarjelost geometrije (2a) --------------------------------------------------------------

    /// <summary>Ponovna obrada dijela usred NFP rada daje nove konture → Stale, bez upisa.</summary>
    [Fact]
    public async Task NfpKonturePromijenjeneTijekomRada_Stale()
    {
        using var strategija = new NfpStrategija { Zadrzi = true };
        var (job, nesting, _) = Build(strategija);
        var prije = Polozaji(nesting);

        var zadatak = nesting.ArrangeOpenSheetAsync(CancellationToken.None);
        await strategija.Krenula.Task.WaitAsync(Rok);

        job.Reprocess();   // lažni procesor daje NOVU listu kontura
        strategija.Pusti();

        (await zadatak.WaitAsync(Rok)).ShouldBe(SheetArrangeOperationOutcome.Stale);
        nesting.ArrangeStatus.ShouldContain("Geometrija");
        Polozaji(nesting).ShouldBe(prije);
    }

    /// <summary>Ista zaštita vrijedi i za Row — 2a je invarijanta životnog ciklusa, ne NFP posebnost.</summary>
    [Fact]
    public async Task RowKonturePromijenjeneTijekomRada_Stale()
    {
        using var strategija = new ZadrzanaRow();
        var (job, nesting, _) = Build(strategija);
        var prije = Polozaji(nesting);

        var zadatak = nesting.ArrangeOpenSheetAsync(CancellationToken.None);
        await strategija.Krenula.Task.WaitAsync(Rok);

        job.Reprocess();
        strategija.Pusti();

        (await zadatak.WaitAsync(Rok)).ShouldBe(SheetArrangeOperationOutcome.Stale);
        nesting.ArrangeStatus.ShouldContain("Geometrija");
        Polozaji(nesting).ShouldBe(prije);
    }

    // ---- 5. Zakašnjeli napredak --------------------------------------------------------------------------

    /// <summary>
    /// Dispatcher koji poruke samo stavlja u red: sve izvještaje napretka i prijelaz faze primijeni tek NAKON
    /// terminalnog statusa. Zaštita generacije i faze mora ih sve odbaciti.
    /// </summary>
    [Fact]
    public async Task ZakasnjeliNapredak_NePrepisujeTerminalniStatus()
    {
        using var strategija = new NfpStrategija();
        var red = new RedDispatcher();
        var (_, nesting, _) = Build(strategija, dispatcher: red);

        (await nesting.ArrangeOpenSheetAsync(CancellationToken.None).WaitAsync(Rok))
            .ShouldBe(SheetArrangeOperationOutcome.Success);
        var terminalni = nesting.ArrangeStatus;
        red.Cekaju.ShouldBeGreaterThan(0, "preduvjet: postoje zakašnjele poruke");

        red.Isprazni();

        nesting.ArrangeStatus.ShouldBe(terminalni);
    }

    // ---- 6. Prekid tijekom parova -----------------------------------------------------------------------

    /// <summary>
    /// Prekid dok traje izračun prvog para: poruka „nakon trenutnog para", tekući par se dovrši, drugi ne krene.
    /// SVJESNO PROMIJENJENO (N5.10, A): par računa izvor NA ZAHTJEV pretrage, pa je pretraga pozvana
    /// (<c>strategija.Poziva</c> 0 → 1); prekid je stvaran (izvor baca prije drugog para), commita nema.
    /// </summary>
    [Fact]
    public async Task PrekidTijekomIzracunaPara_Cancelled_TekuciParSeDovrsi()
    {
        using var strategija = new NfpStrategija { TraziParove = true };
        using var cts = new CancellationTokenSource();
        var (job, nesting, kolizija) = Build(strategija, dispatcher: new SinkroniDispatcher(), zadrziKoliziju: true);
        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        var zadatak = nesting.ArrangeOpenSheetAsync(cts.Token);
        await kolizija.Krenula.Task.WaitAsync(Rok);

        await cts.CancelAsync();
        nesting.ArrangeStatus.ShouldBe("Prekidam nakon trenutnog para…");
        kolizija.Pusti();

        (await zadatak.WaitAsync(Rok)).ShouldBe(SheetArrangeOperationOutcome.Cancelled);
        kolizija.Poziva.ShouldBe(1);
        strategija.Poziva.ShouldBe(1);
        promjena.ShouldBe(0);
        nesting.IsArranging.ShouldBeFalse();
    }

    // ---- 6b. N5.10: napredak komad k / N i stvaran prekid pretrage --------------------------------------

    /// <summary>N5.10: tijekom pretrage status je „Raspoređivanje: komad k / N" (N = komada na limu).</summary>
    [Fact]
    public async Task NapredakPretrage_KomadKodN()
    {
        using var strategija = new NfpStrategija { Zadrzi = true };
        var (_, nesting, _) = Build(strategija, dispatcher: new SinkroniDispatcher());

        var zadatak = nesting.ArrangeOpenSheetAsync(CancellationToken.None);
        await strategija.Krenula.Task.WaitAsync(Rok);

        nesting.ArrangeStatus.ShouldBe("Raspoređivanje: komad 0 / 2");
        strategija.Pusti();

        (await zadatak.WaitAsync(Rok)).ShouldBe(SheetArrangeOperationOutcome.Success);
    }

    /// <summary>N5.10: prekid tijekom PRETRAGE je stvaran — pretraga baca na tokenu, ishod Cancelled, bez commita.</summary>
    [Fact]
    public async Task PrekidTijekomPretrage_Cancelled_BezCommita()
    {
        using var strategija = new NfpStrategija { Zadrzi = true };
        using var cts = new CancellationTokenSource();
        var (job, nesting, _) = Build(strategija, dispatcher: new SinkroniDispatcher());
        var prije = Polozaji(nesting);
        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        var zadatak = nesting.ArrangeOpenSheetAsync(cts.Token);
        await strategija.Krenula.Task.WaitAsync(Rok);

        await cts.CancelAsync();
        nesting.ArrangeStatus.ShouldBe("Prekidam nakon trenutnog para…");
        strategija.Pusti();

        (await zadatak.WaitAsync(Rok)).ShouldBe(SheetArrangeOperationOutcome.Cancelled);
        promjena.ShouldBe(0);
        Polozaji(nesting).ShouldBe(prije);
        nesting.IsArranging.ShouldBeFalse();
    }

    // ---- 7. DI ------------------------------------------------------------------------------------------

    [Fact]
    public async Task NfpStrategijaBezProducenta_Baca()
    {
        using var strategija = new NfpStrategija();
        var (_, nesting, _) = Build(strategija, bezProducenta: true);

        await Should.ThrowAsync<InvalidOperationException>(
            () => nesting.ArrangeOpenSheetAsync(CancellationToken.None).WaitAsync(Rok));
        strategija.Poziva.ShouldBe(0);
    }

    // ---- Testni dvojnici ----------------------------------------------------------------------------------

    /// <summary>NFP strategija: provjerava ugovor, pamti skup, rezultat daje pravi Row. Može se zadržati.</summary>
    private sealed class NfpStrategija : INfpSheetArrangeStrategy, IDisposable
    {
        private readonly RowSheetArrangeStrategy _row = new();
        private readonly ManualResetEventSlim _vrata = new(false);

        public bool Zadrzi { get; init; }

        public int Poziva { get; private set; }

        /// <summary>N5.10: izvor koji je VM predao pretrazi (VM više ne priprema skup).</summary>
        public INfpProvider? ZadnjiIzvor { get; private set; }

        /// <summary>N5.10: zatraži dva para preko izvora (kao prava pretraga) — za test prekida tijekom izračuna para.</summary>
        public bool TraziParove { get; init; }

        public TaskCompletionSource Krenula { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string Id => "test.nfp";

        public string DisplayName => "Testni NFP";

        public SheetArrangeResult Arrange(SheetArrangeInput input)
            => throw new InvalidOperationException("NFP strategija se ne smije zvati bez pripremljenog skupa.");

        public SheetArrangeResult Arrange(
            SheetArrangeInput input,
            INfpProvider provider,
            IProgress<SheetArrangeProgress>? progress,
            CancellationToken cancellationToken)
        {
            NfpArrangeContract.EnsureValid(input, provider);
            Poziva++;
            ZadnjiIzvor = provider;
            progress?.Report(new SheetArrangeProgress(0, input.Placements.Count));
            Krenula.TrySetResult();

            if (TraziParove)
            {
                // Kao prava pretraga: parovi se traže preko izvora; drugi zahtjev nakon prekida baca prije izračuna.
                _ = provider.GetForbiddenTranslations(provider.Variants[0], provider.Variants[1], cancellationToken);
                _ = provider.GetForbiddenTranslations(provider.Variants[1], provider.Variants[0], cancellationToken);
            }

            // Namjerno BEZ tokena: test sam pušta strategiju nakon prekida, pa prekid vidi provjera ispod — inače bi
            // terminalni status mogao pretrčati tvrdnju o poruci „Prekidam…".
            if (Zadrzi && !_vrata.Wait(Rok, CancellationToken.None))
            {
                throw new TimeoutException("Test nije pustio strategiju.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(new SheetArrangeProgress(input.Placements.Count, input.Placements.Count));
            return _row.Arrange(input);
        }

        public void Pusti() => _vrata.Set();

        public void Dispose() => _vrata.Dispose();
    }

    private sealed class ZadrzanaRow : ISheetArrangeStrategy, IDisposable
    {
        private readonly RowSheetArrangeStrategy _row = new();
        private readonly ManualResetEventSlim _vrata = new(false);

        public TaskCompletionSource Krenula { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string Id => "test.zadrzana-row";

        public string DisplayName => "Zadržani Row";

        public SheetArrangeResult Arrange(SheetArrangeInput input)
        {
            Krenula.TrySetResult();
            if (!_vrata.Wait(Rok))
            {
                throw new TimeoutException("Test nije pustio strategiju.");
            }

            return _row.Arrange(input);
        }

        public void Pusti() => _vrata.Set();

        public void Dispose() => _vrata.Dispose();
    }

    private sealed class LaznaGeometrija(bool bezObrisa, bool poOkviru = false) : INestingGeometryService
    {
        public NestingPolygon? Resolve(Part part, IReadOnlyList<ProjectDxfSource> dxfSources, NestingGeometryOptions options)
            => throw new InvalidOperationException("Producent ne smije ponovno uvoziti geometriju.");

        public NestingOutlineResult FromContours(Guid partId, IReadOnlyList<Contour> contours, double rotationDegrees, NestingGeometryOptions options)
        {
            if (bezObrisa)
            {
                return NestingOutlineResult.Unresolved;
            }

            var kut = ((rotationDegrees % 360.0) + 360.0) % 360.0;
            Point2[] obris = [new(0, 0), new(10, 0), new(10, 10), new(0, 10)];
            var poligon = new NestingPolygon
            {
                PartId = partId,
                Outline = obris,
                Bounds = Aabb.FromPoints(obris),
                Key = new NestingGeometryKey(
                    new NestingGeometryFingerprint(FormattableString.Invariant($"{partId}")),
                    kut,
                    options.SpacingBetweenPartsMm,
                    options.TessellationToleranceMm),
            };

            return poOkviru ? NestingOutlineResult.BoundingFrame(poligon) : NestingOutlineResult.Outline(poligon);
        }
    }

    /// <summary>Kolizija: broji pozive; može zadržati PRVI par dok ga test ne pusti.</summary>
    private sealed class LaznaKolizija(bool zadrzi) : INestingCollisionService, IDisposable
    {
        private readonly ManualResetEventSlim _vrata = new(false);
        private int _poziva;

        public int Poziva => Volatile.Read(ref _poziva);

        public TaskCompletionSource Krenula { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public NfpRegion GetForbiddenTranslations(NestingPolygon stationary, NestingPolygon moving)
        {
            if (Interlocked.Increment(ref _poziva) == 1 && zadrzi)
            {
                Krenula.TrySetResult();
                if (!_vrata.Wait(Rok))
                {
                    throw new TimeoutException("Test nije pustio koliziju.");
                }
            }

            Point2[] obris = [new(-10, -10), new(10, -10), new(10, 10), new(-10, 10)];
            return new NfpRegion
            {
                Stationary = stationary.Key,
                Moving = moving.Key,
                Outline = obris,
                Bounds = Aabb.FromPoints(obris),
            };
        }

        public void Pusti() => _vrata.Set();

        public void Dispose() => _vrata.Dispose();
    }

    /// <summary>Izvršava odmah, na pozivajućoj dretvi.</summary>
    private sealed class SinkroniDispatcher : IDispatcherService
    {
        public bool HasThreadAccess => true;

        public void Enqueue(Action action) => action();
    }

    /// <summary>Samo stavlja u red; test ga prazni kad želi — simulira kasnu isporuku poruka.</summary>
    private sealed class RedDispatcher : IDispatcherService
    {
        private readonly Queue<Action> _red = new();
        private readonly Lock _brava = new();

        public bool HasThreadAccess => false;

        public int Cekaju
        {
            get
            {
                lock (_brava)
                {
                    return _red.Count;
                }
            }
        }

        public void Enqueue(Action action)
        {
            lock (_brava)
            {
                _red.Enqueue(action);
            }
        }

        public void Isprazni()
        {
            while (true)
            {
                Action akcija;
                lock (_brava)
                {
                    if (_red.Count == 0)
                    {
                        return;
                    }

                    akcija = _red.Dequeue();
                }

                akcija();
            }
        }
    }

    // ---- Graditelji ------------------------------------------------------------------------------------

    private static List<(Guid Id, Point2 Position)> Polozaji(NestingViewModel nesting)
        => [.. nesting.OpenSheet!.Placements.Select(p => (p.Id, p.Position))];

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
    /// Posao s jednim dijelom (2 komada, oba na limu). Lažni procesor pri SVAKOJ obradi daje NOVU listu
    /// kontura — upravo ono što 2a mora uhvatiti.
    /// </summary>
    private static (JobViewModel Job, NestingViewModel Nesting, LaznaKolizija Kolizija) Build(
        ISheetArrangeStrategy strategija,
        IDispatcherService? dispatcher = null,
        bool bezObrisa = false,
        bool poOkviru = false,
        bool zadrziKoliziju = false,
        bool bezProducenta = false)
    {
        var stock = new SheetStock
        {
            Material = "Čelik", ThicknessMm = 5.0, Width = 2000, Height = 1000, Quantity = 1,
        };

        var part = new Part
        {
            Name = "Kvadrat",
            Source = PartSource.FromDxf(Guid.NewGuid()),
            Machine = Plazma,
            Material = "Čelik",
            ThicknessMm = 5.0,
            Quantity = 2,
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

        var kolizija = new LaznaKolizija(zadrziKoliziju);
        var producent = bezProducenta ? null : new PreparedNfpSetBuilder(new LaznaGeometrija(bezObrisa, poOkviru), kolizija);

        var nesting = new NestingViewModel(
            job,
            arrange: new SheetArrangeStrategyProvider([strategija]),
            nfpBuilder: producent,
            dispatcher: dispatcher);
        nesting.OpenSheetFor(nesting.Groups[0], stock);

        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);

        NamjernoNepravilno(job, nesting);
        return (job, nesting, kolizija);
    }

    /// <summary>
    /// N5.3: ručni smještaj (<c>PlaceOnOpenSheet</c>) sada koristi marginu i razmak iz profila, pa za jednake
    /// komade daje ISTI raspored kao Row — raspoređivač bi vratio <c>NoChange</c>. Ovi testovi trebaju početni
    /// raspored koji raspoređivač MIJENJA, pa se komadi namjerno pomaknu (+40, +30) — kroz raspored posla
    /// (autoritet), ne kroz kopiju lima. Provjere testova se time ne mijenjaju.
    /// </summary>
    private static void NamjernoNepravilno(JobViewModel job, NestingViewModel nesting)
    {
        if (job.NestingLayout is not { } layout || nesting.OpenSheet is not { } open || open.Placements.Count == 0)
        {
            return;
        }

        job.NestingLayout = layout with
        {
            Sheets = [.. layout.Sheets.Select(s => s.Id != open.Id ? s : s with
            {
                Placements = [.. s.Placements.Select(p => p with
                {
                    Position = new Point2(p.Position.X + 40.0, p.Position.Y + 30.0),
                    BoundingBox = new Aabb(
                        p.BoundingBox.MinX + 40.0, p.BoundingBox.MinY + 30.0,
                        p.BoundingBox.MaxX + 40.0, p.BoundingBox.MaxY + 30.0),
                })],
            })],
        };
        nesting.Refresh();
    }
}
