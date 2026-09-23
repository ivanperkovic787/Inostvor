using System.Collections.ObjectModel;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.ViewModels;
using Inostvor.ViewModels.Explorer;
using Inostvor.ViewModels.Workspace;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Workspace (ADR-013 §11.4): desni TabControl slaže tabove iz otvorenog skupa providera,
/// poredane po Order. Properties tab prati Explorerovu selekciju.
/// </summary>
public sealed class WorkspaceViewModelTests
{
    private sealed class FakePanelProvider(int order, string title, object content) : IWorkspacePanelProvider
    {
        public int Order => order;

        public string Title => title;

        public object CreatePanel() => content;
    }

    private sealed class FakeNode(object? properties) : IExplorerNode
    {
        public string Title => "N";

        public string Glyph => "";

        public ObservableCollection<IExplorerNode> Children { get; } = [];

        public bool IsExpanded { get; set; }

        public bool IsSelected { get; set; }

        public bool IsActive { get; set; }

        public object? Properties { get; } = properties;

        public object? Payload => null;

        public IReadOnlyList<ExplorerCommand> Commands => [];

        public PartBadge? Badge => null;

        public bool IsCheckable => false;

#pragma warning disable CS0067 // test-fake: event dio sučelja, ne okida se
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
#pragma warning restore CS0067
    }

    private sealed class FakeNodeProvider(IExplorerNode node) : IExplorerNodeProvider
    {
        public int Order => 1;

        public IReadOnlyList<IExplorerNode> CreateNodes() => [node];
    }

    [Fact]
    public void Panels_PoredaniPoOrder()
    {
        var workspace = new WorkspaceViewModel(new IWorkspacePanelProvider[]
        {
            new FakePanelProvider(30, "Review", new object()),
            new FakePanelProvider(10, "Properties", new object()),
            new FakePanelProvider(20, "Validation", new object()),
        });

        workspace.Panels.Select(p => p.Title).ShouldBe(["Properties", "Validation", "Review"]);
        workspace.SelectedPanel.ShouldBe(workspace.Panels[0]);
    }

    [Fact]
    public void PropertiesPanel_PratiExplorerSelekciju()
    {
        var props = new object();
        var node = new FakeNode(props);
        var selection = new SelectionService();
        var explorer = new ProjectExplorerViewModel([new FakeNodeProvider(node)], selection);
        var panel = (PropertiesPanelViewModel)new PropertiesPanelProvider(explorer, MinimalJob(), selection, Substitute.For<IMachineProfileRepository>()).CreatePanel();

        explorer.SelectedNode = node;

        panel.Content.ShouldBeSameAs(props); // nema selektiranih Partova → primarni čvor (ADR-036 fallback)
    }

    /// <summary>Minimalni JobViewModel (fake ovisnosti) — ADR-036: PropertiesPanel ga treba za agregat > 1 Parta.</summary>
    private static JobViewModel MinimalJob()
    {
        var jobProcessor = Substitute.For<IJobProcessor>();
        jobProcessor.Process(Arg.Any<ProjectDocument>()).Returns(new JobResult());
        var catalog = Substitute.For<IShapeTemplateCatalog>();
        catalog.Templates.Returns([]);
        var techRepo = Substitute.For<ITechnologyRepository>();
        techRepo.GetAll().Returns([]);
        var report = Substitute.For<IManufacturingReportBuilder>();
        report.Build(Arg.Any<ReportContext>()).Returns(new ManufacturingReport { Scope = ReportScope.Job });
        var hash = Substitute.For<IFileHashService>();
        return new JobViewModel(jobProcessor, catalog, techRepo, report, hash, new Inostvor.Core.Services.PartStageResolver());
    }
}
