using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Inostvor.Core.Services;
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
        ScrollOverflowIndicator.Attach(Scroller, MoreBelow); // 10.3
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

    // A-8.3.6d: izbornik tehnologija nosi stavke s oznakom statusa; natrag u VM pišemo samo na KORISNIČKU promjenu
    // (isti obrazac kao Vrsta/Oblik). Lista se rekreira pri osvježavanju statusa, pa TwoWay nije opcija.
    private void OnTechnologySelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { SelectedItem: TechnologyApplyOption option })
        {
            ViewModel.SelectedTechnology = option.Entry;
        }
    }

    // A-8.3.5c: MenuFlyout u WinUI 3 nema ItemsSource, pa stavke gradimo ovdje. Radi se na SVAKO otvaranje jer se
    // Editor mijenja (New/Save/selekcija) — vezanje na zastarjeli Editor bi dodavalo pravila u pogrešan ruleset.
    private void OnPresetFlyoutOpening(object? sender, object e)
    {
        PresetFlyout.Items.Clear();

        if (ViewModel.Editor is not { } editor)
        {
            return;
        }

        foreach (var preset in editor.Presets)
        {
            var item = new MenuFlyoutItem { Text = preset.Label, Tag = preset };

            // A-8.3.6b: ikona se IZVODI iz definicije preseta — isti put kao za ručno pravilo (RuleGlyphs.For),
            // pa izbornik i kartica pravila ne mogu prikazati različite simbole za istu semantiku.
            if (RuleGlyphToGeometryConverter.Lookup(RuleGlyphs.For(preset.Def)) is { } geometry)
            {
                item.Icon = new PathIcon { Data = geometry };
            }

            item.Click += OnPresetClick;
            PresetFlyout.Items.Add(item);
        }
    }

    private void OnPresetClick(object sender, RoutedEventArgs e)
    {
        // Editor se čita PONOVNO (ne iz zatvorenog stanja) — komanda je jedini put do modela.
        if (sender is MenuFlyoutItem { Tag: ConditionRulePreset preset } && ViewModel.Editor is { } editor)
        {
            editor.AddPresetCommand.Execute(preset);
        }
    }
}
