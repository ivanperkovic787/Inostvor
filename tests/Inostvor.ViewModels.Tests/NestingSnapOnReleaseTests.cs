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
/// Paket C-3 (#177): ručno povlačenje je slobodno, a pri OTPUŠTANJU se komad hvata na najbliži dopušteni položaj
/// (margina ruba lima + razmak među komadima). Paket C-18: putanja je po defaultu skrivena; „Kreiraj putanju" ovisi
/// o istoj tehnologiji svih pozicija na limu. Undo/Redo hvatanja pokriva <c>NestingUndoDescriptionTests</c>.
/// </summary>
public sealed class NestingSnapOnReleaseTests
{
    private const double Tol = 0.11;   // SpacingToleranceMm + zaokruživanje

    private static readonly MachineProfile Plazma = new() { Name = "Plazma", PostProcessorId = "inostvor.post.mach3" };

    [Fact]
    public void BezUkljucenogHvatanja_PolozajOtpustanjaOstaje()
    {
        var nesting = Build(5.0, withTechnology: false, "A");
        var minX = nesting.OpenSheetPlacements[0].Placement.BoundingBox.MinX;

        PovuciPrvi(nesting, -300.0, 0.0);

        nesting.OpenSheetPlacements[0].Placement.BoundingBox.MinX.ShouldBe(minX - 300.0, 1e-6);
    }

    [Fact]
    public void RubLima_KomadIzvanLima_UvlaciSeUnutarMargine()
    {
        var nesting = Build(5.0, withTechnology: false, "A");
        nesting.SnapOnRelease = true;

        PovuciPrvi(nesting, -5000.0, -5000.0);

        var margina = nesting.OpenSheet!.EdgeMarginMm;
        var box = nesting.OpenSheetPlacements[0].Placement.BoundingBox;
        box.MinX.ShouldBeGreaterThanOrEqualTo(margina - Tol);
        box.MinY.ShouldBeGreaterThanOrEqualTo(margina - Tol);
        nesting.OpenSheetPlacements[0].IsOutsideSheet.ShouldBeFalse();
    }

    [Fact]
    public void Margina_KomadUBlizini_PomicuSeNaMarginu()
    {
        var nesting = Build(5.0, withTechnology: false, "A");
        nesting.SnapOnRelease = true;
        var margina = nesting.OpenSheet!.EdgeMarginMm;
        var box0 = nesting.OpenSheetPlacements[0].Placement.BoundingBox;

        // Donji lijevi kut gabarita 4 mm ispod margine.
        PovuciPrvi(nesting, (margina - 4.0) - box0.MinX, 0.0);

        var box = nesting.OpenSheetPlacements[0].Placement.BoundingBox;
        box.MinX.ShouldBe(margina, Tol);
    }

    [Fact]
    public void Razmak_KomadPreblizuDrugom_OdmicaSeNaRazmak()
    {
        var nesting = Build(5.0, withTechnology: false, "A", "B");
        nesting.SnapOnRelease = true;
        var prvi = nesting.OpenSheetPlacements[0].Placement.BoundingBox;

        PovuciDrugiNa(nesting, prvi.MaxX + 2.0, prvi.MinY);

        var drugi = nesting.OpenSheetPlacements[1].Placement.BoundingBox;
        nesting.OpenSheetPlacements.ShouldAllBe(p => !p.HasCollision && !p.HasSpacingViolation);
        Razmak(prvi, drugi).ShouldBeGreaterThanOrEqualTo(5.0 - Tol);
    }

    [Fact]
    public void Prepreka_KomadNaDrugomKomadu_ProlaziBezPreklapanja()
    {
        var nesting = Build(5.0, withTechnology: false, "A", "B");
        nesting.SnapOnRelease = true;
        var prvi = nesting.OpenSheetPlacements[0].Placement.BoundingBox;

        PovuciDrugiNa(nesting, prvi.MinX + 20.0, prvi.MinY + 20.0);   // velik preklop

        nesting.OpenSheetPlacements.ShouldAllBe(p => !p.HasCollision && !p.HasSpacingViolation && !p.IsOutsideSheet);
    }

    [Fact]
    public void Grupa_ZadrzavaMedusobniPolozaj()
    {
        var nesting = Build(5.0, withTechnology: false, "A", "B");
        nesting.SnapOnRelease = true;
        var okvir = nesting.OpenSheetBounds!.Value;
        var from = new Point2(okvir.MinX - 5, okvir.MinY - 5);
        var to = new Point2(okvir.MaxX + 5, okvir.MaxY + 5);
        nesting.BeginDrag(from, edgeTolerance: 0.0, bandThreshold: 0.1);
        nesting.DragTo(to);
        nesting.EndDrag(to);
        nesting.SelectedPlacementCount.ShouldBe(2);

        var prije = nesting.OpenSheet!.Placements.Select(p => p.Position).ToList();
        var c = nesting.OpenSheetPlacements[0].Placement.BoundingBox.Center;
        nesting.BeginDrag(c);
        var cilj = new Point2(c.X + 5000.0, c.Y);   // udesno preko ruba: grupa se uvlači na desnu marginu
        nesting.DragTo(cilj);
        nesting.EndDrag(cilj);

        var poslije = nesting.OpenSheet!.Placements.Select(p => p.Position).ToList();
        var dx = poslije[0].X - prije[0].X;
        var dy = poslije[0].Y - prije[0].Y;
        dx.ShouldNotBe(0.0);
        (poslije[1].X - prije[1].X).ShouldBe(dx, 1e-9);
        (poslije[1].Y - prije[1].Y).ShouldBe(dy, 1e-9);
        nesting.OpenSheetPlacements.ShouldAllBe(p => !p.IsOutsideSheet && !p.HasCollision && !p.HasSpacingViolation);
    }

    /// <summary>Margina veća od lima: korisne plohe nema → položaj otpuštanja ostaje (označava se, ne prihvaća kompromis).</summary>
    [Fact]
    public void NedostupanPolozaj_ZadrzavaPolozajOtpustanja()
    {
        var nesting = Build(5.0, withTechnology: false, "A");
        nesting.SnapOnRelease = true;
        nesting.SetOpenSheetSpacing(460.0, 5.0);   // lim 2000 × 1000 → korisna visina 80 mm < komad 100 mm
        var box0 = nesting.OpenSheetPlacements[0].Placement.BoundingBox;

        nesting.OpenSheet!.EdgeMarginMm.ShouldBe(460.0);   // postavka je stvarno primijenjena

        PovuciPrvi(nesting, 37.0, 11.0);

        nesting.OpenSheetPlacements[0].Placement.BoundingBox.MinX.ShouldBe(box0.MinX + 37.0, 1e-6);
        nesting.OpenSheetPlacements[0].Placement.BoundingBox.MinY.ShouldBe(box0.MinY + 11.0, 1e-6);
    }

    // ---- Paket C-18: putanja -------------------------------------------------------------------------------

    [Fact]
    public void Putanja_ZadanoSkrivena()
    {
        var nesting = Build(5.0, withTechnology: true, "A");

        nesting.IsPathVisible.ShouldBeFalse();
    }

    [Fact]
    public void KreirajPutanju_BezTehnologije_NijeDostupnaSRazlogom()
    {
        var nesting = Build(5.0, withTechnology: false, "A");

        nesting.CanTogglePath.ShouldBeFalse();
        nesting.PathToggleReason.ShouldNotBeNullOrEmpty();
        nesting.CreatePathCommand.CanExecute(null).ShouldBeFalse();
    }

    [Fact]
    public void KreirajPutanju_SIstomTehnologijom_Dostupna_PrikazujePutanju_BezPromjenePozicija()
    {
        var nesting = Build(5.0, withTechnology: true, "A", "B");
        var pozicije = nesting.OpenSheet!.Placements.Select(p => (p.Id, p.Position)).ToList();

        nesting.CanTogglePath.ShouldBeTrue();
        nesting.CreatePathCommand.CanExecute(null).ShouldBeTrue();
        nesting.CreatePathCommand.Execute(null);

        nesting.IsPathVisible.ShouldBeTrue();
        nesting.OpenSheet!.Placements.Select(p => (p.Id, p.Position)).ShouldBe(pozicije);

        nesting.IsPathVisible = false;   // skrivanje je samo prikaz
        nesting.OpenSheet!.Placements.Select(p => (p.Id, p.Position)).ShouldBe(pozicije);
    }

    // ---- Harness ---------------------------------------------------------------------------------------------

    private static double Razmak(Aabb a, Aabb b)
    {
        var dx = Math.Max(0.0, Math.Max(a.MinX - b.MaxX, b.MinX - a.MaxX));
        var dy = Math.Max(0.0, Math.Max(a.MinY - b.MaxY, b.MinY - a.MaxY));
        return Math.Sqrt((dx * dx) + (dy * dy));
    }

    /// <summary>Odabere prvi komad (klik) pa ga povuče za (dx, dy); vraća ciljnu točku kursora.</summary>
    private static Point2 PovuciPrvi(NestingViewModel nesting, double dx, double dy)
    {
        var c = nesting.OpenSheetPlacements[0].Placement.BoundingBox.Center;
        nesting.BeginDrag(c);
        nesting.EndDrag(c);
        nesting.BeginDrag(c);
        var cilj = new Point2(c.X + dx, c.Y + dy);
        nesting.DragTo(cilj);
        nesting.EndDrag(cilj);
        return cilj;
    }

    /// <summary>Povuče drugi komad tako da mu donji lijevi kut gabarita bude u (x, y).</summary>
    private static void PovuciDrugiNa(NestingViewModel nesting, double x, double y)
    {
        var drugi = nesting.OpenSheetPlacements[1].Placement.BoundingBox;
        var c = drugi.Center;
        nesting.BeginDrag(c);
        nesting.EndDrag(c);
        nesting.BeginDrag(c);
        var cilj = new Point2(c.X + (x - drugi.MinX), c.Y + (y - drugi.MinY));
        nesting.DragTo(cilj);
        nesting.EndDrag(cilj);
    }

    private static NestingViewModel Build(double razmak, bool withTechnology, params string[] nazivi)
    {
        var stock = new SheetStock { Material = "Čelik", ThicknessMm = 5.0, Width = 2000, Height = 1000, Quantity = 1 };
        var parts = nazivi.Select(n => new Part
        {
            Name = n,
            Source = PartSource.FromDxf(Guid.NewGuid()),
            Machine = Plazma,
            Material = "Čelik",
            ThicknessMm = 5.0,
            Quantity = 1,
            Technology = withTechnology ? TechnologySettings.Default : null,
        }).ToList();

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
                        Contours = Kvadrat(),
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

        var job = new JobViewModel(processor, catalog, technologies, report, Substitute.For<IFileHashService>(), new PartStageResolver());
        job.LoadDocument(new ProjectDocument
        {
            Name = "T",
            Parts = parts,
            Sheets = [stock],
            NestingProfile = NestingProfile.Default with { SpacingBetweenParts = razmak },
        });

        var nesting = new NestingViewModel(job);
        nesting.OpenSheetFor(nesting.Groups[0], stock);
        foreach (var naziv in nazivi)
        {
            nesting.PlaceOnOpenSheet(nesting.OpenSheetParts.Single(s => s.Item.Part.Name == naziv));
        }

        nesting.OpenSheetPlacements.Count.ShouldBe(nazivi.Length);
        return nesting;
    }

    private static IReadOnlyList<Contour> Kvadrat()
    {
        LineSeg[] ring =
        [
            new(new Point2(0, 0), new Point2(100, 0)),
            new(new Point2(100, 0), new Point2(100, 100)),
            new(new Point2(100, 100), new Point2(0, 100)),
            new(new Point2(0, 100), new Point2(0, 0)),
        ];
        var entities = new[] { new ImportedEntity(ring, "0", "TEST", null) };
        return new ContourClassifier().Classify(new ContourBuilder().Build(entities, ContourBuildSettings.Default).Contours);
    }
}
