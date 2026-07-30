using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Inostvor.ViewModels.Workspace;

/// <summary>
/// Doprinos taba desnom Workspace panelu (ADR-013 rev.2 §6, načelo #11) — OTVOREN SKUP kao
/// IExplorerNodeProvider. Svaki modul dodaje svoj tab (Properties, Validation, Review, kasnije
/// Output/Statistics/Nesting Info…) bez izmjene ljuske; <see cref="Order"/> daje redoslijed.
/// </summary>
internal interface IWorkspacePanelProvider
{
    int Order { get; }

    string Title { get; }

    /// <summary>Gradi VM sadržaja taba (prikazan preko DataTemplateSelectora).</summary>
    object CreatePanel();
}

/// <summary>Jedan tab: naslov + VM sadržaja.</summary>
public sealed class WorkspacePanel
{
    internal WorkspacePanel(string title, object content)
    {
        Title = title;
        Content = content;
    }

    public string Title { get; }

    public object Content { get; }
}

/// <summary>
/// Desni Workspace (TabControl) — slaže tabove iz otvorenog skupa providera, poredane po
/// <see cref="IWorkspacePanelProvider.Order"/>. Properties je selection-driven; Validation/Review
/// su globalni (ADR-013 rev.2: struktura vs stanje). Ljuska ne zna koji tabovi postoje.
/// </summary>
public sealed partial class WorkspaceViewModel : ObservableObject
{
    internal WorkspaceViewModel(IEnumerable<IWorkspacePanelProvider> providers)
    {
        ArgumentNullException.ThrowIfNull(providers);
        foreach (var provider in providers.OrderBy(p => p.Order))
        {
            Panels.Add(new WorkspacePanel(provider.Title, provider.CreatePanel()));
        }

        SelectedPanel = Panels.Count > 0 ? Panels[0] : null;
    }

    public ObservableCollection<WorkspacePanel> Panels { get; } = [];

    [ObservableProperty]
    private WorkspacePanel? _selectedPanel;
}

/// <summary>Tab „Properties" — sadržaj prati odabir u Exploreru (node.Properties). Selection-driven.</summary>
internal sealed class PropertiesPanelProvider : IWorkspacePanelProvider
{
    private readonly ProjectExplorerViewModel _explorer;

    public PropertiesPanelProvider(ProjectExplorerViewModel explorer)
    {
        ArgumentNullException.ThrowIfNull(explorer);
        _explorer = explorer;
    }

    public int Order => 10;

    public string Title => "Properties";

    public object CreatePanel() => new PropertiesPanelViewModel(_explorer);
}

/// <summary>
/// VM „Properties" taba: izlaže <see cref="Content"/> = Properties trenutno odabranog čvora
/// (DataTemplateSelector po tipu). Prati Explorerovu selekciju; ništa ne preračunava.
/// </summary>
public sealed partial class PropertiesPanelViewModel : ObservableObject
{
    private readonly ProjectExplorerViewModel _explorer;

    internal PropertiesPanelViewModel(ProjectExplorerViewModel explorer)
    {
        ArgumentNullException.ThrowIfNull(explorer);
        _explorer = explorer;
        _explorer.PropertyChanged += OnExplorerChanged;
    }

    /// <summary>Properties VM odabranog čvora (ili null) — prikazan kroz DataTemplateSelector.</summary>
    public object? Content => _explorer.SelectedProperties;

    private void OnExplorerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ProjectExplorerViewModel.SelectedProperties) or null)
        {
            OnPropertyChanged(nameof(Content));
        }
    }
}

/// <summary>
/// Tab „Validation" — GLOBALNI alat (ADR-013 rev.2 §5/§6): struktura je u Exploreru, STANJE
/// (validacija) je zaseban tab. Omotava postojeći <see cref="MainViewModel"/> (Issues, odabir,
/// REZATI/NE REZATI) — sva plumbing već postoji, ovdje se samo izlaže panelu.
/// </summary>
public sealed class ValidationPanelViewModel
{
    internal ValidationPanelViewModel(MainViewModel main)
    {
        ArgumentNullException.ThrowIfNull(main);
        Main = main;
    }

    public MainViewModel Main { get; }
}

/// <summary>Provider „Validation" taba (Order 20 — iza Propertiesa).</summary>
internal sealed class ValidationPanelProvider : IWorkspacePanelProvider
{
    private readonly MainViewModel _main;

    public ValidationPanelProvider(MainViewModel main)
    {
        ArgumentNullException.ThrowIfNull(main);
        _main = main;
    }

    public int Order => 20;

    public string Title => "Validation";

    public object CreatePanel() => new ValidationPanelViewModel(_main);
}
