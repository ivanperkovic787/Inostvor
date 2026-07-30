using CommunityToolkit.Mvvm.Input;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.ViewModels;
using Inostvor.ViewModels.Explorer;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Project Explorer (ADR-013): stablo se slaže iz providera (otvoren skup), redoslijed sekcija
/// je determinističan, PartNode odražava živi status iz backenda, komande čvora idu kroz
/// JobViewModel, a odabir čvora puni desni Properties panel. Sve bez XAML-a.
/// </summary>
public sealed class ProjectExplorerTests
{
    private const string RingId = "inostvor.shape.ring";

    [Fact]
    public void Stablo_ImaKorijenISekcijeUDeterministickomRedoslijedu()
    {
        var explorer = BuildExplorer(out _);

        explorer.RootNodes.Count.ShouldBe(1);
        var root = explorer.RootNodes[0];
        root.Title.ShouldStartWith("Projekt");
        root.Children.Select(c => c.Title)
            .ShouldBe(["Dijelovi", "Limovi", "Tehnologije", "Profili strojeva", "Manufacturing Report"]);
    }

    [Fact]
    public void DodavanjeDijela_ZivoOsvjeziCvorDijela()
    {
        var explorer = BuildExplorer(out var job);
        var dijelovi = Section(explorer, "Dijelovi");

        dijelovi.Children.Count.ShouldBe(0);
        job.AddShapePart(RingId);

        dijelovi.Children.Count.ShouldBe(1);
        dijelovi.Children[0].Title.ShouldBe("Prsten");
    }

    [Fact]
    public void PartNode_Properties_JeIstiPartItemViewModel()
    {
        var explorer = BuildExplorer(out var job);
        var item = job.AddShapePart(RingId);

        var node = Section(explorer, "Dijelovi").Children[0];
        node.Properties.ShouldBeSameAs(item);
    }

    [Fact]
    public async Task KomandaObrisi_UzPotvrdu_MicheDioKrozJobViewModel()
    {
        var explorer = BuildExplorer(out var job); // messages.ConfirmAsync → true (default)
        job.AddShapePart(RingId);
        var dijelovi = Section(explorer, "Dijelovi");
        var obrisi = dijelovi.Children[0].Commands.Single(c => c.Title == "Obriši");

        await ((IAsyncRelayCommand)obrisi.Command).ExecuteAsync(null);

        job.Parts.Count.ShouldBe(0);
        dijelovi.Children.Count.ShouldBe(0);
    }

    [Fact]
    public async Task KomandaDodajDxf_UvoziDioKrozPicker()
    {
        var job = BuildJob(null);
        var picker = Substitute.For<IFilePickerService>();
        picker.PickOpenFileAsync(Arg.Any<IReadOnlyList<string>>())
            .Returns(Task.FromResult<string?>(@"C:\p\Nosac.dxf"));
        var messages = Substitute.For<IMessageService>();
        var explorer = new ProjectExplorerViewModel(
            [new JobExplorerProvider(job, picker, messages)], new SelectionService());
        var dodaj = explorer.RootNodes[0].Children
            .Single(c => c.Title == "Dijelovi").Commands.Single(c => c.Title == "Dodaj DXF");

        await ((IAsyncRelayCommand)dodaj.Command).ExecuteAsync(null);

        job.Parts.Count.ShouldBe(1);
        job.Parts[0].Name.ShouldBe("Nosac");
    }

    [Fact]
    public void PartNode_Payload_JeDomenskiPart()
    {
        var explorer = BuildExplorer(out var job);
        var item = job.AddShapePart(RingId);

        var node = Section(explorer, "Dijelovi").Children[0];

        node.Payload.ShouldBeSameAs(item.Part);
    }

    [Fact]
    public void OdabirCvora_PostavljaSelekcijuNaPayload()
    {
        var job = BuildJob(null);
        var selection = new SelectionService();
        var explorer = new ProjectExplorerViewModel(
            [new JobExplorerProvider(job, Substitute.For<IFilePickerService>(), Substitute.For<IMessageService>()),
             new ReportExplorerProvider(job)], selection);
        var item = job.AddShapePart(RingId);
        var node = explorer.RootNodes[0].Children.Single(c => c.Title == "Dijelovi").Children[0];

        explorer.SelectedNode = node;

        selection.Current.ShouldBeSameAs(item.Part);
    }

    [Fact]
    public void OdabirCvora_PuniProperties()
    {
        var explorer = BuildExplorer(out var job);
        var item = job.AddShapePart(RingId);
        var node = Section(explorer, "Dijelovi").Children[0];

        explorer.SelectedNode = node;

        explorer.SelectedProperties.ShouldBeSameAs(item);
    }

    [Fact]
    public void Biblioteke_PostajuCvorovi()
    {
        var explorer = BuildExplorer(out _,
            technologies: [new TechnologyEntry { Name = "Čelik 3 mm" }],
            machines: [Machine("Plazma A")]);

        Section(explorer, "Tehnologije").Children.Select(c => c.Title).ShouldContain("Čelik 3 mm");
        Section(explorer, "Profili strojeva").Children.Select(c => c.Title).ShouldContain("Plazma A");
    }

    // ---- tvornice ----

    private static IExplorerNode Section(ProjectExplorerViewModel explorer, string title)
        => explorer.RootNodes[0].Children.Single(c => c.Title == title);

    private static ProjectExplorerViewModel BuildExplorer(
        out JobViewModel job,
        IReadOnlyList<TechnologyEntry>? technologies = null,
        IReadOnlyList<MachineProfile>? machines = null)
    {
        job = BuildJob(technologies);

        var techRepo = Substitute.For<ITechnologyRepository>();
        techRepo.GetAll().Returns(technologies ?? []);
        var machineRepo = Substitute.For<IMachineProfileRepository>();
        machineRepo.GetAll().Returns(machines ?? []);

        var picker = Substitute.For<IFilePickerService>();
        var messages = Substitute.For<IMessageService>();
        messages.ConfirmAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(Task.FromResult(true));

        IExplorerNodeProvider[] providers =
        [
            new JobExplorerProvider(job, picker, messages),
            new LibraryExplorerProvider(techRepo, machineRepo),
            new ReportExplorerProvider(job),
        ];

        return new ProjectExplorerViewModel(providers, new SelectionService());
    }

    private static JobViewModel BuildJob(IReadOnlyList<TechnologyEntry>? technologies)
    {
        var jobProcessor = Substitute.For<IJobProcessor>();
        jobProcessor.Process(Arg.Any<ProjectDocument>()).Returns(ci =>
        {
            var doc = ci.Arg<ProjectDocument>();
            return new JobResult
            {
                Parts = doc.Parts.Select(p => new JobPartResult
                {
                    Part = p,
                    Result = new PartResult
                    {
                        PartId = p.Id,
                        Validation = new ValidationReport([]),
                        Review = [],
                        Toolpaths = [new PartToolpath { Program = ToolpathProgram.Empty }],
                    },
                }).ToList(),
            };
        });

        var catalog = Substitute.For<IShapeTemplateCatalog>();
        var ring = Substitute.For<IShapeTemplate>();
        ring.Id.Returns(RingId);
        ring.DisplayName.Returns("Prsten");
        ring.Parameters.Returns([]);
        catalog.Templates.Returns([ring]);
        catalog.Find(RingId).Returns(ring);

        var techRepo = Substitute.For<ITechnologyRepository>();
        techRepo.GetAll().Returns(technologies ?? []);

        var report = Substitute.For<IManufacturingReportBuilder>();
        report.Build(Arg.Any<ReportContext>()).Returns(new ManufacturingReport { Scope = ReportScope.Job });

        var hash = Substitute.For<IFileHashService>();
        hash.HashFile(Arg.Any<string>()).Returns("hash");

        return new JobViewModel(jobProcessor, catalog, techRepo, report, hash);
    }

    private static MachineProfile Machine(string name) => new()
    {
        Name = name,
        PostProcessorId = "inostvor.post.mach3",
    };
}
