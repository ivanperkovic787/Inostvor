using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Inostvor.ViewModels;

namespace Inostvor.App.Controls;

/// <summary>
/// ADR-040 A-5 / ADR-045 A-8.2b.3: biblioteka Path Rules (predložak). Lijeva lista + READ-ONLY prikaz pravila
/// (KADA→TADA) desno; Dupliciraj/Obriši/Primijeni. Uređivanje je privremeno onemogućeno (pravi editor = A-8.3).
/// Sva logika je u <see cref="PathRuleSetLibraryViewModel"/>; ovaj UserControl je samo vezanje.
/// </summary>
public sealed partial class PathRuleSetLibraryView : UserControl
{
    public PathRuleSetLibraryView()
    {
        ViewModel = App.Services.GetRequiredService<PathRuleSetLibraryViewModel>();
        InitializeComponent();
        ViewModel.Refresh();
    }

    public PathRuleSetLibraryViewModel ViewModel { get; }

    /// <summary>x:Bind bool → Visibility (instancno; x:Bind ne radi implicitnu konverziju).</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance", "CA1822:Mark members as static",
        Justification = "Generirani x:Bind kod je zove instancno (this.BoolToVisibility); static bi dao CS0176.")]
    public Visibility BoolToVisibility(bool value)
        => value ? Visibility.Visible : Visibility.Collapsed;
}
