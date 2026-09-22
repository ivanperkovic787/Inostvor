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
/// Undo/Redo NAD OTVORENIM LIMOM.
///
/// <para><b>Regresija koju ovi testovi čuvaju (nalaz Ivana):</b> „undo ne radi kod zakretanja i zrcaljenja".
/// Undo motor je bio ispravan — snapshot se uredno vraćao u <c>_job.NestingLayout</c>. Problem je bio što
/// <c>NestingViewModel.OpenSheet</c> drži VLASTITU KOPIJU lima, a <c>Refresh()</c> je provjeravao samo
/// POSTOJI li lim tog Id-a u rasporedu — ne i je li mu se sadržaj promijenio. Lim se Undoom nije brisao, pa
/// je provjera prolazila i canvas je nastavio crtati zastarjelu kopiju.</para>
///
/// <para>Zato se ovdje sve mjeri DOK JE LIM OTVOREN: zatvoreni lim nema kopije i bug se ne bi vidio. Upravo
/// je to i zavaralo u prvom smokeu — nakon Save/Open Undo je „radio", jer lim tada nije bio otvoren.</para>
///
/// <para>Harness je namjerno STVARAN (kao <c>UndoCoordinatorTests</c>): pravi <c>UndoRedoService</c>, pravi
/// <c>JobViewModel</c>, pravi <c>UndoCoordinator</c>. Supstitut ne bi dokazao ništa o ovom kvaru, jer kvar
/// nije u motoru nego u putu obnove prikaza.</para>
/// </summary>
public sealed class NestingUndoTests : IDisposable
{
    private const double Tol = 1e-9;

    private static readonly MachineProfile Plazma = new()
    {
        Id = Guid.Parse("99999999-9999-9999-9999-999999999999"),
        Name = "Plazma",
        PostProcessorId = "inostvor.post.mach3",
    };

    private ProjectSession _session = null!;
    private JobViewModel _job = null!;
    private NestingViewModel _nesting = null!;
    private UndoCoordinator _coordinator = null!;

    public void Dispose() => _session?.Dispose();

    /// <summary>Pravokutnik 100×60 — NAMJERNO nije kvadrat, da se rotacija za 90° vidi u gabaritu.</summary>
    private static IReadOnlyList<Contour> Rect()
    {
        var entities = new[]
        {
            new ImportedEntity(
            [
                new LineSeg(new Point2(0, 0), new Point2(100, 0)),
                new LineSeg(new Point2(100, 0), new Point2(100, 60)),
                new LineSeg(new Point2(100, 60), new Point2(0, 60)),
                new LineSeg(new Point2(0, 60), new Point2(0, 0)),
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

    /// <summary>Posao s jednom pozicijom u <paramref name="quantity"/> komada, lim otvoren i komadi složeni.</summary>
    private void Create(int quantity = 3)
    {
        var stock = new SheetStock
        {
            Material = "Čelik", ThicknessMm = 5.0, Width = 1000, Height = 1000, Quantity = 1,
        };

        var part = new Part
        {
            Name = "Pravokutnik",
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
                        Contours = Rect(),
                        Review = [],
                        HasToolpath = true,
                        Toolpaths = [new PartToolpath { Program = PartProgram() }],
                    },
                })
                .ToList(),
        });

        var shapes = Substitute.For<IShapeTemplateCatalog>();
        shapes.Templates.Returns([]);
        var technologies = Substitute.For<ITechnologyRepository>();
        technologies.GetAll().Returns([]);
        var report = Substitute.For<IManufacturingReportBuilder>();
        report.Build(Arg.Any<ReportContext>()).Returns(new ManufacturingReport { Scope = ReportScope.Job });

        _job = new JobViewModel(
            processor, shapes, technologies, report,
            Substitute.For<IFileHashService>(), new PartStageResolver());

        _session = new ProjectSession(new ProjectDocument { Name = "Test" });

        _nesting = new NestingViewModel(
            _job, sheetDialog: null, composer: new SheetProgramComposer(new ToolpathTransformService()));

        _job.LoadDocument(new ProjectDocument { Name = "Test", Parts = [part], Sheets = [stock] });

        _nesting.OpenSheetFor(_nesting.Groups[0], stock);
        for (var i = 0; i < quantity; i++)
        {
            _nesting.PlaceOnOpenSheet(_nesting.OpenSheetParts[0]);
        }

        // Koordinator se veže TEK SADA i odmah resetira: polazno stanje povijesti je „komadi su složeni",
        // pa prvi Undo poništava baš gestu koju test izvodi, a ne slaganje.
        _coordinator = new UndoCoordinator(new UndoRedoService(), _job, _session, Capture, Apply);
        _coordinator.Reset();
    }

    private ProjectDocument Capture() => _job.ToDocument(new ProjectDocument { Name = _job.ProjectName });

    /// <summary>Zrcali <c>MainViewModel.ApplyDocumentCore</c> u dijelu koji je za nesting relevantan.</summary>
    private void Apply(ProjectDocument document)
    {
        _session.Update(document);
        _job.LoadDocument(document);
    }

    private Placement First => _nesting.OpenSheetPlacements[0].Placement;

    private Aabb FirstBox => First.BoundingBox;

    /// <summary>
    /// Odabir ide STVARNOM gestom (klik na metal komada), ne test-only metodom: naredbe nad limom traže
    /// selekciju, pa bi zaobilazni put testirao nešto što u aplikaciji ne postoji.
    /// </summary>
    private void SelectFirst()
    {
        var center = First.BoundingBox.Center;
        _nesting.BeginDrag(center);
        _nesting.EndDrag(center);
        _nesting.SelectedPlacementCount.ShouldBe(1);
    }

    // ---- Orijentacija: kvar koji je nalaz prijavio --------------------------------------------------

    [Fact]
    public void Undo_VracaRotaciju()
    {
        Create();
        var prije = First.RotationDegrees;
        var okvirPrije = FirstBox;

        SelectFirst();
        _nesting.RotateSelectionLeftCommand.Execute(null);
        First.RotationDegrees.ShouldNotBe(prije);

        _coordinator.Undo();

        First.RotationDegrees.ShouldBe(prije, Tol);
        FirstBox.ShouldBe(okvirPrije);
    }

    [Fact]
    public void Redo_PonovoPrimjenjujeRotaciju()
    {
        Create();
        SelectFirst();
        _nesting.RotateSelectionLeftCommand.Execute(null);
        var poslijeRotacije = First.RotationDegrees;

        _coordinator.Undo();
        _coordinator.Redo();

        First.RotationDegrees.ShouldBe(poslijeRotacije, Tol);
    }

    [Fact]
    public void Undo_VracaZrcaljenje()
    {
        Create();
        First.Mirror.ShouldBe(MirrorMode.None);

        SelectFirst();
        _nesting.MirrorSelectionHorizontalCommand.Execute(null);
        First.Mirror.ShouldBe(MirrorMode.Horizontal);

        _coordinator.Undo();

        First.Mirror.ShouldBe(MirrorMode.None);
    }

    // ---- Ostalo što živi na NestedSheet i dijeli isti put -------------------------------------------

    [Fact]
    public void Undo_VracaPoziciju()
    {
        Create();
        var prije = First.Position;

        SelectFirst();
        _nesting.PositionXText = "400";
        _nesting.PositionYText = "400";
        _nesting.ApplyPositionCommand.Execute(null);
        First.Position.ShouldNotBe(prije);

        _coordinator.Undo();

        First.Position.X.ShouldBe(prije.X, Tol);
        First.Position.Y.ShouldBe(prije.Y, Tol);
    }

    [Fact]
    public void Undo_VracaRedoslijed()
    {
        Create();
        var prije = _nesting.OpenSheetPlacements.Select(p => p.Placement.Id).ToList();

        SelectFirst();
        _nesting.MoveSelectionBackwardCommand.Execute(null);
        _nesting.OpenSheetPlacements.Select(p => p.Placement.Id).ShouldNotBe(prije);

        _coordinator.Undo();

        _nesting.OpenSheetPlacements.Select(p => p.Placement.Id).ShouldBe(prije);
    }

    /// <summary>C: nul-točka je isti obrazac — živi na limu, pa ju je isti kvar pogađao.</summary>
    [Fact]
    public void Undo_VracaNulTocku()
    {
        Create();
        _nesting.SheetWorkOrigin.ShouldBe(Point2.Origin);

        _nesting.SetWorkOriginAnchor(OriginAnchor.Center);
        _nesting.SheetWorkOrigin.ShouldNotBe(Point2.Origin);

        _coordinator.Undo();

        _nesting.SheetWorkOrigin.ShouldBe(Point2.Origin);
        _nesting.SelectedWorkOriginAnchor.ShouldBe(OriginAnchor.BottomLeft);
    }

    [Fact]
    public void Redo_PonovoPrimjenjujeNulTocku()
    {
        Create();
        _nesting.SetWorkOriginAnchor(OriginAnchor.Center);
        var poslije = _nesting.SheetWorkOrigin!.Value;

        _coordinator.Undo();
        _coordinator.Redo();

        _nesting.SheetWorkOrigin!.Value.X.ShouldBe(poslije.X, Tol);
        _nesting.SheetWorkOrigin!.Value.Y.ShouldBe(poslije.Y, Tol);
    }

    /// <summary>
    /// KORIJEN kvara, izravno: otvoreni lim u VM-u mora biti ISTI zapis koji stoji u rasporedu. Dok je ova
    /// tvrdnja istinita, nijedna buduća naredba nad limom ne može ispasti iz povijesti.
    /// </summary>
    [Fact]
    public void OtvoreniLim_OstajeIstovjetanZapisuURasporedu()
    {
        Create();
        SelectFirst();
        _nesting.RotateSelectionLeftCommand.Execute(null);
        _coordinator.Undo();

        var uRasporedu = _job.NestingLayout.ShouldNotBeNull().Sheets
            .Single(s => s.Id == _nesting.OpenSheet!.Id);

        _nesting.OpenSheet.ShouldBe(uRasporedu);
    }
}
