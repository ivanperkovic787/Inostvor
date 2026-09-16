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
/// Nesting N2a: procjena potrebne površine lima po grupi i dodavanje lima.
///
/// ŠTO SE OVDJE ŠTITI: procjena je namjerno gruba i namjerno se NE sprema. Ono što mora biti točno jest
/// računica (gabarit × količina), ponašanje kod pozicije bez geometrije (ne ruši i ne nestane tiho) i
/// činjenica da lim naslijedi materijal i debljinu grupe. Bez ovih testova kvar bi bio tih: brojka bi bila
/// kriva, a prikaz bi i dalje izgledao ispravno.
/// </summary>
public sealed class NestingSheetAreaTests
{
    private static readonly MachineProfile Plazma =
        new() { Name = "Plazma", PostProcessorId = "inostvor.post.mach3" };

    /// <summary>Kvadrat zadane stranice → gabarit je točno stranica × stranica.</summary>
    private static IReadOnlyList<Contour> Square(double side)
    {
        var entities = new[]
        {
            new ImportedEntity(
            [
                new LineSeg(new Point2(0, 0), new Point2(side, 0)),
                new LineSeg(new Point2(side, 0), new Point2(side, side)),
                new LineSeg(new Point2(side, side), new Point2(0, side)),
                new LineSeg(new Point2(0, side), new Point2(0, 0)),
            ], "0", "TEST", null),
        };

        return new ContourClassifier().Classify(
            new ContourBuilder().Build(entities, ContourBuildSettings.Default).Contours);
    }

    private static Part ClassifiedPart(string name, int quantity, MachineProfile? machine = null)
        => new()
        {
            Name = name,
            Source = PartSource.FromDxf(Guid.NewGuid()),
            Machine = machine ?? Plazma,
            Material = "Čelik",
            ThicknessMm = 2.0,
            Quantity = quantity,
        };

    /// <summary>
    /// Posao s dijelovima; <paramref name="sideFor"/> odlučuje gabarit po dijelu, a 0 znači BEZ geometrije
    /// (prazan rezultat) — tako se u istom harnessu modelira i klasificirana pozicija bez kontura.
    /// </summary>
    private static NestingViewModel Build(
        IReadOnlyList<Part> parts,
        Func<Part, double> sideFor,
        IReadOnlyList<SheetStock>? sheets = null,
        ISheetDialog? dialog = null)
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
                        Contours = sideFor(p) > 0 ? Square(sideFor(p)) : [],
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

        job.LoadDocument(new ProjectDocument { Name = "T", Parts = parts, Sheets = sheets ?? [] });

        return new NestingViewModel(job, dialog);
    }

    [Fact]
    public void PotrebnaPovrsina_ZbrojGabaritaPutaKolicina()
    {
        // 1000×1000 mm × 2 kom = 2 m², plus 500×500 × 4 kom = 1 m² → 3 m².
        var veliki = ClassifiedPart("veliki", quantity: 2);
        var mali = ClassifiedPart("mali", quantity: 4);

        var vm = Build([veliki, mali], p => p.Name == "veliki" ? 1000.0 : 500.0);

        var group = vm.Groups.ShouldHaveSingleItem();
        group.RequiredAreaM2.ShouldBe(3.0, 0.0001);
        group.RequiredAreaLabel.ShouldBe("Potrebno ~3.00 m²");
    }

    /// <summary>
    /// Klasifikacija ne traži geometriju, pa klasificirana pozicija može biti prazna. Takva u procjenu ne
    /// može ništa dodati — ali mora se REĆI da je izvan nje, inače brojka tiho laže za cijeli jedan dio.
    /// </summary>
    [Fact]
    public void PozicijaBezGeometrije_NeUlaziUProcjenu_AliSePrijavljuje()
    {
        var sGeometrijom = ClassifiedPart("ima", quantity: 1);
        var bezGeometrije = ClassifiedPart("nema", quantity: 10);

        var vm = Build([sGeometrijom, bezGeometrije], p => p.Name == "ima" ? 1000.0 : 0.0);

        var group = vm.Groups.ShouldHaveSingleItem();
        group.RequiredAreaM2.ShouldBe(1.0, 0.0001);      // 10 komada praznog dijela nije ništa dodalo
        group.PartsWithoutGeometry.ShouldBe(1);
        group.GeometryNote.ShouldBe("1 pozicija bez geometrije nije uračunato");
    }

    /// <summary>
    /// KVAR VIĐEN U APLIKACIJI (Ivan): nakon promjene stroja na dvije pozicije nastale su dvije grupe istog
    /// materijala i debljine. Obje su ispisale PUNU zalihu kao svoju — dva lima čitala su se kao četiri,
    /// „kao da sam uduplao limove".
    ///
    /// Zaliha JEST zajednička (lim je sirovina bez stroja) i to se ne mijenja; laže samo prikaz. Zato natpis
    /// više ne kaže „Dodano" (zvuči kao „dodano ovoj grupi") nego „Zaliha", a grupa koja je s nekim dijeli to
    /// izričito kaže. Bez ove napomene brojka je istinita po grupi, a neistinita za posao.
    /// </summary>
    [Fact]
    public void DvijeGrupeIstogMaterijala_DijeleZalihu_IToSePise()
    {
        var drugiStroj = new MachineProfile { Name = "UC300ETH", PostProcessorId = "inostvor.post.mach3" };
        var lim = new SheetStock { Material = "Čelik", ThicknessMm = 2.0, Width = 2000, Height = 1000, Quantity = 2 };

        var vm = Build(
            [ClassifiedPart("plazma", 1), ClassifiedPart("uc300", 1, drugiStroj)],
            _ => 100.0,
            [lim]);

        vm.Groups.Count.ShouldBe(2);

        foreach (var group in vm.Groups)
        {
            group.SharingGroups.ShouldBe(1);
            group.SharedNote.ShouldBe("dijeli se s još 1 grupom");
            group.AvailableAreaLabel.ShouldBe("Zaliha 4.00 m² (2 lima)"); // ista zaliha, ne dvostruka
        }
    }

    /// <summary>Grupa koja je jedina za svoj materijal i debljinu nema što dijeliti — napomena je prazna.</summary>
    [Fact]
    public void JedinaGrupaZaSvojMaterijal_NemaNapomenuODijeljenju()
    {
        var vm = Build([ClassifiedPart("p", 1)], _ => 100.0);

        var group = vm.Groups.ShouldHaveSingleItem();
        group.SharingGroups.ShouldBe(0);
        group.SharedNote.ShouldBe("");
    }

    [Fact]
    public void GrupaBezIkakveGeometrije_NemaBrojku()
    {
        var vm = Build([ClassifiedPart("prazan", quantity: 3)], _ => 0.0);

        var group = vm.Groups.ShouldHaveSingleItem();
        group.RequiredAreaLabel.ShouldBe("—");
    }

    /// <summary>
    /// Limovi se grupi pridružuju po materijalu i debljini. Lim druge debljine joj ne pripada, ma koliko bio
    /// velik — inače bi operater vidio „dodano" za materijal koji tu ne može poslužiti.
    /// </summary>
    [Fact]
    public void Limovi_PridruzujuSePoMaterijaluIDebljini()
    {
        var odgovara = new SheetStock { Material = "Čelik", ThicknessMm = 2.0, Width = 2000, Height = 1000, Quantity = 2 };
        var drugaDebljina = new SheetStock { Material = "Čelik", ThicknessMm = 5.0, Width = 3000, Height = 1500, Quantity = 9 };
        var drugiMaterijal = new SheetStock { Material = "Aluminij", ThicknessMm = 2.0, Width = 3000, Height = 1500, Quantity = 9 };

        var vm = Build([ClassifiedPart("p", 1)], _ => 100.0, [odgovara, drugaDebljina, drugiMaterijal]);

        var group = vm.Groups.ShouldHaveSingleItem();
        group.Sheets.ShouldHaveSingleItem().ShouldBe(odgovara);
        group.AvailableAreaM2.ShouldBe(4.0, 0.0001);     // 2 × (2000 × 1000) mm²
    }

    /// <summary>
    /// KVAR IZ PRVE VERZIJE N2a (viđen u aplikaciji): operater doda jedan unos s količinom 2, a natpis kaže
    /// „1 lim" — brojali su se ZAPISI zalihe umjesto komada. Površina je pritom bila točna, pa je neslaganje
    /// bilo vidljivo samo usporedbom dviju brojki u istom retku. Ovaj test to fiksira s obje strane.
    /// </summary>
    [Fact]
    public void JedanUnosSKolicinomDva_BrojiSeKaoDvaLima()
    {
        var dvaKomada = new SheetStock { Material = "Čelik", ThicknessMm = 2.0, Width = 2000, Height = 1000, Quantity = 2 };

        var vm = Build([ClassifiedPart("p", 1)], _ => 100.0, [dvaKomada]);

        var group = vm.Groups.ShouldHaveSingleItem();
        group.Sheets.Count.ShouldBe(1);                  // jedan unos u zalihi…
        group.SheetPieces.ShouldBe(2);                   // …ali dva fizička lima
        group.AvailableAreaLabel.ShouldBe("Zaliha 4.00 m² (2 lima)");
    }

    [Fact]
    public void PetLimova_MnozinaJeLimova()
    {
        var pet = new SheetStock { Material = "Čelik", ThicknessMm = 2.0, Width = 1000, Height = 1000, Quantity = 5 };

        var vm = Build([ClassifiedPart("p", 1)], _ => 100.0, [pet]);

        vm.Groups[0].AvailableAreaLabel.ShouldBe("Zaliha 5.00 m² (5 limova)");
    }

    /// <summary>
    /// Zbirni popis limova poredan je istim ključem kao grupe (materijal, pa debljina). Panel „LIMOVI" je u
    /// međuvremenu uklonjen (limovi se vide u svojoj grupi), pa se ovaj poredak više ne iscrtava u cjelini —
    /// ostaje kao determinističan ugovor projekcije: isti ulaz, isti redoslijed, bez ovisnosti o unosu.
    /// Redoslijed u DOKUMENTU se ne dira.
    /// </summary>
    [Fact]
    public void ZbirniPopisLimova_SortiranPoMaterijaluPaDebljini()
    {
        // Namjerno unesen izmiješano, kao što bi ih operater i dodavao.
        SheetStock Lim(string material, double thickness, double width) =>
            new() { Material = material, ThicknessMm = thickness, Width = width, Height = 500, Quantity = 1 };

        var unos = new[]
        {
            Lim("Čelik", 5.0, 2000),
            Lim("Aluminij", 2.0, 500),
            Lim("Čelik", 2.0, 1000),
            Lim("Čelik", 5.0, 500),   // isti materijal i debljina kao prvi → ostaje IZA njega (stabilno)
            Lim("Aluminij", 5.0, 800),
        };

        var vm = Build([ClassifiedPart("p", 1)], _ => 100.0, unos);

        vm.Sheets.Select(s => (s.Material, s.ThicknessMm, s.Width)).ShouldBe(
        [
            ("Aluminij", 2.0, 500.0),
            ("Aluminij", 5.0, 800.0),
            ("Čelik", 2.0, 1000.0),
            ("Čelik", 5.0, 2000.0),
            ("Čelik", 5.0, 500.0),
        ]);
    }

    /// <summary><c>Quantity == 0</c> je „neograničeno" — ni površina ni broj komada tada nemaju vrijednost.</summary>
    [Fact]
    public void NeogranicenaKolicina_NePrikazujeZbrojPovrsine()
    {
        var neograniceno = new SheetStock { Material = "Čelik", ThicknessMm = 2.0, Width = 2000, Height = 1000, Quantity = 0 };

        var vm = Build([ClassifiedPart("p", 1)], _ => 100.0, [neograniceno]);

        var group = vm.Groups.ShouldHaveSingleItem();
        group.HasUnlimitedSheet.ShouldBeTrue();
        group.AvailableAreaLabel.ShouldBe("Zaliha: neograničena");
    }

    /// <summary>
    /// Dodavanje lima: materijal i debljina NISU na izbor, nego se nasljeđuju iz grupe. Da se biraju, operater
    /// bi mogao dodati lim koji toj grupi ne može poslužiti — greška koju ovim nije moguće napraviti.
    /// </summary>
    [Fact]
    public async Task DodajLim_NasljedjujeMaterijalIDebljinuGrupe()
    {
        var dialog = Substitute.For<ISheetDialog>();
        dialog.AskAsync(Arg.Any<string>(), Arg.Any<double>())
            .Returns(new SheetDefinition { Width = 2000, Height = 1000, Quantity = 3 });

        var vm = Build([ClassifiedPart("p", 1)], _ => 100.0, dialog: dialog);
        var group = vm.Groups.ShouldHaveSingleItem();

        await vm.AddSheetCommand.ExecuteAsync(group);

        var sheet = vm.Sheets.ShouldHaveSingleItem();
        sheet.Material.ShouldBe("Čelik");
        sheet.ThicknessMm.ShouldBe(2.0);
        sheet.Width.ShouldBe(2000.0);
        sheet.Quantity.ShouldBe(3);
        await dialog.Received(1).AskAsync("Čelik", 2.0);
    }

    /// <summary>
    /// Lim istih dimenzija nije NOVI lim nego još komada postojećeg. Bez spajanja zaliha raste u duple retke
    /// („2000 × 1000 · 1 kom" dvaput) koje operater mora zbrajati pogledom — što je Ivan i primijetio u
    /// aplikaciji. Identitet zaliha (<c>Id</c>) se pritom ČUVA, jer materijalizirani <c>NestedSheet</c>
    /// (N2b-1) pokazuje na njega.
    /// </summary>
    [Fact]
    public async Task DodajLim_IsteDimenzije_ZbrajaKolicinuUmjestoDrugogRetka()
    {
        var dialog = Substitute.For<ISheetDialog>();
        dialog.AskAsync(Arg.Any<string>(), Arg.Any<double>())
            .Returns(new SheetDefinition { Width = 2000, Height = 1000, Quantity = 1 });

        var postojeci = new SheetStock
        {
            Material = "Čelik", ThicknessMm = 2.0, Width = 2000, Height = 1000, Quantity = 1,
        };

        var vm = Build([ClassifiedPart("p", 1)], _ => 100.0, [postojeci], dialog);

        await vm.AddSheetCommand.ExecuteAsync(vm.Groups[0]);

        var sheet = vm.Sheets.ShouldHaveSingleItem();
        sheet.Quantity.ShouldBe(2);
        sheet.Id.ShouldBe(postojeci.Id);            // isti zapis, ne novi
        vm.Groups[0].AvailableAreaLabel.ShouldBe("Zaliha 4.00 m² (2 lima)");
    }

    /// <summary>Druge dimenzije = stvarno drugi lim; spajanje se NE smije dogoditi.</summary>
    [Fact]
    public async Task DodajLim_DrugeDimenzije_DodajeZasebanRedak()
    {
        var dialog = Substitute.For<ISheetDialog>();
        dialog.AskAsync(Arg.Any<string>(), Arg.Any<double>())
            .Returns(new SheetDefinition { Width = 1500, Height = 1000, Quantity = 1 });

        var postojeci = new SheetStock
        {
            Material = "Čelik", ThicknessMm = 2.0, Width = 2000, Height = 1000, Quantity = 1,
        };

        var vm = Build([ClassifiedPart("p", 1)], _ => 100.0, [postojeci], dialog);

        await vm.AddSheetCommand.ExecuteAsync(vm.Groups[0]);

        vm.Sheets.Count.ShouldBe(2);
    }

    /// <summary>Neograničena zaliha spojena s bilo čim ostaje neograničena — nema većeg od beskonačnog.</summary>
    [Fact]
    public async Task DodajLim_NaNeogranicenuZalihu_OstajeNeograniceno()
    {
        var dialog = Substitute.For<ISheetDialog>();
        dialog.AskAsync(Arg.Any<string>(), Arg.Any<double>())
            .Returns(new SheetDefinition { Width = 2000, Height = 1000, Quantity = 5 });

        var neograniceno = new SheetStock
        {
            Material = "Čelik", ThicknessMm = 2.0, Width = 2000, Height = 1000, Quantity = 0,
        };

        var vm = Build([ClassifiedPart("p", 1)], _ => 100.0, [neograniceno], dialog);

        await vm.AddSheetCommand.ExecuteAsync(vm.Groups[0]);

        vm.Sheets.ShouldHaveSingleItem().Quantity.ShouldBe(0);
    }

    [Fact]
    public async Task DodajLim_OperaterOdustao_NistaSeNeDodaje()
    {
        var dialog = Substitute.For<ISheetDialog>();
        dialog.AskAsync(Arg.Any<string>(), Arg.Any<double>()).Returns((SheetDefinition?)null);

        var vm = Build([ClassifiedPart("p", 1)], _ => 100.0, dialog: dialog);

        await vm.AddSheetCommand.ExecuteAsync(vm.Groups[0]);

        vm.Sheets.ShouldBeEmpty();
    }
}
