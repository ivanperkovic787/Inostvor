using Inostvor.ViewModels.Cad;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Inostvor.App;

/// <summary>
/// Svojstva odabranih kota u Properties (DIMSCALE, DIMLFAC, visina teksta, …). Kota nosi vlastitu kopiju stila pa se svako polje mijenja
/// samo na odabranim kotama (jedan korak Undo-a). Polje s različitim vrijednostima je prazno. Enter ili napuštanje polja primjenjuje
/// unos; neispravan unos vraća prikaz na stvarne vrijednosti, a razlog je u naredbenom retku.
/// </summary>
public sealed partial class MainWindow
{
    private bool _buildingDimProps;

    // Grupe svojstava kote su zadano zatvorene; otvorene grupe se pamte dok se panel ponovno gradi (promjena odabira, vrijednosti).
    private readonly HashSet<string> _expandedDimGroups = new(StringComparer.Ordinal);

    private Button BuildDimGroupHeader(string group, StackPanel container)
    {
        var sign = new TextBlock { Text = container.Visibility == Visibility.Visible ? "−" : "+", FontSize = 13, Width = 16, VerticalAlignment = VerticalAlignment.Center };
        var header = new Button
        {
            Padding = new Thickness(0, 2, 0, 2),
            MinHeight = 0,
            MinWidth = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
            Margin = new Thickness(0, 6, 0, 0),
            AllowFocusOnInteraction = false,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    sign,
                    new TextBlock { Text = group, FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center },
                },
            },
        };
        header.Click += (_, _) =>
        {
            var open = container.Visibility != Visibility.Visible;
            container.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            sign.Text = open ? "−" : "+";
            _ = open ? _expandedDimGroups.Add(group) : _expandedDimGroups.Remove(group);
            ReturnFocusToCadCommandLine();
        };
        return header;
    }

    private void InitializeCadDimProps()
    {
        // Esc u bilo kojem polju svojstava (izbornik, tekst) vraća tipkovnicu u naredbeni redak; Esc se i dalje obrađuje kao prije.
        foreach (var panel in new StackPanel[] { CadGeneralPropsPanel, CadDimScalePanel, CadDimPropsPanel })
        {
            panel.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Windows.System.VirtualKey.Escape)
                {
                    ReturnFocusToCadCommandLine();
                }
            };
        }

        CadViewer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CadViewer.SelectionDimProperties))
            {
                RebuildCadDimProps();
            }
            else if (e.PropertyName == nameof(CadViewer.CanChangeLayer))
            {
                UpdateCadDimPropsEnabled(); // omogućenost se mijenja i bez promjene vrijednosti (odabir, kraj naredbe)
            }
        };
        RebuildCadDimProps();
    }

    private void UpdateCadDimPropsEnabled()
    {
        foreach (var scaleRow in CadDimScalePanel.Children)
        {
            SetDimRowEnabled(scaleRow);
        }

        foreach (var child in CadDimPropsPanel.Children)
        {
            if (child is StackPanel group)
            {
                foreach (var inner in group.Children)
                {
                    SetDimRowEnabled(inner);
                }
            }
            else
            {
                SetDimRowEnabled(child);
            }
        }
    }

    private void SetDimRowEnabled(UIElement child)
    {
        if (child is Grid { Children.Count: > 1 } row && row.Children[1] is Control control && control.Tag is not "readonly")
        {
            control.IsEnabled = CadViewer.CanChangeLayer;
        }
    }

    private void RebuildCadDimProps()
    {
        if (_buildingDimProps)
        {
            return;
        }

        _buildingDimProps = true;
        try
        {
            CadDimPropsPanel.Children.Clear();
            CadDimScalePanel.Children.Clear();
            var rows = CadViewer.SelectionDimProperties;
            CadDimPropsPanel.Visibility = rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            CadDimScalePanel.Visibility = rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (rows.Count == 0)
            {
                return;
            }

            CadDimPropsPanel.Children.Add(new TextBlock
            {
                Text = rows[0].Key.StartsWith("TXT_", StringComparison.Ordinal) ? "Tekst" : "Kota (vrijednosti ove kote)",
                FontSize = 12,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Margin = new Thickness(0, 4, 0, 2),
            });
            var group = string.Empty;
            StackPanel? container = null;
            foreach (var row in rows)
            {
                if (string.Equals(row.Group, "Mjerilo", StringComparison.Ordinal))
                {
                    CadDimScalePanel.Children.Add(BuildDimPropRow(row)); // DIMSCALE i DIMLFAC: odmah ispod Stila kote, bez sklopive grupe
                    continue;
                }

                if (row.Group.Length > 0 && !string.Equals(row.Group, group, StringComparison.Ordinal))
                {
                    group = row.Group;
                    container = new StackPanel { Visibility = _expandedDimGroups.Contains(group) ? Visibility.Visible : Visibility.Collapsed };
                    CadDimPropsPanel.Children.Add(BuildDimGroupHeader(group, container));
                    CadDimPropsPanel.Children.Add(container);
                }

                if (container is not null)
                {
                    container.Children.Add(BuildDimPropRow(row));
                }
                else
                {
                    CadDimPropsPanel.Children.Add(BuildDimPropRow(row));
                }
            }

            UpdateCadDimPropsEnabled();
        }
        finally
        {
            _buildingDimProps = false;
        }
    }

    private Grid BuildDimPropRow(CadDimPropertyRow row)
    {
        var grid = new Grid { ColumnSpacing = 6 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(112) });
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

        if (row.ReadOnly)
        {
            var value = new TextBlock
            {
                Text = row.IsMixed ? "različito" : row.Value,
                FontSize = 12,
                Opacity = 0.9,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Tag = "readonly",
            };
            Grid.SetColumn(value, 1);
            grid.Children.Add(value);
            return grid;
        }

        if (row.Options.Count > 0)
        {
            var combo = new ComboBox
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                MinHeight = 0,
                Padding = new Thickness(6, 3, 6, 3),
                FontSize = 12,
                PlaceholderText = row.IsMixed ? "različito" : string.Empty,
                IsEnabled = CadViewer.CanChangeLayer,
            };
            var arrowRow = row.Key == "DIMBLK" && row.Options.Count == Controls.DimArrowPreview.Names.Length;
            for (var i = 0; i < row.Options.Count; i++)
            {
                combo.Items.Add(arrowRow
                    ? new ComboBoxItem { Tag = row.Options[i], Content = Controls.DimArrowPreview.Build(i, Controls.DimArrowPreview.Names[i]) }
                    : row.Options[i]);
            }

            if (!row.IsMixed && row.Options.Contains(row.Value))
            {
                combo.SelectedItem = arrowRow
                    ? combo.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals(i.Tag as string, row.Value, StringComparison.Ordinal))
                    : row.Value;
            }

            combo.SelectionChanged += (_, _) =>
            {
                var chosen = combo.SelectedItem switch
                {
                    string text => text,
                    ComboBoxItem { Tag: string tag } => tag,
                    _ => null,
                };
                if (_buildingDimProps || chosen is null)
                {
                    return;
                }

                _ = CadViewer.SetSelectionDimProperty(row.Key, chosen);
                ReturnFocusToCadCommandLine();
            };
            Grid.SetColumn(combo, 1);
            grid.Children.Add(combo);
            return grid;
        }

        var box = new TextBox
        {
            Text = row.Value,
            PlaceholderText = row.IsMixed ? "različito" : string.Empty,
            FontSize = 12,
            MinHeight = 0,
            Padding = new Thickness(6, 3, 6, 3),
            IsEnabled = CadViewer.CanChangeLayer,
        };
        Grid.SetColumn(box, 1);
        grid.Children.Add(box);

        void Commit()
        {
            if (_buildingDimProps || string.Equals(box.Text, row.Value, StringComparison.Ordinal))
            {
                return;
            }

            var problem = CadViewer.SetSelectionDimProperty(row.Key, box.Text);
            if (problem is not null)
            {
                box.Text = row.Value; // neispravno: natrag na stvarnu vrijednost (razlog je u naredbenom retku)
            }
        }

        box.LostFocus += (_, _) =>
        {
            Commit();
            ReturnFocusIfLeftProperties();
        };
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                Commit();
                e.Handled = true;
                ReturnFocusToCadCommandLine();
            }
        };
        return grid;
    }
}
