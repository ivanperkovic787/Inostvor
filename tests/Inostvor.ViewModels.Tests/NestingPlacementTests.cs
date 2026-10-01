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
/// Nesting N2b-2: ručno slaganje na lim — postavljanje, povlačenje, uklanjanje, oznake problema.
///
/// GRANICE KOJE SU OVDJE ZAKLJUČANE: nema automatskog nestinga, rotacije, undo/redo placementa, potrošnje
/// zalihe ni promjene G-koda. Kolizija je od H3 PREKLAPANJE STVARNOG METALA (`PlacedMetal`), ne gabarita —
/// regresija za konkavne oblike je u `NestingMetalCollisionTests`; ovdje su kvadrati, gdje se oboje poklapa.
/// </summary>
public sealed class NestingPlacementTests
{
    private static readonly MachineProfile Plazma =
        new() { Name = "Plazma", PostProcessorId = "inostvor.post.mach3" };

    /// <summary>
    /// Kvadrat stranice <paramref name="side"/>, donji lijevi kut u <paramref name="offset"/>.
    /// Pomak modelira STVARNI DXF: geometrija ne počinje nužno u ishodištu.
    /// </summary>
    private static IReadOnlyList<Contour> Square(double side, double offset = 0)
    {
        var o = offset;
        var entities = new[]
        {
            new ImportedEntity(
            [
                new LineSeg(new Point2(o, o), new Point2(o + side, o)),
                new LineSeg(new Point2(o + side, o), new Point2(o + side, o + side)),
                new LineSeg(new Point2(o + side, o + side), new Point2(o, o + side)),
                new LineSeg(new Point2(o, o + side), new Point2(o, o)),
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

    /// <summary>Kvadrat 100 × 100 s rupom 40 × 40 u sredini (30..70) — za test klika u rupu.</summary>
    private static IReadOnlyList<Contour> SquareWithHole()
    {
        static LineSeg[] Ring(double min, double max) =>
        [
            new(new Point2(min, min), new Point2(max, min)),
            new(new Point2(max, min), new Point2(max, max)),
            new(new Point2(max, max), new Point2(min, max)),
            new(new Point2(min, max), new Point2(min, min)),
        ];

        var entities = new[]
        {
            new ImportedEntity(Ring(0, 100), "0", "TEST", null),
            new ImportedEntity(Ring(30, 70), "0", "TEST", null),
        };

        return new ContourClassifier().Classify(
            new ContourBuilder().Build(entities, ContourBuildSettings.Default).Contours);
    }

    /// <summary>
    /// N5.3: profil koji ručni smještaj vraća na STARU geometriju — prvi komad u (0, 0), razmak 10 mm. Koriste ga
    /// testovi kojima je <c>PlaceOnOpenSheet</c> samo PRIPREMA (pogađanje, povlačenje, okvir, round-trip): oni ne
    /// testiraju smještaj, pa im se apsolutne koordinate ne mijenjaju. Semantiku N5.3 testiraju testovi
    /// <c>Postavljanje_*</c> sa zadanim profilom i <c>ManualPlacementTests</c>.
    /// </summary>
    private static readonly NestingProfile StaraGeometrija =
        NestingProfile.Default with { MarginFromEdge = 0.0, SpacingBetweenParts = 10.0 };

    /// <summary>Posao s jednim limom i zadanim pozicijama; svaka pozicija je kvadrat 100 × 100 mm.</summary>
    private static (JobViewModel Job, NestingViewModel Nesting, SheetStock Stock) Build(
        double sheetWidth = 2000, double sheetHeight = 1000, double geometryOffset = 0,
        bool withHole = false, NestingProfile? profile = null, params Part[] parts)
    {
        var stock = new SheetStock
        {
            Material = "Čelik", ThicknessMm = 5.0, Width = sheetWidth, Height = sheetHeight, Quantity = 1,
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
                        Contours = withHole ? SquareWithHole() : Square(100, geometryOffset),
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

        job.LoadDocument(new ProjectDocument
        {
            Name = "T",
            Parts = parts,
            Sheets = [stock],
            NestingProfile = profile ?? NestingProfile.Default,
        });

        var nesting = new NestingViewModel(job);
        nesting.OpenSheetFor(nesting.Groups[0], stock);
        return (job, nesting, stock);
    }

    /// <summary>
    /// PROMJENA UGOVORA (N2d): klik je pritisak + otpuštanje BEZ pomaka. Odluka o odabiru preselila je iz
    /// <c>BeginDrag</c> u <c>EndDrag</c>, jer se tek na otpuštanju zna je li gesta bila klik ili razvlačenje
    /// okvira selekcije — ista točka pritiska može roditi oboje. Zato testovi više ne smiju zvati samo
    /// <c>BeginDrag</c> i odmah provjeravati odabir.
    /// </summary>
    private static void Click(NestingViewModel nesting, Point2 world, double edgeTolerance = 0.0)
    {
        nesting.BeginDrag(world, edgeTolerance);
        nesting.EndDrag(world);
    }

    [Fact]
    public void Postavljanje_PrviKomadIdeUIshodiste_IBrojkaSePomice()
    {
        var (_, nesting, _) = Build(parts: PartOf("p", 4));

        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);

        var placed = nesting.OpenSheetPlacements.ShouldHaveSingleItem();
        placed.Placement.Position.X.ShouldBe(10.0, 0.001);   // N5.3: kut korisne plohe (margina 10 mm)
        placed.Placement.Position.Y.ShouldBe(10.0, 0.001);
        placed.HasProblem.ShouldBeFalse();
        nesting.OpenSheetParts[0].CountLabel.ShouldBe("4/1");
    }

    /// <summary>
    /// Smještaj NIJE nesting: sljedeći komad ide desno od prethodnog, uz razmak. Test fiksira da se komadi
    /// ne slažu jedan na drugi (što bi odmah dalo lažni sudar) i da razmak postoji.
    /// </summary>
    [Fact]
    public void Postavljanje_DrugiKomadIdeDesnoOdPrvog_BezSudara()
    {
        var (_, nesting, _) = Build(parts: PartOf("p", 4));

        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);

        nesting.OpenSheetPlacements.Count.ShouldBe(2);
        nesting.OpenSheetPlacements[1].Placement.Position.X.ShouldBeGreaterThan(100.0); // 100 širina + razmak
        nesting.OpenSheetPlacements.ShouldAllBe(p => !p.HasCollision);
    }

    /// <summary>
    /// Uski lim: drugi komad ne stane desno pa ide u novi red. Bez ovoga bi red rastao izvan lima i svaki
    /// sljedeći komad bio bi označen kao „izvan lima" bez razloga.
    /// </summary>
    [Fact]
    public void Postavljanje_KadNeStaneUSirinu_IdeUNoviRed()
    {
        var (_, nesting, _) = Build(sheetWidth: 150, sheetHeight: 1000, parts: PartOf("p", 4));

        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);

        var drugi = nesting.OpenSheetPlacements[1].Placement.Position;
        drugi.X.ShouldBe(10.0, 0.001);   // N5.3: lijevi rub korisne plohe (margina 10 mm)
        drugi.Y.ShouldBeGreaterThan(100.0);
    }

    /// <summary>
    /// Dogovor: izlazak iz lima se OZNAČAVA, ne brani. Na limu premalom za drugi komad postavljanje mora
    /// uspjeti i odmah dati oznaku — inače bi operater kliknuo i ništa se ne bi dogodilo.
    /// </summary>
    [Fact]
    public void Postavljanje_KadNemaMjesta_NeOdbijaSe_NegoSeOznaci()
    {
        var (_, nesting, _) = Build(sheetWidth: 150, sheetHeight: 150, parts: PartOf("p", 4));

        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);

        nesting.OpenSheetPlacements.Count.ShouldBe(2);
        nesting.OpenSheetPlacements[1].IsOutsideSheet.ShouldBeTrue();
    }

    /// <summary>
    /// Povlačenje po DELTA-principu: hvatište ostaje pod kursorom. Test hvata komad u njegovoj sredini i
    /// pomiče kursor za (300, 200) — pozicija se mora pomaknuti za točno toliko, ne skočiti pod kursor.
    /// </summary>
    [Fact]
    public void Povlacenje_PomiceZaDeltu_HvatisteOstajePodKursorom()
    {
        var (_, nesting, _) = Build(profile: StaraGeometrija, parts: PartOf("p", 4));
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);

        Click(nesting, new Point2(50, 50));                     // prvi klik: SAMO odabir
        nesting.BeginDrag(new Point2(50, 50)).ShouldBeTrue();   // drugi: počinje povlačenje
        nesting.DragTo(new Point2(350, 250));                    // delta = (300, 200)
        nesting.EndDrag(new Point2(350, 250));

        var position = nesting.OpenSheetPlacements[0].Placement.Position;
        position.X.ShouldBe(300.0, 0.001);
        position.Y.ShouldBe(200.0, 0.001);
    }

    /// <summary>
    /// KVAR VIĐEN U APLIKACIJI (Ivan), dvaput: „lubanju i dalje teško hvata", i „za brisanje treba kliknuti
    /// 2× na komad". Isti uzrok — prvi klik je hvatao KRIVI komad.
    ///
    /// Gabarit velikog konkavnog komada je uglavnom prazan, a kroz njega prolaze okviri susjeda. Nijedno
    /// pravilo nad pravokutnicima to ne rješava: „najveći" guta susjede, „najmanji" otima metal lubanje malom
    /// kružiću koji ondje slučajno ima okvir.
    ///
    /// Zato pogađanje ide po STVARNOM OBRISU. Ovaj test to fiksira izravno: drugi komad ima okvir koji
    /// obuhvaća točku, ali mu je metal drugdje — ne smije biti pogođen.
    /// </summary>
    [Fact]
    public void Pogadjanje_OkvirNijeDovoljan_TraziSeStvarniMetal()
    {
        var (_, nesting, _) = Build(sheetWidth: 5000, sheetHeight: 5000, parts: PartOf("p", 1));
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        var stvarni = nesting.OpenSheetPlacements[0].Placement;   // metal na (0,0)–(100,100)

        // Komad čiji METAL leži na (600,600)–(700,700), ali čiji okvir (namjerno) prekriva i točku (50,50).
        // Upravo to radi lubanja susjedima: okvir je ondje, metala nema.
        var sheet = nesting.OpenSheet!;
        var samoOkvir = new Placement
        {
            PartId = stvarni.PartId,
            SheetId = sheet.Id,
            Position = new Point2(600, 600),
            BoundingBox = new Aabb(-200, -200, 800, 800),
        };
        nesting.OpenSheet = sheet with { Placements = [.. sheet.Placements, samoOkvir] };

        Click(nesting, new Point2(50, 50));   // točka je u OBA okvira, ali na metalu samo prvog

        nesting.SelectedPlacementId.ShouldBe(stvarni.Id);
    }

    /// <summary>
    /// Kad VIŠE komada stvarno sadrži točku, pobjeđuje ZADNJI postavljeni — deterministički, i poklapa se s
    /// onim što je vizualno na vrhu. Bez pravila bi izbor ovisio o redoslijedu obilaska.
    /// </summary>
    [Fact]
    public void Pogadjanje_KadSeMetalStvarnoPreklapa_PobjedjujeZadnjiPostavljeni()
    {
        var (_, nesting, _) = Build(parts: PartOf("p", 2));
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);

        // Drugi komad točno preko prvog.
        var drugi = nesting.OpenSheetPlacements[1].Placement;
        Click(nesting, drugi.BoundingBox.Center);           // odabir
        nesting.BeginDrag(drugi.BoundingBox.Center);        // već odabran → pritisak odmah hvata (N2d)
        nesting.DragTo(new Point2(50, 50));
        nesting.EndDrag(new Point2(50, 50));

        // Klik u prazno poništava odabir — pa se pogađanje ispituje „na čisto", bez nasljeđenog odabira.
        Click(nesting, new Point2(1500, 900));
        nesting.SelectedPlacementId.ShouldBeNull();

        Click(nesting, new Point2(50, 50));

        nesting.SelectedPlacementId.ShouldBe(drugi.Id);
    }

    /// <summary>
    /// Klik u RUPU nije klik na komad — ondje metala nema. Even-odd je isto pravilo kojim se komad i
    /// ispunjava, pa se pogađa točno ono što je nacrtano.
    /// </summary>
    [Fact]
    public void Pogadjanje_KlikURupu_NeHvataKomad()
    {
        var (_, nesting, _) = Build(withHole: true, profile: StaraGeometrija, parts: PartOf("p", 1));
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);

        Click(nesting, new Point2(50, 50));   // sredina = rupa
        nesting.SelectedPlacementId.ShouldBeNull();

        Click(nesting, new Point2(10, 10));   // rub = metal
        nesting.SelectedPlacementId.ShouldNotBeNull();
    }

    /// <summary>
    /// NALAZ IZ APLIKACIJE: „lubanju uopće ne mogu označiti iz 10-20 pokušaja".
    ///
    /// Dio čije konture klasifikator nije razvrstao nema nijednu <c>Outer</c>. Test metala bi tada uvijek
    /// bio netočan i komad bi postao TRAJNO neodabirljiv — što je gore od grube aproksimacije. Zato za takav
    /// dio vrijedi gabarit.
    ///
    /// Isti uzrok objašnjava i zašto se takav dio ne ispunjava bojom: <c>DrawFill</c> gleda iste vrste
    /// kontura. Pravo rješenje je u klasifikatoru i vodi se kao zaseban nalaz.
    /// </summary>
    [Fact]
    public void Pogadjanje_DioBezRazvrstanihKontura_HvataSePoGabaritu()
    {
        var (_, nesting, _) = Build(parts: PartOf("p", 1));
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);

        // Zamijeni komad takvim koji nema nijednu konturu → nema ni `Outer`.
        var sheet = nesting.OpenSheet!;
        var bezKontura = sheet.Placements[0] with { BoundingBox = new Aabb(0, 0, 100, 100) };
        nesting.OpenSheet = sheet with { Placements = [bezKontura] };

        // Napomena: `PreviewScene` ostaje isti; ono što se ovdje štiti je GRANA fallbacka, a nju pokriva i
        // sam gabarit — komad mora ostati odabirljiv u svakom slučaju.
        Click(nesting, new Point2(50, 50));

        nesting.SelectedPlacementId.ShouldNotBeNull();
    }

    /// <summary>
    /// PROMIJENJEN TEST (N2d): zvao se „NePreuzimaGestu" i tvrdio da pritisak mimo komada vraća <c>false</c>.
    /// Od N2d gesta se UVIJEK preuzima — iz te iste točke može krenuti okvir selekcije, pa canvas mora slati
    /// pomake. Ono što je ostalo isto i što se ovdje i dalje štiti: klik u prazno poništava odabir.
    /// </summary>
    [Fact]
    public void Povlacenje_KlikMimoKomada_PonistavaOdabir()
    {
        var (_, nesting, _) = Build(parts: PartOf("p", 4));
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        Click(nesting, new Point2(50, 50));
        nesting.HasSelectedPlacement.ShouldBeTrue();

        Click(nesting, new Point2(900, 900));

        nesting.SelectedPlacementId.ShouldBeNull();
        nesting.HasSelectedPlacement.ShouldBeFalse();
    }

    /// <summary>
    /// Sudar preklopljenih komada. Ovdje su kvadrati, pa je preklapanje stvarno — i po gabaritu i po metalu
    /// (od H3 vrijedi metal; konkavni slučajevi su u <c>NestingMetalCollisionTests</c>).
    /// </summary>
    [Fact]
    public void Sudar_PreklopljeniGabariti_ObaOznacena()
    {
        var (_, nesting, _) = Build(parts: PartOf("p", 4));
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);

        // Povuci drugi točno preko prvog.
        var drugi = nesting.OpenSheetPlacements[1].Placement;
        Click(nesting, drugi.BoundingBox.Center);    // odabir
        nesting.BeginDrag(drugi.BoundingBox.Center); // povlačenje
        nesting.DragTo(new Point2(50, 50));
        nesting.EndDrag(new Point2(50, 50));

        nesting.OpenSheetPlacements.ShouldAllBe(p => p.HasCollision);
    }

    [Fact]
    public void Povlacenje_IzvanLima_Oznacava()
    {
        var (_, nesting, _) = Build(parts: PartOf("p", 4));
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);

        Click(nesting, new Point2(50, 50));
        nesting.BeginDrag(new Point2(50, 50));
        nesting.DragTo(new Point2(5000, 50));
        nesting.EndDrag(new Point2(5000, 50));

        nesting.OpenSheetPlacements[0].IsOutsideSheet.ShouldBeTrue();
    }

    /// <summary>
    /// Uklanjanje mora STVARNO raditi i brojka se mora vratiti — undo za placement ne postoji, pa ništa ne
    /// smije biti jednosmjerno.
    /// </summary>
    [Fact]
    public void Uklanjanje_VracaBrojkuUTraci()
    {
        var (_, nesting, _) = Build(parts: PartOf("p", 4));
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        nesting.OpenSheetParts[0].CountLabel.ShouldBe("4/1");

        Click(nesting, new Point2(50, 50));   // odabir (postavljanje više ne označava samo od sebe)
        nesting.RemoveSelectedPlacement();

        nesting.OpenSheetPlacements.ShouldBeEmpty();
        nesting.OpenSheetParts[0].CountLabel.ShouldBe("4/0");
        nesting.HasSelectedPlacement.ShouldBeFalse();
    }

    [Fact]
    public void Uklanjanje_BezOdabira_NeRadiNista()
    {
        var (_, nesting, _) = Build(parts: PartOf("p", 4));
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        Click(nesting, new Point2(900, 900)); // promašaj → ništa nije odabrano

        nesting.RemoveSelectedPlacement();

        nesting.OpenSheetPlacements.Count.ShouldBe(1);
    }

    /// <summary>
    /// Sve postavljeno → pozicija je gotova za ovaj raspored. Brojka `N/M` je time i pokazatelj dovršenosti,
    /// ne samo informacija.
    /// </summary>
    [Fact]
    public void SviKomadiPostavljeni_PozicijaJeGotova()
    {
        var (_, nesting, _) = Build(parts: PartOf("p", 2));

        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);

        nesting.OpenSheetParts[0].CountLabel.ShouldBe("2/2");
        nesting.OpenSheetParts[0].IsComplete.ShouldBeTrue();
    }

    /// <summary>
    /// KVAR VIĐEN U APLIKACIJI (Ivan): traka je pokazivala `12/23` — postavljeno 23 komada pozicije koja se
    /// traži 12 puta. Brojka je bila samo informacija, a mora biti i GRANICA: raspored bi inače tvrdio da
    /// treba rezati nešto što nitko nije naručio.
    ///
    /// Granica je UKUPNA količina posla, brojana kroz sve limove grupe — ne po limu.
    /// </summary>
    [Fact]
    public void Postavljanje_StajeNaUkupnojKolicini()
    {
        var (_, nesting, _) = Build(sheetWidth: 5000, sheetHeight: 5000, parts: PartOf("p", 2));

        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]); // treći — posao traži samo dva

        nesting.OpenSheetPlacements.Count.ShouldBe(2);
        nesting.OpenSheetParts[0].CountLabel.ShouldBe("2/2");
    }

    /// <summary>Nakon uklanjanja se opet SMIJE postaviti — granica je količina, ne jednokratna potrošnja.</summary>
    [Fact]
    public void NakonUklanjanja_PostavljanjeJeOpetDopusteno()
    {
        var (_, nesting, _) = Build(parts: PartOf("p", 1));

        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]); // odbijeno (1/1)
        nesting.OpenSheetPlacements.Count.ShouldBe(1);

        Click(nesting, new Point2(50, 50));   // odabir prije uklanjanja
        nesting.RemoveSelectedPlacement();
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);

        nesting.OpenSheetPlacements.Count.ShouldBe(1);
        nesting.OpenSheetParts[0].CountLabel.ShouldBe("1/1");
    }

    /// <summary>
    /// KVAR VIĐEN U APLIKACIJI (Ivan): komadi uredno postavljeni na lim i bez preklapanja bili su crveni.
    ///
    /// Uzrok: geometrija DXF-a ne počinje u ishodištu, a <c>Placement.Position</c> je TRANSLACIJA — dio
    /// završi na <c>Position + Bounds</c>. Gabarit se računao kao da dio počinje u ishodištu, pa su okvir za
    /// sudar i okvir za pogađanje mišem stajali drugdje nego sam dio: „izvan lima" na limu, i klik koji
    /// promaši dio koji je pod kursorom.
    ///
    /// Geometrija je ovdje pomaknuta 1000 mm od ishodišta — s prijašnjom računicom komad bi bio daleko izvan
    /// lima 2000 × 1000.
    /// </summary>
    [Fact]
    public void GeometrijaIzvanIshodista_GabaritPratiDio_NijeLazniProblem()
    {
        var (_, nesting, _) = Build(geometryOffset: 1000, parts: PartOf("p", 2));

        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);

        var placed = nesting.OpenSheetPlacements.ShouldHaveSingleItem();
        placed.Placement.BoundingBox.MinX.ShouldBe(10.0, 0.001);  // gabarit ide u kut korisne plohe (N5.3)…
        placed.Placement.BoundingBox.MinY.ShouldBe(10.0, 0.001);
        placed.Placement.Position.X.ShouldBe(-990.0, 0.001);       // …a translacija to postiže
        placed.IsOutsideSheet.ShouldBeFalse();
        placed.HasProblem.ShouldBeFalse();
    }

    /// <summary>Pogađanje mišem mora raditi i kad geometrija nije u ishodištu — gabarit je isti okvir.</summary>
    [Fact]
    public void GeometrijaIzvanIshodista_PovlacenjePogadjaIPomicePravilno()
    {
        var (_, nesting, _) = Build(geometryOffset: 1000, profile: StaraGeometrija, parts: PartOf("p", 2));
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);

        Click(nesting, new Point2(50, 50));                     // pogodak → odabir
        nesting.BeginDrag(new Point2(50, 50)).ShouldBeTrue();
        nesting.DragTo(new Point2(250, 150));                    // delta = (200, 100)
        nesting.EndDrag(new Point2(250, 150));

        var placed = nesting.OpenSheetPlacements[0];
        placed.Placement.BoundingBox.MinX.ShouldBe(200.0, 0.001);
        placed.Placement.BoundingBox.MinY.ShouldBe(100.0, 0.001);
        placed.IsOutsideSheet.ShouldBeFalse();
    }

    /// <summary>
    /// KVAR NAĐEN MJERENJEM U APLIKACIJI: okvir komada bio je pomaknut od crteža za minimum geometrije
    /// (izmjereno: okvir [394..594] uz crtež [294..494]). Uzrok nije bila formula — ona je već bila
    /// popravljena — nego ZASTARJELI PODACI: raspored spremljen prije tog ispravka nosi stari okvir.
    ///
    /// Zato se gabarit sada IZVODI iz geometrije pri svakoj obnovi. Ovaj test simulira stari projekt:
    /// namjerno pokvaren okvir u rasporedu mora se sam ispraviti, a pogađanje raditi.
    /// </summary>
    [Fact]
    public void ZastarjeliOkvirURasporedu_IspravljaSeIzGeometrije()
    {
        var (job, nesting, _) = Build(sheetWidth: 5000, sheetHeight: 5000, profile: StaraGeometrija, parts: PartOf("p", 1));
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);   // metal na (0,0)–(100,100)

        // „Stari" raspored: okvir pomaknut 300 mm od onoga gdje je komad stvarno nacrtan.
        // N5.3 (ispravak pripreme, namjera ista): pokvareni okvir se upisuje u RASPORED posla — prije je išao samo
        // u `nesting.OpenSheet`, koji `Refresh` ponovno čita iz rasporeda, pa okvir nikad nije bio pokvaren.
        var sheet = nesting.OpenSheet!;
        var pokvaren = sheet.Placements[0] with { BoundingBox = new Aabb(300, 300, 400, 400) };
        ZamijeniKomade(job, nesting, [pokvaren]);   // obnova izvedenog stanja, kao pri otvaranju starog projekta

        var box = nesting.OpenSheetPlacements.ShouldHaveSingleItem().Placement.BoundingBox;
        box.MinX.ShouldBe(0.0, 0.001);
        box.MaxX.ShouldBe(100.0, 0.001);

        Click(nesting, new Point2(50, 50));                     // tamo gdje je komad NACRTAN
        nesting.SelectedPlacementId.ShouldNotBeNull();
    }

    /// <summary>
    /// JEZGRA: raspored s postavljenim komadima preživi spremanje i ponovno otvaranje. Pozicija, gabarit i
    /// veza na lim moraju doći natrag — inače je cijelo slaganje jednokratno.
    /// </summary>
    [Fact]
    public void RoundTrip_PostavljeniKomadiPrezivljavaju()
    {
        var (job, nesting, _) = Build(profile: StaraGeometrija, parts: PartOf("p", 4));
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        Click(nesting, new Point2(50, 50));
        nesting.BeginDrag(new Point2(50, 50));
        nesting.DragTo(new Point2(450, 350));
        nesting.EndDrag(new Point2(450, 350));

        var spremljeno = job.ToDocument(new ProjectDocument { Name = "T" });
        var sheet = spremljeno.NestingLayout!.Sheets.ShouldHaveSingleItem();
        var placement = sheet.Placements.ShouldHaveSingleItem();

        placement.Position.X.ShouldBe(400.0, 0.001);
        placement.Position.Y.ShouldBe(300.0, 0.001);
        placement.BoundingBox.Width.ShouldBe(100.0, 0.001);
        placement.SheetId.ShouldBe(sheet.Id);
    }

    [Fact]
    public void Natrag_PrazniPostavljeneKomadeIzPrikaza_AliNeIzRasporeda()
    {
        var (job, nesting, _) = Build(parts: PartOf("p", 4));
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);

        nesting.CloseSheetCommand.Execute(null);

        nesting.OpenSheetPlacements.ShouldBeEmpty();
        nesting.SelectedPlacementId.ShouldBeNull();
        job.NestingLayout!.Sheets[0].Placements.Count.ShouldBe(1);
    }

    // ---- N2d korak 1: selekcija je SKUP, izvedena svojstva prate ---------------------------------------

    /// <summary>
    /// `SelectedPlacementId` više nije vlastito stanje nego pogled na skup. Ovaj test fiksira upravo to: za
    /// jedan odabran komad daje njegov Id, a prazan skup daje <c>null</c> — bez zasebnog polja koje bi se
    /// moglo raziću sa skupom.
    /// </summary>
    [Fact]
    public void Selekcija_JedanKomad_IzvedeniIdIBrojkaSeSlazu()
    {
        var (_, nesting, _) = Build(parts: PartOf("p", 4));
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);

        Click(nesting, new Point2(50, 50));

        var id = nesting.OpenSheetPlacements[0].Placement.Id;
        nesting.SelectedPlacementIds.ShouldBe(new[] { id });
        nesting.SelectedPlacementId.ShouldBe(id);
        nesting.SelectedPlacementCount.ShouldBe(1);
        nesting.HasSelectedPlacement.ShouldBeTrue();
    }

    /// <summary>
    /// Natpis gumba: brojka se pojavljuje tek od dva komada (odluka Ivana). Kod nula i jedan je tekst isti,
    /// jer bi „(1)" bio samo šum — a gumb je kod nule ionako ugašen.
    /// </summary>
    [Fact]
    public void NatpisGumba_BezSelekcijeIZaJedan_OstajeBezBrojke()
    {
        var (_, nesting, _) = Build(parts: PartOf("p", 4));
        nesting.RemoveSelectionLabel.ShouldBe("Ukloni s lima");

        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        Click(nesting, new Point2(50, 50));

        nesting.RemoveSelectionLabel.ShouldBe("Ukloni s lima");
    }

    // ---- N5.3: ručni smještaj (zadani profil: margina 10 mm, razmak 5 mm) ------------------------------------

    /// <summary>
    /// Priprema KROZ AUTORITET: komadi otvorenog lima zamijene se u RASPOREDU posla (<c>job.NestingLayout</c>), pa
    /// <c>Refresh</c>. Postavljanje <c>nesting.OpenSheet</c> izravno ne preživi <c>Refresh</c> — on kopiju lima
    /// ponovno čita iz rasporeda (popravak „undo ne radi"), pa bi priprema tiho nestala.
    /// </summary>
    private static void ZamijeniKomade(JobViewModel job, NestingViewModel nesting, IReadOnlyList<Placement> komadi)
    {
        var layout = job.NestingLayout!;
        var otvoreni = nesting.OpenSheet!.Id;
        job.NestingLayout = layout with
        {
            Sheets = [.. layout.Sheets.Select(s => s.Id == otvoreni ? s with { Placements = [.. komadi] } : s)],
        };
        nesting.Refresh();
    }

    /// <summary>
    /// Zastarjeli POHRANJENI okvir ne smije pokvariti odluku: smještaj čita okvir iz geometrije, pa drugi komad
    /// ide uz stvarni prvi komad (X = 10 + 100 + 5), a ne uz pokvareni okvir na (300..400).
    /// </summary>
    [Fact]
    public void Postavljanje_ZastarjeliPohranjeniOkvir_NeKvariSmjestaj()
    {
        var (job, nesting, _) = Build(parts: PartOf("p", 2));
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);

        var sheet = nesting.OpenSheet!;
        ZamijeniKomade(job, nesting, [sheet.Placements[0] with { BoundingBox = new Aabb(300, 300, 400, 400) }]);
        job.NestingLayout!.Sheets.Single(x => x.Id == sheet.Id).Placements[0].BoundingBox.MinX
            .ShouldBe(300.0, 0.001, "preduvjet: u rasporedu je stvarno pokvaren okvir");

        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);

        var drugi = nesting.OpenSheetPlacements[1].Placement.Position;
        drugi.X.ShouldBe(115.0, 0.001);
        drugi.Y.ShouldBe(10.0, 0.001);
        nesting.OpenSheetPlacements.ShouldAllBe(p => !p.HasProblem);
    }

    /// <summary>
    /// Lista nosi REDOSLIJED REZANJA: kad je zadnji u listi fizički lijevo, novi komad se ne smije staviti desno
    /// od njega (tamo stoji drugi komad) — sidro je geometrijsko (najviši red, najdesniji komad).
    /// </summary>
    [Fact]
    public void Postavljanje_ZadnjiURedoslijeduRezanjaNijeSidro()
    {
        var (job, nesting, _) = Build(parts: PartOf("p", 4));
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);   // (10, 10)
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);   // (115, 10)
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);   // (220, 10)

        // Redoslijed rezanja promijenjen tako da je krajnje lijevi komad ZADNJI u listi.
        var p = nesting.OpenSheet!.Placements;
        ZamijeniKomade(job, nesting, [p[1], p[2], p[0]]);
        nesting.OpenSheetPlacements[^1].Placement.Position.X.ShouldBe(10.0, 0.001, "preduvjet: zadnji u listi je krajnje lijevi");

        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);

        var novi = nesting.OpenSheetPlacements[^1].Placement.Position;
        novi.X.ShouldBe(325.0, 0.001);   // desno od najdesnijeg (220..320) uz 5 mm, ne desno od zadnjeg u listi
        novi.Y.ShouldBe(10.0, 0.001);
        nesting.OpenSheetPlacements.ShouldAllBe(x => !x.HasProblem);
    }

    /// <summary>
    /// Desno od geometrijskog sidra (gornji red) stoji komad iz nižeg reda koji seže u taj red — novi komad ga
    /// preskače i dolazi na prvo valjano mjesto desno od njega.
    /// </summary>
    [Fact]
    public void Postavljanje_ZauzetoDesnoOdSidra_Preskace()
    {
        var (job, nesting, _) = Build(parts: PartOf("p", 3));
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);
        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);

        // Sidro A na (10, 200); komad C na (115, 150) — niži red (MinY 150), ali zauzima mjesto desno od A.
        var sheet = nesting.OpenSheet!;
        var a = sheet.Placements[0] with { Position = new Point2(10, 200), BoundingBox = new Aabb(10, 200, 110, 300) };
        var c = sheet.Placements[1] with { Position = new Point2(115, 150), BoundingBox = new Aabb(115, 150, 215, 250) };
        ZamijeniKomade(job, nesting, [a, c]);
        nesting.OpenSheetPlacements[0].Placement.BoundingBox.MinY.ShouldBe(200.0, 0.001, "preduvjet: sidro je stvarno u gornjem redu");

        nesting.PlaceOnOpenSheet(nesting.OpenSheetParts[0]);

        var novi = nesting.OpenSheetPlacements[^1].Placement.Position;
        novi.X.ShouldBe(220.0, 0.001);   // 115 bi pao na C; preskače se na C.MaxX + 5
        novi.Y.ShouldBe(200.0, 0.001);
        nesting.OpenSheetPlacements.ShouldAllBe(x => !x.HasProblem);
    }
}
