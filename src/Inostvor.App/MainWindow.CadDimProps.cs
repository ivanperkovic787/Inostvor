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

    private void InitializeCadDimProps()
    {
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
        foreach (var child in CadDimPropsPanel.Children)
        {
            if (child is Grid { Children.Count: > 1 } row && row.Children[1] is TextBox box)
            {
                box.IsEnabled = CadViewer.CanChangeLayer;
            }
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
            var rows = CadViewer.SelectionDimProperties;
            CadDimPropsPanel.Visibility = rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (rows.Count == 0)
            {
                return;
            }

            CadDimPropsPanel.Children.Add(new TextBlock
            {
                Text = "Kota (vrijednosti ove kote)",
                FontSize = 12,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Margin = new Thickness(0, 4, 0, 2),
            });
            foreach (var row in rows)
            {
                CadDimPropsPanel.Children.Add(BuildDimPropRow(row));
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
        var box = new TextBox
        {
            Text = row.Value,
            PlaceholderText = row.Value.Length == 0 ? "različito" : string.Empty,
            FontSize = 12,
            MinHeight = 0,
            Padding = new Thickness(6, 3, 6, 3),
            IsEnabled = CadViewer.CanChangeLayer,
        };
        Grid.SetColumn(box, 1);
        grid.Children.Add(label);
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

        box.LostFocus += (_, _) => Commit();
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
