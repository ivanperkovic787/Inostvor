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
/// Desni klik na komad: priprema selekcije za kontekstni izbornik.
///
/// <para>Operacije nad komadom (rotacije, zrcaljenja, redoslijed, uklanjanje) više nisu na traci nego u
/// izborniku desnog klika. Time selekcija postaje DIO GESTE — a pravilo po kojem se mijenja je ovdje
/// zaključano, jer je upravo ono razlika između „zakreni ovih pet" i „zakreni ovaj jedan".</para>
/// </summary>
public sealed class NestingContextMenuTests
{
    private static readonly MachineProfile Plazma = new()
    {
        Id = Guid.Parse("77777777-7777-7777-7777-777777777777"),
        Name = "Plazma",
        PostProcessorId = "inostvor.post.mach3",
    };

    /// <summary>Kvadrat 100×100 u ishodištu — pogađanje ide po METALU, pa mora biti pun oblik.</summary>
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

    private static ToolpathProgram PartProgram()
    {
        var pierce = new Point2(10, 10);
        var seq = new CutSequence(1, pierce,
            [new CutMove(new LineSeg(pierce, new Point2(60, 10)), MoveKind.Cut, 3000.0)])
        {
            PierceTime = 0.6,
        };

        return new ToolpathProgram(
            [seq], [new RapidMove(new Point2(0, 0), pierce)],
            TechnologySettings.Default with { FeedRate = 3000.0, RapidRate = 6000.0, PierceTime = 0.6 },
            new ToolpathStatistics(50, 14.1, 1, 0.14, 0.6, 1));
    }

    private static NestingViewModel Build(int quantity)
    {
        var stock = new SheetStock
        {
            Material = "Čelik", ThicknessMm = 5.0, Width = 1000, Height = 1000, Quantity = 1,
        };

        var part = new Part
        {
            Name = "Kvadrat",
            Source = PartSource.FromDxf(Guid.NewGuid()),
            Machine = Plazma,
            Material = "Čelik",
            ThicknessMm = 5.0,
            Quantity = quantity,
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

        job.LoadDocument(new ProjectDocument { Name = "T", Parts = [part], Sheets = [stock] });

        var nesting = new NestingViewModel(
            job, sheetDialog: null, composer: new SheetProgramComposer(new ToolpathTransformService()));

        nesting.OpenSheetFor(nesting.Groups[0], stock);
        for (var i = 0; i < quantity; i++)
        {
            nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        }

        return nesting;
    }

    /// <summary>Središte gabarita n-tog postavljenog komada — točka koja sigurno pogađa metal.</summary>
    private static Point2 CenterOf(NestingViewModel nesting, int index)
    {
        var box = nesting.OpenSheetPlacements[index].Placement.BoundingBox;
        return new Point2((box.MinX + box.MaxX) / 2.0, (box.MinY + box.MaxY) / 2.0);
    }

    [Fact]
    public void KlikNaPrazno_NemaIzbornika()
    {
        var nesting = Build(1);

        // Daleko od svega — ali unutar lima 1000×1000, da se ne testira slučajno nešto drugo.
        nesting.PrepareContextMenu(new Point2(900, 900)).ShouldBeFalse();
    }

    /// <summary>Klik na prazno NE gasi postojeću selekciju — desna tipka ondje ostaje samo pan.</summary>
    [Fact]
    public void KlikNaPrazno_NeDiraSelekciju()
    {
        var nesting = Build(2);
        nesting.PrepareContextMenu(CenterOf(nesting, 0));
        var prije = nesting.SelectedPlacementIds.ToHashSet();

        nesting.PrepareContextMenu(new Point2(900, 900)).ShouldBeFalse();

        nesting.SelectedPlacementIds.ShouldBe(prije, ignoreOrder: true);
    }

    [Fact]
    public void KlikNaNeodabraniKomad_PostajeJedinaSelekcija()
    {
        var nesting = Build(2);

        nesting.PrepareContextMenu(CenterOf(nesting, 1)).ShouldBeTrue();

        nesting.SelectedPlacementId.ShouldBe(nesting.OpenSheetPlacements[1].Placement.Id);
    }

    /// <summary>
    /// JEZGRA: desni klik na komad koji je VEĆ odabran ne smije svesti selekciju na taj jedan.
    ///
    /// Bez ovoga bi operater označio pet komada, desno kliknuo na jedan od njih i „Zakreni 90°" bi zavrtjelo
    /// jedan — bez ijedne poruke da se selekcija u međuvremenu promijenila.
    /// </summary>
    [Fact]
    public void KlikNaVecOdabraniKomad_CuvaVisestrukuSelekciju()
    {
        var nesting = Build(3);
        var box = nesting.OpenSheetBounds!.Value;

        // Okvir se razvlači IZVAN lima (klik unutar bi pogodio komad i postao pomak, a ne okvir).
        var from = new Point2(box.MinX - 5, box.MinY - 5);
        var to = new Point2(box.MaxX + 5, box.MaxY + 5);
        nesting.BeginDrag(from, edgeTolerance: 0.0, bandThreshold: 0.1);
        nesting.DragTo(to);
        nesting.EndDrag(to);
        nesting.SelectedPlacementCount.ShouldBe(3);

        nesting.PrepareContextMenu(CenterOf(nesting, 1)).ShouldBeTrue();

        nesting.SelectedPlacementCount.ShouldBe(3);
    }

    // ---- Raster 3×3: koje je sidro aktivno ------------------------------------------------------------

    [Fact]
    public void NoviLim_AktivnoSidroJeDonjiLijeviKut()
    {
        var nesting = Build(1);

        nesting.SelectedWorkOriginAnchor.ShouldBe(OriginAnchor.BottomLeft);
    }

    [Theory]
    [InlineData(OriginAnchor.Center)]
    [InlineData(OriginAnchor.TopRight)]
    [InlineData(OriginAnchor.MiddleLeft)]
    public void PostavljenoSidro_RasterGaPokazuje(OriginAnchor anchor)
    {
        var nesting = Build(1);

        nesting.SetWorkOriginAnchor(anchor);

        nesting.SelectedWorkOriginAnchor.ShouldBe(anchor);
    }

    [Fact]
    public void ZatvorenLim_NemaAktivnogSidra()
    {
        var nesting = Build(1);

        nesting.CloseSheetCommand.Execute(null);

        nesting.SelectedWorkOriginAnchor.ShouldBeNull();
    }
}
