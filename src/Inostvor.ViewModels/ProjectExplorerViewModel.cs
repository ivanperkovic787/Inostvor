using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Inostvor.ViewModels.Explorer;

namespace Inostvor.ViewModels;

/// <summary>
/// Trajni Project Explorer aplikacije (ADR-013 rev.2) — navigacijski hrbat po uzoru na Solution
/// Explorer. Slaže stablo ISKLJUČIVO iz otvorenog skupa providera
/// (<see cref="IExplorerNodeProvider"/>) i izlaže odabrani čvor + njegov Properties VM za desni
/// panel. Ljuska NE poznaje nijedan modulski ViewModel — provideri projiciraju svoje module i
/// sami (u §11.5) nose komande kroz servisni seam. Novi modul = novi provider, nula izmjena ove
/// ljuske.
/// </summary>
public sealed partial class ProjectExplorerViewModel : ObservableObject
{
    private readonly IReadOnlyList<IExplorerNodeProvider> _providers;
    private readonly ISelectionService _selection;

    internal ProjectExplorerViewModel(IEnumerable<IExplorerNodeProvider> providers, ISelectionService selection)
    {
        ArgumentNullException.ThrowIfNull(providers);
        ArgumentNullException.ThrowIfNull(selection);
        _providers = providers.OrderBy(p => p.Order).ToList();
        _selection = selection;
        BuildTree();
    }

    /// <summary>Korijen stabla (jedan „Projekt" čvor sa sekcijama).</summary>
    public ObservableCollection<IExplorerNode> RootNodes { get; } = [];

    [ObservableProperty]
    private IExplorerNode? _selectedNode;

    /// <summary>Sadržaj desnog Properties panela = Properties odabranog čvora.</summary>
    public object? SelectedProperties => SelectedNode?.Properties;

    partial void OnSelectedNodeChanged(IExplorerNode? value)
    {
        OnPropertyChanged(nameof(SelectedProperties));
        _selection.SelectItem(value?.Payload); // neutralna selekcija → Canvas renderira (ADR-013 rev.2)
    }

    private void BuildTree()
    {
        RootNodes.Clear();
        var root = new SectionNode("Projekt", "") { IsExpanded = true };

        foreach (var provider in _providers)
        {
            foreach (var node in provider.CreateNodes())
            {
                root.Children.Add(node);
            }
        }

        RootNodes.Add(root);
        SelectedNode = root;
    }
}
