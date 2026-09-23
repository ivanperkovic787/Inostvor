using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;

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
    private readonly JobViewModel _job;
    private readonly ISelectionService _selection;
    private readonly IMachineProfileRepository _machines;

    public PropertiesPanelProvider(
        ProjectExplorerViewModel explorer, JobViewModel job, ISelectionService selection,
        IMachineProfileRepository machines)
    {
        ArgumentNullException.ThrowIfNull(explorer);
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentNullException.ThrowIfNull(machines);
        _explorer = explorer;
        _job = job;
        _selection = selection;
        _machines = machines;
    }

    public int Order => 10;

    public string Title => "Properties";

    public object CreatePanel() => new PropertiesPanelViewModel(_explorer, _job, _selection, _machines);
}

/// <summary>
/// VM „Properties" taba (ADR-036): <see cref="Content"/> = Properties NAD SELEKCIJOM. > 1 odabrani Part →
/// <see cref="SelectionPropertiesViewModel"/> (agregat + Mixed + batch); inače Properties primarnog čvora
/// (jedan Part/Sheet/…), kao dosad. Selection-driven; DataTemplateSelector bira template po tipu Contenta.
/// </summary>
public sealed partial class PropertiesPanelViewModel : ObservableObject
{
    private readonly ProjectExplorerViewModel _explorer;
    private readonly JobViewModel _job;
    private readonly ISelectionService _selection;
    private readonly IMachineProfileRepository _machines;

    internal PropertiesPanelViewModel(
        ProjectExplorerViewModel explorer, JobViewModel job, ISelectionService selection,
        IMachineProfileRepository machines)
    {
        ArgumentNullException.ThrowIfNull(explorer);
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentNullException.ThrowIfNull(machines);
        _explorer = explorer;
        _job = job;
        _selection = selection;
        _machines = machines;
        _explorer.PropertyChanged += OnExplorerChanged;
        _selection.Changed += (_, _) => Recompute();
        Recompute();
    }

    /// <summary>Properties VM za trenutni odabir (jedan čvor ILI selekcija Partova) — kroz DataTemplateSelector.</summary>
    public object? Content { get; private set; }

    private void Recompute()
    {
        Content = Resolve();
        OnPropertyChanged(nameof(Content));
    }

    /// <summary>ADR-036: > 1 odabrani Part → agregatni SelectionProperties; inače Properties primarnog čvora.</summary>
    private object? Resolve()
    {
        var parts = _selection.SelectedItems.OfType<Part>().ToList();
        if (parts.Count > 1)
        {
            var items = _job.Parts.Where(item => parts.Exists(p => p.Id == item.Part.Id)).ToList();
            if (items.Count > 1)
            {
                return new SelectionPropertiesViewModel(_job, items);
            }
        }

        // E1b-0: profil stroja se ne izlaže kao goli record nego kroz edit-buffer, jer se na `init`
        // svojstva ne može vezati TwoWay. Omotava se OVDJE, a ne u Exploreru, da Explorer ostane
        // neutralan model stabla (ADR-013) i ne zna za biblioteku.
        return _explorer.SelectedProperties is MachineProfile machine
            ? new MachineProfileEditorViewModel(machine, _machines)
            : _explorer.SelectedProperties;
    }

    private void OnExplorerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ProjectExplorerViewModel.SelectedProperties) or null)
        {
            Recompute();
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
