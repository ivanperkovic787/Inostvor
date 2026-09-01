using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Inostvor.ViewModels;

namespace Inostvor.App.Controls;

/// <summary>
/// ADR-040 A-5 / ADR-045 A-8.3.4: biblioteka Path Rules — lijevo lista ruleseta, desno GENERIČKI „KADA → TADA"
/// editor (uvjeti: vrsta/oblik/min/maks/Ø luka/kut; akcija: brzina %, zona prije/poslije kuta). Prazno numeričko
/// polje = uvjet se ne primjenjuje (NaN → null u VM-u). Sva logika i validacija su u VM-u / Core validatoru;
/// ovaj UserControl je samo vezanje.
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

    // Enum ComboBoxevi: SelectedItem je OneWay (VM → UI); natrag pišemo SAMO na korisničku promjenu (isti obrazac
    // kao TechnologyLibraryView) — TwoWay na value-type/nullable enum zna upisati null pri swapu izvora.
    // DataContext retka je ConditionRuleEditorViewModel; opcija nosi Value (null = „Bilo koja/koji").
    private void OnKindSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ViewModel.Editor is not null
            && sender is ComboBox { DataContext: ConditionRuleEditorViewModel rule, SelectedItem: ContourKindOption option })
        {
            rule.Kind = option.Value;
        }
    }

    private void OnShapeSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ViewModel.Editor is not null
            && sender is ComboBox { DataContext: ConditionRuleEditorViewModel rule, SelectedItem: ContourShapeOption option })
        {
            rule.Shape = option.Value;
        }
    }
}
