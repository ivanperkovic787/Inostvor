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
        DispatcherQueue.TryEnqueue(() =>
        {
            if (ViewModel.IsCadMode && CadViewer.CanInquire)
            {
                CadCommandInput.Focus(FocusState.Programmatic);
            }
        });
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

        if (row.Options.Count == 0)
        {
            var box = new TextBox { Text = row.Value, PlaceholderText = row.Value.Length == 0 ? "različito" : string.Empty, FontSize = 12, MinHeight = 0, Padding = new Thickness(6, 3, 6, 3) };
            box.LostFocus += (_, _) => Commit(box.Text);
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
}
