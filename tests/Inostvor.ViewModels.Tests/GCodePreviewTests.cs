using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Inostvor.Sdk.Post;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Nalaz 10.6 — pregled G-koda u vanjskom editoru.
///
/// Najvažnija invarijanta koju ovi testovi čuvaju: pregled i izvoz idu kroz ISTI generator, pa za isto
/// stanje projekta daju BAJT-ISTI G-kod. Da svaki ima svoju kopiju generiranja, razišli bi se prvom
/// sljedećom izmjenom postprocesorskog puta — isti obrazac koji nas je ugrizao kod
/// <c>HasToolpath</c> vs <c>PlacedToolpath</c>.
/// </summary>
public sealed class GCodePreviewTests
{
    private static readonly MachineProfile Machine = new() { Name = "Parkside", PostProcessorId = "mach3" };

    private static TechnologyEntry Profile() => new()
    {
        Id = Guid.NewGuid(),
        Name = "Čelik 2 mm",
        Material = "S235JR",
        ThicknessMm = 2.0,
        Status = ProfileStatus.Tested,
        Version = 1,
        DefaultMachineProfileId = Machine.Id,
        Settings = TechnologySettings.Default,
    };

    private static Part NewPart() => new()
    {
        Name = "P01",
        Source = PartSource.FromShape("x", new Dictionary<string, double>()),
        Material = "S235JR",
        ThicknessMm = 2.0,
        Machine = Machine,
    };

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

    private static IPartProcessor FakeProcessor()
    {
        var processor = Substitute.For<IPartProcessor>();
        processor.Process(Arg.Any<Part>(), Arg.Any<IReadOnlyList<ProjectDxfSource>>()).Returns(ci =>
        {
            var p = ci.Arg<Part>();
            var withTech = p.Technology is not null;
            var seq = new CutSequence(0, new Point2(0, 0),
                [new CutMove(new LineSeg(new Point2(0, 0), new Point2(10, 0)), MoveKind.Cut, 3000)]);
            var program = new ToolpathProgram([seq], [], p.Technology ?? TechnologySettings.Default,
                new ToolpathStatistics(0, 0, 0, 0, 0, 0));

            return new PartResult
            {
                PartId = p.Id,
                Validation = new ValidationReport([]),
                Contours = [Square()],
                Review = [],
                Toolpaths = withTech ? [new PartToolpath { Program = program }] : [],
                HasToolpath = withTech,
            };
        });
        return processor;
    }

    /// <summary>Postprocesor koji broji pozive i vraća prepoznatljiv tekst + jedno upozorenje.</summary>
    private sealed class CountingPost : IPostProcessor
    {
        public int Calls { get; private set; }

        public PostResult Generate(ToolpathProgram program)
        {
            Calls++;
            return new PostResult("G0 X0\nG1 X10\n", ".tap", ["probno upozorenje"]);
        }

        public PostResult Generate(SheetProgram sheet)
        {
            Calls++;
            return new PostResult("G0 X0\nG1 X10\n", ".tap", ["probno upozorenje"]);
        }
    }

    private sealed class FakeViewer : IGCodeViewer
    {
        public string? LastContent { get; private set; }

        public string? LastExtension { get; private set; }

        public Task<string?> OpenAsync(string suggestedFileName, string extension, string content)
        {
            LastContent = content;
            LastExtension = extension;
            return Task.FromResult<string?>("C:\\temp\\preview.tap");
        }
    }

    private static IPostProcessorCatalog Catalog(IPostProcessor post)
    {
        var plugin = Substitute.For<IPostProcessorPlugin>();
        plugin.Create(Arg.Any<GCodeDialect>(), Arg.Any<MachineProfile>()).Returns(post);

        var catalog = Substitute.For<IPostProcessorCatalog>();
        catalog.Find(Arg.Any<string>()).Returns(plugin);
        return catalog;
    }

    private static SinglePartViewModel Ready(
        IPostProcessorCatalog catalog,
        IFileSaveService fileSave,
        IGCodeViewer viewer,
        List<string> warnings)
    {
        var vm = new SinglePartViewModel(
            NewPart(), [], FakeProcessor(), new PartFingerprintService(),
            new SheetProgramComposer(new ToolpathTransformService()),
            () => [Profile()], catalog, fileSave, "Ograda2026",
            gcodeViewer: viewer,
            logWarning: warnings.Add);

        vm.ApplyProfileCommand.Execute(null);
        vm.CreateToolpathCommand.Execute(null);
        return vm;
    }

    [Fact]
    public async Task PregledIIzvoz_DajuISTIGKod()
    {
        // SRŽ 10.6: isti generator → isti bajtovi. Da su dva puta, ovaj test bi bio jedini koji to primijeti.
        var post = new CountingPost();
        var fileSave = Substitute.For<IFileSaveService>();
        var viewer = new FakeViewer();
        var vm = Ready(Catalog(post), fileSave, viewer, []);

        vm.ReadyForGCode.ShouldBeTrue();

        await vm.PreviewGCodeCommand.ExecuteAsync(null);
        await vm.ExportCommand.ExecuteAsync(null);

        await fileSave.Received(1).SaveTextAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Is<string>(s => s == viewer.LastContent));
    }

    [Fact]
    public async Task Pregled_NeSpremaDatoteku()
    {
        // Pregled ne smije ništa zapisati kroz izvozni put — ide isključivo u preglednik.
        var fileSave = Substitute.For<IFileSaveService>();
        var viewer = new FakeViewer();
        var vm = Ready(Catalog(new CountingPost()), fileSave, viewer, []);

        await vm.PreviewGCodeCommand.ExecuteAsync(null);

        await fileSave.DidNotReceive().SaveTextAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>());
        viewer.LastContent.ShouldNotBeNull();
        viewer.LastExtension.ShouldBe(".tap");
    }

    [Fact]
    public async Task Pregled_LogiraPostprocesorskaUpozorenja()
    {
        // Inventar 10.6: u Single Partu su se `result.Warnings` dosad TIHO gubili.
        var warnings = new List<string>();
        var vm = Ready(Catalog(new CountingPost()), Substitute.For<IFileSaveService>(), new FakeViewer(), warnings);
        warnings.Clear(); // odbaci upozorenja iz „Kreiraj putanju"

        await vm.PreviewGCodeCommand.ExecuteAsync(null);

        warnings.ShouldContain("probno upozorenje");
    }

    /// <summary>
    /// Nalaz 10.8 — postprocesor koji u zaglavlje upiše NAZIV STROJA, pa se iz G-koda vidi koji je stroj
    /// doista upotrijebljen. Bez toga bi test prošao i kad bi Job uzeo krivi stroj.
    /// </summary>
    private sealed class MachineNamingPost(MachineProfile machine) : IPostProcessor
    {
        public PostResult Generate(ToolpathProgram program)
            => new($"( {machine.Name} )\nG0 X0\n", ".tap", []);

        public PostResult Generate(SheetProgram sheet)
            => new($"( {machine.Name} )\nG0 X0\n", ".tap", []);
    }

    private static IPostProcessorCatalog NamingCatalog()
    {
        var plugin = Substitute.For<IPostProcessorPlugin>();
        plugin.Create(Arg.Any<GCodeDialect>(), Arg.Any<MachineProfile>())
            .Returns(ci => new MachineNamingPost(ci.Arg<MachineProfile>()));

        var catalog = Substitute.For<IPostProcessorCatalog>();
        catalog.Find(Arg.Any<string>()).Returns(plugin);
        return catalog;
    }

    [Fact]
    public void Pregled_NijeDostupanBezReady()
    {
        // Isti gate kao izvoz: ono što se ne smije izvesti, ne smije se ni pogledati.
        var vm = new SinglePartViewModel(
            NewPart(), [], FakeProcessor(), new PartFingerprintService(),
            new SheetProgramComposer(new ToolpathTransformService()),
            () => [Profile()], Catalog(new CountingPost()), Substitute.For<IFileSaveService>(), "Ograda2026",
            gcodeViewer: new FakeViewer());

        vm.ReadyForGCode.ShouldBeFalse();
        vm.PreviewGCodeCommand.CanExecute(null).ShouldBeFalse();
        vm.ExportCommand.CanExecute(null).ShouldBeFalse();
    }
}
