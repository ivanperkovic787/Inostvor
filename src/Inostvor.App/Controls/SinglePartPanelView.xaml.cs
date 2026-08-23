using Inostvor.ViewModels.Workspace;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Inostvor.App.Controls;

/// <summary>
/// Reusable Single Part panel (ADR-032 tok) — DataContext = SinglePartPanelViewModel. Dijele ga Job
/// Workspace tab i Single Part workspace (ADR-035 2·C-3b1): jedan view, dva mjesta, bez duplikata.
/// </summary>
public sealed partial class SinglePartPanelView : UserControl
{
    public SinglePartPanelView() => InitializeComponent();

    /// <summary>Enter u polju kuta → primijeni apsolutni kut (bez klika na „Postavi").</summary>
    private void OnAngleKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter && DataContext is SinglePartPanelViewModel { Current: { } vm })
        {
            vm.ApplyRotationAngleCommand.Execute(null);
            e.Handled = true;
        }
    }

    /// <summary>Enter u X/Y → primijeni pomak nul-točke (bez klika na „Primijeni pomak").</summary>
    private void OnOriginCoordKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter && DataContext is SinglePartPanelViewModel panel)
        {
            panel.ApplyOriginCoordinatesCommand.Execute(null);
            e.Handled = true;
        }
    }
}
