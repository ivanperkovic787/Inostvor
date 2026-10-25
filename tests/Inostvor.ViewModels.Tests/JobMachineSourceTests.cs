using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Inostvor.Sdk.Post;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Nalaz 10.8 — Job izvoz mora koristiti <c>Part.Machine</c>, ne projektni <c>ActiveMachine</c>.
///
/// Prije ovoga isti dio izvezen iz Joba i iz Single Parta davao je programe za RAZLIČITE strojeve; razlika
/// je uključivala `M31` (proba visine floating heada) i sigurnu visinu, dakle ono što stroj FIZIČKI izvodi.
/// `ActiveMachine` je ne-nullable s ugrađenim defaultom, pa Job nikad nije ni pitao za stroj dijela.
///
/// Zaključana semantika: <c>Part + Technology + Machine → G-kod</c>.
/// </summary>
public sealed class JobMachineSourceTests : IDisposable
{
    private static readonly MachineProfile ProjektniStroj = new() { Name = "STROJ-PROJEKTA", PostProcessorId = "p1" };
    private static readonly MachineProfile StrojDijela = new() { Name = "STROJ-DIJELA", PostProcessorId = "p2" };

    private readonly IFileHashService _fileHash = Substitute.For<IFileHashService>();
    private readonly SelectionService _selection = new();
    private readonly IPartProcessor _partProcessor = Substitute.For<IPartProcessor>();
    private readonly IFileSaveService _fileSave = Substitute.For<IFileSaveService>();
    private ProjectSession _session = null!;
    private JobViewModel _job = null!;

    public void Dispose() => _session?.Dispose();

    /// <summary>Postprocesor koji u zaglavlje upiše NAZIV STROJA — iz G-koda se vidi koji je stroj upotrijebljen.</summary>
    private sealed class MachineNamingPost(MachineProfile machine) : IPostProcessor
    {
        public PostResult Generate(ToolpathProgram program) => new($"( {machine.Name} )\n", ".tap", []);

        public PostResult Generate(SheetProgram sheet) => new($"( {machine.Name} )\n", ".tap", []);
    }

    private sealed class FakeViewer : IGCodeViewer
    {
        public string? LastContent { get; private set; }

        public Task<string?> OpenAsync(string suggestedFileName, string extension, string content)
        {
            LastContent = content;
            return Task.FromResult<string?>("C:\\temp\\preview.tap");
        }
    }

    private static Contour Square() => new(
        0,
        new Polyline2(
        [
            new LineSeg(new Point2(0, 0), new Point2(10, 0)),
            new LineSeg(new Point2(10, 0), new Point2(10, 10)),
            new LineSeg(new Point2(10, 10), new Point2(0, 10)),
            new LineSeg(new Point2(0, 10), new Point2(0, 0)),
        ]),
        "0",
        ContourKind.Outer,
        false);

    private MainViewModel Create(FakeViewer viewer)
    {
        _fileHash.HashFile(Arg.Any<string>()).Returns(ci => ci.Arg<string>());

        // INVARIJANTA IR-a (ne kozmetika): `Rapids` ide PARALELNO sa `Sequences` — `SimulationEngine`
        // čita `program.Rapids[si]` za svaki niz. Moja prva verzija ovog harnessa imala je jedan niz i
        // NULA rapida, pa je `Simulation.SetProgram` (iz settera `LastToolpath`) bacao izvan raspona;
        // `ShowSelectedPart` je tu iznimku uhvatio i tiho postavio `LastToolpath = null` — pa su testovi
        // padali na izvozu, iako izvoz nije bio kriv.
        var program = new ToolpathProgram(
            [new CutSequence(0, new Point2(0, 0),
                [new CutMove(new LineSeg(new Point2(0, 0), new Point2(10, 0)), MoveKind.Cut, 3000)])],
            [new RapidMove(new Point2(0, 0), new Point2(0, 0))],
            TechnologySettings.Default, new ToolpathStatistics(0, 0, 0, 0, 0, 0));

        _partProcessor.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>())
            .Returns(ci => new PartResult
            {
                PartId = ci.Arg<Part>().Id,
                Validation = new ValidationReport([]),
                Contours = [Square()],
                Review = [],
                Toolpaths = [new PartToolpath { Program = program }],
                HasToolpath = true,
            });

        var plugin = Substitute.For<IPostProcessorPlugin>();
        plugin.Create(Arg.Any<GCodeDialect>(), Arg.Any<MachineProfile>())
            .Returns(ci => new MachineNamingPost(ci.Arg<MachineProfile>()));
        var catalog = Substitute.For<IPostProcessorCatalog>();
        catalog.Find(Arg.Any<string>()).Returns(plugin);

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

        var vm = new MainViewModel(
            Substitute.For<IUndoService>(), Substitute.For<IDxfImporter>(), Substitute.For<IFilePickerService>(),
            catalog, _fileSave,
            new ProjectViewModel(Substitute.For<IProjectStore>(), Substitute.For<IAutoSaveService>(), _fileHash),
            _job, _session, _selection, _partProcessor, Substitute.For<IMessageService>(),
            Substitute.For<IMarkerDxfExporter>(), NullLogger<MainViewModel>.Instance,
            new Inostvor.ViewModels.Cad.CadViewerViewModel(Substitute.For<Inostvor.Cad.ICadDocumentLoader>()),
            gcodeViewer: viewer);

        // Projektni stroj je NAMJERNO drugi od strojа dijela — da se vidi koji je doista upotrijebljen.
        vm.ActiveMachine = ProjektniStroj;
        return vm;
    }

    private PartItemViewModel AddPart(MachineProfile? machine)
    {
        var item = _job.AddDxfPart("a.dxf");
        item.Machine = machine;
        return _job.Parts[0];
    }

    [Fact]
    public void JobIzvoz_KoristiStrojDIJELA_NeProjekta()
    {
        var viewer = new FakeViewer();
        var vm = Create(viewer);
        var item = AddPart(StrojDijela);
        _selection.SelectItem(item.Part);

        vm.PreviewGCodeCommand.Execute(null);

        viewer.LastContent.ShouldNotBeNull();
        viewer.LastContent!.ShouldContain("STROJ-DIJELA");
        viewer.LastContent.ShouldNotContain("STROJ-PROJEKTA");
    }

    [Fact]
    public void JobIzvoz_BezStrojaDijela_NijeDostupan()
    {
        // Prije 10.8 je Job tiho posezao za ActiveMachine, pa je izvoz bio moguć i BEZ stroja na dijelu.
        var vm = Create(new FakeViewer());
        var item = AddPart(machine: null);
        _selection.SelectItem(item.Part);

        vm.LastToolpath.ShouldNotBeNull();               // putanja postoji…
        vm.ExportGCodeCommand.CanExecute(null).ShouldBeFalse();  // …ali izvoza nema
        vm.PreviewGCodeCommand.CanExecute(null).ShouldBeFalse();
        vm.ExportGCodeBlockedReason.ShouldNotBeEmpty();   // i razlog je vidljiv
    }

    [Fact]
    public void UklanjanjeStroja_OdmahGasiGumbe()
    {
        // Stroj NIJE u PartProcessingFingerprintu → promjena daje cache-hit i ISTU instancu programa.
        // Bez bezuvjetne notifikacije `CanExecute` bi ostao u starom stanju (peti slučaj istog obrasca).
        var vm = Create(new FakeViewer());
        var item = AddPart(StrojDijela);
        _selection.SelectItem(item.Part);
        vm.ExportGCodeCommand.CanExecute(null).ShouldBeTrue();

        _job.Parts[0].Machine = null;

        vm.ExportGCodeCommand.CanExecute(null).ShouldBeFalse();
    }
}
