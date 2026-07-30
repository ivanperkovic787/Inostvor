using System.Collections.ObjectModel;
using Inostvor.ViewModels;
using Inostvor.ViewModels.Explorer;
using Inostvor.ViewModels.Workspace;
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

        public object? Properties { get; } = properties;

        public object? Payload => null;

        public IReadOnlyList<ExplorerCommand> Commands => [];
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
        var explorer = new ProjectExplorerViewModel([new FakeNodeProvider(node)], new SelectionService());
        var panel = (PropertiesPanelViewModel)new PropertiesPanelProvider(explorer).CreatePanel();

        explorer.SelectedNode = node;

        panel.Content.ShouldBeSameAs(props);
    }
}
