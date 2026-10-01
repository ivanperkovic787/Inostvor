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
/// Nesting N2d: rubber-band selekcija i grupne operacije.
///
/// RAZVOD KOJI SE OVDJE ŠTITI (odluka Ivana, namjerno tri različita kriterija):
/// • pojedinačni klik → STVARNI OBRIS (true-shape),
/// • rubber-band → GABARIT (AABB),
/// • sudar → GABARIT (AABB).
/// Miješanje bi značilo da operater u istom prizoru dobiva različite odgovore na isto pitanje.
///
/// Smjer po CAD konvenciji: UDESNO = Window (samo cijeli unutra), ULIJEVO = Crossing (i dodirnuti).
/// </summary>
public sealed class NestingSelectionBandTests
{
    private static readonly MachineProfile Plazma =
        new() { Name = "Plazma", PostProcessorId = "inostvor.post.mach3" };

    /// <summary>Kvadrat 100 × 100 u ishodištu geometrije.</summary>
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

    private static Part PartOf(string name, int quantity)
        => new()
        {
            Name = name,
            Source = PartSource.FromDxf(Guid.NewGuid()),
            Machine = Plazma,
            Material = "Čelik",
            ThicknessMm = 5.0,
            Quantity = quantity,
        };

    private static (JobViewModel Job, NestingViewModel Nesting) Build(int quantity = 4)
    {
        var stock = new SheetStock
        {
            Material = "Čelik", ThicknessMm = 5.0, Width = 2000, Height = 1000, Quantity = 1,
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

        // N5.3: ručni smještaj koristi marginu i razmak iz profila. Testovi pojasa računaju s rasporedom iz
        // ishodišta uz razmak 10 mm (klik/pojas uz rub lima), pa se profil prikiva na tu geometriju.
        job.LoadDocument(new ProjectDocument
        {
            Name = "T",
            Parts = [PartOf("p", quantity)],
            Sheets = [stock],
            NestingProfile = NestingProfile.Default with { MarginFromEdge = 0.0, SpacingBetweenParts = 10.0 },
        });

        var nesting = new NestingViewModel(job);
        nesting.OpenSheetFor(nesting.Groups[0], stock);
        return (job, nesting);
    }

    /// <summary>Postavi <paramref name="count"/> komada; svaki je 100 × 100, razmaknuti po X (razmak 10 mm).</summary>
    private static void Place(NestingViewModel nesting, int count)
    {
        for (var i = 0; i < count; i++)
        {
            nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        }
    }

    /// <summary>Prag je 1 mm u testovima; u aplikaciji je 3 px podijeljeno mjerilom kamere.</summary>
    private const double Threshold = 1.0;

    private static void Band(NestingViewModel nesting, Point2 from, Point2 to)
    {
        nesting.BeginDrag(from, edgeTolerance: 0.0, bandThreshold: Threshold);
        nesting.DragTo(to);
        nesting.EndDrag(to);
    }

    // ---- Window (udesno): samo CIJELI unutra ----------------------------------------------------------

    [Fact]
    public void Window_KomadPotpunoUnutra_JeOdabran()
    {
        var (_, nesting) = Build();
        Place(nesting, 1); // (0,0)–(100,100)

        Band(nesting, new Point2(-50, -50), new Point2(200, 200)); // dx > 0 → Window

        nesting.SelectedPlacementCount.ShouldBe(1);
    }

    [Fact]
    public void Window_KomadSamoDodirnut_NijeOdabran()
    {
        var (_, nesting) = Build();
        Place(nesting, 1);

        // Okvir siječe komad, ali ga ne obuhvaća cijelog.
        Band(nesting, new Point2(-50, -50), new Point2(50, 50));

        nesting.SelectedPlacementCount.ShouldBe(0);
    }

    // ---- Crossing (ulijevo): i DODIRNUTI -------------------------------------------------------------

    [Fact]
    public void Crossing_KomadPotpunoUnutra_JeOdabran()
    {
        var (_, nesting) = Build();
        Place(nesting, 1);

        Band(nesting, new Point2(200, 200), new Point2(-50, -50)); // dx < 0 → Crossing

        nesting.SelectedPlacementCount.ShouldBe(1);
    }

    [Fact]
    public void Crossing_KomadSamoDodirnut_JeOdabran()
    {
        var (_, nesting) = Build();
        Place(nesting, 1);

        Band(nesting, new Point2(50, 50), new Point2(-50, -50));

        nesting.SelectedPlacementCount.ShouldBe(1);
    }

    // ---- Više komada, grupne operacije ----------------------------------------------------------------

    [Fact]
    public void Okvir_ViseKomada_DajeJednuSelekciju()
    {
        var (_, nesting) = Build();
        Place(nesting, 3);

        Band(nesting, new Point2(-50, -50), new Point2(5000, 5000));

        nesting.SelectedPlacementCount.ShouldBe(3);
        nesting.SelectedPlacementId.ShouldBeNull();   // izvedeni Id postoji samo za točno jedan
        nesting.HasSelectedPlacement.ShouldBeTrue();
        nesting.RemoveSelectionLabel.ShouldBe("Ukloni s lima (3)");
    }

    /// <summary>
    /// JEZGRA grupnog pomaka: SVI se pomiču za istu deltu, pa međusobni razmaci ostaju netaknuti. Kad bi se
    /// delta računala iz trenutnih pozicija, greške bi se zbrajale kroz stotine poruka o pomaku miša.
    /// </summary>
    [Fact]
    public void GrupniPomak_SviZaIstuDeltu_RazmaciOstaju()
    {
        var (_, nesting) = Build();
        Place(nesting, 3);
        Band(nesting, new Point2(-50, -50), new Point2(5000, 5000));

        var prije = nesting.OpenSheetPlacements
            .ToDictionary(p => p.Placement.Id, p => p.Placement.Position);

        // Pritisak na komad KOJI JE u selekciji → hvata odmah, bez drugog klika (odluka Ivana).
        nesting.BeginDrag(new Point2(50, 50)).ShouldBeTrue();
        nesting.DragTo(new Point2(250, 350));
        nesting.EndDrag(new Point2(250, 350));

        foreach (var placed in nesting.OpenSheetPlacements)
        {
            var start = prije[placed.Placement.Id];
            placed.Placement.Position.X.ShouldBe(start.X + 200.0, 0.001);
            placed.Placement.Position.Y.ShouldBe(start.Y + 300.0, 0.001);
        }

        nesting.SelectedPlacementCount.ShouldBe(3); // pomicanje ne dira odabir
    }

    [Fact]
    public void Brisanje_UklanjaCijeluSelekciju_IVracaBrojku()
    {
        var (_, nesting) = Build();
        Place(nesting, 3);
        nesting.OpenSheetParts[0].CountLabel.ShouldBe("4/3");

        Band(nesting, new Point2(-50, -50), new Point2(5000, 5000));
        nesting.RemoveSelectedPlacement();

        nesting.OpenSheetPlacements.ShouldBeEmpty();
        nesting.OpenSheetParts[0].CountLabel.ShouldBe("4/0");
        nesting.HasSelectedPlacement.ShouldBeFalse();
        nesting.RemoveSelectionLabel.ShouldBe("Ukloni s lima");
    }

    /// <summary>
    /// Ivanova izričita provjera: Delete i gumb „Ukloni s lima (N)" NE SMIJU imati različit kriterij. Oba
    /// vode na istu metodu, pa je ovo mreža koja to fiksira — dvije putanje, isti skup.
    /// </summary>
    [Fact]
    public void DeleteIGumb_DjelujuNadISTIMSkupom()
    {
        var (_, nestingA) = Build();
        Place(nestingA, 3);
        Band(nestingA, new Point2(-50, -50), new Point2(5000, 5000));
        var skup = nestingA.SelectedPlacementIds.ToHashSet();

        var (_, nestingB) = Build();
        Place(nestingB, 3);
        Band(nestingB, new Point2(-50, -50), new Point2(5000, 5000));

        nestingA.RemoveSelectedPlacement(); // put tipke Delete
        nestingB.RemoveSelectedPlacement(); // put gumba

        skup.Count.ShouldBe(3);
        nestingA.OpenSheetPlacements.Count.ShouldBe(nestingB.OpenSheetPlacements.Count);
        nestingA.OpenSheetPlacements.ShouldBeEmpty();
    }

    // ---- Prag, prazan okvir, i suživot s postojećim gestama -------------------------------------------

    /// <summary>
    /// Ispod praga gesta je i dalje KLIK, ne okvir. Bez ovoga bi podrhtavanje ruke pri kliku poništavalo
    /// odabir umjesto da ga postavi.
    /// </summary>
    [Fact]
    public void IspodPraga_GestaOstajeKlik()
    {
        var (_, nesting) = Build();
        Place(nesting, 1);

        nesting.BeginDrag(new Point2(50, 50), edgeTolerance: 0.0, bandThreshold: 10.0);
        nesting.DragTo(new Point2(52, 50)); // pomak 2 mm < prag 10 mm
        nesting.SelectionBand.ShouldBeNull();
        nesting.EndDrag(new Point2(52, 50));

        nesting.SelectedPlacementCount.ShouldBe(1); // klik na komad → odabran
    }

    [Fact]
    public void OkvirKojiNistaNeObuhvati_PrazniSelekciju()
    {
        var (_, nesting) = Build();
        Place(nesting, 1);
        Band(nesting, new Point2(-50, -50), new Point2(200, 200));
        nesting.SelectedPlacementCount.ShouldBe(1);

        Band(nesting, new Point2(1500, 800), new Point2(1900, 950));

        nesting.SelectedPlacementCount.ShouldBe(0);
    }

    /// <summary>Okvir je vidljiv DOK se vuče, a nestaje na otpuštanju — prolazni je i nigdje se ne sprema.</summary>
    [Fact]
    public void OkvirPostojiSamoDokSeVuce()
    {
        var (_, nesting) = Build();
        Place(nesting, 1);

        nesting.BeginDrag(new Point2(500, 500), edgeTolerance: 0.0, bandThreshold: Threshold);
        nesting.DragTo(new Point2(300, 400));

        var band = nesting.SelectionBand.ShouldNotBeNull();
        band.IsCrossing.ShouldBeTrue();           // povlačenje ULIJEVO
        band.Bounds.MinX.ShouldBe(300.0, 0.001);
        band.Bounds.MaxX.ShouldBe(500.0, 0.001);

        nesting.EndDrag(new Point2(300, 400));
        nesting.SelectionBand.ShouldBeNull();
    }

    /// <summary>
    /// REGRESIJSKA MREŽA za N2c: rub lima i dalje ima prednost — ali samo kod klika BEZ pomaka. Čim se
    /// prijeđe prag, ista gesta postaje okvir selekcije.
    /// </summary>
    [Fact]
    public void RubLima_KlikBezPomakaOtvaraSvojstva_AliPovlacenjeNe()
    {
        var (_, nesting) = Build();
        Place(nesting, 1);
        var requested = 0;
        nesting.SheetPropertiesRequested += (_, _) => requested++;

        // Klik bez pomaka na rubu.
        nesting.BeginDrag(new Point2(3, 500), edgeTolerance: 6.0, bandThreshold: Threshold);
        nesting.EndDrag(new Point2(3, 500));
        requested.ShouldBe(1);
        nesting.IsSheetSelected.ShouldBeTrue();

        // Ista početna točka, ali s pomakom → okvir, NE svojstva. Povlači se ULIJEVO (Crossing) i preko ruba
        // lima, što je dopušteno: okvir smije početi i završiti izvan lima.
        nesting.BeginDrag(new Point2(3, 500), edgeTolerance: 6.0, bandThreshold: Threshold);
        nesting.DragTo(new Point2(-30, -30));
        nesting.EndDrag(new Point2(-30, -30));

        requested.ShouldBe(1);                      // svojstva se NISU otvorila drugi put
        nesting.IsSheetSelected.ShouldBeFalse();
        nesting.SelectedPlacementCount.ShouldBe(1); // Crossing: okvir siječe komad (0..100) na x ≤ 3
    }

    /// <summary>
    /// Klik na PRAZNINU unutar okvira komada (između dva razmaknuta komada) i dalje ne hvata ništa — dokaz da
    /// je pojedinačni klik ostao na stvarnom obrisu, dok je okvir gabaritni. Razvod se ne smije pomiješati.
    /// (Dublji true-shape slučajevi — rupa, preklop, lubanja — pokriveni su u <c>NestingPlacementTests</c>.)
    /// </summary>
    [Fact]
    public void PojedinacniKlik_UPrazninuIzmedjuKomada_NeHvataNista()
    {
        var (_, nesting) = Build();
        Place(nesting, 2); // drugi ide desno od prvog, uz razmak → između njih je praznina

        var prvi = nesting.OpenSheetPlacements[0].Placement.BoundingBox;
        var drugi = nesting.OpenSheetPlacements[1].Placement.BoundingBox;
        var izmedju = new Point2((prvi.MaxX + drugi.MinX) / 2.0, 50);

        nesting.BeginDrag(izmedju);
        nesting.EndDrag(izmedju);

        nesting.SelectedPlacementCount.ShouldBe(0);
    }
}
