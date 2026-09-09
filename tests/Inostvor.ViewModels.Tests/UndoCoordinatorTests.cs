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
public sealed class UndoCoordinatorTests
{
    private readonly IFileHashService _fileHash = Substitute.For<IFileHashService>();
    private readonly UndoRedoService _undo = new();
    private JobViewModel _job = null!;

    /// <summary>Koliko je puta snapshot DOISTA primijenjen (restore). Ulazak u povijest se ne broji.</summary>
    private int _applied;

    private UndoCoordinator Create()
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

        _job = new JobViewModel(processor, shapes, technologies, report, _fileHash, new PartStageResolver());
        return new UndoCoordinator(_undo, _job, Capture, Apply);
    }

    private ProjectDocument Capture() => _job.ToDocument(new ProjectDocument { Name = _job.ProjectName });

    private void Apply(ProjectDocument document)
    {
        _applied++;
        _job.LoadDocument(document);
    }

    /// <summary>Troši povijest do kraja i vraća njezinu dubinu (motor ne izlaže broj koraka).</summary>
    private int DrainDepth()
    {
        var steps = 0;
        while (_undo.CanUndo)
        {
            _undo.Undo();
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

        _undo.Undo();
        _job.Parts.Count.ShouldBe(1);

        _undo.Redo();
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
            _undo.Undo();
            _undo.Redo();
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
        _undo.Undo();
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

        _undo.Undo();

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

        _undo.Undo();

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

        _undo.Undo();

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

        _undo.Undo();
        _undo.Undo();
        _undo.Undo();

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

        _undo.Undo();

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

    [Fact]
    public void NovaIzmjenaNakonUndoa_OdsijecaRedoGranu()
    {
        var coordinator = Create();
        coordinator.Reset();
        _job.AddDxfPart("a.dxf");
        _job.AddDxfPart("b.dxf");

        _undo.Undo();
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
            Substitute.For<IMarkerDxfExporter>(), NullLogger<MainViewModel>.Instance);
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

        _undo.Undo();

        vm.LastToolpath.ShouldNotBeNull();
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

        _undo.Undo();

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

        _undo.Undo();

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
