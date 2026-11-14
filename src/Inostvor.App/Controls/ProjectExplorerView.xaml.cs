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
    }

    public ProjectExplorerViewModel ViewModel { get; }

    /// <summary>Okvir „Dodavanje pozicija" vidljiv je samo kad odabrani čvor ima komande.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance", "CA1822:Mark members as static",
        Justification = "Ne smije biti static — generirani x:Bind kod je zove instancno.")]
    public Microsoft.UI.Xaml.Visibility HasCommands(IReadOnlyList<ExplorerCommand>? commands)
        => commands is { Count: > 0 } ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;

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

    private void OnNodeCheckClick(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        // Kvačica NE piše izravno u čvor (OneWay); mijenja selekciju u SelectionService, a stablo se
        // preračuna. Tako je aktivni/označeni skup uvijek dosljedan (stablo, galerija, canvas).
        if (sender is FrameworkElement element && element.DataContext is IExplorerNode node)
        {
            ViewModel.ToggleNodeSelection(node);
        }
    }

    /// <summary>
    /// Puni padajući izbornik komande koja ima podkomande (npr. „Dodaj oblik" → kategorije → oblici).
    /// MenuFlyout u WinUI nema ItemsSource, pa se gradi u code-behindu iz <see cref="ExplorerCommand.Items"/>.
    /// </summary>
    private void OnCommandMenuLoaded(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        if (sender is DropDownButton button && button.Flyout is null && button.DataContext is ExplorerCommand command)
        {
            var flyout = new MenuFlyout();
            PopulateMenu(flyout.Items, command.Items);
            button.Flyout = flyout;
        }
    }

    private static void PopulateMenu(IList<MenuFlyoutItemBase> target, IReadOnlyList<ExplorerCommand> items)
    {
        foreach (var command in items)
        {
            if (command.HasItems)
            {
                var sub = new MenuFlyoutSubItem { Text = command.Title };
                PopulateMenu(sub.Items, command.Items);
                target.Add(sub);
            }
            else
            {
                target.Add(new MenuFlyoutItem { Text = command.Title, Command = command.Command });
            }
        }
    }
}
