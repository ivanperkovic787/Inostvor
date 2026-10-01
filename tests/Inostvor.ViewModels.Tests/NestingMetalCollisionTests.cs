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
/// H3: <c>HasCollision</c> je PREKLAPANJE STVARNOG METALA (<see cref="PlacedMetal"/>), ne gabarita. Regresija za
/// dosadašnje lažne uzbune: komadi čiji se okviri sijeku, a metal ne, NISU „za provjeru".
/// </summary>
public sealed class NestingMetalCollisionTests
{
    private static readonly MachineProfile Plazma = new() { Name = "Plazma", PostProcessorId = "inostvor.post.mach3" };

    /// <summary>Mali kvadrat u udubini slova L: okviri se sijeku, metal ne → nijedan nije za provjeru.</summary>
    [Fact]
    public void KonkavniOblik_KomadUUdubini_NijeZaProvjeru()
    {
        var nesting = Build(
            ("L", [Ring((0, 0), (100, 0), (100, 30), (30, 30), (30, 100), (0, 100))]),
            ("mali", [Ring((0, 0), (40, 0), (40, 40), (0, 40))]));

        PomakniDrugiNa(nesting, 50, 50);

        var l = nesting.OpenSheetPlacements[0];
        var mali = nesting.OpenSheetPlacements[1];
        mali.Placement.BoundingBox.MinX.ShouldBe(50.0, 0.001);
        mali.Placement.BoundingBox.MinY.ShouldBe(50.0, 0.001);
        l.Placement.BoundingBox.Intersects(mali.Placement.BoundingBox).ShouldBeTrue("preduvjet: okviri se sijeku");

        nesting.OpenSheetPlacements.ShouldAllBe(p => !p.HasCollision);
        nesting.OpenSheetPlacements.ShouldAllBe(p => !p.HasProblem);
    }

    /// <summary>Mali kvadrat u rupi ploče: rupa je slobodan prostor → nijedan nije za provjeru.</summary>
    [Fact]
    public void KomadURupiDrugog_NijeZaProvjeru()
    {
        var nesting = Build(
            ("ploca", [Ring((0, 0), (200, 0), (200, 200), (0, 200)), Ring((50, 50), (150, 50), (150, 150), (50, 150))]),
            ("mali", [Ring((0, 0), (40, 0), (40, 40), (0, 40))]));

        PomakniDrugiNa(nesting, 80, 80);

        var ploca = nesting.OpenSheetPlacements[0];
        var mali = nesting.OpenSheetPlacements[1];
        mali.Placement.BoundingBox.MinX.ShouldBe(80.0, 0.001);
        ploca.Placement.BoundingBox.Intersects(mali.Placement.BoundingBox).ShouldBeTrue("preduvjet: okviri se sijeku");

        nesting.OpenSheetPlacements.ShouldAllBe(p => !p.HasCollision);
    }

    // ---- Harness ---------------------------------------------------------------------------------------------

    /// <summary>Dva dijela (svaki po jedan komad) na limu 2000 × 1000; oba se postave na lim redom.</summary>
    private static NestingViewModel Build(params (string Naziv, LineSeg[][] Prstenovi)[] dijelovi)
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
        job.LoadDocument(new ProjectDocument { Name = "T", Parts = parts, Sheets = [stock] });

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
