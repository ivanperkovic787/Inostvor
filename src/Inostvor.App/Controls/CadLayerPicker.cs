using Inostvor.Cad;
using Inostvor.ViewModels.Cad;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Inostvor.App.Controls;

/// <summary>
/// Izbornik slojeva trake Object Properties (kao AutoCAD): u zatvorenom stanju trenutni sloj sa žaruljicom (uključen/isključen), suncem
/// ili pahuljicom (odmrznut/zamrznut), lokotom, bojom i nazivom; otvoren popis ima iste ikone za svaki sloj. Klik na ikonu mijenja stanje
/// sloja, klik na naziv postavlja sloj trenutnim. Vlastiti popis (Flyout) umjesto ComboBox-a jer ikone moraju biti zasebni gumbi.
/// </summary>
internal sealed class CadLayerPicker
{
    private readonly CadViewerViewModel _vm;
    private readonly Action _focusBack;
    private readonly Action<string?> _report;
    private readonly Flyout _flyout = new();
    private readonly StackPanel _rows = new();

    /// <summary>Korijenski element koji se umeće u traku (Border je zapečaćen pa se ne nasljeđuje).</summary>
    public Border Root { get; } = new();

    public CadLayerPicker(CadViewerViewModel vm, Action focusBack, Action<string?> report)
    {
        _vm = vm;
        _focusBack = focusBack;
        _report = report;
        Root.Width = 190;
        Root.MinHeight = 30;
        Root.Padding = new Thickness(2, 0, 2, 0);
        Root.BorderThickness = new Thickness(1);
        Root.CornerRadius = new CornerRadius(4);
        Root.BorderBrush = OptionsDialog.ThemeBrush("ControlStrokeColorDefaultBrush");
        Root.Background = OptionsDialog.ThemeBrush("ControlFillColorDefaultBrush");
        _flyout.Content = new ScrollViewer { MaxHeight = 340, MinWidth = 300, Content = _rows };
        _flyout.Opened += (_, _) => _vm.BeginLayerSession();
        _flyout.Closed += (_, _) =>
        {
            _vm.EndLayerSession();
            _focusBack();
        };
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(CadViewerViewModel.ActiveLayer) or nameof(CadViewerViewModel.ActiveLayerName)
                or nameof(CadViewerViewModel.Layers) or nameof(CadViewerViewModel.HasLayers) or nameof(CadViewerViewModel.HasDocument))
            {
                Refresh();
            }
        };
        Refresh();
    }

    private void Refresh()
    {
        var current = _vm.ActiveLayer;
        Root.Child = current is null ? new TextBlock { Text = string.Empty, Margin = new Thickness(8, 5, 8, 5) } : BuildRow(current, inList: false);
        Root.IsHitTestVisible = current is not null;
        _rows.Children.Clear();
        foreach (var layer in _vm.LayerModels)
        {
            _rows.Children.Add(BuildRow(layer, inList: true));
        }
    }

    private Grid BuildRow(CadLayer layer, bool inList)
    {
        var grid = new Grid { ColumnSpacing = 2, Padding = new Thickness(2, 1, 2, 1), MinHeight = 28 };
        for (var i = 0; i < 4; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }

        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (!inList)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }

        var isCurrent = string.Equals(layer.Name, _vm.ActiveLayerName, StringComparison.Ordinal);
        if (inList && isCurrent)
        {
            grid.Background = OptionsDialog.ThemeBrush("SubtleFillColorSecondaryBrush");
        }

        var bulb = IconButton(
            "", layer.Visible, null, layer.Visible ? "Uključen — klik isključuje (Off)" : "Isključen — klik uključuje (On)",
            () => Change(layer with { Visible = !layer.Visible }));
        var freeze = layer.Frozen
            ? IconButton("", true, null, "Zamrznut (Freeze) — klik odmrzava (Thaw)", () => Change(layer with { Frozen = false }))
            : IconButton("", true, null, "Odmrznut (Thaw) — klik zamrzava (Freeze)", () => Change(layer with { Frozen = true }));
        var rgb = CadAci.ToRgb(layer.ColorIndex);
        var padlock = IconButton(
            layer.Locked ? "" : "", layer.Locked, null, layer.Locked ? "Zaključan — klik otključava (Unlock)" : "Otključan — klik zaključava (Lock)",
            () => Change(layer with { Locked = !layer.Locked }));
        var swatch = new Border
        {
            Width = 14,
            Height = 14,
            Margin = new Thickness(6, 0, 4, 0),
            VerticalAlignment = VerticalAlignment.Center,
            BorderThickness = new Thickness(1),
            BorderBrush = OptionsDialog.ThemeBrush("TextFillColorSecondaryBrush"),
            Background = Rgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb),
        };
        var name = new Border
        {
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            Padding = new Thickness(2, 3, 8, 3),
            Child = new TextBlock { Text = layer.Name, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis },
        };
        name.Tapped += (_, _) =>
        {
            if (inList)
            {
                _report(_vm.MakeLayerCurrent(layer.Name));
                _flyout.Hide();
            }
            else
            {
                _flyout.ShowAt(Root);
            }
        };

        Place(grid, bulb, 0);
        Place(grid, freeze, 1);
        Place(grid, padlock, 2);
        Place(grid, swatch, 3);
        Place(grid, name, 4);
        if (!inList)
        {
            var chevron = new Border
            {
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                Padding = new Thickness(6, 0, 6, 0),
                Child = new FontIcon { Glyph = "", FontSize = 10, VerticalAlignment = VerticalAlignment.Center },
            };
            chevron.Tapped += (_, _) => _flyout.ShowAt(Root);
            Place(grid, chevron, 5);
        }

        return grid;
    }

    private static void Place(Grid grid, UIElement element, int column)
    {
        Grid.SetColumn((FrameworkElement)element, column);
        grid.Children.Add(element);
    }

    private static SolidColorBrush Rgb(byte r, byte g, byte b) => new(Windows.UI.Color.FromArgb(255, r, g, b));

    private static Button IconButton(string glyph, bool active, Brush? tint, string tip, Action click)
    {
        var icon = new FontIcon
        {
            Glyph = glyph,
            FontSize = active ? 15 : 13,
            FontWeight = Microsoft.UI.Text.FontWeights.ExtraBold,
            Opacity = active ? 1.0 : 0.35,
        };
        if (tint is not null && active)
        {
            icon.Foreground = tint;
        }

        var button = new Button
        {
            Padding = new Thickness(5, 3, 5, 3),
            MinWidth = 0,
            MinHeight = 0,
            BorderThickness = new Thickness(0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            IsTabStop = false,
            VerticalAlignment = VerticalAlignment.Center,
            Content = icon,
        };
        ToolTipService.SetToolTip(button, tip);
        button.Click += (_, _) => click();
        return button;
    }

    private void Change(CadLayer updated)
    {
        _report(_vm.SetLayer(updated));
        Refresh();
    }
}
