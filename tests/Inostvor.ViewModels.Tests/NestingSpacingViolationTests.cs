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
/// S1: <c>HasSpacingViolation</c> — metal bliži od razmaka profila (<c>d &lt; S − 0,1 mm</c>, točna udaljenost), bez
/// dodira. Upozorenje: NE ulazi u <c>HasProblem</c>; par u koliziji nije amber (crveno ima prednost); S = 0 → nema
/// provjere. Harness je kopija <c>NestingMetalCollisionTests</c> uz razmak profila.
/// </summary>
public sealed class NestingSpacingViolationTests
{
    private static readonly MachineProfile Plazma = new() { Name = "Plazma", PostProcessorId = "inostvor.post.mach3" };

    [Fact]
    public void Razmak3_UzS5_JePovreda_NijeProblem()
    {
        var nesting = DvaKvadrata(5.0, 3.0);

        nesting.OpenSheetPlacements.ShouldAllBe(p => p.HasSpacingViolation);
        nesting.OpenSheetPlacements.ShouldAllBe(p => !p.HasCollision);
        nesting.OpenSheetPlacements.ShouldAllBe(p => !p.HasProblem);
    }

    [Fact]
    public void Razmak4_8_JePovreda()
        => DvaKvadrata(5.0, 4.8).OpenSheetPlacements.ShouldAllBe(p => p.HasSpacingViolation);

    [Fact]
    public void TocnoS_NijePovreda()
        => DvaKvadrata(5.0, 5.0).OpenSheetPlacements.ShouldAllBe(p => !p.HasSpacingViolation);

    /// <summary>Unutar τ (0,05 mm ispod S): NFP sam odstupa do 0,083 mm — to nije povreda.</summary>
    [Fact]
    public void UnutarTolerancije_NijePovreda()
        => DvaKvadrata(5.0, 4.95).OpenSheetPlacements.ShouldAllBe(p => !p.HasSpacingViolation);

    [Fact]
    public void Kolizija_NijeAmber_CrvenoImaPrednost()
    {
        var nesting = DvaKvadrata(5.0, -10.0);

        nesting.OpenSheetPlacements.ShouldAllBe(p => p.HasCollision);
        nesting.OpenSheetPlacements.ShouldAllBe(p => !p.HasSpacingViolation);
    }

    [Fact]
    public void RazmakNula_NemaProvjere()
        => DvaKvadrata(0.0, 1.0).OpenSheetPlacements.ShouldAllBe(p => !p.HasSpacingViolation);

    /// <summary>Kvadrat 100 × 100 u rupi Ø-kvadrata ploče: udaljenost do ruba rupe 3 mm → povreda, bez kolizije.</summary>
    [Fact]
    public void KomadURupi_BlizuRuba_JePovreda()
    {
        var nesting = Build(
            5.0,
            ("ploca", [Ring((0, 0), (300, 0), (300, 300), (0, 300)), Ring((50, 50), (250, 50), (250, 250), (50, 250))]),
            ("mali", [Ring((0, 0), (100, 0), (100, 100), (0, 100))]));
        var ploca = nesting.OpenSheetPlacements[0].Placement.BoundingBox;

        PomakniDrugiNa(nesting, ploca.MinX + 53.0, ploca.MinY + 100.0);

        nesting.OpenSheetPlacements.ShouldAllBe(p => !p.HasCollision);
        nesting.OpenSheetPlacements.ShouldAllBe(p => p.HasSpacingViolation);
    }

    /// <summary>Dva kvadrata 100 × 100; drugi desno od prvog na razmaku <paramref name="razmakIzmedju"/> (negativno = preklop).</summary>
    private static NestingViewModel DvaKvadrata(double razmakProfila, double razmakIzmedju)
    {
        var nesting = Build(
            razmakProfila,
            ("A", [Ring((0, 0), (100, 0), (100, 100), (0, 100))]),
            ("B", [Ring((0, 0), (100, 0), (100, 100), (0, 100))]));
        var prvi = nesting.OpenSheetPlacements[0].Placement.BoundingBox;

        PomakniDrugiNa(nesting, prvi.MaxX + razmakIzmedju, prvi.MinY);

        nesting.OpenSheetPlacements[1].Placement.BoundingBox.MinX.ShouldBe(prvi.MaxX + razmakIzmedju, 0.001);
        return nesting;
    }

    // ---- Harness ---------------------------------------------------------------------------------------------

    /// <summary>Dva dijela (svaki po jedan komad) na limu 2000 × 1000, razmak profila <paramref name="razmak"/>.</summary>
    private static NestingViewModel Build(double razmak, params (string Naziv, LineSeg[][] Prstenovi)[] dijelovi)
    {
        var stock = new SheetStock { Material = "Čelik", ThicknessMm = 5.0, Width = 2000, Height = 1000, Quantity = 1 };
        var parts = dijelovi.Select(d => new Part
        {
            Name = d.Naziv,
            Source = PartSource.FromDxf(Guid.NewGuid()),
            Machine = Plazma,
            Material = "Čelik",
            ThicknessMm = 5.0,
            Quantity = 1,
        }).ToList();
        var konture = dijelovi.ToDictionary(d => d.Naziv, d => Konture(d.Prstenovi), StringComparer.Ordinal);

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
                        Contours = konture[p.Name],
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
        foreach (var naziv in dijelovi.Select(d => d.Naziv))
        {
            nesting.PlaceOnOpenSheet(nesting.OpenSheetParts.Single(s => s.Item.Part.Name == naziv));
        }

        nesting.OpenSheetPlacements.Count.ShouldBe(dijelovi.Length);
        return nesting;
    }

    /// <summary>Drugi postavljeni komad povuče tako da mu donji lijevi kut gabarita bude u (x, y).</summary>
    private static void PomakniDrugiNa(NestingViewModel nesting, double x, double y)
    {
        var drugi = nesting.OpenSheetPlacements[1].Placement;
        var c = drugi.BoundingBox.Center;
        nesting.BeginDrag(c);   // klik = odabir
        nesting.EndDrag(c);
        nesting.BeginDrag(c);   // povlačenje odabranog
        var cilj = new Point2(c.X + (x - drugi.BoundingBox.MinX), c.Y + (y - drugi.BoundingBox.MinY));
        nesting.DragTo(cilj);
        nesting.EndDrag(cilj);
    }

    private static LineSeg[] Ring(params (double X, double Y)[] tocke)
    {
        var bridovi = new LineSeg[tocke.Length];
        for (var i = 0; i < tocke.Length; i++)
        {
            var a = tocke[i];
            var b = tocke[(i + 1) % tocke.Length];
            bridovi[i] = new LineSeg(new Point2(a.X, a.Y), new Point2(b.X, b.Y));
        }

        return bridovi;
    }

    private static IReadOnlyList<Contour> Konture(LineSeg[][] prstenovi)
    {
        var entities = prstenovi.Select(r => new ImportedEntity(r, "0", "TEST", null)).ToArray();
        return new ContourClassifier().Classify(new ContourBuilder().Build(entities, ContourBuildSettings.Default).Contours);
    }
}
