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
/// N4c na razini ViewModela: strategija → <c>Placements</c> → sve nizvodno.
///
/// INVARIJANTA: strategija nije autoritet. Ona izračuna listu, a autoritet postaje tek
/// <c>NestedSheet.Placements</c> nakon primjene — nizvodno se nigdje ne sortira.
///
/// Raspored se gradi STVARNIM putem (postavljanje na lim), ne petljanjem po modelu: lim je namjerno uzak
/// (250 mm) pa automatski smještaj sam napravi dva reda po dva komada.
/// </summary>
public sealed class NestingCutOrderStrategyTests
{
    private static readonly MachineProfile Plazma = new()
    {
        Id = Guid.Parse("55555555-5555-5555-5555-555555555555"),
        Name = "Plazma",
        PostProcessorId = "inostvor.post.mach3",
    };

    private static SheetCutOrderStrategyProvider Provider()
        => new([
            new ManualSheetCutOrderStrategy(),
            new RowByRowSheetCutOrderStrategy(),
            new ZigZagSheetCutOrderStrategy(),
            new NearestNeighborSheetCutOrderStrategy(),
        ]);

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
    /// Jedna sekvenca: probod u (10,10) lokalno, kraj reza u (60,10).
    ///
    /// Namjerno NIJE dijagonala: s krajem reza u gornjem desnom kutu udaljenosti do dva sljedeća kandidata
    /// izlaze jednake, pa bi red za `nearest-neighbor` ovisio o poretku iteracije. Ovako je ruta jednoznačna.
    /// </summary>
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

    private static Part PartOf(string name)
        => new()
        {
            Name = name,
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

    private static JobViewModel Job(SheetStock stock)
    {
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
        // testiraju smještaj, nego strategije redoslijeda rezanja; koordinate im ostaju iste.
        job.LoadDocument(new ProjectDocument { Name = "Ino1", Parts = [PartOf("A")], Sheets = [stock], NestingProfile = NestingProfile.Default with { MarginFromEdge = 0.0, SpacingBetweenParts = 10.0 } });
        return job;
    }

    /// <summary>
    /// Lim 250 mm širok: komadi 100×100 s razmakom 10 stanu po dva u red, pa četiri komada daju mrežu 2×2.
    /// Očekivani raspored: (0,0) (110,0) / (0,110) (110,110).
    /// </summary>
    private static NestingViewModel Grid2x2(bool withCutOrder = true)
    {
        var stock = new SheetStock
        {
            Material = "Čelik", ThicknessMm = 5.0, Width = 250, Height = 3000, Quantity = 1,
        };

        var nesting = new NestingViewModel(
            Job(stock), sheetDialog: null,
            composer: new SheetProgramComposer(new ToolpathTransformService()),
            cutOrder: withCutOrder ? Provider() : null);

        nesting.OpenSheetFor(nesting.Groups[0], stock);
        for (var i = 0; i < 4; i++)
        {
            nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        }

        nesting.OpenSheet.ShouldNotBeNull().Placements.Count.ShouldBe(4);
        return nesting;
    }

    private static IReadOnlyList<Point2> Corners(NestingViewModel nesting)
        => [.. nesting.OpenSheet!.Placements.Select(p => new Point2(p.BoundingBox.MinX, p.BoundingBox.MinY))];

    private static readonly Point2[] RowByRowOrder =
        [new(0, 0), new(110, 0), new(0, 110), new(110, 110)];

    private static readonly Point2[] ZigZagOrder =
        [new(0, 0), new(110, 0), new(110, 110), new(0, 110)];

    [Fact]
    public void SmjestajDajeMrezu2x2()
        => Corners(Grid2x2()).ShouldBe(RowByRowOrder);

    [Fact]
    public void ZigZag_ObrceDrugiRed()
    {
        var nesting = Grid2x2();

        nesting.ApplyCutOrderStrategy(ZigZagSheetCutOrderStrategy.StrategyId);

        Corners(nesting).ShouldBe(ZigZagOrder);
    }

    [Fact]
    public void RowByRow_VracaRedPoRed()
    {
        var nesting = Grid2x2();
        nesting.ApplyCutOrderStrategy(ZigZagSheetCutOrderStrategy.StrategyId);

        nesting.ApplyCutOrderStrategy(RowByRowSheetCutOrderStrategy.StrategyId);

        Corners(nesting).ShouldBe(RowByRowOrder);
    }

    [Fact]
    public void Manual_NeMijenjaRed()
    {
        var nesting = Grid2x2();
        nesting.ApplyCutOrderStrategy(ZigZagSheetCutOrderStrategy.StrategyId);
        var before = Corners(nesting);

        nesting.ApplyCutOrderStrategy(ManualSheetCutOrderStrategy.StrategyId);

        Corners(nesting).ShouldBe(before);
    }

    [Fact]
    public void PrimjenaStrategije_ZapisujeOznakuNaLim()
    {
        var nesting = Grid2x2();

        nesting.ApplyCutOrderStrategy(ZigZagSheetCutOrderStrategy.StrategyId);

        nesting.OpenSheet!.CutOrderStrategyId.ShouldBe(ZigZagSheetCutOrderStrategy.StrategyId);
        nesting.AppliedCutOrderStrategyId.ShouldBe(ZigZagSheetCutOrderStrategy.StrategyId);
    }

    /// <summary>Oznaka mora opisivati STANJE liste — ručni pomak je čini netočnom, pa se vraća na manual.</summary>
    [Fact]
    public void RucniPomak_VracaOznakuNaManual()
    {
        var nesting = Grid2x2();
        nesting.ApplyCutOrderStrategy(ZigZagSheetCutOrderStrategy.StrategyId);

        SelectFirst(nesting);
        nesting.MoveSelectionBackwardCommand.Execute(null);

        nesting.AppliedCutOrderStrategyId.ShouldBe(ManualSheetCutOrderStrategy.StrategyId);
    }

    /// <summary>Selekcija ide po Id-u, ne po indeksu — preslagivanje je ne smije izgubiti.</summary>
    [Fact]
    public void Selekcija_PrezivljavaPreslagivanje()
    {
        var nesting = Grid2x2();
        var selected = SelectFirst(nesting);

        nesting.ApplyCutOrderStrategy(ZigZagSheetCutOrderStrategy.StrategyId);

        nesting.SelectedPlacementIds.ShouldHaveSingleItem().ShouldBe(selected);
    }

    /// <summary>N3 i dalje radi nakon preslagivanja — pomak je i dalje jedno mjesto.</summary>
    [Fact]
    public void N3PomakRadiNakonPreslagivanja()
    {
        var nesting = Grid2x2();
        nesting.ApplyCutOrderStrategy(ZigZagSheetCutOrderStrategy.StrategyId);
        SelectFirst(nesting);

        nesting.MoveSelectionBackwardCommand.Execute(null);

        // Prvi komad je otišao na drugo mjesto; ostatak zig-zag reda je netaknut.
        Corners(nesting).ShouldBe([new Point2(110, 0), new Point2(0, 0), new Point2(110, 110), new Point2(0, 110)]);
    }

    /// <summary>Strategija mijenja SAMO red — pozicije i identiteti ostaju netaknuti.</summary>
    [Fact]
    public void Preslagivanje_NeDiraPozicijeNiIdentitete()
    {
        var nesting = Grid2x2();
        var before = nesting.OpenSheet!.Placements.ToDictionary(p => p.Id, p => p.Position);

        nesting.ApplyCutOrderStrategy(ZigZagSheetCutOrderStrategy.StrategyId);

        var after = nesting.OpenSheet!.Placements.ToDictionary(p => p.Id, p => p.Position);
        after.Count.ShouldBe(before.Count);
        foreach (var (id, position) in before)
        {
            after[id].ShouldBe(position);
        }
    }

    /// <summary>N4b: putanja lima prati novi red bez ikakvog dodatnog sortiranja.</summary>
    [Fact]
    public void Preslagivanje_MijenjaLanacPutanje()
    {
        var nesting = Grid2x2();
        var before = nesting.SheetToolpath.ShouldNotBeNull().Sequences[^1].PiercePoint;

        nesting.ApplyCutOrderStrategy(ZigZagSheetCutOrderStrategy.StrategyId);

        // Zadnji rezani komad više nije (110,110) nego (0,110); probod je +10,+10 od kuta.
        nesting.SheetToolpath.ShouldNotBeNull().Sequences[^1].PiercePoint.ShouldBe(new Point2(10, 120));
        before.ShouldBe(new Point2(120, 120));
    }

    /// <summary>N3 redni brojevi su izvedeni iz liste, pa se preslažu sami.</summary>
    [Fact]
    public void Preslagivanje_ObnavljaRedneBrojeve()
    {
        var nesting = Grid2x2();

        nesting.ApplyCutOrderStrategy(ZigZagSheetCutOrderStrategy.StrategyId);

        nesting.OpenSheetPlacements.Select(p => p.CutOrder).ShouldBe([1, 2, 3, 4]);
        nesting.OpenSheetPlacements[2].Placement.BoundingBox.MinX.ShouldBe(110);   // treći je desni gornji
    }

    /// <summary>
    /// Najbliža pozicija koristi STVARNE točke iz putanje, ne središta gabarita: skače s KRAJA reza jednog
    /// komada na PROBOD sljedećeg. Na ovoj mreži ruta ispada (0,0) → A → B → D → C, dakle isto što i cik-cak,
    /// ali zato što su te točke najbliže — a ne zato što je red posložen po redovima.
    /// </summary>
    [Fact]
    public void NearestNeighbor_KoristiStvarneTockePutanje()
    {
        var nesting = Grid2x2();

        nesting.ApplyCutOrderStrategy(NearestNeighborSheetCutOrderStrategy.StrategyId);

        Corners(nesting).ShouldBe(ZigZagOrder);
        nesting.AppliedCutOrderStrategyId.ShouldBe(NearestNeighborSheetCutOrderStrategy.StrategyId);
    }

    [Fact]
    public void BezProvidera_NemaPonudeNiNaredbe()
    {
        var nesting = Grid2x2(withCutOrder: false);

        nesting.CutOrderStrategies.ShouldBeEmpty();
        nesting.HasCutOrderStrategies.ShouldBeFalse();
        nesting.ApplyCutOrderCommand.CanExecute(null).ShouldBeFalse();
    }

    [Fact]
    public void JedanKomad_NaredbaOnemogucena()
    {
        var stock = new SheetStock
        {
            Material = "Čelik", ThicknessMm = 5.0, Width = 250, Height = 3000, Quantity = 1,
        };

        var nesting = new NestingViewModel(
            Job(stock), sheetDialog: null,
            composer: new SheetProgramComposer(new ToolpathTransformService()),
            cutOrder: Provider());

        nesting.OpenSheetFor(nesting.Groups[0], stock);
        nesting.ApplyCutOrderCommand.CanExecute(null).ShouldBeFalse();   // prazan lim

        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        nesting.ApplyCutOrderCommand.CanExecute(null).ShouldBeFalse();   // jedan komad — nema što presložiti

        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        nesting.ApplyCutOrderCommand.CanExecute(null).ShouldBeTrue();
    }

    /// <summary>Odabir u biraču sam po sebi NIŠTA ne mijenja — red se prekraja tek naredbom.</summary>
    [Fact]
    public void SamoOdabirUBiracu_NeMijenjaRed()
    {
        var nesting = Grid2x2();
        var before = Corners(nesting);

        nesting.SelectedCutOrderStrategyId = ZigZagSheetCutOrderStrategy.StrategyId;

        Corners(nesting).ShouldBe(before);
        nesting.AppliedCutOrderStrategyId.ShouldBe(ManualSheetCutOrderStrategy.StrategyId);
    }

    /// <summary>N2d: „prvi klik označi" — odabir ide kroz stvarnu gestu.</summary>
    private static Guid SelectFirst(NestingViewModel nesting)
    {
        var box = nesting.OpenSheetPlacements[0].Placement.BoundingBox;
        var center = new Point2((box.MinX + box.MaxX) / 2.0, (box.MinY + box.MaxY) / 2.0);
        nesting.BeginDrag(center);
        nesting.EndDrag(center);
        return nesting.SelectedPlacementIds.ShouldHaveSingleItem();
    }
}
