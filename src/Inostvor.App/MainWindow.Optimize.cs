using Microsoft.UI.Xaml;

namespace Inostvor.App;

/// <summary>Nesting → prekidač „Optimizacija" nakon Popuni (najviše 30 s; vrijednost živi u ViewModelu).</summary>
public sealed partial class MainWindow
{
    private void OnOptimizeToggleClick(object sender, RoutedEventArgs e)
        => ViewModel.Nesting.FillOptimize = OptimizeToggle.IsChecked == true;
}
