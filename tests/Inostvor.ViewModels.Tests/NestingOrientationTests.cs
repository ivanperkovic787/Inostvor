using System.Globalization;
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
/// A2.1 na razini ViewModela: rotacija i zrcaljenje odabranih komada.
///
/// FIXTURE: pravokutnik 200×100 čija geometrija leži na X ∈ [500,700], Y ∈ [300,400] u koordinatama DIJELA —
/// dakle DALEKO od ishodišta. To je jedini fixture na kojem se vidi razlika između „zavrti na mjestu" i
/// „promijeni kut pa neka leti"; oblik oko (0,0) bi prošao i bez kompenzacije.
/// </summary>
public sealed class NestingOrientationTests
{
    private const double Tol = 1e-9;

    private static readonly MachineProfile Plazma = new()
    {
        Id = Guid.Parse("77777777-7777-7777-7777-777777777777"),
        Name = "Plazma",
        PostProcessorId = "inostvor.post.mach3",
    };

    private static IReadOnlyList<Contour> FarRectangle()
    {
        var entities = new[]
        {
            new ImportedEntity(
            [
                new LineSeg(new Point2(500, 300), new Point2(700, 300)),
                new LineSeg(new Point2(700, 300), new Point2(700, 400)),
                new LineSeg(new Point2(700, 400), new Point2(500, 400)),
                new LineSeg(new Point2(500, 400), new Point2(500, 300)),
            ], "0", "TEST", null),
        };

        return new ContourClassifier().Classify(
            new ContourBuilder().Build(entities, ContourBuildSettings.Default).Contours);
    }

    /// <summary>Jedna sekvenca unutar komada, da lim ima putanju koju rotacija mora pomaknuti.</summary>
    private static ToolpathProgram PartProgram()
    {
        var pierce = new Point2(510, 310);
        var seq = new CutSequence(1, pierce,
            [new CutMove(new LineSeg(pierce, new Point2(690, 310)), MoveKind.Cut, 3000.0)])
        {
            PierceTime = 0.6,
        };

        return new ToolpathProgram(
            [seq], [new RapidMove(new Point2(0, 0), pierce)],
            TechnologySettings.Default with { FeedRate = 3000.0, RapidRate = 6000.0, PierceTime = 0.6 },
            new ToolpathStatistics(180, 600, 3.6, 6.0, 0.6, 1));
    }

    private static (JobViewModel Job, NestingViewModel Nesting) Build()
    {
        var stock = new SheetStock
        {
            Material = "Čelik", ThicknessMm = 5.0, Width = 3000, Height = 3000, Quantity = 1,
        };

        var part = new Part
        {
            Name = "Daleki pravokutnik",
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
                        Contours = FarRectangle(),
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
        return (job, nesting);
    }

    private static NestingViewModel WithParts(int count)
    {
        var (_, nesting) = Build();
        for (var i = 0; i < count; i++)
        {
            nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        }

        return nesting;
    }

    /// <summary>
    /// N2d: „prvi klik označi". Klik ZAMJENJUJE selekciju (<c>ResolveClick</c> → <c>SetSelection([hit])</c>),
    /// pa se ovim bira točno jedan komad.
    /// </summary>
    private static void Select(NestingViewModel nesting, int index)
    {
        var centar = CenterOf(nesting, index);
        nesting.BeginDrag(centar);
        nesting.EndDrag(centar);
        nesting.SelectedPlacementIds.ShouldContain(nesting.OpenSheetPlacements[index].Placement.Id);
    }

    /// <summary>
    /// Višestruki odabir ide RUBBER-BANDOM, jer klik selekciju zamjenjuje, ne dopunjuje. Okvir se razvlači iz
    /// praznine ispod komada prema gore-desno; „window" način traži da komad bude CIJELI unutar okvira.
    /// </summary>
    private static void SelectByBand(NestingViewModel nesting, Aabb band)
    {
        var from = new Point2(band.MinX, band.MinY);
        var to = new Point2(band.MaxX, band.MaxY);

        nesting.BeginDrag(from, edgeTolerance: 0.0, bandThreshold: 0.1);
        nesting.DragTo(to);
        nesting.EndDrag(to);
    }

    private static Point2 CenterOf(NestingViewModel nesting, int index)
        => nesting.OpenSheetPlacements[index].Placement.BoundingBox.Center;

    private static void ShouldBeAt(Point2 actual, Point2 expected)
    {
        actual.X.ShouldBe(expected.X, Tol);
        actual.Y.ShouldBe(expected.Y, Tol);
    }

    // ---- CanExecute ----------------------------------------------------------------------------------

    [Fact]
    public void BezSelekcije_NaredbeOnemogucene()
    {
        var nesting = WithParts(2);

        nesting.CanOrientSelection.ShouldBeFalse();
        nesting.RotateSelectionLeftCommand.CanExecute(null).ShouldBeFalse();
        nesting.MirrorSelectionVerticalCommand.CanExecute(null).ShouldBeFalse();
    }

    [Fact]
    public void SaSelekcijom_NaredbeOmogucene()
    {
        var nesting = WithParts(2);

        Select(nesting, 0);

        nesting.CanOrientSelection.ShouldBeTrue();
        nesting.RotateSelectionLeftCommand.CanExecute(null).ShouldBeTrue();
        nesting.RotateSelectionRightCommand.CanExecute(null).ShouldBeTrue();
        nesting.RotateSelectionHalfTurnCommand.CanExecute(null).ShouldBeTrue();
        nesting.MirrorSelectionHorizontalCommand.CanExecute(null).ShouldBeTrue();
        nesting.MirrorSelectionVerticalCommand.CanExecute(null).ShouldBeTrue();
    }

    // ---- Rotacija na mjestu --------------------------------------------------------------------------

    /// <summary>JEZGRA: komad se zavrti, ali mu središte ostane gdje je bilo.</summary>
    [Fact]
    public void Rotacija_KomadOstajeNaMjestu()
    {
        var nesting = WithParts(1);
        Select(nesting, 0);
        var prije = CenterOf(nesting, 0);

        nesting.RotateSelectionLeftCommand.Execute(null);

        ShouldBeAt(CenterOf(nesting, 0), prije);
    }

    [Fact]
    public void Rotacija90_ZamjenjujeSirinuIVisinu()
    {
        var nesting = WithParts(1);
        Select(nesting, 0);
        var prije = nesting.OpenSheetPlacements[0].Placement.BoundingBox;

        nesting.RotateSelectionRightCommand.Execute(null);

        var poslije = nesting.OpenSheetPlacements[0].Placement.BoundingBox;
        poslije.Width.ShouldBe(prije.Height, Tol);
        poslije.Height.ShouldBe(prije.Width, Tol);
    }

    [Fact]
    public void CetiriRotacije_VracajuNaPocetno()
    {
        var nesting = WithParts(1);
        Select(nesting, 0);
        var pocetni = nesting.OpenSheet.ShouldNotBeNull().Placements[0];

        for (var i = 0; i < 4; i++)
        {
            nesting.RotateSelectionLeftCommand.Execute(null);
        }

        var zavrsni = nesting.OpenSheet.ShouldNotBeNull().Placements[0];
        zavrsni.RotationDegrees.ShouldBe(0.0, Tol);
        ShouldBeAt(zavrsni.Position, pocetni.Position);
    }

    /// <summary>Svaki odabrani komad se vrti oko SVOG središta — razmaci grupe ostaju (odluka Ivana).</summary>
    [Fact]
    public void ViseOdabranih_SvakiOkoSvogSredista()
    {
        var nesting = WithParts(3);

        // Okvir obuhvaća prva dva komada (kutovi na X = 0 i 210, širina 200), treći (X = 420) ostaje izvan.
        SelectByBand(nesting, new Aabb(-50, -50, 415, 150));
        nesting.SelectedPlacementIds.Count.ShouldBe(2);

        var prije = new[] { CenterOf(nesting, 0), CenterOf(nesting, 1), CenterOf(nesting, 2) };

        nesting.RotateSelectionHalfTurnCommand.Execute(null);

        ShouldBeAt(CenterOf(nesting, 0), prije[0]);
        ShouldBeAt(CenterOf(nesting, 1), prije[1]);
        ShouldBeAt(CenterOf(nesting, 2), prije[2]);   // neodabran — ni kut ni pozicija

        var placements = nesting.OpenSheet.ShouldNotBeNull().Placements;
        placements[0].RotationDegrees.ShouldBe(180.0, Tol);
        placements[1].RotationDegrees.ShouldBe(180.0, Tol);
        placements[2].RotationDegrees.ShouldBe(0.0, Tol);   // neodabran ostaje netaknut
    }

    // ---- Zrcaljenje ----------------------------------------------------------------------------------

    [Fact]
    public void Zrcaljenje_KomadOstajeNaMjestu()
    {
        var nesting = WithParts(1);
        Select(nesting, 0);
        var prije = CenterOf(nesting, 0);

        nesting.MirrorSelectionHorizontalCommand.Execute(null);

        ShouldBeAt(CenterOf(nesting, 0), prije);
        nesting.OpenSheet.ShouldNotBeNull().Placements[0].Mirror.ShouldBe(MirrorMode.Horizontal);
    }

    [Fact]
    public void Zrcaljenje_IstaOsDvaputVraca()
    {
        var nesting = WithParts(1);
        Select(nesting, 0);

        nesting.MirrorSelectionVerticalCommand.Execute(null);
        nesting.MirrorSelectionVerticalCommand.Execute(null);

        nesting.OpenSheet.ShouldNotBeNull().Placements[0].Mirror.ShouldBe(MirrorMode.None);
    }

    [Fact]
    public void Zrcaljenje_DrugaOsPreuzima()
    {
        var nesting = WithParts(1);
        Select(nesting, 0);

        nesting.MirrorSelectionHorizontalCommand.Execute(null);
        nesting.MirrorSelectionVerticalCommand.Execute(null);

        nesting.OpenSheet.ShouldNotBeNull().Placements[0].Mirror.ShouldBe(MirrorMode.Vertical);
    }

    // ---- Granice prema N3 i N4c ----------------------------------------------------------------------

    /// <summary>
    /// Rotacija je promjena GEOMETRIJE, ne odluke o redoslijedu. Lista, redni brojevi i oznaka strategije
    /// ostaju netaknuti — za razliku od ručnog pomaka po redoslijedu, koji oznaku vraća na `manual`.
    /// </summary>
    [Fact]
    public void Rotacija_NeDiraRedoslijedNiOznakuStrategije()
    {
        var nesting = WithParts(3);
        var idPrije = nesting.OpenSheet.ShouldNotBeNull().Placements.Select(p => p.Id).ToList();
        var oznakaPrije = nesting.AppliedCutOrderStrategyId;
        Select(nesting, 1);

        nesting.RotateSelectionLeftCommand.Execute(null);

        nesting.OpenSheet.ShouldNotBeNull().Placements.Select(p => p.Id).ShouldBe(idPrije);
        nesting.OpenSheetPlacements.Select(p => p.CutOrder).ShouldBe([1, 2, 3]);
        nesting.AppliedCutOrderStrategyId.ShouldBe(oznakaPrije);
    }

    [Fact]
    public void Rotacija_CuvaSelekciju()
    {
        var nesting = WithParts(2);
        Select(nesting, 0);
        var odabran = nesting.SelectedPlacementIds.ShouldHaveSingleItem();

        nesting.RotateSelectionLeftCommand.Execute(null);

        nesting.SelectedPlacementIds.ShouldHaveSingleItem().ShouldBe(odabran);
    }

    // ---- Nizvodno: putanja i gabarit reza ------------------------------------------------------------

    [Fact]
    public void Rotacija_PreracunavaPutanjuLima()
    {
        var nesting = WithParts(1);
        Select(nesting, 0);
        var prije = nesting.SheetToolpath.ShouldNotBeNull().Sequences[0].PiercePoint;

        nesting.RotateSelectionLeftCommand.Execute(null);

        nesting.SheetToolpath.ShouldNotBeNull().Sequences[0].PiercePoint.ShouldNotBe(prije);
    }

    /// <summary>B: gabarit reza se zakrene zajedno s komadom.</summary>
    [Fact]
    public void Rotacija_PreracunavaGabaritReza()
    {
        var nesting = WithParts(1);
        Select(nesting, 0);
        var prije = nesting.SheetCutBounds!.Value;

        nesting.RotateSelectionRightCommand.Execute(null);

        var poslije = nesting.SheetCutBounds!.Value;
        poslije.Width.ShouldBe(prije.Height, 1e-6);
        poslije.Height.ShouldBe(prije.Width, 1e-6);
    }

    // ---- A2.2: numerički unos pozicije ---------------------------------------------------------------

    [Fact]
    public void BezJednogOdabranog_UnosPozicijeOnemogucen()
    {
        var nesting = WithParts(3);

        nesting.CanApplyPosition.ShouldBeFalse();          // ništa odabrano
        nesting.PositionXText.ShouldBe("");

        SelectByBand(nesting, new Aabb(-50, -50, 700, 150));

        nesting.SelectedPlacementIds.Count.ShouldBe(3);
        nesting.CanApplyPosition.ShouldBeFalse();          // troje odabranih — jedna koordinata nema značenje
    }

    /// <summary>Polja pokazuju STVARNI kut gabarita, ne `Position` (koji je ovdje 500 mm drugdje).</summary>
    [Fact]
    public void OdabirJednog_PoljaPokazujuKutGabarita()
    {
        var nesting = WithParts(1);

        Select(nesting, 0);

        nesting.CanApplyPosition.ShouldBeTrue();
        var box = nesting.OpenSheetPlacements[0].Placement.BoundingBox;
        nesting.PositionXText.ShouldBe(box.MinX.ToString("0.###", CultureInfo.InvariantCulture));
        nesting.PositionYText.ShouldBe(box.MinY.ToString("0.###", CultureInfo.InvariantCulture));
    }

    [Fact]
    public void UnosPozicije_PremjestaKomad()
    {
        var nesting = WithParts(1);
        Select(nesting, 0);

        nesting.PositionXText = "250";
        nesting.PositionYText = "175";
        nesting.ApplyPositionCommand.Execute(null);

        var box = nesting.OpenSheetPlacements[0].Placement.BoundingBox;
        box.MinX.ShouldBe(250.0, Tol);
        box.MinY.ShouldBe(175.0, Tol);
    }

    /// <summary>Zarez i točka su isti decimalni znak — operater ne mora paziti na raspored tipkovnice.</summary>
    [Fact]
    public void UnosPozicije_PrimaZarezITocku()
    {
        var nesting = WithParts(1);
        Select(nesting, 0);

        nesting.PositionXText = "12,5";
        nesting.PositionYText = "7.25";
        nesting.ApplyPositionCommand.Execute(null);

        var box = nesting.OpenSheetPlacements[0].Placement.BoundingBox;
        box.MinX.ShouldBe(12.5, Tol);
        box.MinY.ShouldBe(7.25, Tol);
    }

    [Fact]
    public void UnosPozicije_PrimaNegativne()
    {
        var nesting = WithParts(1);
        Select(nesting, 0);

        nesting.PositionXText = "-40";
        nesting.PositionYText = "-15";
        nesting.ApplyPositionCommand.Execute(null);

        var box = nesting.OpenSheetPlacements[0].Placement.BoundingBox;
        box.MinX.ShouldBe(-40.0, Tol);
        box.MinY.ShouldBe(-15.0, Tol);
    }

    /// <summary>Neispravan unos NE pomiče komad i vraća prikaz na stvarno stanje — bez tihog nul-pomaka.</summary>
    [Fact]
    public void NeispravanUnos_NePomiceIVracaPrikaz()
    {
        var nesting = WithParts(1);
        Select(nesting, 0);
        var prije = nesting.OpenSheetPlacements[0].Placement.BoundingBox;

        nesting.PositionXText = "abc";
        nesting.ApplyPositionCommand.Execute(null);

        nesting.OpenSheetPlacements[0].Placement.BoundingBox.ShouldBe(prije);
        nesting.PositionXText.ShouldBe(prije.MinX.ToString("0.###", CultureInfo.InvariantCulture));
    }

    /// <summary>Prazno polje nije 0 (za razliku od Single Parta) — apsolutna koordinata mora biti upisana.</summary>
    [Fact]
    public void PraznoPolje_NePomice()
    {
        var nesting = WithParts(1);
        Select(nesting, 0);
        var prije = nesting.OpenSheetPlacements[0].Placement.BoundingBox;

        nesting.PositionYText = "";
        nesting.ApplyPositionCommand.Execute(null);

        nesting.OpenSheetPlacements[0].Placement.BoundingBox.ShouldBe(prije);
    }

    /// <summary>Rotacija pomiče kut gabarita, pa polja moraju pokazati novo stanje bez novog odabira.</summary>
    [Fact]
    public void RotacijaOsvjezavaPolja()
    {
        var nesting = WithParts(1);
        Select(nesting, 0);
        var prije = nesting.PositionYText;

        nesting.RotateSelectionLeftCommand.Execute(null);

        var box = nesting.OpenSheetPlacements[0].Placement.BoundingBox;
        nesting.PositionYText.ShouldBe(box.MinY.ToString("0.###", CultureInfo.InvariantCulture));
        nesting.PositionYText.ShouldNotBe(prije);
    }

    [Fact]
    public void UnosPozicije_NeDiraRedoslijed()
    {
        var nesting = WithParts(3);
        Select(nesting, 1);
        var idPrije = nesting.OpenSheet.ShouldNotBeNull().Placements.Select(p => p.Id).ToList();

        nesting.PositionXText = "800";
        nesting.PositionYText = "800";
        nesting.ApplyPositionCommand.Execute(null);

        nesting.OpenSheet.ShouldNotBeNull().Placements.Select(p => p.Id).ShouldBe(idPrije);
        nesting.OpenSheetPlacements.Select(p => p.CutOrder).ShouldBe([1, 2, 3]);
    }

    /// <summary>
    /// Jedan klik = jedan korak povijesti. `ReplaceSheet` javlja `EditedWithoutReprocess` točno jednom po
    /// potvrđenoj promjeni, pa `UndoCoordinator` snimi jedan snapshot — bez obzira koliko je komada odabrano.
    /// </summary>
    [Fact]
    public void JednaNaredba_JedanSignalPovijesti()
    {
        var (job, nesting) = Build();
        for (var i = 0; i < 3; i++)
        {
            nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        }

        SelectByBand(nesting, new Aabb(-50, -50, 700, 150));
        nesting.SelectedPlacementIds.Count.ShouldBe(3);

        var signals = 0;
        job.EditedWithoutReprocess += (_, _) => signals++;

        nesting.RotateSelectionHalfTurnCommand.Execute(null);

        signals.ShouldBe(1);
    }
}
