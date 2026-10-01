using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Inostvor.Geometry.Contours;
using Inostvor.Kernel.Primitives;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Korak B na razini ViewModela: gabarit STVARNOG REZA prati isti životni vijek kao putanja lima.
///
/// FIXTURE JE NAMJERNO ASIMETRIČAN (§8): kontura je kvadrat 100×100, ali putanja ima lead-in koji počinje
/// 15 mm LIJEVO od njega i lead-out koji završava 15 mm DESNO. Zato je gabarit reza uvijek širi od gabarita
/// kontura — i svaki test koji bi slučajno čitao konture umjesto putanje ovdje pada s konkretnom razlikom,
/// a ne tek teoretski.
/// </summary>
public sealed class NestingCutBoundsTests
{
    private const double Feed = 3000.0;

    /// <summary>Koliko lead-in viri lijevo, a lead-out desno od obrisa. Sve tvrdnje računaju s ovim brojem.</summary>
    private const double LeadOverhang = 15.0;

    private static readonly MachineProfile Plazma = new()
    {
        Id = Guid.Parse("66666666-6666-6666-6666-666666666666"),
        Name = "Plazma",
        PostProcessorId = "inostvor.post.mach3",
    };

    private static IReadOnlyList<Contour> Square()
    {
        var entities = new[]
        {
            new ImportedEntity(
            [
                new LineSeg(new Point2(0, 0), new Point2(100, 0)),
                new LineSeg(new Point2(100, 0), new Point2(100, 100)),
                new LineSeg(new Point2(100, 100), new Point2(0, 100)),
                new LineSeg(new Point2(0, 100), new Point2(0, 0)),
            ], "0", "TEST", null),
        };

        return new ContourClassifier().Classify(
            new ContourBuilder().Build(entities, ContourBuildSettings.Default).Contours);
    }

    /// <summary>
    /// Putanja koja NAMJERNO izlazi izvan obrisa: probod u (−15, 50), rez po sredini kvadrata, lead-out do
    /// (115, 50). Gabarit reza je dakle 130 mm širok, a obris samo 100.
    /// </summary>
    private static ToolpathProgram PartProgram()
    {
        var pierce = new Point2(-LeadOverhang, 50);
        var seq = new CutSequence(1, pierce,
        [
            new CutMove(new LineSeg(pierce, new Point2(0, 50)), MoveKind.LeadIn, Feed),
            new CutMove(new LineSeg(new Point2(0, 50), new Point2(100, 50)), MoveKind.Cut, Feed),
            new CutMove(
                new LineSeg(new Point2(100, 50), new Point2(100 + LeadOverhang, 50)), MoveKind.LeadOut, Feed),
        ])
        {
            PierceTime = 0.6,
        };

        return new ToolpathProgram(
            [seq], [new RapidMove(new Point2(0, 0), pierce)],
            TechnologySettings.Default with { FeedRate = Feed, RapidRate = 6000.0, PierceTime = 0.6 },
            new ToolpathStatistics(130, 52, 2.6, 0.5, 0.6, 1));
    }

    private static (JobViewModel Job, NestingViewModel Nesting) Build(SheetStock stock, bool withComposer = true)
    {
        var part = new Part
        {
            Name = "Kvadrat",
            Source = PartSource.FromDxf(Guid.NewGuid()),
            Machine = Plazma,
            Material = "Čelik",
            ThicknessMm = 5.0,
            Quantity = 9,
            Technology = TechnologySettings.Default,
            TechnologyProvenance = new TechnologyProvenance
            {
                MaterialAtApply = "Čelik",
                ThicknessMmAtApply = 5.0,
            },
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
                        Contours = Square(),
                        Review = [],
                        HasToolpath = true,
                        Toolpaths = [new PartToolpath { Program = PartProgram() }],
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

        // N5.3: ručni smještaj NAMJERNO na staroj geometriji (prvi komad u (0, 0), razmak 10 mm) — ovi testovi ne
        // testiraju smještaj, nego gabarit reza; koordinate im ostaju iste.
        job.LoadDocument(new ProjectDocument { Name = "T", Parts = [part], Sheets = [stock], NestingProfile = NestingProfile.Default with { MarginFromEdge = 0.0, SpacingBetweenParts = 10.0 } });

        var nesting = withComposer
            ? new NestingViewModel(
                job, sheetDialog: null, composer: new SheetProgramComposer(new ToolpathTransformService()))
            : new NestingViewModel(job);

        nesting.OpenSheetFor(nesting.Groups[0], stock);
        return (job, nesting);
    }

    private static SheetStock Stock() => new()
    {
        Material = "Čelik", ThicknessMm = 5.0, Width = 2000, Height = 1000, Quantity = 1,
    };

    private static NestingViewModel WithParts(int count)
    {
        var (_, nesting) = Build(Stock());
        for (var i = 0; i < count; i++)
        {
            nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        }

        return nesting;
    }

    private static void SelectFirst(NestingViewModel nesting)
    {
        var box = nesting.OpenSheetPlacements[0].Placement.BoundingBox;
        var centar = new Point2((box.MinX + box.MaxX) / 2.0, (box.MinY + box.MaxY) / 2.0);
        nesting.BeginDrag(centar);   // N2d: prvi klik označi
        nesting.EndDrag(centar);
    }

    [Fact]
    public void PrazanLim_NemaGabarita()
        => WithParts(0).SheetCutBounds.ShouldBeNull();

    /// <summary>
    /// §8: gabarit reza DOLAZI IZ PUTANJE, ne iz kontura. Komad je 100 mm širok, ali s leadovima rez zauzima
    /// 130 mm — i to je broj koji mora ispasti.
    /// </summary>
    [Fact]
    public void JedanKomad_GabaritDolaziIzPutanje_NeIzKontura()
    {
        var nesting = WithParts(1);

        var cut = nesting.SheetCutBounds!.Value;
        cut.Width.ShouldBe(100 + (2 * LeadOverhang));   // 130, ne 100
        cut.MinX.ShouldBe(-LeadOverhang);               // lead-in viri LIJEVO od lima
        cut.MaxX.ShouldBe(100 + LeadOverhang);

        // Kontrola u istom testu: obris komada je uistinu samo 100 mm.
        var box = nesting.OpenSheetPlacements[0].Placement.BoundingBox;
        box.Width.ShouldBe(100.0);
    }

    /// <summary>Rez je jedna vodoravna crta po sredini, pa je gabarit po visini degeneriran — i to je točno.</summary>
    [Fact]
    public void JedanKomad_VisinaGabaritaJeVisinaReza()
        => WithParts(1).SheetCutBounds!.Value.Height.ShouldBe(0.0);

    [Fact]
    public void ViseKomada_GabaritIhObuhvaca()
    {
        var nesting = WithParts(3);

        // Smještaj slaže komade udesno s razmakom 10: kutovi na X = 0, 110, 220.
        var cut = nesting.SheetCutBounds!.Value;
        cut.MinX.ShouldBe(-LeadOverhang);
        cut.MaxX.ShouldBe(220 + 100 + LeadOverhang);
    }

    /// <summary>Redoslijed mijenja prazan hod, ali ne i zauzeti prostor.</summary>
    [Fact]
    public void PromjenaRedoslijeda_NeMijenjaGabarit()
    {
        var nesting = WithParts(3);
        var prije = nesting.SheetCutBounds!.Value;

        SelectFirst(nesting);
        nesting.MoveSelectionBackwardCommand.Execute(null);

        nesting.SheetCutBounds!.Value.ShouldBe(prije);
    }

    [Fact]
    public void PomicanjeKomada_MijenjaGabarit()
    {
        var nesting = WithParts(2);
        var prije = nesting.SheetCutBounds!.Value;

        SelectFirst(nesting);
        var box = nesting.OpenSheetPlacements[0].Placement.BoundingBox;
        var centar = new Point2((box.MinX + box.MaxX) / 2.0, (box.MinY + box.MaxY) / 2.0);
        nesting.BeginDrag(centar);
        nesting.DragTo(new Point2(centar.X, centar.Y + 400));
        nesting.EndDrag(new Point2(centar.X, centar.Y + 400));

        var poslije = nesting.SheetCutBounds!.Value;
        poslije.ShouldNotBe(prije);
        poslije.MaxY.ShouldBe(prije.MaxY + 400, 1e-9);
    }

    // Rotacija POJEDINOG komada nema ulaznu točku u ovom ViewModelu (nesting je još ne nudi), pa se pokriva
    // ondje gdje stvarno djeluje — nad transformacijom u Core-u (`SheetCutBoundsTests.RotacijaPlacementa_…`).
    // Namjerno se NE dodaje test-only metoda u produkcijski VM samo da bi test imao kroz što ući.

    [Fact]
    public void UklanjanjeKomada_PreracunavaGabarit()
    {
        var nesting = WithParts(2);
        var sDva = nesting.SheetCutBounds!.Value;

        SelectFirst(nesting);
        nesting.RemoveSelectedPlacement();

        nesting.SheetCutBounds!.Value.ShouldNotBe(sDva);
    }

    [Fact]
    public void UklanjanjeSvih_GasiGabarit()
    {
        var nesting = WithParts(1);
        nesting.SheetCutBounds.ShouldNotBeNull();

        SelectFirst(nesting);
        nesting.RemoveSelectedPlacement();

        nesting.SheetCutBounds.ShouldBeNull();
    }

    [Fact]
    public void ZatvaranjeLima_GasiGabarit()
    {
        var nesting = WithParts(2);
        nesting.SheetCutBounds.ShouldNotBeNull();

        nesting.CloseSheetCommand.Execute(null);

        nesting.SheetCutBounds.ShouldBeNull();
    }

    /// <summary>
    /// N4b policy: putanja se NE preračunava usred povlačenja, pa ni gabarit. Da se računa, svaki pomak miša
    /// značio bi spljoštenje cijelog lima — trzanje koje je N2d već jednom riješio.
    /// </summary>
    [Fact]
    public void TijekomPovlacenja_GabaritSeNePreracunava()
    {
        var nesting = WithParts(2);
        SelectFirst(nesting);
        var prije = nesting.SheetCutBounds!.Value;

        var box = nesting.OpenSheetPlacements[0].Placement.BoundingBox;
        var centar = new Point2((box.MinX + box.MaxX) / 2.0, (box.MinY + box.MaxY) / 2.0);
        nesting.BeginDrag(centar);
        for (var i = 1; i <= 5; i++)
        {
            nesting.DragTo(new Point2(centar.X, centar.Y + (i * 50)));
            nesting.SheetCutBounds!.Value.ShouldBe(prije);   // zamrznut
        }

        nesting.EndDrag(new Point2(centar.X, centar.Y + 250));

        nesting.SheetCutBounds!.Value.ShouldNotBe(prije);    // tek otpuštanje preračunava
    }

    /// <summary>Bez composera (headless) putanje nema, pa nema ni gabarita — i ništa ne puca.</summary>
    [Fact]
    public void BezComposera_NemaGabarita()
    {
        var (_, nesting) = Build(Stock(), withComposer: false);

        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);

        nesting.SheetToolpath.ShouldBeNull();
        nesting.SheetCutBounds.ShouldBeNull();
        nesting.OpenSheetPlacements.Count.ShouldBe(1);
    }
}
