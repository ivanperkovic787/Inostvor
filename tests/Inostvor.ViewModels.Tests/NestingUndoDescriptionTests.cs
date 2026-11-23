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
/// POVIJEST KOJA GOVORI ISTINU O SEBI (zahtjev Ivana): ↶ je siv dok nema izmjene, a kad je ima, tooltip kaže
/// ŠTO će se poništiti — i to se mijenja odmah nakon Undo/Redo.
///
/// <para>Opis se OBAVEZNO provjerava preko stvarnog <see cref="IUndoService.UndoDescription"/>, dakle preko
/// sadržaja povijesti, a ne preko niza koji ViewModel sastavi (odluka Ivana). Inače bi test mogao biti zelen
/// nad lijepim tekstom dok povijest zapravo nosi generički „Izmjena projekta".</para>
/// </summary>
public sealed class NestingUndoDescriptionTests : IDisposable
{
    private static readonly MachineProfile Plazma = new()
    {
        Id = Guid.Parse("55555555-5555-5555-5555-555555555555"),
        Name = "Plazma",
        PostProcessorId = "inostvor.post.mach3",
    };

    private ProjectSession _session = null!;
    private JobViewModel _job = null!;
    private NestingViewModel _nesting = null!;
    private UndoRedoService _undo = null!;
    private UndoCoordinator _coordinator = null!;

    public void Dispose() => _session?.Dispose();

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
        return new ToolpathProgram(
            [
                new CutSequence(1, pierce,
                    [new CutMove(new LineSeg(pierce, new Point2(60, 10)), MoveKind.Cut, 3000.0)])
                {
                    PierceTime = 0.6,
                },
            ],
            [new RapidMove(new Point2(0, 0), pierce)],
            TechnologySettings.Default with { FeedRate = 3000.0, RapidRate = 6000.0, PierceTime = 0.6 },
            new ToolpathStatistics(50, 14.1, 1, 0.14, 0.6, 1));
    }

    /// <summary>Posao s limom otvorenim i tri komada složena — povijest se resetira NAKON slaganja.</summary>
    /// <param name="sRasporedom">M5: s gabaritnim raspoređivačem (zadano bez, kao prije).</param>
    private void Create(bool sRasporedom = false)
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
            Quantity = 3,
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
            _job,
            sheetDialog: null,
            composer: new SheetProgramComposer(new ToolpathTransformService()),
            arrange: sRasporedom ? new SheetArrangeStrategyProvider([new RowSheetArrangeStrategy()]) : null);

        _job.LoadDocument(new ProjectDocument { Name = "Test", Parts = [part], Sheets = [stock] });

        _nesting.OpenSheetFor(_nesting.Groups[0], stock);
        for (var i = 0; i < 3; i++)
        {
            _nesting.PlaceOnOpenSheet(_nesting.OpenSheetParts[0]);
        }

        _undo = new UndoRedoService();
        _coordinator = new UndoCoordinator(
            _undo, _job, _session,
            () => _job.ToDocument(new ProjectDocument { Name = _job.ProjectName }),
            doc => { _session.Update(doc); _job.LoadDocument(doc); });

        // Zrcali Open: povijest se briše i ovo stanje postaje polazna točka.
        _coordinator.Reset();
    }

    private void SelectFirst()
    {
        var center = _nesting.OpenSheetPlacements[0].Placement.BoundingBox.Center;
        _nesting.BeginDrag(center);
        _nesting.EndDrag(center);
        _nesting.SelectedPlacementCount.ShouldBe(1);
    }

    // ---- 1. Open → prazna povijest, ↶ siv ------------------------------------------------------------

    [Fact]
    public void NakonOpena_PovijestJePrazna()
    {
        Create();

        _undo.CanUndo.ShouldBeFalse();
        _undo.CanRedo.ShouldBeFalse();
        _undo.UndoDescription.ShouldBeNull();
    }

    // ---- 2./3. Jedna promjena → korak s KONKRETNIM imenom --------------------------------------------

    [Theory]
    [InlineData("Zakretanje 90° ulijevo")]
    [InlineData("Zakretanje 90° udesno")]
    [InlineData("Okretanje za 180°")]
    [InlineData("Zrcaljenje vodoravno")]
    [InlineData("Zrcaljenje okomito")]
    public void Orijentacija_ImenujeKorak(string ocekivano)
    {
        Create();
        SelectFirst();

        switch (ocekivano)
        {
            case "Zakretanje 90° ulijevo": _nesting.RotateSelectionLeftCommand.Execute(null); break;
            case "Zakretanje 90° udesno": _nesting.RotateSelectionRightCommand.Execute(null); break;
            case "Okretanje za 180°": _nesting.RotateSelectionHalfTurnCommand.Execute(null); break;
            case "Zrcaljenje vodoravno": _nesting.MirrorSelectionHorizontalCommand.Execute(null); break;
            default: _nesting.MirrorSelectionVerticalCommand.Execute(null); break;
        }

        _undo.CanUndo.ShouldBeTrue();
        _undo.UndoDescription.ShouldBe(ocekivano);
    }

    [Fact]
    public void NulTocka_ImenujeKorak()
    {
        Create();

        _nesting.SetWorkOriginAnchor(OriginAnchor.Center);

        _undo.UndoDescription.ShouldBe("Nul-točka lima");
    }

    [Fact]
    public void Redoslijed_ImenujeKorak()
    {
        Create();
        SelectFirst();

        _nesting.MoveSelectionBackwardCommand.Execute(null);

        _undo.UndoDescription.ShouldBe("Reži kasnije");
    }

    /// <summary>Uklanjanje nosi BROJ komada — operater prije poništavanja vidi koliko ih se vraća.</summary>
    [Fact]
    public void Uklanjanje_ImenujeKorakSBrojem()
    {
        Create();
        var box = _nesting.OpenSheetBounds!.Value;
        var from = new Point2(box.MinX - 5, box.MinY - 5);
        var to = new Point2(box.MaxX + 5, box.MaxY + 5);
        _nesting.BeginDrag(from, edgeTolerance: 0.0, bandThreshold: 0.1);
        _nesting.DragTo(to);
        _nesting.EndDrag(to);
        _nesting.SelectedPlacementCount.ShouldBe(3);

        _nesting.RemoveSelectedPlacement();

        _undo.UndoDescription.ShouldBe("Uklanjanje 3 s lima");
    }

    // ---- 4./5. Undo → opisi se pomiču na sljedeći korak ----------------------------------------------

    /// <summary>
    /// JEZGRA UX-a: nakon Undoa ↶ mora opisivati PRETHODNU izmjenu, a ↷ onu koja je upravo poništena.
    /// Zadržan natpis bio bi gori od praznog — izgledao bi točno, a opisivao stanje koje više ne postoji.
    /// </summary>
    [Fact]
    public void UndoIRedo_PomicuOpiseNaSljedeciKorak()
    {
        Create();
        SelectFirst();

        _nesting.RotateSelectionLeftCommand.Execute(null);   // korak 1
        _nesting.SetWorkOriginAnchor(OriginAnchor.Center);   // korak 2

        _undo.UndoDescription.ShouldBe("Nul-točka lima");
        _undo.RedoDescription.ShouldBeNull();

        _coordinator.Undo();

        _undo.UndoDescription.ShouldBe("Zakretanje 90° ulijevo");
        _undo.RedoDescription.ShouldBe("Nul-točka lima");

        _coordinator.Undo();

        _undo.CanUndo.ShouldBeFalse();
        _undo.UndoDescription.ShouldBeNull();
        _undo.RedoDescription.ShouldBe("Zakretanje 90° ulijevo");

        _coordinator.Redo();

        _undo.UndoDescription.ShouldBe("Zakretanje 90° ulijevo");
        _undo.RedoDescription.ShouldBe("Nul-točka lima");
    }

    /// <summary>
    /// N5.11 M3: zaključavanje je JEDAN imenovani korak povijesti; Undo ga vraća, Redo ponovno primjenjuje — i
    /// zastavica preživljava snimku dokumenta (isti put kao spremanje projekta).
    /// </summary>
    [Fact]
    public void Zakljucavanje_ImenujeKorak_UndoIRedo()
    {
        Create();
        SelectFirst();
        var id = _nesting.OpenSheet!.Placements[0].Id;

        _nesting.LockSelectionCommand.Execute(null);

        _undo.UndoDescription.ShouldBe("Zaključavanje");
        _nesting.OpenSheet!.Placements.Single(p => p.Id == id).LockedByUser.ShouldBeTrue();

        _coordinator.Undo();
        _nesting.OpenSheet!.Placements.Single(p => p.Id == id).LockedByUser.ShouldBeFalse();
        _undo.CanUndo.ShouldBeFalse();

        _coordinator.Redo();
        _nesting.OpenSheet!.Placements.Single(p => p.Id == id).LockedByUser.ShouldBeTrue();
        _undo.UndoDescription.ShouldBe("Zaključavanje");
    }

    /// <summary>Paket C-3: povlačenje jednog komada izvan lima + hvatanje pri otpuštanju je JEDAN korak; Undo/Redo ga vraćaju.</summary>
    [Fact]
    public void SnapNaOtpustanju_JedanKomad_UndoIRedo()
    {
        Create();
        _nesting.SnapOnRelease = true;
        SelectFirst();
        var id = _nesting.OpenSheet!.Placements[0].Id;
        var prije = _nesting.OpenSheet!.Placements.Single(p => p.Id == id).Position;
        var c = _nesting.OpenSheetPlacements[0].Placement.BoundingBox.Center;

        _nesting.BeginDrag(c);
        var cilj = new Point2(c.X + 5000.0, c.Y);   // udesno preko ruba lima (komad je na lijevoj margini)
        _nesting.DragTo(cilj);
        _nesting.EndDrag(cilj);

        var poslije = _nesting.OpenSheet!.Placements.Single(p => p.Id == id).Position;
        poslije.ShouldNotBe(prije);
        var box = _nesting.OpenSheetPlacements.Single(p => p.Placement.Id == id).Placement.BoundingBox;
        box.MinX.ShouldBeGreaterThanOrEqualTo(_nesting.OpenSheet!.EdgeMarginMm - 0.11);
        _undo.CanUndo.ShouldBeTrue();

        _coordinator.Undo();
        _nesting.OpenSheet!.Placements.Single(p => p.Id == id).Position.ShouldBe(prije);
        _undo.CanUndo.ShouldBeFalse();

        _coordinator.Redo();
        _nesting.OpenSheet!.Placements.Single(p => p.Id == id).Position.ShouldBe(poslije);
    }

    /// <summary>Paket C-3: grupa odabranih komada hvata se kao cjelina (međusobni položaj očuvan); Undo/Redo vraćaju sve članove.</summary>
    [Fact]
    public void SnapNaOtpustanju_Grupa_ZadrzavaMedusobniPolozaj_UndoIRedo()
    {
        Create();
        _nesting.SnapOnRelease = true;
        var okvir = _nesting.OpenSheetBounds!.Value;
        var from = new Point2(okvir.MinX - 5, okvir.MinY - 5);
        var to = new Point2(okvir.MaxX + 5, okvir.MaxY + 5);
        _nesting.BeginDrag(from, edgeTolerance: 0.0, bandThreshold: 0.1);
        _nesting.DragTo(to);
        _nesting.EndDrag(to);
        _nesting.SelectedPlacementCount.ShouldBe(3);

        var prije = _nesting.OpenSheet!.Placements.ToDictionary(p => p.Id, p => p.Position);
        var ids = prije.Keys.ToList();
        var c = _nesting.OpenSheetPlacements[0].Placement.BoundingBox.Center;
        _nesting.BeginDrag(c);
        var cilj = new Point2(c.X + 5000.0, c.Y);   // udesno preko ruba: grupa se uvlači na desnu marginu
        _nesting.DragTo(cilj);
        _nesting.EndDrag(cilj);

        var poslije = _nesting.OpenSheet!.Placements.ToDictionary(p => p.Id, p => p.Position);
        var d0 = new Point2(poslije[ids[0]].X - prije[ids[0]].X, poslije[ids[0]].Y - prije[ids[0]].Y);
        d0.X.ShouldNotBe(0.0);
        foreach (var id in ids)
        {
            (poslije[id].X - prije[id].X).ShouldBe(d0.X, 1e-9);
            (poslije[id].Y - prije[id].Y).ShouldBe(d0.Y, 1e-9);
        }

        var margina = _nesting.OpenSheet!.EdgeMarginMm - 0.11;
        _nesting.OpenSheetPlacements.ShouldAllBe(p => p.Placement.BoundingBox.MinX >= margina && p.Placement.BoundingBox.MinY >= margina);

        _coordinator.Undo();
        foreach (var id in ids)
        {
            _nesting.OpenSheet!.Placements.Single(p => p.Id == id).Position.ShouldBe(prije[id]);
        }

        _coordinator.Redo();
        foreach (var id in ids)
        {
            _nesting.OpenSheet!.Placements.Single(p => p.Id == id).Position.ShouldBe(poslije[id]);
        }
    }

    /// <summary>
    /// N5.11 M5: „Rasporedi sve" je JEDAN imenovani korak koji obuhvaća i lim i traku — Undo vraća oboje.
    /// </summary>
    [Fact]
    public void RasporediSve_JedanKorak_UndoVracaLimITraku()
    {
        Create(sRasporedom: true);
        SelectFirst();
        _nesting.RemoveSelectedPlacement();   // manjak 1 u traci
        _nesting.OpenSheetParts[0].Placed.ShouldBe(2);
        var limPrije = _nesting.OpenSheet!.Placements.Select(p => p.Id).ToList();

        _nesting.ArrangeAllOnOpenSheet().ShouldBe(SheetArrangeOperationOutcome.Success);

        _nesting.OpenSheet!.Placements.Count.ShouldBe(3);
        _nesting.OpenSheetParts[0].Placed.ShouldBe(3);
        _undo.UndoDescription.ShouldBe("Rasporedi sve");

        _coordinator.Undo();

        _nesting.OpenSheet!.Placements.Select(p => p.Id).ShouldBe(limPrije);
        _nesting.OpenSheetParts[0].Placed.ShouldBe(2);
    }

    /// <summary>
    /// Undo i Redo brišu poruku skočnog statusa — ona opisuje stanje koje je upravo vraćeno ili ponovljeno. Brisanje
    /// nije korak povijesti.
    /// </summary>
    [Fact]
    public void UndoIRedo_BriseSkocniStatus_BezNovogKoraka()
    {
        Create(sRasporedom: true);
        SelectFirst();
        _nesting.RemoveSelectedPlacement();
        _nesting.ArrangeAllOnOpenSheet().ShouldBe(SheetArrangeOperationOutcome.Success);
        _nesting.ArrangeStatus.ShouldNotBeEmpty();

        _coordinator.Undo();
        _nesting.ArrangeStatus.ShouldBeEmpty("Undo");
        _undo.RedoDescription.ShouldBe("Rasporedi sve", "brisanje statusa ne smije dirati povijest");

        _nesting.ArrangeStatus = "stara poruka";
        _coordinator.Redo();
        _nesting.ArrangeStatus.ShouldBeEmpty("Redo");
        _undo.UndoDescription.ShouldBe("Rasporedi sve");
    }

    /// <summary>
    /// Restore NE smije ostaviti ime iza sebe. Bez čišćenja bi ime poništene geste sjelo na sljedeću,
    /// posve nepovezanu izmjenu — i tooltip bi lagao uvjerljivo.
    /// </summary>
    [Fact]
    public void ImeSePotrosi_INeCuriUSljedeciKorak()
    {
        Create();
        SelectFirst();

        _nesting.RotateSelectionLeftCommand.Execute(null);
        _coordinator.Undo();

        // Sljedeća izmjena je DRUGA gesta — mora nositi svoje ime, ne zaostalo.
        _nesting.SetWorkOriginAnchor(OriginAnchor.Center);

        _undo.UndoDescription.ShouldBe("Nul-točka lima");
    }
}
