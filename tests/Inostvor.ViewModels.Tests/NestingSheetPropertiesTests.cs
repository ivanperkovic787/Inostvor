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
/// Nesting N2c: svojstva lima. Dvije zaključane odluke koje ovdje stoje na provjeri:
///
/// A1 — AUTORITET ZA DIMENZIJE je <see cref="SheetStock"/>. <see cref="NestedSheet"/> više ne nosi kopiju za
/// lim iz zalihe; kad zalihe nema, stanje je nevaljano i to se VIDI (nema tihog vraćanja na staru brojku).
///
/// RUB LIMA — klik unutar tolerancije od obruba pripada LIMU, i to ima prednost pred komadom ispod kursora.
/// Bez toga bi komad položen uz rub zauvijek zaklanjao jedini način da se lim otvori u svojstvima.
/// </summary>
public sealed class NestingSheetPropertiesTests
{
    private static readonly MachineProfile Plazma =
        new() { Name = "Plazma", PostProcessorId = "inostvor.post.mach3" };

    /// <summary>Kvadrat 100 × 100 u ishodištu — dovoljno za provjeru tko dobiva klik.</summary>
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

    private static Part PartOf(string name, int quantity = 4)
        => new()
        {
            Name = name,
            Source = PartSource.FromDxf(Guid.NewGuid()),
            Machine = Plazma,
            Material = "Čelik",
            ThicknessMm = 5.0,
            Quantity = quantity,
        };

    private static SheetStock Stock(double width, double height, int quantity)
        => new() { Material = "Čelik", ThicknessMm = 5.0, Width = width, Height = height, Quantity = quantity };

    /// <summary>Posao s jednom pozicijom i zadanim zalihama; otvara se PRVA zaliha.</summary>
    private static (JobViewModel Job, NestingViewModel Nesting) Build(params SheetStock[] stock)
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

        // N5.3: ručni smještaj NAMJERNO na staroj geometriji (prvi komad u (0, 0), razmak 10 mm) — ovi testovi ne
        // testiraju smještaj, nego svojstva lima i klik uz rub; koordinate im ostaju iste.
        job.LoadDocument(new ProjectDocument { Name = "T", Parts = [PartOf("p")], Sheets = [.. stock], NestingProfile = NestingProfile.Default with { MarginFromEdge = 0.0, SpacingBetweenParts = 10.0 } });

        var nesting = new NestingViewModel(job);
        nesting.OpenSheetFor(nesting.Groups[0], stock[0]);
        return (job, nesting);
    }

    /// <summary>
    /// PROMJENA UGOVORA (N2d): klik je pritisak + otpuštanje BEZ pomaka, jer odluka o odabiru od N2d živi u
    /// <c>EndDrag</c> — do otpuštanja se ne zna je li gesta bila klik ili okvir selekcije.
    /// </summary>
    private static void Click(NestingViewModel nesting, Point2 world, double edgeTolerance = 0.0)
    {
        nesting.BeginDrag(world, edgeTolerance);
        nesting.EndDrag(world);
    }

    // ---- A1: dimenzije dolaze iz zalihe -------------------------------------------------------------

    /// <summary>
    /// Promjena je TRAJNA i vrijedi za svu količinu te zalihe — mijenja se sirovina, ne pojedini komad lima.
    /// Zato se mijenja `SheetStock`, a ne zapis u rasporedu.
    /// </summary>
    [Fact]
    public void PromjenaDimenzija_MijenjaZalihu_IPlohaJeOdmahNova()
    {
        var (job, nesting) = Build(Stock(500, 500, 3));

        nesting.ApplySheetProperties(new SheetDefinition { Width = 500, Height = 600, Quantity = 3 });

        var stock = job.Sheets.ShouldHaveSingleItem();
        stock.Width.ShouldBe(500.0);
        stock.Height.ShouldBe(600.0);
        stock.Quantity.ShouldBe(3);          // svi komadi te zalihe, ne samo otvoreni lim

        nesting.OpenSheetBounds!.Value.Height.ShouldBe(600.0);
    }

    /// <summary>
    /// Izvedeni potrošači (npr. iskorištenost u izvještaju) moraju vidjeti NOVU dimenziju bez ikakve migracije
    /// rasporeda — upravo zato lim i ne nosi kopiju.
    /// </summary>
    [Fact]
    public void PromjenaDimenzija_RazrjesavanjeLimaDajeNovuVrijednost()
    {
        var (job, nesting) = Build(Stock(500, 500, 1));

        nesting.ApplySheetProperties(new SheetDefinition { Width = 800, Height = 400, Quantity = 1 });

        var sheet = job.NestingLayout!.Sheets.ShouldHaveSingleItem();
        var size = NestedSheetSize.Resolve(sheet, [.. job.Sheets]);
        size!.Value.Width.ShouldBe(800.0);
        size.Value.Height.ShouldBe(400.0);
    }

    /// <summary>
    /// Zaliha je obrisana: dimenzije se NE mogu razriješiti. Nema fallbacka na staru kopiju — ploha nestaje i
    /// naslov to kaže. Bolje vidljivo nevaljano stanje nego uvjerljiv, a netočan broj.
    /// </summary>
    [Fact]
    public void LimBezZalihe_NemaPlohe_INaslovToKaze()
    {
        var (job, nesting) = Build(Stock(500, 500, 1));

        job.Sheets.Clear();

        nesting.OpenSheetBounds.ShouldBeNull();
        nesting.OpenSheetStock.ShouldBeNull();
        nesting.OpenSheetTitle.ShouldBe("Lim bez zalihe");
    }

    // ---- Spajanje ------------------------------------------------------------------------------------

    /// <summary>
    /// Uređivanje na dimenzije koje već postoje kao zasebna zaliha nije novi lim nego još komada postojećeg —
    /// isto pravilo kao kod dodavanja. Preživi ZATEČENI zapis, jer na njega već mogu pokazivati limovi u
    /// rasporedu; otvoreni lim se prebacuje na njega.
    /// </summary>
    [Fact]
    public void Uredivanje_NaPostojeceDimenzije_SpajaZalihe()
    {
        var a = Stock(500, 500, 2);
        var b = Stock(600, 400, 3);
        var (job, nesting) = Build(a, b);

        nesting.ApplySheetProperties(new SheetDefinition { Width = 600, Height = 400, Quantity = 2 });

        var survivor = job.Sheets.ShouldHaveSingleItem();
        survivor.Id.ShouldBe(b.Id);          // preživi zatečeni zapis
        survivor.Quantity.ShouldBe(5);       // 3 + 2

        var sheet = job.NestingLayout!.Sheets.ShouldHaveSingleItem();
        sheet.SheetStockId.ShouldBe(b.Id);   // otvoreni lim nije osirotio
        nesting.OpenSheetBounds!.Value.Width.ShouldBe(600.0);
    }

    // ---- Rub lima ------------------------------------------------------------------------------------

    /// <summary>
    /// Tolerancija ruba: 5 mm od obruba je lim, 8 mm nije. (U aplikaciji je tolerancija 6 PIKSELA i host je
    /// dijeli s mjerilom kamere; ViewModel je prima već pretvorenu u milimetre.)
    /// </summary>
    [Fact]
    public void KlikBlizuRuba_OdabireLim_KlikDalje_Ne()
    {
        var (_, nesting) = Build(Stock(2000, 1000, 1));
        var requested = 0;
        nesting.SheetPropertiesRequested += (_, _) => requested++;

        Click(nesting, new Point2(5, 500), edgeTolerance: 6.0);
        nesting.IsSheetSelected.ShouldBeTrue();
        requested.ShouldBe(1);

        Click(nesting, new Point2(8, 500), edgeTolerance: 6.0);
        nesting.IsSheetSelected.ShouldBeFalse();
        requested.ShouldBe(1);               // sredina lima ne otvara svojstva
    }

    /// <summary>
    /// Komad položen preko ruba NE smije ukrasti klik na rub (zaključana odluka): inače bi lim uz koji stoji
    /// pozicija ostao bez ijednog načina da se otvori.
    /// </summary>
    [Fact]
    public void KomadNaRubu_NeKradeKlikNaRub()
    {
        var (_, nesting) = Build(Stock(2000, 1000, 1));
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]); // prvi komad ide u (0,0), 100 × 100

        Click(nesting, new Point2(3, 50), edgeTolerance: 6.0);

        nesting.IsSheetSelected.ShouldBeTrue();
        nesting.SelectedPlacementId.ShouldBeNull();
    }

    /// <summary>Klik po sredini komada i dalje bira KOMAD — prednost ruba vrijedi samo na rubnoj vrpci.</summary>
    [Fact]
    public void KlikSredinomKomada_BiraKomad_NeLim()
    {
        var (_, nesting) = Build(Stock(2000, 1000, 1));
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);

        Click(nesting, new Point2(50, 50), edgeTolerance: 6.0);

        nesting.IsSheetSelected.ShouldBeFalse();
        nesting.SelectedPlacementId.ShouldNotBeNull();
    }
}
