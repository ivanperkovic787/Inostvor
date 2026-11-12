using System.Globalization;
using Inostvor.Cad;
using Inostvor.ViewModels.Cad;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Inostvor.App.Controls;

/// <summary>
/// CIRCLE+: način zadavanja kružnice (središte i polumjer, dvije točke, tri točke, dvije tangente i polumjer), produžetak krakova osi
/// i praznina u središtu križa. „U redu” pokreće naredbu CIRCLEP; kružnica ide na aktivni sloj, četiri kraka osi na sloj AXIS.
/// </summary>
internal static class CirclePlusDialog
{
    private static readonly (CadCircleDefinition Definition, string Label)[] Definitions =
    [
        (CadCircleDefinition.CenterRadius, "Središte i polumjer"),
        (CadCircleDefinition.TwoPoint, "Dvije točke (promjer)"),
        (CadCircleDefinition.ThreePoint, "Tri točke (svaka može biti osnap, i TAN)"),
        (CadCircleDefinition.TangentTangentRadius, "Tangenta, tangenta, polumjer"),    ];

    public static async Task ShowAsync(XamlRoot xamlRoot, CadViewerViewModel cad)
    {
        ArgumentNullException.ThrowIfNull(xamlRoot);
        ArgumentNullException.ThrowIfNull(cad);

        var s = cad.CirclePlusSettings;
        var options = new List<RadioButton>();
        foreach (var (definition, label) in Definitions)
        {
            options.Add(new RadioButton { Content = label, GroupName = "CirclePlusDefinition", IsChecked = definition == s.Definition, MinHeight = 0 });
        }

        var overshoot = Field(s.Overshoot);
        var overshootUnit = new ComboBox { Width = 84, MinHeight = 0, Items = { "jedinice", "% promjera" }, SelectedIndex = s.OvershootIsPercent ? 1 : 0 };
        var overshootEditor = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        overshootEditor.Children.Add(overshoot);
        overshootEditor.Children.Add(overshootUnit);
        var gap = Field(s.CenterGap);
        var problem = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.OrangeRed),
            Visibility = Visibility.Collapsed,
        };

        var panel = new StackPanel { Spacing = 8, MinWidth = 320 };
        panel.Children.Add(Header("Način zadavanja"));
        foreach (var option in options)
        {
            panel.Children.Add(option);
        }

        panel.Children.Add(Header("Osi (sloj AXIS)"));
        panel.Children.Add(Row("Produžetak krakova", overshootEditor));
        panel.Children.Add(Row("Središnji otvor", gap));
        panel.Children.Add(problem);
        panel.Children.Add(new TextBlock
        {
            Text = "Nakon „U redu” zadajte kružnicu klikovima; četiri kraka osi nastaju automatski. Središnji otvor je ukupna širina praznine u križu.",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Opacity = 0.7,
        });

        bool TryRead(out CadCirclePlusSettings result)
        {
            result = s;
            var index = options.FindIndex(o => o.IsChecked == true);
            if (!TryNumber(overshoot, out var over) || over < 0)
            {
                return Fail("Produžetak krakova mora biti broj, najmanje nula.");
            }

            if (!TryNumber(gap, out var g) || g < 0)
            {
                return Fail("Središnji otvor mora biti broj, najmanje nula.");
            }

            result = new CadCirclePlusSettings(Definitions[Math.Max(0, index)].Definition, over, g, overshootUnit.SelectedIndex == 1);
            problem.Visibility = Visibility.Collapsed;
            return true;
        }

        bool Fail(string message)
        {
            problem.Text = message;
            problem.Visibility = Visibility.Visible;
            return false;
        }

        var dialog = new ContentDialog
        {
            Title = "Kružnica+ (CIRCLEP)",
            Content = panel,
            PrimaryButtonText = "U redu",
            CloseButtonText = "Odustani",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = xamlRoot,
        };
        dialog.PrimaryButtonClick += (sender, args) =>
        {
            if (!TryRead(out var validated))
            {
                args.Cancel = true; // neispravan unos: prozor ostaje otvoren, poruka je u njemu
            }
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary && TryRead(out var settings))
        {
            _ = cad.StartCirclePlus(settings);
        }
    }

    private static TextBox Field(double value)
        => new() { Text = value.ToString("0.####", CultureInfo.InvariantCulture), Width = 90, MinHeight = 0, Padding = new Thickness(8, 4, 8, 4), HorizontalAlignment = HorizontalAlignment.Left };

    private static bool TryNumber(TextBox box, out double value)
        => double.TryParse(box.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    private static TextBlock Header(string text) => new() { Text = text, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };

    private static Grid Row(string label, FrameworkElement editor)
    {
        var grid = new Grid { ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 });
        Grid.SetColumn(editor, 1);
        grid.Children.Add(editor);
        return grid;
    }
}
