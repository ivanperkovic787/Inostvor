using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Core.Model.Library;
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
/// Korak A: referenca na nesting canvasu opisuje STVARNI LIM.
///
/// <c>NestingSheetHost.Reference</c> je tanak omotač — uzima <see cref="NestingViewModel.OpenSheetBounds"/> i
/// dodaje (0,0) kao nul-točku. Host živi u <c>Inostvor.App</c> (nema test projekt), pa se ovdje fiksira ono
/// jedino što on čita, i to s naglaskom na ono što se lako pokvari: da okvir NE prati komade.
///
/// Zašto je to važno: default ponašanje renderera crta okvir oko <c>scene.Bounds</c>, a to je gabarit
/// postavljenih komada. Takav okvir bi se stezao i širio sa svakim pomakom i ne bi opisivao lim — a nul-točka
/// se odnosi upravo na lim.
///
/// Semantiku razrješavanja dimenzija (zaliha / obrisana zaliha / virtualni radni okvir) pokriva
/// <c>NestedSheetSizeTests</c> u Core-u i ovdje se namjerno ne duplicira; ovo su njezini potrošači.
/// </summary>
public sealed class NestingSheetReferenceTests
{
    private static readonly MachineProfile Plazma =
        new() { Name = "Plazma", PostProcessorId = "inostvor.post.mach3" };

    private static SheetStock Stock(double width = 2000, double height = 1000)
        => new() { Material = "Čelik", ThicknessMm = 5.0, Width = width, Height = height, Quantity = 1 };

    /// <summary>Kvadrat 100×100 — dovoljno da komad ima gabarit, pa i da ga postavljanje može promašiti.</summary>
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

    private static (JobViewModel Job, NestingViewModel Nesting) Build(SheetStock stock)
    {
        var part = new Part
        {
            Name = "Kvadrat",
            Source = PartSource.FromDxf(Guid.NewGuid()),
            Machine = Plazma,
            Material = "Čelik",
            ThicknessMm = 5.0,
            Quantity = 9,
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

        var job = new JobViewModel(
            processor, catalog, technologies, report,
            Substitute.For<IFileHashService>(), new PartStageResolver());

        job.LoadDocument(new ProjectDocument { Name = "T", Parts = [part], Sheets = [stock] });

        var nesting = new NestingViewModel(job);
        nesting.OpenSheetFor(nesting.Groups[0], stock);
        return (job, nesting);
    }

    [Fact]
    public void OtvoreniLim_OkvirSuDimenzijeZalihe()
    {
        var (_, nesting) = Build(Stock(2000, 1000));

        var bounds = nesting.OpenSheetBounds!.Value;
        bounds.Width.ShouldBe(2000.0);
        bounds.Height.ShouldBe(1000.0);
    }

    /// <summary>Nul-točka lima je njegov donji lijevi kut — ista točka iz koje kreće prvi brzi hod.</summary>
    [Fact]
    public void OkvirLima_PocinjeUNuli()
    {
        var (_, nesting) = Build(Stock(2000, 1000));

        var bounds = nesting.OpenSheetBounds!.Value;
        bounds.MinX.ShouldBe(0.0);
        bounds.MinY.ShouldBe(0.0);
    }

    /// <summary>
    /// JEZGRA KORAKA A: komadi zauzimaju djelić lima, ali okvir ostaje okvir LIMA.
    ///
    /// Da referenca ikad počne dolaziti iz gabarita kontura ili postavljenih komada, ovdje bi ispalo 210×100
    /// umjesto 2000×1000 — i nul-točka bi se objesila o raspored umjesto o lim.
    /// </summary>
    [Fact]
    public void PostavljeniKomadi_NeOdredujuOkvir()
    {
        var (_, nesting) = Build(Stock(2000, 1000));
        var prazan = nesting.OpenSheetBounds!.Value;

        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);

        nesting.OpenSheet.ShouldNotBeNull().Placements.Count.ShouldBe(2);
        nesting.OpenSheetBounds!.Value.ShouldBe(prazan);
    }

    /// <summary>Ni pomicanje komada ne smije pomaknuti okvir — lim stoji, raspored se mijenja.</summary>
    [Fact]
    public void PomicanjeKomada_NeMicePrikazLima()
    {
        var (_, nesting) = Build(Stock(2000, 1000));
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        var prije = nesting.OpenSheetBounds!.Value;

        var box = nesting.OpenSheetPlacements[0].Placement.BoundingBox;
        var centar = new Point2((box.MinX + box.MaxX) / 2.0, (box.MinY + box.MaxY) / 2.0);
        nesting.BeginDrag(centar);          // N2d: prvi klik označi
        nesting.EndDrag(centar);
        nesting.BeginDrag(centar);          // drugi vuče
        nesting.DragTo(new Point2(centar.X + 700, centar.Y + 400));
        nesting.EndDrag(new Point2(centar.X + 700, centar.Y + 400));

        nesting.OpenSheetBounds!.Value.ShouldBe(prije);
    }

    /// <summary>
    /// Promjena zalihe je JEDINO što okvir smije promijeniti — jer je zaliha jedini izvor dimenzija.
    /// </summary>
    [Fact]
    public void PromjenaZalihe_MijenjaOkvir()
    {
        var (_, nesting) = Build(Stock(2000, 1000));

        nesting.ApplySheetProperties(new SheetDefinition { Width = 1500, Height = 3000, Quantity = 1 });

        var bounds = nesting.OpenSheetBounds!.Value;
        bounds.Width.ShouldBe(1500.0);
        bounds.Height.ShouldBe(3000.0);
        bounds.MinX.ShouldBe(0.0);          // nul-točka ostaje u kutu lima
        bounds.MinY.ShouldBe(0.0);
    }

    /// <summary>
    /// Obrisana zaliha: okvira nema. Host tada ne daje referencu, pa se ne nacrta ni okvir ni nul-točka —
    /// umjesto da se nacrta uvjerljiv, a netočan lim. Postojeća semantika, ovdje samo zaključana za referencu.
    /// </summary>
    [Fact]
    public void ObrisanaZaliha_NemaOkvira()
    {
        var (job, nesting) = Build(Stock(2000, 1000));

        job.Sheets.Clear();

        nesting.OpenSheetBounds.ShouldBeNull();
    }

    /// <summary>Zatvoren lim — nema što referencirati.</summary>
    [Fact]
    public void ZatvorenLim_NemaOkvira()
    {
        var (_, nesting) = Build(Stock(2000, 1000));

        nesting.CloseSheetCommand.Execute(null);

        nesting.OpenSheetBounds.ShouldBeNull();
    }
}
