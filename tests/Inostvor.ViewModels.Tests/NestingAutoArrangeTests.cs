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
/// N5.2b — operacija „Automatski rasporedi otvoreni lim", svih šest ishoda.
///
/// <para>Ugovor: docs/design/N5-2-AUTOMATSKI-RASPORED.md. Ovdje se testira ADAPTER, ne algoritam —
/// algoritam ima vlastite testove (<c>RowSheetArrangeStrategyTests</c>). Predmet je: sastavljanje ulaza,
/// razlučivi ishodi, i to da neuspjeh NE dira raspored.</para>
///
/// <para>Geometrija dijela NAMJERNO ima pomak od ishodišta (kvadrat počinje u (40,40)) — stvarni DXF ne
/// počinje u (0,0), a upravo je na tome <c>ShelfNestingStrategy</c> pogriješila.</para>
/// </summary>
public sealed class NestingAutoArrangeTests
{
    private static readonly MachineProfile Plazma =
        new() { Name = "Plazma", PostProcessorId = "inostvor.post.uccnc" };

    // ---- Ishodi -------------------------------------------------------------------------------------

    [Fact]
    public void DvaKomada_Success_IJedanKorakPovijesti()
    {
        var (job, nesting) = Build(sheet: 2000, side: 100, komada: 2);
        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        nesting.ArrangeOpenSheet().ShouldBe(SheetArrangeOperationOutcome.Success);

        promjena.ShouldBe(1, "jedan raspored = jedan korak povijesti");
        nesting.OpenSheet!.Placements.Count.ShouldBe(2);
    }

    [Fact]
    public void PonovnoPokretanje_NoChange_IBezKorakaPovijesti()
    {
        var (job, nesting) = Build(sheet: 2000, side: 100, komada: 2);
        nesting.ArrangeOpenSheet().ShouldBe(SheetArrangeOperationOutcome.Success);

        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        nesting.ArrangeOpenSheet().ShouldBe(SheetArrangeOperationOutcome.NoChange);
        promjena.ShouldBe(0, "bez promjene nema commita, pa ni koraka povijesti");
    }

    /// <summary>
    /// Lim manji od dvostruke margine. Legitimno korisničko stanje (margina 10 mm na limu 20 mm), pa je
    /// ishod, ne iznimka — i nastaje PRIJE nego raspoređivač bude pozvan.
    /// </summary>
    [Fact]
    public void LimManjiOdDvostrukeMargine_InvalidSheet()
    {
        var (_, nesting) = Build(sheet: 20, side: 100, komada: 1);

        nesting.ArrangeOpenSheet().ShouldBe(SheetArrangeOperationOutcome.InvalidSheet);
    }

    [Fact]
    public void KomadNeStaneNiSam_PieceDoesNotFit()
    {
        // Korisna ploha 200 − 2×10 = 180; komad 300 ne stane ni sam, ni zakrenut.
        var (_, nesting) = Build(sheet: 200, side: 300, komada: 1);

        nesting.ArrangeOpenSheet().ShouldBe(SheetArrangeOperationOutcome.PieceDoesNotFit);
    }

    /// <summary>Komad koji već leži na limu i ne stane: poruka nosi NAZIV pozicije, ne Id komada.</summary>
    [Fact]
    public void KomadNaLimuNeStane_PorukaNosiNazivPozicije()
    {
        var (_, nesting) = Build(sheet: 200, side: 300, komada: 1);
        var id = nesting.OpenSheet!.Placements.ShouldHaveSingleItem().Id;

        nesting.ArrangeOpenSheet().ShouldBe(SheetArrangeOperationOutcome.PieceDoesNotFit);

        nesting.ArrangeStatus.ShouldBe("Pozicija Kvadrat ne stane na korisnu plohu ni u jednoj dopuštenoj orijentaciji.");
        nesting.ArrangeStatus.ShouldNotContain(id.ToString());
    }

    /// <summary>Novi komad (preostala količina, „Rasporedi sve") koji ne stane: poruka nosi naziv pozicije, kao i dosad.</summary>
    [Fact]
    public void NoviKomadNeStane_PorukaNosiNazivPozicije()
    {
        var (_, nesting) = Build(sheet: 200, side: 300, komada: 1);
        var c = nesting.OpenSheet!.Placements.ShouldHaveSingleItem().BoundingBox.Center;
        nesting.BeginDrag(c);   // klik = odabir
        nesting.EndDrag(c);
        nesting.RemoveSelectedPlacement();   // količina 1 ostaje nepostavljena → „Rasporedi sve" gradi NOVI komad
        nesting.OpenSheet!.Placements.ShouldBeEmpty();

        nesting.ArrangeAllOnOpenSheet().ShouldBe(SheetArrangeOperationOutcome.PieceDoesNotFit);

        nesting.ArrangeStatus.ShouldBe("Pozicija Kvadrat ne stane na korisnu plohu ni u jednoj dopuštenoj orijentaciji.");
    }

    [Fact]
    public void SviPojedinacnoStanu_AliNeZajedno_CannotArrangeAll()
    {
        // Ploha 180 × 180, razmak 5, tri komada 100 × 100: svaki stane sam, nijedna dva jedan uz drugi.
        var (_, nesting) = Build(sheet: 200, side: 100, komada: 3);

        nesting.ArrangeOpenSheet().ShouldBe(SheetArrangeOperationOutcome.CannotArrangeAll);
    }

    /// <summary>
    /// Raspoređivač koji vrati drukčiji skup placementa. Ishod, NE iznimka: komponenta iza ugovora ne
    /// smije rušiti aplikaciju, a prijava je razlučiva od domenskih neuspjeha.
    /// </summary>
    [Fact]
    public void StrategijaVratiDrukcijiSkup_StrategyContractViolation()
    {
        var (_, nesting) = Build(sheet: 2000, side: 100, komada: 2, arrange: Podmetnuta());

        nesting.ArrangeOpenSheet().ShouldBe(SheetArrangeOperationOutcome.StrategyContractViolation);
    }

    // ---- All-or-nothing -----------------------------------------------------------------------------

    [Theory]
    [InlineData(20, 100, 1)]    // InvalidSheet
    [InlineData(200, 300, 1)]   // PieceDoesNotFit
    [InlineData(200, 100, 3)]   // CannotArrangeAll
    public void Neuspjeh_NeDiraRaspored(double sheet, double side, int komada)
    {
        var (job, nesting) = Build(sheet, side, komada);

        var prije = nesting.OpenSheet!.Placements
            .Select(p => (p.Id, p.Position, p.RotationDegrees))
            .ToList();
        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        nesting.ArrangeOpenSheet().ShouldNotBe(SheetArrangeOperationOutcome.Success);

        nesting.OpenSheet!.Placements
            .Select(p => (p.Id, p.Position, p.RotationDegrees))
            .ShouldBe(prije);
        promjena.ShouldBe(0);
    }

    [Fact]
    public void StrategijaVratiDrukcijiSkup_NeDiraRaspored()
    {
        var (job, nesting) = Build(sheet: 2000, side: 100, komada: 2, arrange: Podmetnuta());

        var prije = nesting.OpenSheet!.Placements.Select(p => p.Position).ToList();
        var promjena = 0;
        job.NestingLayoutChanged += (_, _) => promjena++;

        nesting.ArrangeOpenSheet();

        nesting.OpenSheet!.Placements.Select(p => p.Position).ShouldBe(prije);
        promjena.ShouldBe(0);
    }

    // ---- Podaci lima ostaju netaknuti ----------------------------------------------------------------

    [Fact]
    public void PodaciLima_OstajuNetaknuti()
    {
        var (_, nesting) = Build(sheet: 2000, side: 100, komada: 2);
        var prije = nesting.OpenSheet!;

        nesting.ArrangeOpenSheet().ShouldBe(SheetArrangeOperationOutcome.Success);

        var poslije = nesting.OpenSheet!;
        poslije.Id.ShouldBe(prije.Id);
        poslije.SheetStockId.ShouldBe(prije.SheetStockId);
        poslije.MachineId.ShouldBe(prije.MachineId);
        poslije.WorkOrigin.ShouldBe(prije.WorkOrigin);
        poslije.CutOrderStrategyId.ShouldBe(prije.CutOrderStrategyId);
    }

    [Fact]
    public void BezProvidera_NaredbaNijeDostupna()
    {
        var (_, nesting) = Build(sheet: 2000, side: 100, komada: 2, bezProvidera: true);

        nesting.CanArrangeOpenSheet.ShouldBeFalse();
    }

    // ---- Graditelji ---------------------------------------------------------------------------------

    /// <summary>Raspoređivač koji se NE drži ugovora: vrati uspjeh s praznom listom.</summary>
    private static ISheetArrangeStrategyProvider Podmetnuta()
    {
        var strategija = Substitute.For<ISheetArrangeStrategy>();
        strategija.Id.Returns("test.lazna");
        strategija.DisplayName.Returns("Lažna");
        strategija.Arrange(Arg.Any<SheetArrangeInput>()).Returns(SheetArrangeResult.Success([]));

        var provider = Substitute.For<ISheetArrangeStrategyProvider>();
        provider.Strategies.Returns([strategija]);
        provider.Resolve(Arg.Any<string>()).Returns(strategija);
        return provider;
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

    private static (JobViewModel Job, NestingViewModel Nesting) Build(
        double sheet,
        double side,
        int komada,
        ISheetArrangeStrategyProvider? arrange = null,
        bool bezProvidera = false)
    {
        var stock = new SheetStock
        {
            Material = "Čelik", ThicknessMm = 5.0, Width = sheet, Height = sheet, Quantity = 1,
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
                        Contours = Kvadrat(side),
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

        var provider = bezProvidera
            ? null
            : arrange ?? new SheetArrangeStrategyProvider([new RowSheetArrangeStrategy()]);

        var nesting = new NestingViewModel(job, arrange: provider);
        nesting.OpenSheetFor(nesting.Groups[0], stock);

        for (var i = 0; i < komada; i++)
        {
            nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        }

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
