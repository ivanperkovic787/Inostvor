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
/// N4b na razini ViewModela: putanja lima je IZVEDENO stanje koje se osvježava nakon svake POTVRĐENE promjene
/// rasporeda — i nikad usred geste povlačenja.
///
/// Zašto ne usred geste: <c>DragTo</c> stiže jednom po pomaku miša, a spljoštenje stotina sekvenci ondje
/// vratilo bi trzanje koje je N2d riješio. Autoritet ostaje <c>NestedSheet.Placements</c>; ovo je cache.
/// </summary>
public sealed class NestingSheetToolpathTests
{
    private static readonly MachineProfile Plazma = new()
    {
        Id = Guid.Parse("44444444-4444-4444-4444-444444444444"),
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

    /// <summary>Jedna sekvenca: probod u (10,10), rez do (60,10). Dovoljno da lanac ima što spajati.</summary>
    private static ToolpathProgram PartProgram()
    {
        var pierce = new Point2(10, 10);
        var seq = new CutSequence(1, pierce,
            [new CutMove(new LineSeg(pierce, new Point2(60, 10)), MoveKind.Cut, 3000.0)])
        {
            PierceTime = 0.6,
        };

        return new ToolpathProgram(
            [seq],
            [new RapidMove(new Point2(0, 0), pierce)],
            TechnologySettings.Default with { FeedRate = 3000.0, RapidRate = 6000.0, PierceTime = 0.6 },
            new ToolpathStatistics(50, 14.1, 1, 0.14, 0.6, 1));
    }

    private static Part PartOf(string name)
        => new()
        {
            Name = name,
            Source = PartSource.FromDxf(Guid.NewGuid()),
            Machine = Plazma,
            Material = "Čelik",
            ThicknessMm = 5.0,
            Quantity = 4,
            Technology = TechnologySettings.Default,
            TechnologyProvenance = new TechnologyProvenance
            {
                MaterialAtApply = "Čelik",
                ThicknessMmAtApply = 5.0,
            },
        };

    private static NestingViewModel Build()
    {
        var stock = new SheetStock
        {
            Material = "Čelik", ThicknessMm = 5.0, Width = 5000, Height = 5000, Quantity = 1,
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

        job.LoadDocument(new ProjectDocument
        {
            Name = "Ino1", Parts = [PartOf("A"), PartOf("B")], Sheets = [stock],
        });

        var nesting = new NestingViewModel(
            job, sheetDialog: null, composer: new SheetProgramComposer(new ToolpathTransformService()));

        nesting.OpenSheetFor(nesting.Groups[0], stock);
        return nesting;
    }

    private static void PlaceAll(NestingViewModel nesting)
    {
        foreach (var item in nesting.OpenSheetParts.ToList())
        {
            nesting.PlaceOnOpenSheet(item);
        }
    }

    private static Point2 CenterOf(NestingViewModel nesting, int index)
    {
        var box = nesting.OpenSheetPlacements[index].Placement.BoundingBox;
        return new Point2((box.MinX + box.MaxX) / 2.0, (box.MinY + box.MaxY) / 2.0);
    }

    /// <summary>
    /// N2d: „prvi klik označi, drugi vuče" — <c>BeginDrag</c> hvata grupu SAMO ako je komad već u selekciji.
    /// Bez ovog koraka gesta postaje razvlačenje okvira i komad se uopće ne pomakne.
    /// </summary>
    private static Point2 SelectByClick(NestingViewModel nesting, int index)
    {
        var center = CenterOf(nesting, index);
        nesting.BeginDrag(center);
        nesting.EndDrag(center);
        nesting.SelectedPlacementIds.ShouldContain(nesting.OpenSheetPlacements[index].Placement.Id);
        return center;
    }

    [Fact]
    public void PrazanLim_NemaPutanje()
        => Build().SheetToolpath.ShouldBeNull();

    [Fact]
    public void NakonPostavljanja_PutanjaKreceIzNulTockeLima()
    {
        var nesting = Build();
        PlaceAll(nesting);

        var path = nesting.SheetToolpath.ShouldNotBeNull();
        path.Sequences.Count.ShouldBe(2);              // dva komada × jedna sekvenca
        path.Rapids.Count.ShouldBe(2);
        path.Rapids[0].From.ShouldBe(new Point2(0, 0));
        path.Rapids[1].From.ShouldBe(path.Sequences[0].EndPoint);   // prijelaz s kraja reza, ne iz (0,0)
    }

    /// <summary>
    /// Tijekom povlačenja putanja ostaje ZAMRZNUTA — ista instanca, koliko god pomaka miša stiglo.
    /// </summary>
    [Fact]
    public void TijekomPovlacenja_PutanjaSeNePreracunava()
    {
        var nesting = Build();
        PlaceAll(nesting);

        var center = SelectByClick(nesting, 0);
        var before = nesting.SheetToolpath.ShouldNotBeNull();

        nesting.BeginDrag(center);
        for (var i = 1; i <= 10; i++)
        {
            nesting.DragTo(new Point2(center.X + (i * 20), center.Y + (i * 10)));
            ReferenceEquals(nesting.SheetToolpath, before).ShouldBeTrue();
        }

        nesting.EndDrag(new Point2(center.X + 200, center.Y + 100));

        // Tek otpuštanje potvrđuje pomak — i tek tada se putanja osvježi.
        ReferenceEquals(nesting.SheetToolpath, before).ShouldBeFalse();
    }

    [Fact]
    public void NakonPovlacenja_PutanjaPratiNovuPoziciju()
    {
        var nesting = Build();
        PlaceAll(nesting);
        var beforeTarget = nesting.SheetToolpath!.Rapids[0].To;

        var center = SelectByClick(nesting, 0);
        nesting.BeginDrag(center);
        nesting.DragTo(new Point2(center.X + 500, center.Y));
        nesting.EndDrag(new Point2(center.X + 500, center.Y));

        nesting.SheetToolpath!.Rapids[0].To.X.ShouldBe(beforeTarget.X + 500, 1e-6);
    }

    /// <summary>N3 preslagivanje mijenja lanac — putanja je posljedica redoslijeda, ne prostornog sorta.</summary>
    [Fact]
    public void PromjenaRedoslijeda_MijenjaLanac()
    {
        var nesting = Build();
        PlaceAll(nesting);
        var first = nesting.SheetToolpath!.Rapids[0].To;

        // Odaberi PRVI komad i pomakni ga jedno mjesto kasnije (= zamjena s drugim).
        SelectByClick(nesting, 0);
        nesting.MoveSelectionBackwardCommand.Execute(null);

        nesting.SheetToolpath!.Rapids[0].To.ShouldNotBe(first);
    }

    [Fact]
    public void UklanjanjeKomada_OsvjezavaPutanju()
    {
        var nesting = Build();
        PlaceAll(nesting);
        nesting.SheetToolpath!.Sequences.Count.ShouldBe(2);

        SelectByClick(nesting, 0);
        nesting.RemoveSelectedPlacement();

        nesting.SheetToolpath!.Sequences.Count.ShouldBe(1);
    }

    [Fact]
    public void ZatvaranjeLima_GasiPutanju()
    {
        var nesting = Build();
        PlaceAll(nesting);
        nesting.SheetToolpath.ShouldNotBeNull();

        nesting.CloseSheetCommand.Execute(null);

        nesting.SheetToolpath.ShouldBeNull();
    }

    /// <summary>Bez composera (headless) putanje nema, ali ništa ne puca — ostalo stanje lima radi normalno.</summary>
    [Fact]
    public void BezComposera_NemaPutanjeAliNemaNiGreske()
    {
        var stock = new SheetStock
        {
            Material = "Čelik", ThicknessMm = 5.0, Width = 5000, Height = 5000, Quantity = 1,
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

        job.LoadDocument(new ProjectDocument { Name = "Ino1", Parts = [PartOf("A")], Sheets = [stock] });

        var nesting = new NestingViewModel(job);
        nesting.OpenSheetFor(nesting.Groups[0], stock);
        PlaceAll(nesting);

        nesting.SheetToolpath.ShouldBeNull();
        nesting.OpenSheetPlacements.Count.ShouldBe(1);
    }
}
