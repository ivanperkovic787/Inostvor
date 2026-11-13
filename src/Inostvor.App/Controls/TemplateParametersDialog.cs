using Inostvor.Core.Abstractions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Inostvor.App.Controls;

/// <summary>
/// Dijalog parametara oblika iz kataloga (TEMPLATE u CAD-u): za svaki parametar po jedna kontrola (broj, izbor ili kvačica),
/// uz provjeru <see cref="IShapeTemplate.Validate"/> prije potvrde. Vraća skup vrijednosti ili <c>null</c> kod odustajanja.
/// </summary>
internal static class TemplateParametersDialog
{
    public static async Task<ShapeParameterSet?> ShowAsync(XamlRoot root, IShapeTemplate template)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(template);

        var readers = new List<(string Key, Func<double> Read)>();
        var panel = new StackPanel { Spacing = 8, MinWidth = 340 };
        string? lastGroup = null;

        foreach (var def in template.Parameters)
        {
            if (def.Group is { Length: > 0 } group && group != lastGroup)
            {
                panel.Children.Add(new TextBlock { Text = group, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0) });
                lastGroup = group;
            }

            var label = def.Unit is { Length: > 0 } unit ? def.DisplayName + " (" + unit + ")" : def.DisplayName;

            switch (def.Type)
            {
                case ParameterType.Bool:
                {
                    var box = new CheckBox { Content = label, IsChecked = def.Default >= 0.5 };
                    panel.Children.Add(box);
                    readers.Add((def.Key, () => box.IsChecked == true ? 1.0 : 0.0));
                    break;
                }

                case ParameterType.Enum when def.Choices is { Count: > 0 } choices:
                {
                    var combo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, Header = label };
                    foreach (var choice in choices)
                    {
                        combo.Items.Add(choice);
                    }

                    combo.SelectedIndex = Math.Clamp((int)Math.Round(def.Default), 0, choices.Count - 1);
                    panel.Children.Add(combo);
                    readers.Add((def.Key, () => Math.Max(0, combo.SelectedIndex)));
                    break;
                }

                default:
                {
                    var number = new NumberBox
                    {
                        Header = label,
                        Value = def.Default,
                        SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden,
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        AcceptsExpression = false,
                    };
                    if (def.Min is { } min)
                    {
                        number.Minimum = min;
                    }

                    if (def.Max is { } max)
                    {
                        number.Maximum = max;
                    }

                    var fallback = def.Default;
                    panel.Children.Add(number);
                    readers.Add((def.Key, () => double.IsNaN(number.Value) ? fallback : number.Value));
                    break;
                }
            }
        }

        var error = new TextBlock { Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.OrangeRed), TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(error);

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = template.DisplayName,
            Content = new ScrollViewer { Content = panel, MaxHeight = 520 },
            PrimaryButtonText = "Umetni",
            CloseButtonText = "Odustani",
            DefaultButton = ContentDialogButton.Primary,
        };

        ShapeParameterSet? result = null;
        dialog.PrimaryButtonClick += (_, args) =>
        {
            var values = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var (key, read) in readers)
            {
                values[key] = read();
            }

            var set = new ShapeParameterSet(values);
            var problems = template.Validate(set);
            if (problems.Count > 0)
            {
                error.Text = string.Join(Environment.NewLine, problems);
                args.Cancel = true;
                return;
            }

            result = set;
        };

        await dialog.ShowAsync();
        return result;
    }
}
