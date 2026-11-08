using System.Globalization;
using Inostvor.Cad;
using Inostvor.ViewModels.Cad;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace Inostvor.App.Controls;

/// <summary>
/// HATCH: prozor sa sličicama vrsta šrafure (paralelne linije, križna, dvostruke, gusto-rijetko, tri smjera, cigla, saće, točkice), kutom,
/// razmakom i otocima. „Odaberi točku” traži klik unutar zatvorenog područja, „Odaberi objekte” klik na same konture; nakon odabira Enter
/// stvara šrafuru na sloju HATCH. Ako je odabrana postojeća šrafura, prozor mijenja nju. Postavke se pamte do zatvaranja programa.
/// Sve vrste su vlastita geometrija (<see cref="CadHatchPatterns"/>), bez tuđih datoteka uzoraka.
/// </summary>
internal static class HatchDialog
{
    private const double SwatchWidth = 84;

    private const double SwatchHeight = 56;

    private static readonly string[] IslandNames = ["Normalno (rupe prazne, otoci u rupama šrafirani)", "Vanjsko (samo prva razina rupa)", "Zanemari (bez rupa)"];

    public static async Task ShowAsync(XamlRoot xamlRoot, CadViewerViewModel cad)
    {
        ArgumentNullException.ThrowIfNull(xamlRoot);
        ArgumentNullException.ThrowIfNull(cad);

        // Ako je odabrana šrafura, prozor mijenja nju (vrsta, kut, razmak iz zapamćenih područja); „Nova šrafura” stvara novu.
        var editing = cad.SelectedHatchSettings;
        var current = editing ?? cad.HatchSettings;
        var selectedPattern = Math.Clamp(current.Pattern, 0, CadHatchPatterns.Names.Count - 1);

        var islands = Combo(IslandNames, (int)current.Islands);
        var angle = new TextBox { Text = current.AngleDegrees.ToString("0.####", CultureInfo.InvariantCulture), MinHeight = 0, Padding = new Thickness(8, 4, 8, 4) };
        var spacing = new TextBox { Text = current.Spacing.ToString("0.####", CultureInfo.InvariantCulture), MinHeight = 0, Padding = new Thickness(8, 4, 8, 4) };
        var problem = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Microsoft.UI.Colors.OrangeRed), Visibility = Visibility.Collapsed };

        Brush stroke = new SolidColorBrush(Microsoft.UI.Colors.Gainsboro);
        if (Application.Current.Resources.TryGetValue("TextFillColorPrimaryBrush", out var themed) && themed is Brush themedBrush)
        {
            stroke = themedBrush;
        }

        // Mreža sličica: 4 u retku; odabrana je istaknuta (ToggleButton), klik mijenja odabir.
        var buttons = new List<ToggleButton>();
        var grid = new Grid { ColumnSpacing = 6, RowSpacing = 6 };
        const int perRow = 4;
        for (var c = 0; c < perRow; c++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        for (var i = 0; i < CadHatchPatterns.Names.Count; i++)
        {
            if (i % perRow == 0)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }

            var index = i;
            var content = new StackPanel { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center };
            content.Children.Add(new Border
            {
                BorderBrush = stroke,
                BorderThickness = new Thickness(1),
                Opacity = 0.9,
                Child = Swatch(i, stroke),
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            content.Children.Add(new TextBlock { Text = CadHatchPatterns.Names[i], FontSize = 12, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap });
            var button = new ToggleButton
            {
                Content = content,
                IsChecked = i == selectedPattern,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Padding = new Thickness(4),
                MinHeight = 0,
            };
            ToolTipService.SetToolTip(button, CadHatchPatterns.Names[i] + " — " + CadHatchPatterns.Hints[i]);
            button.Click += (_, _) =>
            {
                selectedPattern = index;
                for (var k = 0; k < buttons.Count; k++)
                {
                    buttons[k].IsChecked = k == index;
                }
            };
            buttons.Add(button);
            Grid.SetRow(button, i / perRow);
            Grid.SetColumn(button, i % perRow);
            grid.Children.Add(button);
        }

        var panel = new StackPanel { Spacing = 6, MinWidth = 520 };
        panel.Children.Add(new TextBlock { Text = "Vrsta šrafure", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        panel.Children.Add(grid);
        panel.Children.Add(Row("Kut (°)", angle));
        panel.Children.Add(Row("Razmak", spacing));
        panel.Children.Add(Row("Otoci", islands));
        panel.Children.Add(problem);
        panel.Children.Add(new TextBlock
        {
            Text = "Šrafura nastaje na sloju HATCH kao jedan objekt; EXPLODE ga razbija u linije. Razmak je u jedinicama crteža (kod cigle i saća veličina elementa). Nakon odabira područja pritisnite Enter.",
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
            selectedPattern, a, s, (CadHatchIslands)Math.Max(0, islands.SelectedIndex), PickPoint: editing is not null || result == ContentDialogResult.Primary);
        if (editing is not null && result == ContentDialogResult.Primary)
        {
            _ = cad.EditSelectedHatches(chosen);
            return;
        }

        _ = cad.StartHatch(chosen);
    }

    /// <summary>Sličica vrste: ista geometrija kao stvarna šrafura, na pravokutniku sličice (linije vrsta 0–4 pod 45°, ostale pod 0°).</summary>
    private static Canvas Swatch(int pattern, Brush stroke)
    {
        var canvas = new Canvas { Width = SwatchWidth, Height = SwatchHeight };
        CadPoint[] ring = [new(0, 0), new(SwatchWidth, 0), new(SwatchWidth, SwatchHeight), new(0, SwatchHeight)];
        var lines = CadHatchPatterns.Generate([ring], pattern, pattern <= 4 ? 45.0 : 0.0, 8.0);
        foreach (var line in lines)
        {
            if (line.Count < 2)
            {
                continue;
            }

            canvas.Children.Add(new Line
            {
                X1 = line[0].X,
                Y1 = SwatchHeight - line[0].Y,
                X2 = line[1].X,
                Y2 = SwatchHeight - line[1].Y,
                Stroke = stroke,
                StrokeThickness = pattern == 7 ? 1.6 : 1.0,
            });
        }

        return canvas;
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
