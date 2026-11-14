using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Inostvor.Core.Model.Toolpath;
using Inostvor.ViewModels;

namespace Inostvor.App.Controls;

/// <summary>
/// Editor biblioteke tehnologija (materijal, debljina, proces, kerf, feed, pierce
/// delay/visine, THC, leadovi, overcut). Sva logika je u <see cref="TechnologyLibraryViewModel"/>
/// / <c>TechnologyEditorViewModel</c>; ovaj UserControl je samo vezanje.
/// </summary>
public sealed partial class TechnologyLibraryView : UserControl
{
    public TechnologyLibraryView()
    {
        ViewModel = App.Services.GetRequiredService<TechnologyLibraryViewModel>();
        InitializeComponent();
        ScrollOverflowIndicator.Attach(Scroller, MoreBelow); // 10.3
        ViewModel.Refresh();
    }

    public TechnologyLibraryViewModel ViewModel { get; }

    /// <summary>x:Bind bool → Visibility (instancno; x:Bind ne radi implicitnu konverziju).</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance", "CA1822:Mark members as static",
        Justification = "Generirani x:Bind kod je zove instancno (this.BoolToVisibility); static bi dao CS0176.")]
    public Visibility BoolToVisibility(bool value)
        => value ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>x:Bind bool → obrnuta Visibility (npr. poruka „nema pravila").</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance", "CA1822:Mark members as static",
        Justification = "Generirani x:Bind kod je zove instancno (this.BoolToVisibilityInverse); static bi dao CS0176.")]
    public Visibility BoolToVisibilityInverse(bool value)
        => value ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>Klik na uobičajeni materijal upisuje njegovu gustoću u polje (korisnik je i dalje može izmijeniti).</summary>
    private void OnDensityPresetClick(object sender, ItemClickEventArgs e)
    {
        if (ViewModel.Editor is { } editor && e.ClickedItem is Inostvor.Core.Services.MaterialDensityPreset preset)
        {
            editor.DensityKgPerM3 = preset.KgPerM3;
        }
    }

    // Enum ComboBoxevi: SelectedItem je OneWay (VM → UI); natrag pišemo SAMO na korisničku promjenu.
    // TwoWay na value-type enum zna upisati null pri swapu Editor-a → NullReferenceException (WinUI x:Bind).
    private void OnProcessSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ViewModel.Editor is { } editor && sender is ComboBox { SelectedItem: CutProcess process })
        {
            editor.Process = process;
        }
    }

    private void OnLeadInSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ViewModel.Editor is { } editor && sender is ComboBox { SelectedItem: LeadStyle style })
        {
            editor.LeadInStyle = style;
        }
    }

    private void OnLeadOutSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ViewModel.Editor is { } editor && sender is ComboBox { SelectedItem: LeadStyle style })
        {
            editor.LeadOutStyle = style;
        }
    }
}
