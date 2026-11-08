using System.Globalization;
using Inostvor.Cad;
using Inostvor.ViewModels.Cad;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Inostvor.App.Controls;

/// <summary>
/// HATCH: prozor s vrstom šrafure (paralelne linije / križna), kutom, razmakom i otocima. „Odaberi točku” traži klik unutar zatvorene konture,
/// „Odaberi objekte” klik na same konture; nakon odabira Enter stvara šrafuru na sloju HATCH. Postavke se pamte do zatvaranja programa.
/// </summary>
internal static class HatchDialog
{
    private static readonly string[] PatternNames = ["Paralelne linije", "Križna šrafura (dva smjera)"];

    private static readonly string[] IslandNames = ["Normalno (rupe prazne, otoci u rupama šrafirani)", "Vanjsko (samo prva razina rupa)", "Zanemari (bez rupa)"];

    public static async Task ShowAsync(XamlRoot xamlRoot, CadViewerViewModel cad)
    {
        ArgumentNullException.ThrowIfNull(xamlRoot);
        ArgumentNullException.ThrowIfNull(cad);

        // Ako je odabrana šrafura, prozor mijenja nju (vrsta, kut, razmak, otoci iz zapamćenih područja); „Nova šrafura” stvara novu.
        var editing = cad.SelectedHatchSettings;
        var current = editing ?? cad.HatchSettings;
        var pattern = Combo(PatternNames, Math.Clamp(current.Pattern, 0, PatternNames.Length - 1));
        var islands = Combo(IslandNames, (int)current.Islands);
        var angle = new TextBox { Text = current.AngleDegrees.ToString("0.####", CultureInfo.InvariantCulture), MinHeight = 0, Padding = new Thickness(8, 4, 8, 4) };
        var spacing = new TextBox { Text = current.Spacing.ToString("0.####", CultureInfo.InvariantCulture), MinHeight = 0, Padding = new Thickness(8, 4, 8, 4) };
        var problem = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.OrangeRed), Visibility = Visibility.Collapsed };

        var panel = new StackPanel { Spacing = 6, MinWidth = 420 };
        panel.Children.Add(Row("Vrsta", pattern));
        panel.Children.Add(Row("Kut (°)", angle));
        panel.Children.Add(Row("Razmak", spacing));
        panel.Children.Add(Row("Otoci", islands));
        panel.Children.Add(problem);
        panel.Children.Add(new TextBlock
        {
            Text = "Šrafura nastaje na sloju HATCH kao jedan objekt; EXPLODE ga razbija u linije. Nakon odabira područja pritisnite Enter.",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Opacity = 0.7,
        });

        var dialog = new ContentDialog
        {
            Title = "Šrafura (HATCH)",
            Content = panel,
            PrimaryButtonText = editing is null ? "Odaberi točku" : "Primijeni na odabranu šrafuru",
            SecondaryButtonText = editing is null ? "Odaberi objekte" : "Nova šrafura (točka)",
            CloseButtonText = "Odustani",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = xamlRoot,
        };

        // Neispravan unos ne zatvara prozor: poruka ostaje u prozoru.
        bool TryRead(out double angleValue, out double spacingValue)
        {
            angleValue = 0;
            var okAngle = double.TryParse(angle.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out angleValue) && double.IsFinite(angleValue);
            var okSpacing = double.TryParse(spacing.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out spacingValue) && spacingValue > 0 && double.IsFinite(spacingValue);
            problem.Text = !okAngle ? "Kut mora biti broj." : !okSpacing ? "Razmak mora biti broj veći od nule." : string.Empty;
            problem.Visibility = problem.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            return okAngle && okSpacing;
        }

        dialog.PrimaryButtonClick += (sender, e) => e.Cancel = !TryRead(out var _a1, out var _s1);
        dialog.SecondaryButtonClick += (sender, e) => e.Cancel = !TryRead(out var _a2, out var _s2);

        var result = await dialog.ShowAsync();
        if (result is not (ContentDialogResult.Primary or ContentDialogResult.Secondary) || !TryRead(out var a, out var s))
        {
            return;
        }

        var chosen = new CadHatchSettings(
            Math.Max(0, pattern.SelectedIndex), a, s, (CadHatchIslands)Math.Max(0, islands.SelectedIndex), PickPoint: editing is not null || result == ContentDialogResult.Primary);
        if (editing is not null && result == ContentDialogResult.Primary)
        {
            _ = cad.EditSelectedHatches(chosen);
            return;
        }

        _ = cad.StartHatch(chosen);
    }

    private static ComboBox Combo(string[] items, int selected)
    {
        var box = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 0, Padding = new Thickness(8, 4, 8, 4) };
        foreach (var item in items)
        {
            box.Items.Add(item);
        }

        box.SelectedIndex = selected;
        return box;
    }

    private static Grid Row(string label, FrameworkElement editor)
    {
        var grid = new Grid { ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 });
        Grid.SetColumn(editor, 1);
        grid.Children.Add(editor);
        return grid;
    }
}
