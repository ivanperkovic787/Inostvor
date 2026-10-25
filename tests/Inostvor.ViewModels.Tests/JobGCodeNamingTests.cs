using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Library;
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
/// Nalaz 10.5 — Job je za G-code datoteku predlagao doslovnu konstantu <c>"program"</c>, dok Single Part
/// koristi <see cref="GCodeNaming"/> i daje npr. <c>Ograda2026-P01-Čelik2mm-20260913</c>.
///
/// Zašto to nije kozmetika: na kontroleru se datoteke razlikuju SAMO po nazivu. „program.tap" ne kaže ni
/// koji dio, ni koji materijal, ni koji stroj — a od 10.8 znamo da je isti dio izvezen iz oba moda
/// bajt-identičan, pa je naziv jedino po čemu ih operater razlikuje.
///
/// Invarijanta koju ovi testovi čuvaju: izvoz i pregled dijele JEDAN izvor naziva. Da svaki sam slaže
/// argumente za <c>Suggest</c>, razišli bi se prvom sljedećom izmjenom — isti obrazac koji je 10.6 riješio
/// za sadržaj G-koda.
/// </summary>
public sealed class JobGCodeNamingTests : IDisposable
{
    private const string JobName = "Ograda 2026";
    private const string ProfileName = "Čelik 2 mm";

    private static readonly MachineProfile Machine = new() { Name = "Everlast 52i", PostProcessorId = "mach3" };

    private readonly IFileHashService _fileHash = Substitute.For<IFileHashService>();
    private readonly IFileSaveService _fileSave = Substitute.For<IFileSaveService>();
    private readonly IPartProcessor _partProcessor = Substitute.For<IPartProcessor>();
    private readonly SelectionService _selection = new();
    private ProjectSession _session = null!;

    public void Dispose() => _session?.Dispose();

    private sealed class FakeViewer : IGCodeViewer
    {
        public string? LastName { get; private set; }

        public Task<string?> OpenAsync(string suggestedFileName, string extension, string content)
        {
            LastName = suggestedFileName;
            return Task.FromResult<string?>("C:\\temp\\preview.tap");
        }
    }

    /// <summary>Dio s punom klasifikacijom I proveniencijom — naziv profila postoji SAMO tamo.</summary>
    private static Part ClassifiedPart() => new()
    {
        Name = "P01",
        Source = PartSource.FromShape("x", new Dictionary<string, double>()),
        Material = "Čelik",
        ThicknessMm = 2.0,
        Machine = Machine,
        Technology = TechnologySettings.Default,
        TechnologyProvenance = new TechnologyProvenance
        {
            ProfileId = Guid.NewGuid(),
            ProfileNameAtApply = ProfileName,
            ProfileVersion = 1,
            AppliedAtUtc = DateTime.UtcNow,
            MaterialAtApply = "Čelik",
            ThicknessMmAtApply = 2.0,
        },
    };

    private static ToolpathProgram ShortProgram() => new(
        [new CutSequence(0, new Point2(0, 0),
            [new CutMove(new LineSeg(new Point2(0, 0), new Point2(10, 0)), MoveKind.Cut, 3000)])],
        // Rapids ide PARALELNO sa Sequences — SimulationEngine čita Rapids[si] (vidi 10.8 harness).
        [new RapidMove(new Point2(0, 0), new Point2(0, 0))],
        TechnologySettings.Default,
        new ToolpathStatistics(0, 0, 30, 0, 0, 1)); // 30 s → ispod praga za pitanje o pauzi (ADR-027)

    private MainViewModel Create(FakeViewer viewer)
    {
        _fileHash.HashFile(Arg.Any<string>()).Returns(ci => ci.Arg<string>());

        _partProcessor.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>())
            .Returns(ci => new PartResult
            {
                PartId = ci.Arg<Part>().Id,
                Validation = new ValidationReport([]),
                Contours = [],
                Review = [],
                Toolpaths = [new PartToolpath { Program = ShortProgram() }],
                HasToolpath = true,
            });

        var post = Substitute.For<IPostProcessor>();
        post.Generate(Arg.Any<ToolpathProgram>(), Arg.Any<PausePolicy>())
            .Returns(new PostResult("G0 X0\n", ".tap", []));
        var plugin = Substitute.For<IPostProcessorPlugin>();
        plugin.DefaultDialect.Returns(new GCodeDialect { Name = "test" });
        plugin.Create(Arg.Any<GCodeDialect>(), Arg.Any<MachineProfile>()).Returns(post);
        var catalog = Substitute.For<IPostProcessorCatalog>();
        catalog.Find(Arg.Any<string>()).Returns(plugin);

        _fileSave.SaveTextAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>())
            .Returns(Task.FromResult<string?>("C:\\out.tap"));

        var jobProcessor = Substitute.For<IJobProcessor>();
        jobProcessor.Process(Arg.Any<ProjectDocument>()).Returns(new JobResult());
        var shapes = Substitute.For<IShapeTemplateCatalog>();
        shapes.Templates.Returns([]);
        var technologies = Substitute.For<ITechnologyRepository>();
        technologies.GetAll().Returns([]);
        var report = Substitute.For<IManufacturingReportBuilder>();
        report.Build(Arg.Any<ReportContext>()).Returns(new ManufacturingReport { Scope = ReportScope.Job });
        var job = new JobViewModel(jobProcessor, shapes, technologies, report, _fileHash, new PartStageResolver());

        // Naziv projekta je izvor `jobName` — isti koji Single Part dobiva kroz SinglePartPanel.
        _session = new ProjectSession(new ProjectDocument { Name = JobName });

        return new MainViewModel(
            Substitute.For<IUndoService>(), Substitute.For<IDxfImporter>(), Substitute.For<IFilePickerService>(),
            catalog, _fileSave,
            new ProjectViewModel(Substitute.For<IProjectStore>(), Substitute.For<IAutoSaveService>(), _fileHash),
            job, _session, _selection, _partProcessor, Substitute.For<IMessageService>(),
            Substitute.For<IMarkerDxfExporter>(), NullLogger<MainViewModel>.Instance,
            new Inostvor.ViewModels.Cad.CadViewerViewModel(Substitute.For<Inostvor.Cad.ICadDocumentLoader>()),
            gcodeViewer: viewer);
    }

    // Datum se NE uspoređuje: proizvodni kod ga uzima iz `DateTime.UtcNow`, pa bi točna usporedba bila
    // flaky oko ponoći. Testira se sastav naziva, a jednakost izvoz↔pregled provjerava zaseban test.
    private const string Prefix = "Ograda2026-P01-Čelik2mm-";

    [Fact]
    public async Task JobIzvoz_PredlazeSmislenNaziv_NeKonstantuProgram()
    {
        var vm = Create(new FakeViewer());
        _selection.SelectItem(ClassifiedPart());
        vm.LastToolpath.ShouldNotBeNull(); // preduvjet: selekcija je proizvela putanju

        await vm.ExportGCodeCommand.ExecuteAsync(null);

        await _fileSave.Received(1).SaveTextAsync(
            Arg.Is<string>(n => n.StartsWith(Prefix, StringComparison.Ordinal)),
            Arg.Any<string>(), Arg.Any<string>());
        await _fileSave.DidNotReceive().SaveTextAsync("program", Arg.Any<string>(), Arg.Any<string>());
    }

    [Fact]
    public async Task JobPregled_KoristiISTINaziv_KaoIzvoz()
    {
        // SRŽ 10.5: jedan izvor naziva. Da svaki poziv sam slaže argumente za `Suggest`, razišli bi se
        // prvom sljedećom izmjenom — ovaj test je jedini koji bi to primijetio.
        var viewer = new FakeViewer();
        var vm = Create(viewer);
        _selection.SelectItem(ClassifiedPart());

        await vm.PreviewGCodeCommand.ExecuteAsync(null);
        await vm.ExportGCodeCommand.ExecuteAsync(null);

        viewer.LastName.ShouldNotBeNull();
        viewer.LastName!.ShouldStartWith(Prefix);
        await _fileSave.Received(1).SaveTextAsync(viewer.LastName, Arg.Any<string>(), Arg.Any<string>());
    }

    [Fact]
    public void SastavNaziva_ProjektDioTehnologijaDatum()
    {
        // Zašto naziv uopće nosi tehnologiju: „program.tap" ne razlikuje dva programa na stroju.
        GCodeNaming.Suggest(JobName, "P01", ProfileName, new DateTime(2026, 9, 13, 0, 0, 0, DateTimeKind.Utc))
            .ShouldBe("Ograda2026-P01-Čelik2mm-20260913"); // Clean briše razmake i separator '-'
    }
}
