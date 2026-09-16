using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Nesting N2b-1 (varijanta A): otvaranje lima u kontekstu GRUPE, persistencija rasporeda i traka pozicija.
///
/// Dvije stvari koje se ovdje čuvaju, a koje bi inače pukle tiho:
/// 1. `ProjectDocument.NestingLayout` je bio mrtvo polje — raspored bi se vidio na ekranu, spremanje bi
///    „uspjelo", i tek bi se pri ponovnom otvaranju ispostavilo da ga nema.
/// 2. Lim NEMA stroj (zaliha je sirovina), ali stvarni lim u rasporedu ga mora imati. Bez toga bi se na
///    istom limu našle pozicije dvaju strojeva — pravilo koje je namjerno ugrađeno u ključ grupe.
/// </summary>
public sealed class NestingSheetCanvasTests
{
    private static readonly MachineProfile Plazma =
        new() { Name = "Plazma", PostProcessorId = "inostvor.post.mach3" };

    private static readonly MachineProfile Laser =
        new() { Name = "Laser", PostProcessorId = "inostvor.post.mach3" };

    private static SheetStock Stock(double width = 2000, double height = 1000)
        => new() { Material = "Čelik", ThicknessMm = 5.0, Width = width, Height = height, Quantity = 2 };

    private static Part PartOn(MachineProfile machine, string name, int quantity = 1)
        => new()
        {
            Name = name,
            Source = PartSource.FromDxf(Guid.NewGuid()),
            Machine = machine,
            Material = "Čelik",
            ThicknessMm = 5.0,
            Quantity = quantity,
        };

    private static (JobViewModel Job, NestingViewModel Nesting) Build(
        IReadOnlyList<Part>? parts = null, params SheetStock[] sheets)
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

        job.LoadDocument(new ProjectDocument { Name = "T", Parts = parts ?? [], Sheets = sheets });

        return (job, new NestingViewModel(job));
    }

    private static NestingGroupViewModel GroupOf(NestingViewModel nesting, MachineProfile machine)
        => nesting.Groups.Single(g => g.Key.MachineId == machine.Id);

    /// <summary>
    /// <see cref="SheetStock"/> je ZALIHA, <see cref="NestedSheet"/> je stvarni lim u rasporedu. Otvaranje
    /// materijalizira drugo iz prvog i pritom ga veže uz stroj grupe — bez toga raspored ne bi imao sadržaja,
    /// pa ni što spremiti, a N4 ne bi znao kojim postprocesorom lim reže.
    /// </summary>
    [Fact]
    public void OtvaranjeLima_MaterijaliziraLimVezanUzStrojGrupe()
    {
        var stock = Stock();
        var (job, nesting) = Build([PartOn(Plazma, "p")], stock);

        nesting.OpenSheetFor(GroupOf(nesting, Plazma), stock);

        nesting.HasOpenSheet.ShouldBeTrue();
        var sheet = job.NestingLayout!.Sheets.ShouldHaveSingleItem();
        sheet.SheetStockId.ShouldBe(stock.Id);
        sheet.MachineId.ShouldBe(Plazma.Id);

        // PROMIJENJEN REDAK (N2c, odluka A1): prije je ovdje stajalo `sheet.Width.ShouldBe(2000.0)` — lim je
        // nosio KOPIJU dimenzija. Sada ih ne kopira; dimenzije se razrješavaju iz zalihe, pa se i provjerava
        // razriješena ploha. Kopija u limu je namjerno nula: da je itko ipak čita, ispast će očito.
        sheet.Width.ShouldBe(0.0);
        nesting.OpenSheetBounds!.Value.Width.ShouldBe(2000.0);
        sheet.Placements.ShouldBeEmpty();   // N2b-1: prazan lim, slaganje je N2b-2
    }

    [Fact]
    public void PonovnoOtvaranje_IstaGrupa_NeStvaraDrugiLim()
    {
        var stock = Stock();
        var (job, nesting) = Build([PartOn(Plazma, "p")], stock);
        var group = GroupOf(nesting, Plazma);

        nesting.OpenSheetFor(group, stock);
        var prvi = nesting.OpenSheet;
        nesting.CloseSheetCommand.Execute(null);
        nesting.OpenSheetFor(GroupOf(nesting, Plazma), stock);

        job.NestingLayout!.Sheets.Count.ShouldBe(1);
        nesting.OpenSheet.ShouldBe(prvi);
    }

    /// <summary>
    /// JEZGRA VARIJANTE A: zaliha nema stroj, pa je dijele sve grupe istog materijala i debljine. Ali na
    /// jednom limu smiju biti pozicije samo JEDNOG stroja — ista zaliha otvorena iz dvije strojne grupe zato
    /// daje DVA lima u rasporedu. To je svjesno plaćena cijena, a ne previd.
    /// </summary>
    [Fact]
    public void IstaZalihaIzDvijeStrojneGrupe_DajeDvaLima()
    {
        var stock = Stock();
        var (job, nesting) = Build([PartOn(Plazma, "p"), PartOn(Laser, "l")], stock);

        nesting.OpenSheetFor(GroupOf(nesting, Plazma), stock);
        nesting.OpenSheetFor(GroupOf(nesting, Laser), stock);

        job.NestingLayout!.Sheets.Count.ShouldBe(2);
        job.NestingLayout.Sheets.Select(s => s.MachineId).ShouldBe([Plazma.Id, Laser.Id], ignoreOrder: true);
        job.NestingLayout.Sheets.Select(s => s.SheetStockId).Distinct().ShouldHaveSingleItem();
    }

    /// <summary>
    /// ONO ŠTO SE STVARNO ŠTITI: traka jednog lima NE SMIJE pokazivati pozicije druge grupe. Dvije grupe
    /// dijele materijal, debljinu i zalihu — razlikuje ih samo stroj, pa je ovo jedino mjesto koje bi
    /// primijetilo da je stroj ispao iz konteksta otvorenog lima.
    /// </summary>
    [Fact]
    public void TrakaLima_PokazujeSamoPozicijeSvojeGrupe()
    {
        var stock = Stock();
        var (_, nesting) = Build([PartOn(Plazma, "plazma-dio"), PartOn(Laser, "laser-dio")], stock);

        nesting.OpenSheetFor(GroupOf(nesting, Plazma), stock);
        nesting.OpenSheetParts.Select(p => p.Item.Name).ShouldBe(["plazma-dio"]);

        nesting.OpenSheetFor(GroupOf(nesting, Laser), stock);
        nesting.OpenSheetParts.Select(p => p.Item.Name).ShouldBe(["laser-dio"]);
    }

    /// <summary>
    /// „N/M" = traženo / postavljeno. Do N2b-2 je M uvijek 0 — nema placementa. Ovaj test fiksira i format
    /// i tu nulu, da se kasnije vidi kad brojka počne rasti.
    /// </summary>
    [Fact]
    public void BrojkaUTraci_TrazenoKrozPostavljeno_BezPlacementaJeNula()
    {
        var stock = Stock();
        var (_, nesting) = Build([PartOn(Plazma, "p", quantity: 8)], stock);

        nesting.OpenSheetFor(GroupOf(nesting, Plazma), stock);

        var item = nesting.OpenSheetParts.ShouldHaveSingleItem();
        item.Required.ShouldBe(8);
        item.Placed.ShouldBe(0);
        item.CountLabel.ShouldBe("8/0");
        item.IsComplete.ShouldBeFalse();
    }

    [Fact]
    public void Natrag_ZatvaraPrikazIPrazniTraku_AliNeBriseRaspored()
    {
        var stock = Stock();
        var (job, nesting) = Build([PartOn(Plazma, "p")], stock);

        nesting.OpenSheetFor(GroupOf(nesting, Plazma), stock);
        nesting.CloseSheetCommand.Execute(null);

        nesting.HasOpenSheet.ShouldBeFalse();
        nesting.OpenSheetGroupKey.ShouldBeNull();
        nesting.OpenSheetParts.ShouldBeEmpty();
        job.NestingLayout!.Sheets.Count.ShouldBe(1); // prikaz je zatvoren, raspored je ostao
    }

    /// <summary>
    /// Raspored preživi spremanje i ponovno učitavanje, ZAJEDNO sa strojem lima. Da `MachineId` ispadne iz
    /// round-tripa, reotvoreni projekt bi imao limove bez stroja — a takvi ne pripadaju nijednoj grupi.
    /// </summary>
    [Fact]
    public void RoundTrip_RasporedIStrojLimaPrezivljavaju()
    {
        var stock = Stock();
        var (job, nesting) = Build([PartOn(Plazma, "p")], stock);
        nesting.OpenSheetFor(GroupOf(nesting, Plazma), stock);
        var ocekivani = job.NestingLayout!.Sheets[0];

        var spremljeno = job.ToDocument(new ProjectDocument { Name = "T" });

        spremljeno.NestingLayout.ShouldNotBeNull();
        spremljeno.NestingLayout.Sheets.ShouldHaveSingleItem().Id.ShouldBe(ocekivani.Id);

        // Novi posao iz spremljenog dokumenta — kao da je aplikacija zatvorena i projekt ponovno otvoren.
        var (drugi, _) = Build();
        drugi.LoadDocument(spremljeno);

        var ucitani = drugi.NestingLayout!.Sheets.ShouldHaveSingleItem();
        ucitani.SheetStockId.ShouldBe(stock.Id);
        ucitani.MachineId.ShouldBe(Plazma.Id);
    }

    [Fact]
    public void PromjenaRasporeda_JavljaSeSignalom()
    {
        var stock = Stock();
        var (job, nesting) = Build([PartOn(Plazma, "p")], stock);
        var javljeno = 0;
        job.NestingLayoutChanged += (_, _) => javljeno++;

        nesting.OpenSheetFor(GroupOf(nesting, Plazma), stock);

        javljeno.ShouldBe(1);
    }

    [Fact]
    public void UcitavanjeDrugogProjekta_ZatvaraLimKojegVisePostojiNema()
    {
        var stock = Stock();
        var (job, nesting) = Build([PartOn(Plazma, "p")], stock);
        nesting.OpenSheetFor(GroupOf(nesting, Plazma), stock);
        nesting.HasOpenSheet.ShouldBeTrue();

        job.LoadDocument(new ProjectDocument { Name = "drugi" }); // bez pozicija, limova i rasporeda

        nesting.HasOpenSheet.ShouldBeFalse();
    }

    /// <summary>
    /// Ako grupa nestane (npr. promjena klasifikacije), lim se zatvara — isto pravilo kao kad nestane sam
    /// raspored. Prikaz bez pokrića gori je od praznog prikaza.
    /// </summary>
    [Fact]
    public void NestanakGrupe_ZatvaraOtvoreniLim()
    {
        var stock = Stock();
        var dio = PartOn(Plazma, "p");
        var (job, nesting) = Build([dio], stock);
        nesting.OpenSheetFor(GroupOf(nesting, Plazma), stock);

        // Ista pozicija ostaje, ali bez stroja → grupe više nema.
        job.LoadDocument(new ProjectDocument
        {
            Name = "T",
            Parts = [dio with { Machine = null }],
            Sheets = [stock],
            NestingLayout = job.NestingLayout,
        });

        nesting.HasOpenSheet.ShouldBeFalse();
        nesting.OpenSheetGroupKey.ShouldBeNull();
    }

    [Fact]
    public void NaslovOtvorenogLima_NosiMaterijalDebljinuIDimenzije()
    {
        var stock = Stock();
        var (_, nesting) = Build([PartOn(Plazma, "p")], stock);

        nesting.OpenSheetFor(GroupOf(nesting, Plazma), stock);

        nesting.OpenSheetTitle.ShouldBe("Čelik · 5 mm · 2000 × 1000 mm");
    }
}
