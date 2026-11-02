using Inostvor.Cad;
using Inostvor.ViewModels.Cad;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Inostvor.App;

/// <summary>
/// Odjeljak „Općenito” u Properties (kao AutoCAD): boja, tip linije, mjerilo tipa linije i debljina odabranih objekata. Odabir iz popisa
/// ili Enter/napuštanje polja primjenjuje vrijednost na sve odabrane objekte (jedan Undo); polje s različitim vrijednostima je prazno.
/// </summary>
public sealed partial class MainWindow
{
    private bool _buildingGeneralProps;

    private void InitializeCadGeneralProps()
    {
        CadViewer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CadViewer.SelectionGeneralProperties))
            {
                RebuildCadGeneralProps();
            }
            else if (e.PropertyName == nameof(CadViewer.CanChangeLayer))
            {
                UpdateCadGeneralPropsEnabled();
            }
        };
        RebuildCadGeneralProps();
    }

    /// <summary>Nakon potvrde vrijednosti u Properties tipkovnica opet ide u naredbeni redak (odgođeno: panel se može još graditi).</summary>
    private void ReturnFocusToCadCommandLine()
    {
        // Jedan odgođeni poziv nije dovoljan: izbornik se zatvara i panel se ponovno gradi POSLIJE, pa bi fokus ostao u svojstvima.
        // Zato se koristi isto kratko ponavljanje kao pri promjeni kartice.
        FocusCadCommandLineDeferred();
    }

    /// <summary>Izlazak iz polja svojstava (Tab, klik na crtež…): ako fokus nije prešao na drugo polje svojstava, vraća se u naredbeni redak.</summary>
    private void ReturnFocusIfLeftProperties()
    {
        if (Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(Content.XamlRoot) is DependencyObject focused)
        {
            for (var node = focused; node is not null; node = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(node))
            {
                if (ReferenceEquals(node, CadGeneralPropsPanel) || ReferenceEquals(node, CadDimScalePanel) || ReferenceEquals(node, CadDimPropsPanel))
                {
                    return;
                }
            }
        }

        ReturnFocusToCadCommandLine();
    }

    private void UpdateCadGeneralPropsEnabled()
    {
        foreach (var child in CadGeneralPropsPanel.Children)
        {
            if (child is Grid { Children.Count: > 1 } row && row.Children[1] is Control control)
            {
                control.IsEnabled = CadViewer.CanChangeLayer;
            }
        }
    }

    private void RebuildCadGeneralProps()
    {
        if (_buildingGeneralProps)
        {
            return;
        }

        _buildingGeneralProps = true;
        try
        {
            CadGeneralPropsPanel.Children.Clear();
            var rows = CadViewer.SelectionGeneralProperties;
            CadGeneralPropsPanel.Visibility = rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (rows.Count == 0)
            {
                return;
            }

            CadGeneralPropsPanel.Children.Add(new TextBlock
            {
                Text = "Općenito",
                FontSize = 12,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Margin = new Thickness(0, 4, 0, 2),
            });
            foreach (var row in rows)
            {
                CadGeneralPropsPanel.Children.Add(BuildGeneralPropRow(row));
            }

            UpdateCadGeneralPropsEnabled();
        }
        finally
        {
            _buildingGeneralProps = false;
        }
    }

    private Grid BuildGeneralPropRow(CadGeneralPropertyRow row)
    {
        var grid = new Grid { ColumnSpacing = 6 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var label = new TextBlock
        {
            Text = row.Label,
            FontSize = 11,
            Opacity = 0.75,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        ToolTipService.SetToolTip(label, row.Label);
        grid.Children.Add(label);

        void Commit(string text)
        {
            if (_buildingGeneralProps || string.Equals(text, row.Value, StringComparison.Ordinal) || text.Length == 0)
            {
                return;
            }

            if (CadViewer.SetSelectionGeneralProperty(row.Key, text) is not null)
            {
                RebuildCadGeneralProps(); // neispravno: natrag na stvarne vrijednosti (razlog je u naredbenom retku)
            }
        }

        if (row.Key is "COLOR" or "LINETYPE" or "LINEWEIGHT")
        {
            var rich = BuildRichGeneralCombo(row, Commit);
            Grid.SetColumn(rich, 1);
            grid.Children.Add(rich);
            return grid;
        }

        if (row.Options.Count == 0)
        {
            var box = new TextBox { Text = row.Value, PlaceholderText = row.Value.Length == 0 ? "različito" : string.Empty, FontSize = 12, MinHeight = 0, Padding = new Thickness(6, 3, 6, 3) };
            box.LostFocus += (_, _) =>
            {
                Commit(box.Text);
                ReturnFocusIfLeftProperties();
            };
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Windows.System.VirtualKey.Enter)
                {
                    Commit(box.Text);
                    e.Handled = true;
                    ReturnFocusToCadCommandLine();
                }
            };
            Grid.SetColumn(box, 1);
            grid.Children.Add(box);
            return grid;
        }

        var combo = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinHeight = 0,
            Padding = new Thickness(6, 3, 6, 3),
            FontSize = 12,
            IsEditable = row.Editable,
            PlaceholderText = row.Value.Length == 0 ? "različito" : string.Empty,
        };
        foreach (var option in row.Options)
        {
            combo.Items.Add(option);
        }

        if (row.Value.Length > 0)
        {
            if (!row.Options.Contains(row.Value))
            {
                combo.Items.Add(row.Value);
            }

            combo.SelectedItem = row.Value;
        }

        combo.SelectionChanged += (_, _) =>
        {
            if (!_buildingGeneralProps && combo.SelectedItem is string chosen)
            {
                Commit(chosen);
                ReturnFocusToCadCommandLine();
            }
        };
        if (row.Editable)
        {
            combo.KeyDown += (_, e) =>
            {
                if (e.Key == Windows.System.VirtualKey.Enter)
                {
                    Commit(combo.Text);
                    e.Handled = true;
                    ReturnFocusToCadCommandLine();
                }
            };
        }

        Grid.SetColumn(combo, 1);
        grid.Children.Add(combo);
        return grid;
    }

    private const string OtherTag = "\u0001other";

    private static readonly Dictionary<string, double[]> LinetypePreviews = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Dashed"] = [6, 3],
        ["Center"] = [12, 2, 2, 2],
        ["DashDot"] = [6, 2, 0.6, 2],
        ["Dot"] = [0.6, 2.4],
    };

    private static readonly string[] AciNames = ["", "crvena", "žuta", "zelena", "cijan", "plava", "ljubičasta", "bijela"];

    /// <summary>
    /// Izbornik boje, tipa linije i debljine kao u AutoCAD-u: boje s uzorkom (boje slojeva crteža + „Other …” za paletu od 256 boja),
    /// tipovi linije s crtežom linije i nazivom, debljine uz „Other …” za upis vlastite vrijednosti.
    /// </summary>
    private ComboBox BuildRichGeneralCombo(CadGeneralPropertyRow row, Action<string> commit)
    {
        var combo = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinHeight = 0,
            Padding = new Thickness(6, 3, 6, 3),
            FontSize = 12,
            PlaceholderText = row.Value.Length == 0 ? "različito" : string.Empty,
        };
        var values = new List<string>(row.Options);
        if (row.Value.Length > 0 && !values.Contains(row.Value))
        {
            values.Add(row.Value);
        }

        foreach (var value in values)
        {
            combo.Items.Add(new ComboBoxItem { Tag = value, Content = BuildGeneralOptionContent(row.Key, value) });
        }

        if (row.Key is "COLOR" or "LINEWEIGHT")
        {
            combo.Items.Add(new ComboBoxItem { Tag = OtherTag, Content = new TextBlock { Text = "Other ..." } });
        }

        if (row.Value.Length > 0)
        {
            combo.SelectedItem = combo.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals(i.Tag as string, row.Value, StringComparison.Ordinal));
        }

        combo.SelectionChanged += async (_, _) =>
        {
            if (_buildingGeneralProps || combo.SelectedItem is not ComboBoxItem { Tag: string tag })
            {
                return;
            }

            if (!string.Equals(tag, OtherTag, StringComparison.Ordinal))
            {
                commit(tag);
                ReturnFocusToCadCommandLine();
                return;
            }

            var picked = row.Key == "COLOR" ? await PickAciColorAsync() : await PickLineweightAsync();
            if (picked is null)
            {
                RebuildCadGeneralProps(); // odustajanje: natrag na stvarnu vrijednost
                return;
            }

            commit(picked);
            ReturnFocusToCadCommandLine();
        };
        return combo;
    }

    private static UIElement BuildGeneralOptionContent(string key, string value)
    {
        if (key == "COLOR" && int.TryParse(value, out var aci))
        {
            var rgb = CadAci.ToRgb(aci);
            var name = aci is >= 1 and <= 7 ? " (" + AciNames[aci] + ")" : string.Empty;
            return new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children =
                {
                    new Microsoft.UI.Xaml.Shapes.Rectangle
                    {
                        Width = 14,
                        Height = 14,
                        Stroke = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Gray),
                        StrokeThickness = 1,
                        Fill = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(255, (byte)((rgb >> 16) & 0xFF), (byte)((rgb >> 8) & 0xFF), (byte)(rgb & 0xFF))),
                    },
                    new TextBlock { Text = value + name, VerticalAlignment = VerticalAlignment.Center },
                },
            };
        }

        if (key == "LINETYPE" && !value.Equals("ByLayer", StringComparison.OrdinalIgnoreCase))
        {
            var line = new Microsoft.UI.Xaml.Shapes.Line
            {
                X1 = 0,
                X2 = 64,
                Y1 = 7,
                Y2 = 7,
                Width = 64,
                Height = 14,
                StrokeThickness = 1.5,
                Stroke = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorPrimaryBrush"],
            };
            if (LinetypePreviews.TryGetValue(value, out var dashes))
            {
                var pattern = new Microsoft.UI.Xaml.Media.DoubleCollection();
                foreach (var d in dashes)
                {
                    pattern.Add(d);
                }

                line.StrokeDashArray = pattern;
            }

            return new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children = { line, new TextBlock { Text = value, VerticalAlignment = VerticalAlignment.Center } },
            };
        }

        return new TextBlock { Text = value };
    }

    /// <summary>Paleta od 256 boja (ACI 1–255) u dijalogu; vraća odabrani indeks kao tekst ili <c>null</c> kad se odustane.</summary>
    private async Task<string?> PickAciColorAsync()
    {
        var selected = 0;
        var info = new TextBlock { Text = "Odaberite boju ili upišite indeks 1–255", FontSize = 12 };
        var input = new TextBox { PlaceholderText = "1–255", Width = 90, FontSize = 12 };
        var cells = new Dictionary<int, Border>();
        var palette = new Grid();
        for (var i = 0; i < 16; i++)
        {
            palette.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            palette.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        void Select(int index)
        {
            if (cells.TryGetValue(selected, out var previous))
            {
                previous.BorderBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
            }

            selected = index;
            if (cells.TryGetValue(index, out var current))
            {
                current.BorderBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White);
            }

            input.Text = index.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        for (var index = 1; index <= 255; index++)
        {
            var rgb = CadAci.ToRgb(index);
            var cell = new Border
            {
                Width = 20,
                Height = 20,
                Margin = new Thickness(1),
                BorderThickness = new Thickness(2),
                BorderBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
                Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(255, (byte)((rgb >> 16) & 0xFF), (byte)((rgb >> 8) & 0xFF), (byte)(rgb & 0xFF))),
            };
            var captured = index;
            ToolTipService.SetToolTip(cell, captured.ToString(System.Globalization.CultureInfo.InvariantCulture));
            cell.Tapped += (_, _) => Select(captured);
            Grid.SetColumn(cell, (index - 1) % 16);
            Grid.SetRow(cell, (index - 1) / 16);
            palette.Children.Add(cell);
            cells[index] = cell;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = "Boja objekta",
            PrimaryButtonText = "U redu",
            CloseButtonText = "Odustani",
            DefaultButton = ContentDialogButton.Primary,
            Content = new StackPanel { Spacing = 8, Children = { info, palette, input } },
        };
        var result = await dialog.ShowAsync();
        return result == ContentDialogResult.Primary
            && int.TryParse(input.Text.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var aci)
            && aci is >= 1 and <= 255
            ? aci.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : null;
    }

    /// <summary>Upis vlastite debljine linije (mm); vrijednost se zaokružuje na najbližu standardnu.</summary>
    private async Task<string?> PickLineweightAsync()
    {
        var input = new TextBox { PlaceholderText = "npr. 0.35", Header = "Debljina linije (mm, 0–2.11)", FontSize = 12 };
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = "Debljina linije",
            PrimaryButtonText = "U redu",
            CloseButtonText = "Odustani",
            DefaultButton = ContentDialogButton.Primary,
            Content = input,
        };
        var result = await dialog.ShowAsync();
        return result == ContentDialogResult.Primary && input.Text.Trim().Length > 0 ? input.Text.Trim() : null;
    }
}
