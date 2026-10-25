using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Nalaz 10.2a — Undo/Redo preko snapshota dokumenta. Prije ovoga <c>IUndoService.Execute</c> nije bio
/// pozvan nigdje u produkcijskom kodu, pa su gumbi ↶ ↷ bili trajno zasivljeni: motor je bio ispravan,
/// ali prazan. Testovi ovdje koriste STVARNI <see cref="UndoRedoService"/> i stvarni
/// <see cref="JobViewModel"/> — supstitut motora ne bi dokazao ništa o dubini povijesti.
/// </summary>
public sealed class UndoCoordinatorTests : IDisposable
{
    private readonly IFileHashService _fileHash = Substitute.For<IFileHashService>();
    private UndoRedoService _undo = new();
    private UndoCoordinator _coordinator = null!;
    private ProjectSession _session = null!;
    private JobViewModel _job = null!;

    public void Dispose() => _session?.Dispose();

    /// <summary>Koliko je puta snapshot DOISTA primijenjen (restore). Ulazak u povijest se ne broji.</summary>
    private int _applied;

    /// <summary>10.2c: simulira rebuild koji tijekom restorea okine obavijest o izmjeni bez reobrade.</summary>
    private bool _notifyDuringApply;

    private UndoCoordinator Create(int capacity = 100)
    {
        // Putanja kao hash (isti obrazac kao MainViewModelTests): različit sadržaj → različit dedup ključ.
        _fileHash.HashFile(Arg.Any<string>()).Returns(ci => ci.Arg<string>());

        var processor = Substitute.For<IJobProcessor>();
        processor.Process(Arg.Any<ProjectDocument>()).Returns(new JobResult());
        var shapes = Substitute.For<IShapeTemplateCatalog>();
        shapes.Templates.Returns([]);
        var technologies = Substitute.For<ITechnologyRepository>();
        technologies.GetAll().Returns([]);
        var report = Substitute.For<IManufacturingReportBuilder>();
        report.Build(Arg.Any<ReportContext>()).Returns(new ManufacturingReport { Scope = ReportScope.Job });

        _undo = new UndoRedoService(capacity);
        _job = new JobViewModel(processor, shapes, technologies, report, _fileHash, new PartStageResolver());
        _session = new ProjectSession(new ProjectDocument { Name = "Test" });

        // Zrcali nalaz 6.2 iz MainViewModela: reobrada prlja projekt. Pretplata ide PRIJE koordinatora,
        // isto kao u produkciji — koordinator mora imati zadnju riječ o čistoći.
        _job.Reprocessed += (_, _) => _session.MarkDirty();

        _coordinator = new UndoCoordinator(_undo, _job, _session, Capture, Apply);
        return _coordinator;
    }

    private ProjectDocument Capture() => _job.ToDocument(new ProjectDocument { Name = _job.ProjectName });

    private void Apply(ProjectDocument document)
    {
        _applied++;
        _session.Update(document); // kao ApplyDocumentCore: restore PRLJA, čistoću odlučuje EvaluateClean poslije
        _job.LoadDocument(document);

        if (_notifyDuringApply)
        {
            _job.NotifyEditedWithoutReprocess(); // 10.2c: mora ga progutati guard `_restoring`
        }
    }

    /// <summary>Troši povijest do kraja i vraća njezinu dubinu (motor ne izlaže broj koraka).</summary>
    private int DrainDepth()
    {
        var steps = 0;
        while (_undo.CanUndo)
        {
            _coordinator.Undo();
            steps++;
        }

        return steps;
    }

    [Fact]
    public void UlazakUPovijest_NePrimjenjujeSnapshotPonovno()
    {
        // KLJUČNO: snapshot se hvata NAKON mutacije, a UndoRedoService.Execute ipak zove Command.Execute.
        // Bez „alreadyApplied" guarda svaka bi izmjena okinula suvišan LoadDocument (i srušila selekciju).
        var coordinator = Create();
        coordinator.Reset();

        _job.AddDxfPart("a.dxf");
        _job.AddDxfPart("b.dxf");

        _undo.CanUndo.ShouldBeTrue();
        _applied.ShouldBe(0);
    }

    [Fact]
    public void Undo_VracaPrethodnoStanje_Redo_GaVraca()
    {
        var coordinator = Create();
        coordinator.Reset();

        _job.AddDxfPart("a.dxf");
        _job.AddDxfPart("b.dxf");
        _job.Parts.Count.ShouldBe(2);

        _coordinator.Undo();
        _job.Parts.Count.ShouldBe(1);

        _coordinator.Redo();
        _job.Parts.Count.ShouldBe(2);
    }

    [Fact]
    public void CiklusiUndoRedo_NeMijenjajuDubinuPovijesti()
    {
        // INVARIJANTA: restore ide kroz LoadDocument, koji okida Reprocessed. Bez guarda bi svaki Undo
        // gurnuo NOVI korak i povijest bi rasla umjesto da se troši — klasični način na koji ovakvi
        // sustavi tiho puknu.
        var coordinator = Create();
        coordinator.Reset();

        _job.AddDxfPart("a.dxf");
        _job.AddDxfPart("b.dxf");
        _job.AddDxfPart("c.dxf");

        for (var i = 0; i < 5; i++)
        {
            _coordinator.Undo();
            _coordinator.Redo();
        }

        DrainDepth().ShouldBe(3); // tri izmjene = tri koraka, bez obzira na broj ciklusa
    }

    [Fact]
    public void PrvaIzmjenaNakonReseta_JePonistiva()
    {
        // Reset uzima polaznu točku, pa i PRVI uvoz ulazi u povijest (bez njega bi samo postavio bazu).
        var coordinator = Create();
        coordinator.Reset();

        _job.AddDxfPart("a.dxf");

        _undo.CanUndo.ShouldBeTrue();
        _coordinator.Undo();
        _job.Parts.ShouldBeEmpty();
    }

    [Fact]
    public void Reset_BrisePovijest_PrethodnogProjekta()
    {
        // Latentna greška prije 10.2a: Clear() se nije zvao nigdje, pa bi Undo nakon otvaranja drugog
        // projekta vraćao poteze iz prethodnog.
        var coordinator = Create();
        coordinator.Reset();
        _job.AddDxfPart("a.dxf");
        _job.AddDxfPart("b.dxf");

        coordinator.Reset();

        _undo.CanUndo.ShouldBeFalse();
        _undo.CanRedo.ShouldBeFalse();
    }

    [Fact]
    public void Undo_VracaDebljinu_SkupinaA()
    {
        var coordinator = Create();
        coordinator.Reset();
        _job.AddDxfPart("a.dxf");

        _job.Parts[0].ThicknessMm = 5.0;
        _job.Parts[0].ThicknessMm = 8.0;

        _coordinator.Undo();

        // Napomena: nakon restorea LoadDocument gradi NOVE PartItemViewModel-e, pa se stara referenca
        // ne smije koristiti — čita se iz kolekcije.
        _job.Parts[0].ThicknessMm.ShouldBe(5.0);
    }

    [Fact]
    public void Undo_VracaMaterijalIKolicinu_SkupinaA()
    {
        var coordinator = Create();
        coordinator.Reset();
        _job.AddDxfPart("a.dxf");

        _job.Parts[0].Material = "Čelik";
        _job.Parts[0].Quantity = 7;

        _coordinator.Undo();

        _job.Parts[0].Quantity.ShouldBe(1);
        _job.Parts[0].Material.ShouldBe("Čelik"); // poništen je SAMO zadnji korak
    }

    [Fact]
    public void Undo_VracaBrisanjeDijela_SkupinaD()
    {
        var coordinator = Create();
        coordinator.Reset();
        _job.AddDxfPart("a.dxf");
        _job.AddDxfPart("b.dxf");

        _job.RemovePart(_job.Parts[0]);
        _job.Parts.Count.ShouldBe(1);

        _coordinator.Undo();

        _job.Parts.Count.ShouldBe(2);
    }

    [Fact]
    public void ViseUzastopnihUndo_VracaKrozCijeluPovijest()
    {
        var coordinator = Create();
        coordinator.Reset();
        _job.AddDxfPart("a.dxf");
        _job.AddDxfPart("b.dxf");
        _job.AddDxfPart("c.dxf");

        _coordinator.Undo();
        _coordinator.Undo();
        _coordinator.Undo();

        _job.Parts.ShouldBeEmpty();
        _undo.CanUndo.ShouldBeFalse();
    }

    [Fact]
    public void Transakcija_DajeJEDANKorak_ZaViseReprocesa()
    {
        // REGRESIJA iz smokea 10.2a: uvoz DXF-a je JEDNA gesta, ali dva reobradna poziva
        // (AddDxfPart + ClassifyImportedParts) → prije ovoga dva koraka povijesti. Prvi ↶ vraćao je
        // neklasificirani dio, tek drugi je uklanjao uvoz.
        var coordinator = Create();
        coordinator.Reset();

        coordinator.Transaction(() =>
        {
            _job.AddDxfPart("a.dxf");
            _job.Parts[0].ThicknessMm = 6.0;
            _job.Parts[0].Quantity = 3;
        });

        DrainDepth().ShouldBe(1);
    }

    [Fact]
    public void Transakcija_JednimUndoom_VracaCijeluGestu()
    {
        var coordinator = Create();
        coordinator.Reset();

        coordinator.Transaction(() =>
        {
            _job.AddDxfPart("a.dxf");
            _job.Parts[0].ThicknessMm = 6.0;
        });

        _coordinator.Undo();

        _job.Parts.ShouldBeEmpty(); // i dodavanje i klasifikacija su poništeni odjednom
    }

    [Fact]
    public void UgnijezdenaTransakcija_NeUdvostrucujeKorake()
    {
        var coordinator = Create();
        coordinator.Reset();

        coordinator.Transaction(() =>
        {
            _job.AddDxfPart("a.dxf");
            coordinator.Transaction(() => _job.AddDxfPart("b.dxf")); // vlasnik ostaje vanjska
        });

        DrainDepth().ShouldBe(1);
    }

    // ─────────── 10.2b: spremljena točka ───────────

    /// <summary>Simulira Save: sesija je čista i trenutna pozicija je spremljena.</summary>
    private void Save()
    {
        _session.MarkClean();
        _coordinator.MarkSavePoint();
    }

    [Fact]
    public void UndoNaSpremljenuPoziciju_CistiProjekt()
    {
        var c = Create();
        c.Reset();
        _job.AddDxfPart("a.dxf");
        Save();

        _job.AddDxfPart("b.dxf");
        _session.IsDirty.ShouldBeTrue();

        c.Undo();

        _session.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public void RedoSaSpremljenePozicije_PonovnoPrlja()
    {
        var c = Create();
        c.Reset();
        _job.AddDxfPart("a.dxf");
        Save();
        _job.AddDxfPart("b.dxf");

        c.Undo();
        _session.IsDirty.ShouldBeFalse();

        c.Redo();
        _session.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public void UndoIspodSpremljenePozicije_Prlja()
    {
        var c = Create();
        c.Reset();
        _job.AddDxfPart("a.dxf");
        _job.AddDxfPart("b.dxf");
        Save(); // spremljeno na poziciji 2

        c.Undo(); // pozicija 1 — PRIJE spremljenog stanja
        _session.IsDirty.ShouldBeTrue();

        c.Redo();
        _session.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public void NovaIzmjenaNakonUndoa_CiniSpremljenuTockuNEDOSTIZNOM()
    {
        // A → B → C, Save na C, ↶ na B, pa nova izmjena: stara grana (i s njom spremljena točka) nestaje.
        // Projekt mora ostati prljav ZAUVIJEK do sljedećeg spremanja — nema pozicije koja bi ga očistila.
        var c = Create();
        c.Reset();
        _job.AddDxfPart("a.dxf");
        _job.AddDxfPart("b.dxf");
        Save(); // savePoint = 2

        c.Undo();                 // pozicija 1
        _job.AddDxfPart("c.dxf"); // nova grana → savePoint (2) je bio IZNAD pozicije (1) → null

        _session.IsDirty.ShouldBeTrue();

        c.Undo();
        _session.IsDirty.ShouldBeTrue();
        c.Redo();
        _session.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public void IzmjenaIzvanPovijesti_SprjecavaCiscenjeUndoom()
    {
        // KLJUČNI TEST 10.2b: rotacija ne stvara korak povijesti. Bez ljepljive zastavice bi Undo/Redo
        // natrag na spremljenu poziciju ugasio zvjezdicu iako je rotacija i dalje nespremljena —
        // laž u opasnom smjeru.
        var c = Create();
        c.Reset();
        _job.AddDxfPart("a.dxf");
        Save();

        _session.MarkDirtyOutsideHistory(); // rotacija / potvrda odstupanja / Kreiraj putanju
        _job.AddDxfPart("b.dxf");

        c.Undo(); // pozicija se vratila na spremljenu…

        _session.IsDirty.ShouldBeTrue(); // …ali izmjena izvan povijesti je i dalje tu
    }

    [Fact]
    public void Spremanje_BriseLjepljivuZastavicu()
    {
        var c = Create();
        c.Reset();
        _job.AddDxfPart("a.dxf");
        _session.MarkDirtyOutsideHistory();

        Save(); // MarkClean briše i zastavicu

        _session.HasChangesOutsideHistory.ShouldBeFalse();

        _job.AddDxfPart("b.dxf");
        c.Undo();
        _session.IsDirty.ShouldBeFalse(); // od sada se opet može očistiti Undoom
    }

    [Fact]
    public void KapacitetPrekoracen_SpremljenoStanjeJosDostizno_JeCisto()
    {
        // DOKAZ (a ne pretpostavka): izbacivanje najstarije naredbe oduzima mogućnost dolaska do stanja
        // PRIJE nje, ne do stanja POSLIJE nje. Save je na poziciji 1; kapacitet 5, još 5 izmjena →
        // naredba 1 ispada, ali Undo do dna vraća upravo stanje nakon naredbe 1. Poklapanje je istinito.
        var c = Create(capacity: 5);
        c.Reset();
        _job.AddDxfPart("a.dxf"); // pozicija 1
        Save();

        foreach (var name in new[] { "b", "c", "d", "e", "f" })
        {
            _job.AddDxfPart(name + ".dxf"); // pozicije 2..6; povijest drži zadnjih 5 (2..6)
        }

        while (_undo.CanUndo)
        {
            c.Undo();
        }

        _job.Parts.Count.ShouldBe(1);      // dokument je STVARNO spremljeno stanje
        _session.IsDirty.ShouldBeFalse();  // pa je i oznaka istinita
    }

    [Fact]
    public void KapacitetPrekoracen_SpremljenoStanjeIspalo_OstajePrljavo()
    {
        // Jedna izmjena više: naredbe 1 i 2 ispadaju, Undo do dna staje na poziciji 2 ≠ savePoint 1.
        // Nikakvo posebno pravilo nije potrebno — aritmetika sama prepoznaje da se do njega ne može.
        var c = Create(capacity: 5);
        c.Reset();
        _job.AddDxfPart("a.dxf"); // pozicija 1
        Save();

        foreach (var name in new[] { "b", "c", "d", "e", "f", "g" })
        {
            _job.AddDxfPart(name + ".dxf"); // pozicije 2..7; povijest drži 3..7
        }

        while (_undo.CanUndo)
        {
            c.Undo();
        }

        _undo.CanUndo.ShouldBeFalse();
        _session.IsDirty.ShouldBeTrue();
        _job.Parts.Count.ShouldBe(2); // do jednog dijela se više ne može vratiti
    }

    [Fact]
    public void Reset_UzimaNovuPolaznuTockuKaoSpremljenu()
    {
        var c = Create();
        c.Reset();
        _job.AddDxfPart("a.dxf");
        Save();
        _job.AddDxfPart("b.dxf");

        c.Reset(); // Open / Novi projekt
        _session.MarkClean();

        _job.AddDxfPart("c.dxf");
        _session.IsDirty.ShouldBeTrue();

        c.Undo();
        _session.IsDirty.ShouldBeFalse();
    }

    // ─────────── 10.2c: rotacija u povijesti ───────────

    /// <summary>
    /// Zrcali <c>SinglePartPanel.persistRotation</c> nakon 10.2c: upis u živi Part, pa prljanje, pa
    /// obavijest. Redoslijed je bitan — snapshot mora uhvatiti NOVU rotaciju.
    /// </summary>
    private void Rotate(PartItemViewModel item, double degrees)
    {
        if (!item.SetRotation(degrees))
        {
            return;
        }

        _session.MarkDirty();
        _job.NotifyEditedWithoutReprocess();
    }

    [Fact]
    public void Rotacija_DajeTocnoJedanKorakPovijesti()
    {
        var c = Create();
        var item = _job.AddDxfPart("a.dxf");
        c.Reset(); // zaboravi korak uvoza — mjeri se ISKLJUČIVO rotacija

        Rotate(item, 90);

        DrainDepth().ShouldBe(1);
    }

    [Fact]
    public void RotacijaNaIstiKut_NeStvaraKorak()
    {
        // „Reset rotacije" na dijelu koji je već na 0°: SetRotation vraća false → nema praznog koraka.
        var c = Create();
        var item = _job.AddDxfPart("a.dxf");
        c.Reset(); // zaboravi korak uvoza

        item.SetRotation(0).ShouldBeFalse();
        Rotate(item, 0);

        DrainDepth().ShouldBe(0);
    }

    [Fact]
    public void UndoRotacije_VracaPrethodniKut()
    {
        var c = Create();
        c.Reset();
        var item = _job.AddDxfPart("a.dxf");
        Rotate(item, 90);
        Rotate(_job.Parts[0], 180);

        c.Undo();

        _job.Parts[0].Part.RotationDegrees.ShouldBe(90);
    }

    [Fact]
    public void PetRotacija_PetKoraka_PovratakNaPocetak()
    {
        // Odluka o granularnosti: jedan korisnički potez = jedan korak, bez grupiranja po vremenu.
        var c = Create();
        c.Reset();
        _job.AddDxfPart("a.dxf");

        foreach (var deg in new double[] { 90, 180, 270, 45, 135 })
        {
            Rotate(_job.Parts[0], deg);
        }

        for (var i = 0; i < 5; i++)
        {
            c.Undo();
        }

        _job.Parts[0].Part.RotationDegrees.ShouldBe(0);
    }

    [Fact]
    public void UndoRotacije_NeStvaraNoviKorak()
    {
        var c = Create();
        c.Reset();
        var item = _job.AddDxfPart("a.dxf");
        Rotate(item, 90);
        Rotate(_job.Parts[0], 180);

        for (var i = 0; i < 5; i++)
        {
            c.Undo();
            c.Redo();
        }

        DrainDepth().ShouldBe(3); // uvoz + dvije rotacije
    }

    [Fact]
    public void ObavijestTijekomRestorea_NeStvaraKorak()
    {
        // Izričita brava: ako rebuild tijekom ApplyDocumentCore okine NotifyEditedWithoutReprocess,
        // guard `_restoring` to mora progutati. Inače bi svaki Undo rastao povijest.
        var c = Create();
        c.Reset();
        _job.AddDxfPart("a.dxf");
        Rotate(_job.Parts[0], 90);

        _notifyDuringApply = true;
        c.Undo();
        _notifyDuringApply = false;

        DrainDepth().ShouldBe(1); // ostao je samo korak uvoza
    }

    [Fact]
    public void UndoRotacije_NeMijenjaProizvodniUlaz()
    {
        // SEMANTIČKA BRAVA: rotacija je orijentacija pripreme (ADR-035 P2), ne CAM ulaz. Ni sama rotacija
        // ni njeno poništavanje ne smiju dirati tehnologiju, provenance ni klasifikaciju.
        var c = Create();
        c.Reset();
        var item = _job.AddDxfPart("a.dxf");
        item.Material = "Čelik";
        item.ThicknessMm = 5.0;

        var prije = _job.Parts[0].Part;

        Rotate(_job.Parts[0], 90);
        _job.Parts[0].Part.Technology.ShouldBe(prije.Technology);
        _job.Parts[0].Part.TechnologyProvenance.ShouldBe(prije.TechnologyProvenance);
        _job.Parts[0].Part.Material.ShouldBe(prije.Material);
        _job.Parts[0].Part.ThicknessMm.ShouldBe(prije.ThicknessMm);

        c.Undo();

        var poslije = _job.Parts[0].Part;
        poslije.RotationDegrees.ShouldBe(0);
        poslije.Technology.ShouldBe(prije.Technology);
        poslije.TechnologyProvenance.ShouldBe(prije.TechnologyProvenance);
        poslije.Material.ShouldBe(prije.Material);
        poslije.ThicknessMm.ShouldBe(prije.ThicknessMm);
    }

    [Fact]
    public void Rotacija_ViseNeBlokiraCiscenjeUndoom()
    {
        // Payoff 10.2c: prije je rotacija bila izvan povijesti i ljepljivo je držala zvjezdicu upaljenom.
        var c = Create();
        c.Reset();
        var item = _job.AddDxfPart("a.dxf");
        Save();

        Rotate(_job.Parts[0], 90);
        _session.IsDirty.ShouldBeTrue();

        c.Undo();

        _session.HasChangesOutsideHistory.ShouldBeFalse();
        _session.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public void NovaIzmjenaNakonUndoa_OdsijecaRedoGranu()
    {
        var coordinator = Create();
        coordinator.Reset();
        _job.AddDxfPart("a.dxf");
        _job.AddDxfPart("b.dxf");

        _coordinator.Undo();
        _undo.CanRedo.ShouldBeTrue();

        _job.AddDxfPart("c.dxf"); // nova grana

        _undo.CanRedo.ShouldBeFalse();
        _job.Parts.Count.ShouldBe(2);
    }
}

/// <summary>
/// Nalaz 10.2a — REGRESIJE nađene u ručnom smokeu, na razini <see cref="MainViewModel"/>. Obje su bile
/// nevidljive u testovima koordinatora jer je dokument bio uredno vraćen: problem je bio u tome što UI
/// to nije prikazivao. Zato ovi testovi idu kroz cijeli VM, ne kroz zamijenjeni apply.
/// </summary>
public sealed class UndoUiRefreshTests : IDisposable
{
    private readonly UndoRedoService _undo = new(); // CA1859: konkretan tip (i ovdje treba stvarni motor)
    private readonly IFileHashService _fileHash = Substitute.For<IFileHashService>();
    private readonly SelectionService _selection = new();
    private readonly IPartProcessor _partProcessor = Substitute.For<IPartProcessor>();
    private JobViewModel _job = null!;
    private ProjectSession _session = null!;

    public void Dispose() => _session?.Dispose();

    private MainViewModel Create()
    {
        _fileHash.HashFile(Arg.Any<string>()).Returns(ci => ci.Arg<string>());

        var program = new ToolpathProgram([], [], TechnologySettings.Default, new ToolpathStatistics(0, 0, 0, 0, 0, 0));
        _partProcessor.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>())
            .Returns(ci => new PartResult
            {
                PartId = ci.Arg<Part>().Id,
                Validation = new Core.Model.Validation.ValidationReport([]),
                Contours = [],
                Review = [],
                Toolpaths = [new PartToolpath { Program = program }],
            });

        var jobProcessor = Substitute.For<IJobProcessor>();
        jobProcessor.Process(Arg.Any<ProjectDocument>()).Returns(new JobResult());
        var shapes = Substitute.For<IShapeTemplateCatalog>();
        shapes.Templates.Returns([]);
        var technologies = Substitute.For<ITechnologyRepository>();
        technologies.GetAll().Returns([]);
        var report = Substitute.For<IManufacturingReportBuilder>();
        report.Build(Arg.Any<ReportContext>()).Returns(new ManufacturingReport { Scope = ReportScope.Job });
        _job = new JobViewModel(jobProcessor, shapes, technologies, report, _fileHash, new PartStageResolver());

        _session = new ProjectSession(new ProjectDocument { Name = "Test" });
        return new MainViewModel(
            _undo, Substitute.For<IDxfImporter>(), Substitute.For<IFilePickerService>(),
            Substitute.For<Sdk.Post.IPostProcessorCatalog>(), Substitute.For<IFileSaveService>(),
            new ProjectViewModel(Substitute.For<IProjectStore>(), Substitute.For<IAutoSaveService>(), _fileHash),
            _job, _session, _selection, _partProcessor, Substitute.For<IMessageService>(),
            Substitute.For<IMarkerDxfExporter>(), NullLogger<MainViewModel>.Instance,
            new Inostvor.ViewModels.Cad.CadViewerViewModel(Substitute.For<Inostvor.Cad.ICadDocumentLoader>()));
    }

    [Fact]
    public void NakonUndoa_IzvedeniPrikazNijeObrisan()
    {
        // REGRESIJA: ApplyDocumentCore je čistio scenu/LastToolpath NAKON LoadDocument, a LoadDocument
        // okida Reprocess → ShowSelectedPart, koji ih upravo napuni. Rezultat: Undo bi obrisao crtež.
        var vm = Create();
        _job.AddDxfPart("a.dxf");
        _selection.SelectItem(_job.Parts[0].Part);

        _job.Parts[0].ThicknessMm = 5.0;
        _job.Parts[0].ThicknessMm = 8.0;

        vm.UndoCommand.Execute(null); // 10.2b: kroz komandu → koordinator → servis

        vm.LastToolpath.ShouldNotBeNull();
    }

    private static Inostvor.ViewModels.Cad.CadViewerViewModel NewGatedCad(ManualResetEventSlim gate)
        => new(new GateCadLoader(gate));

    private sealed class GateCadLoader(ManualResetEventSlim gate) : Inostvor.Cad.ICadDocumentLoader
    {
        public Inostvor.Cad.CadLoadResult Load(string path)
        {
            gate.Wait(TimeSpan.FromSeconds(20)).ShouldBeTrue("vrata nisu otvorena");
            var doc = new Inostvor.Cad.CadDocument(path);
            doc.Add(new Inostvor.Cad.CadLine(0, "0", new Inostvor.Cad.CadPoint(0, 0), new Inostvor.Cad.CadPoint(10, 0)));
            return new Inostvor.Cad.CadLoadResult(doc, null);
        }
    }

    [Fact]
    public async Task CadIzlaz_PoništavaUcitavanjeUTijeku_StariRezultatSeNePrimjenjuje()
    {
        // C1 izrez 9c: Natrag tijekom ucitavanja -> CadModeExited -> Close() -> kasni rezultat se ne smije primijeniti.
        var vm = Create();
        var gate = new ManualResetEventSlim(false);
        var cad = NewGatedCad(gate);
        vm.CadModeExited += (_, _) => cad.Close();

        vm.EnterCadModeCommand.Execute(null);
        var pending = cad.OpenAsync("a.dxf");
        cad.IsLoading.ShouldBeTrue();

        vm.BackFromCadCommand.Execute(null);
        cad.IsLoading.ShouldBeFalse();
        gate.Set();

        (await pending).ShouldBeFalse();
        cad.HasDocument.ShouldBeFalse();
        cad.Document.ShouldBeNull();
        cad.Viewport.Scene.SegmentCount.ShouldBe(0);
        cad.UnsupportedNotice.ShouldBeEmpty();
        cad.IsLoading.ShouldBeFalse();
        vm.IsJobMode.ShouldBeTrue();
    }

    [Fact]
    public async Task CadIzlaz_NakonZavrsenogUcitavanja_ZatvaraDokument_IPonovniUlazRadi()
    {
        var vm = Create();
        var gate = new ManualResetEventSlim(true);
        var cad = NewGatedCad(gate);
        vm.CadModeExited += (_, _) => cad.Close();

        vm.EnterCadModeCommand.Execute(null);
        (await cad.OpenAsync("a.dxf")).ShouldBeTrue();
        cad.HasDocument.ShouldBeTrue();

        vm.BackFromCadCommand.Execute(null);
        cad.HasDocument.ShouldBeFalse();

        vm.EnterCadModeCommand.Execute(null);
        (await cad.OpenAsync("b.dxf")).ShouldBeTrue();
        cad.HasDocument.ShouldBeTrue();
        cad.Document!.SourcePath.ShouldBe("b.dxf");
    }

    [Fact]
    public void CadModeExited_PodiziseSamoPriNapustanjuCada()
    {
        var vm = Create();
        var count = 0;
        vm.CadModeExited += (_, _) => count++;

        vm.EnterCadModeCommand.Execute(null);
        count.ShouldBe(0);
        vm.BackFromCadCommand.Execute(null);
        count.ShouldBe(1);
        vm.BackFromCadCommand.Execute(null); // vec u Jobu — nema promjene moda
        count.ShouldBe(1);
    }

    [Fact]
    public void CadMode_BlokiraUndoRedo_IUlazIzlazNeDiraJob()
    {
        // C1 izrez 2: dok je CAD pregled aktivan, Ctrl+Z/Y (UndoCommand/RedoCommand) NE smiju djelovati na JOB,
        // a ulazak/izlazak iz CAD-a ne mijenja JOB (dijelovi, debljina, selekcija, mogucnost Undo-a).
        var vm = Create();
        _job.AddDxfPart("a.dxf");
        _selection.SelectItem(_job.Parts[0].Part);
        _job.Parts[0].ThicknessMm = 5.0;
        _job.Parts[0].ThicknessMm = 8.0;
        var partsBefore = _job.Parts.Count;
        vm.UndoCommand.CanExecute(null).ShouldBeTrue();

        vm.EnterCadModeCommand.Execute(null);

        vm.IsCadMode.ShouldBeTrue();
        vm.IsJobMode.ShouldBeFalse();
        vm.UndoCommand.CanExecute(null).ShouldBeFalse();
        vm.RedoCommand.CanExecute(null).ShouldBeFalse();
        vm.UndoCommand.Execute(null); // zaobilazenje CanExecute — zastita je i u samoj naredbi
        vm.RedoCommand.Execute(null);
        _job.Parts[0].ThicknessMm.ShouldBe(8.0);
        _job.Parts.Count.ShouldBe(partsBefore);

        vm.BackFromCadCommand.Execute(null);

        vm.IsJobMode.ShouldBeTrue();
        vm.IsCadMode.ShouldBeFalse();
        _job.Parts[0].ThicknessMm.ShouldBe(8.0);
        _job.Parts.Count.ShouldBe(partsBefore);
        vm.UndoCommand.CanExecute(null).ShouldBeTrue("Undo istorija JOB-a je netaknuta");
        (_selection.Current as Core.Model.Project.Part).ShouldNotBeNull();
    }

    [Fact]
    public void NakonUndoa_SelekcijaPokazujeVRACENUVrijednost()
    {
        // REGRESIJA: dokument je bio vraćen, ali _selection.Current je držao MRTAV Part record, pa se
        // Properties nije osvježio i promjena debljine je izgledala kao da se nije poništila.
        var vm = Create();
        _job.AddDxfPart("a.dxf");
        _selection.SelectItem(_job.Parts[0].Part);

        _job.Parts[0].ThicknessMm = 5.0;
        _job.Parts[0].ThicknessMm = 8.0;

        vm.UndoCommand.Execute(null);

        _job.Parts[0].ThicknessMm.ShouldBe(5.0);
        var current = _selection.Current.ShouldBeOfType<Part>();
        current.ThicknessMm.ShouldBe(5.0); // selekcija pokazuje ŽIVI dio, ne stari record
        vm.ShouldNotBeNull();
    }

    [Fact]
    public void UndoUvoza_KadDioNestane_CistiSelekciju()
    {
        var vm = Create();
        _job.AddDxfPart("a.dxf");
        _selection.SelectItem(_job.Parts[0].Part);

        vm.UndoCommand.Execute(null);

        _job.Parts.ShouldBeEmpty();
        _selection.Current.ShouldBeNull();
        vm.ShouldNotBeNull();
    }
}

/// <summary>
/// Nalaz 10.2a — ponašanje same naredbe, odvojeno od koordinatora. Prvi <c>Execute</c> mora biti no-op
/// jer je mutacija već primijenjena kad naredba ulazi u povijest.
/// </summary>
public sealed class DocumentSnapshotCommandTests
{
    private static ProjectDocument Doc(string name) => new() { Name = name };

    [Fact]
    public void PrviExecute_JeNoOp_KadJeVecPrimijenjeno()
    {
        var applied = new List<string>();
        var command = new DocumentSnapshotCommand("test", Doc("A"), Doc("B"), d => applied.Add(d.Name), alreadyApplied: true);

        command.Execute();

        applied.ShouldBeEmpty();
    }

    [Fact]
    public void UndoPaRedo_VracaBeforePaAfter()
    {
        var applied = new List<string>();
        var command = new DocumentSnapshotCommand("test", Doc("A"), Doc("B"), d => applied.Add(d.Name), alreadyApplied: true);

        command.Execute(); // ulazak u povijest — no-op
        command.Undo();    // → A
        command.Execute(); // Redo → B
        command.Undo();    // → A

        applied.ShouldBe(["A", "B", "A"]);
    }

    [Fact]
    public void KadNijeVecPrimijenjeno_PrviExecutePrimjenjujeAfter()
    {
        var applied = new List<string>();
        var command = new DocumentSnapshotCommand("test", Doc("A"), Doc("B"), d => applied.Add(d.Name), alreadyApplied: false);

        command.Execute();

        applied.ShouldBe(["B"]);
    }
}
