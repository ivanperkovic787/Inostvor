using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using Inostvor.ViewModels;
using Inostvor.ViewModels.Explorer;

namespace Inostvor.App.Controls;

/// <summary>
/// Trajni Project Explorer (ADR-013 rev.2) — TreeView nad <see cref="ProjectExplorerViewModel"/>
/// (otvoren skup providera) + toolbar komandi odabranog čvora. Sva logika je u VM-u; code-behind
/// samo prosljeđuje WinUI TreeView selekciju (koju MVVM ne veže elegantno) natrag u VM.
/// </summary>
public sealed partial class ProjectExplorerView : UserControl
{
    public ProjectExplorerView()
    {
        ViewModel = App.Services.GetRequiredService<ProjectExplorerViewModel>();
        InitializeComponent();
    }

    public ProjectExplorerViewModel ViewModel { get; }

    private void OnItemInvoked(TreeView sender, TreeViewItemInvokedEventArgs args)
    {
        if (args.InvokedItem is IExplorerNode node)
        {
            ViewModel.SelectedNode = node;
        }
    }
}
