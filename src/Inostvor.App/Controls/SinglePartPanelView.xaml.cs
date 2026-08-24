using Inostvor.ViewModels.Workspace;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Inostvor.App.Controls;

/// <summary>
/// Single Part panel (ADR-032 tok) — DataContext = SinglePartPanelViewModel. Desni panel Single Part
/// workspace moda (ADR-035); Job „Single Part" tab je uklonjen — jedna ulazna točka, bez duplikata.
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
