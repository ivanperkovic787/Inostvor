using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Inostvor.Core.Model.Project;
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
        ViewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ProjectExplorerViewModel.CanDelete))
            {
                RefreshDeleteButtons();
            }
        };
    }

    public ProjectExplorerViewModel ViewModel { get; }

    // Koš (ikona uz „Pozicije") živi u DataTemplateu pa ga prati kod: zasivljen bez odabrane/označene pozicije.
    private readonly List<Button> _deleteButtons = [];

    private void OnDeleteButtonLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is Button button)
        {
            if (!_deleteButtons.Contains(button))
            {
                _deleteButtons.Add(button);
            }

            button.IsEnabled = ViewModel.CanDelete;
        }
    }

    private void OnDeleteButtonUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is Button button)
        {
            _deleteButtons.Remove(button);
        }
    }

    private void RefreshDeleteButtons()
    {
        var enabled = ViewModel.CanDelete;
        foreach (var button in _deleteButtons)
        {
            button.IsEnabled = enabled;
        }
    }

    // Naredbe se razrješavaju U TRENUTKU KLIKA (čvorovi i njihove komande se grade iznova), a ne vezivanjem pri izradi predloška.
    private void OnImportClick(object sender, RoutedEventArgs e) => ViewModel.ImportDrawingCommand?.Execute(null);

    private void OnShapeClick(object sender, RoutedEventArgs e) => ViewModel.AddShapeCommand?.Execute(null);

    /// <summary>Ikona šestara: prelazak u CAD (JOB ostaje otvoren).</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance", "CA1822:Mark members as static",
        Justification = "XAML obrađivač događaja mora biti instancni.")]
    private void OnCadClick(object sender, RoutedEventArgs e)
        => App.Services.GetRequiredService<MainViewModel>().EnterCadModeCommand.Execute(null);

    private void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.DeleteSelectedCommand.CanExecute(null))
        {
            ViewModel.DeleteSelectedCommand.Execute(null);
        }
    }

    /// <summary>Redak sekcije „Pozicije" nosi tri trajne ikone (import, predlošci, koš).</summary>
    public static Visibility IsPositionsTitle(string title)
        => string.Equals(title, "Pozicije", StringComparison.Ordinal) ? Visibility.Visible : Visibility.Collapsed;

    private void OnItemInvoked(TreeView sender, TreeViewItemInvokedEventArgs args)
    {
        if (args.InvokedItem is not IExplorerNode node)
        {
            return;
        }

        // ADR-036: SHIFT = raspon od sidra; CTRL = toggle; bez modifiera = jedno-select (+ novo sidro).
        // Kvačice i dalje rade zasebno (OnNodeCheckClick).
        if (IsKeyDown(Windows.System.VirtualKey.Shift))
        {
            ViewModel.SelectRange(node);
        }
        else if (IsKeyDown(Windows.System.VirtualKey.Control))
        {
            ViewModel.ToggleSelect(node);
        }
        else
        {
            ViewModel.SelectedNode = node;
        }
    }

    private static bool IsKeyDown(Windows.System.VirtualKey key)
        => Microsoft.UI.Input.InputKeyboardSource
            .GetKeyStateForCurrentThread(key)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    /// <summary>
    /// ADR-037 kontekstni ruter (2·C-1): desni-klik na PART → učini ga aktivnim (Current, NE dira
    /// SelectedItems — O2) pa otvori izbornik modula. Uredi/Nesting su „uskoro" (disabled); Single
    /// Part vodi na postojeći Single Part tab za trenutni dio. Ne-Part čvorovi nemaju ruter.
    /// </summary>
    private void OnNodeRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement element || element.DataContext is not IExplorerNode node
            || node.Payload is not Part)
        {
            return;
        }

        ViewModel.SetActivePart(node); // O2: samo Current, Selection nepromijenjen
        PartModuleContextMenu.ShowFor(element, e.GetPosition(element));
        e.Handled = true;
    }

    /// <summary>
    /// Brzi dvoklik na poziciju otvara je u Single Partu (isto kao „Single Part" iz desnog klika): pozicija postaje aktivna
    /// (Current, odabir se ne mijenja), pa se ulazi u Single Part mode. Dvoklik na sekciju ili lim ne radi ništa.
    /// </summary>
    private void OnNodeDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement element || element.DataContext is not IExplorerNode node
            || node.Payload is not Part)
        {
            return;
        }

        ViewModel.SetActivePart(node);
        App.Services.GetRequiredService<MainViewModel>().EnterSinglePartCommand.Execute(null);
        e.Handled = true;
    }

    private void OnNodeCheckClick(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        // Kvačica NE piše izravno u čvor (OneWay); mijenja selekciju u SelectionService, a stablo se
        // preračuna. Tako je aktivni/označeni skup uvijek dosljedan (stablo, galerija, canvas).
        if (sender is FrameworkElement element && element.DataContext is IExplorerNode node)
        {
            ViewModel.ToggleNodeSelection(node);
        }
    }
}
