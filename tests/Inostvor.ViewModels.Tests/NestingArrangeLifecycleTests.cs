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
/// N5.4 — ŽIVOTNI CIKLUS asinkronog automatskog rasporeda: otkazivanje i zastarjelost.
///
/// <para>Dokazuje se MODEL oko raspoređivača, ne raspoređivač: snimka lima → rad na pozadinskoj
/// dretvi → povratak → provjera → commit samo ako je snimka još aktualna. Ako je prekinuto ili
/// zastarjelo: nema <c>ReplaceSheet</c>, nema koraka povijesti, nema djelomičnog rezultata.</para>
///
/// <para><b>Zadržana strategija</b> postoji samo u testu. Pravi gabaritni raspoređivač je prebrz da
/// bi se išta moglo dogoditi „dok radi", pa bi test otkazivanja nad njim hvatao slučaj, ne ponašanje.
/// Ovdje strategija javi da je krenula, pa čeka dok je test ne pusti — između toga test radi ono
/// što bi operater mogao: prekinuti, urediti lim, pritisnuti Undo.</para>
///
/// <para><c>ISheetArrangeStrategy</c> nema token (namjerno, u ovom koraku), pa prekid ODBACUJE
/// rezultat, ali ne prekida rad strategije. Testovi zato uvijek puste strategiju do kraja.</para>
/// </summary>
public sealed class NestingArrangeLifecycleTests
{
    private static readonly MachineProfile Plazma =
        new() { Name = "Plazma", PostProcessorId = "inostvor.post.uccnc" };

    private static readonly TimeSpan Rok = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task NormalanZavrsetak_JedanReplaceSheet_JedanKorakPovijesti()
    {
        using var strategija = new ZadrzanaStrategija();
        var (job, nesting) = Build(strategija, komada: 2, postaviti: 2);
        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        var zadatak = nesting.ArrangeOpenSheetAsync(CancellationToken.None);
        await strategija.Krenula.Task.WaitAsync(Rok);

        nesting.IsArranging.ShouldBeTrue();
        strategija.Pusti();

        (await zadatak.WaitAsync(Rok)).ShouldBe(SheetArrangeOperationOutcome.Success);
        promjena.ShouldBe(1);
        nesting.IsArranging.ShouldBeFalse();
    }

    [Fact]
    public async Task PrekidTijekomRada_NemaReplaceSheet_NemaKoraka()
    {
        using var strategija = new ZadrzanaStrategija();
        using var cts = new CancellationTokenSource();
        var (job, nesting) = Build(strategija, komada: 2, postaviti: 2);
        var prije = Polozaji(nesting);
        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        var zadatak = nesting.ArrangeOpenSheetAsync(cts.Token);
        await strategija.Krenula.Task.WaitAsync(Rok);

        await cts.CancelAsync();
        strategija.Pusti();

        (await zadatak.WaitAsync(Rok)).ShouldBe(SheetArrangeOperationOutcome.Cancelled);
        promjena.ShouldBe(0, "prekinuta operacija ne smije stvoriti korak povijesti");
        Polozaji(nesting).ShouldBe(prije);
        nesting.ArrangeStatus.ShouldNotBeEmpty();
        nesting.IsArranging.ShouldBeFalse();
    }

    [Fact]
    public async Task PrekidPrijePocetka_NistaSeNeMijenja()
    {
        using var strategija = new ZadrzanaStrategija();
        using var cts = new CancellationTokenSource();
        var (job, nesting) = Build(strategija, komada: 2, postaviti: 2);
        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        await cts.CancelAsync();
        strategija.Pusti();

        (await nesting.ArrangeOpenSheetAsync(cts.Token).WaitAsync(Rok))
            .ShouldBe(SheetArrangeOperationOutcome.Cancelled);
        promjena.ShouldBe(0);
    }

    /// <summary>
    /// Operater doda komad dok raspored traje. Rezultat je izračunat nad starim limom i mora se odbaciti.
    ///
    /// <para>Ovo je slučaj koji invariant identiteta NE hvata kad je izmjena puki pomak — ovdje je
    /// dodavanje, ali provjera zastarjelosti mora ga uhvatiti neovisno o tome.</para>
    /// </summary>
    [Fact]
    public async Task IzmjenaLimaTijekomRada_Stale_RezultatOdbacen()
    {
        using var strategija = new ZadrzanaStrategija();
        var (job, nesting) = Build(strategija, komada: 3, postaviti: 2);
        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        var zadatak = nesting.ArrangeOpenSheetAsync(CancellationToken.None);
        await strategija.Krenula.Task.WaitAsync(Rok);

        // Operaterova izmjena usred rada.
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        var nakonIzmjene = Polozaji(nesting);
        strategija.Pusti();

        (await zadatak.WaitAsync(Rok)).ShouldBe(SheetArrangeOperationOutcome.Stale);
        promjena.ShouldBe(1, "jedini korak je operaterova izmjena; raspored se ne smije upisati");
        Polozaji(nesting).ShouldBe(nakonIzmjene);
    }

    /// <summary>
    /// Undo dok raspored traje. Simulira se kroz ISTI put kojim ide stvarni Undo:
    /// <c>UndoCoordinator.Restore → apply → LoadDocument</c>.
    ///
    /// <para>Snimka se uzima PRIJE jedne izmjene, a raspored kreće NAKON nje — kao u stvarnosti, gdje
    /// Undo vodi u stanje prije zadnje izmjene, dakle različito od onoga nad kojim raspored radi.</para>
    /// </summary>
    [Fact]
    public async Task UndoTijekomRada_Stale_RezultatOdbacen()
    {
        using var strategija = new ZadrzanaStrategija();
        var (job, nesting) = Build(strategija, komada: 2, postaviti: 1);

        var prijeIzmjene = job.ToDocument(new ProjectDocument { Name = "T" });
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);   // izmjena koju će Undo poništiti

        var zadatak = nesting.ArrangeOpenSheetAsync(CancellationToken.None);
        await strategija.Krenula.Task.WaitAsync(Rok);

        job.LoadDocument(prijeIzmjene);   // Undo
        var nakonUndo = job.NestingLayout;
        strategija.Pusti();

        (await zadatak.WaitAsync(Rok)).ShouldBe(SheetArrangeOperationOutcome.Stale);
        ReferenceEquals(job.NestingLayout, nakonUndo).ShouldBeTrue("raspored se nakon Undo ne smije prepisati");
    }

    /// <summary>
    /// REGRESIJA: `OpenSheet` i raspored drže RAZLIČITE reference ISTOG sadržaja.
    ///
    /// <para>Stanje je stvarno moguće: `[ObservableProperty]` ne zamijeni `OpenSheet` kad je nova vrijednost
    /// strukturno jednaka, pa VM kopija može zaostati za rasporedom po referenci, ne po sadržaju. Da se
    /// snimka uzima iz `OpenSheet`, a provjera radi nad rasporedom, ovaj bi slučaj dao lažni `Stale` — i
    /// raspored se nikad ne bi upisao, bez ikakve stvarne promjene.</para>
    ///
    /// <para>Preduvjet se izričito provjerava, da test ne prođe prazno ako se ponašanje VM kopije promijeni.</para>
    /// </summary>
    [Fact]
    public async Task RazlicitaReferencaIstiSadrzaj_NijeZastarjelo()
    {
        var (job, nesting) = Build(new RowSheetArrangeStrategy(), komada: 2, postaviti: 2);

        // Raspored dobiva NOVE objekte limova istog sadržaja (`with { }` uvijek stvara nov zapis).
        var layout = job.NestingLayout!;
        job.NestingLayout = layout with { Sheets = [.. layout.Sheets.Select(s => s with { })] };

        var uRasporedu = job.NestingLayout.Sheets.Single(s => s.Id == nesting.OpenSheet!.Id);
        ReferenceEquals(nesting.OpenSheet, uRasporedu).ShouldBeFalse("preduvjet: različite reference");
        nesting.OpenSheet.ShouldBe(uRasporedu, "preduvjet: isti sadržaj");

        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        (await nesting.ArrangeOpenSheetAsync(CancellationToken.None).WaitAsync(Rok))
            .ShouldBe(SheetArrangeOperationOutcome.Success, "nije se ništa promijenilo — ne smije biti Stale");
        promjena.ShouldBe(1);
    }

    // ---- Zadržana strategija (samo test) --------------------------------------------------------------

    /// <summary>
    /// Javi da je krenula, pa čeka dok je test ne pusti. Rezultat daje PRAVI gabaritni raspoređivač, pa
    /// uspješan slučaj prolazi isti commit kao u produkciji.
    /// </summary>
    private sealed class ZadrzanaStrategija : ISheetArrangeStrategy, IDisposable
    {
        private readonly RowSheetArrangeStrategy _prava = new();
        private readonly ManualResetEventSlim _vrata = new(false);

        public TaskCompletionSource Krenula { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string Id => "test.zadrzana";

        public string DisplayName => "Zadržana";

        public SheetArrangeResult Arrange(SheetArrangeInput input)
        {
            Krenula.TrySetResult();
            if (!_vrata.Wait(Rok))
            {
                throw new TimeoutException("Test nije pustio strategiju.");
            }

            return _prava.Arrange(input);
        }

        public void Pusti() => _vrata.Set();

        public void Dispose() => _vrata.Dispose();
    }

    // ---- Graditelji ---------------------------------------------------------------------------------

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

    private static (JobViewModel Job, NestingViewModel Nesting) Build(
        ISheetArrangeStrategy strategija, int komada, int postaviti)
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

        var nesting = new NestingViewModel(job, arrange: new SheetArrangeStrategyProvider([strategija]));
        nesting.OpenSheetFor(nesting.Groups[0], stock);

        for (var i = 0; i < postaviti; i++)
        {
            nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        }

        // Samo početni raspored iz harnessa; `PlaceOnOpenSheet` USRED testova (izmjena lima / Undo tijekom rada)
        // ostaje netaknut — ondje je izmjena sama predmet testa.
        NamjernoNepravilno(job, nesting);
        return (job, nesting);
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
