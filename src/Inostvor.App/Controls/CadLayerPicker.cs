using Inostvor.Cad;
using Inostvor.ViewModels.Cad;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;

namespace Inostvor.App.Controls;

/// <summary>
/// Izbornik slojeva trake Object Properties (kao AutoCAD): u zatvorenom stanju trenutni sloj sa žaruljicom (uključen/isključen), suncem
/// ili pahuljicom (odmrznut/zamrznut), lokotom, bojom i nazivom; otvoren popis ima iste ikone za svaki sloj. Klik na ikonu mijenja stanje
/// sloja, klik na naziv postavlja sloj trenutnim. Ikone su vektorske stalne veličine koje samo mijenjaju boju: žaruljica žuta/svijetloplava,
/// sunce žuto, pahuljica plava, lokot crven kad je zaključan. Trenutni sloj se ne može zamrznuti (ikona je onemogućena).
/// </summary>
internal sealed class CadLayerPicker
{
    private const string BulbPath = "M10,2.5 A5,5 0 0 1 13.5,11 C12.7,11.8 12.5,12.5 12.5,13.5 H7.5 C7.5,12.5 7.3,11.8 6.5,11 A5,5 0 0 1 10,2.5 Z M8,16 H12 M8.8,18.2 H11.2";
    private const string SunPath = "M10,6.5 A3.5,3.5 0 1 0 10,13.5 A3.5,3.5 0 1 0 10,6.5 M10,1.5 V4 M10,16 V18.5 M1.5,10 H4 M16,10 H18.5 M4,4 L5.8,5.8 M14.2,14.2 L16,16 M16,4 L14.2,5.8 M5.8,14.2 L4,16";
    private const string SnowflakePath = "M10,1.5 V18.5 M2.6,5.8 L17.4,14.2 M2.6,14.2 L17.4,5.8 M7.8,3.4 L10,5.4 L12.2,3.4 M7.8,16.6 L10,14.6 L12.2,16.6";
    private const string LockedPath = "M5,9 H15 V17.5 H5 Z M7,9 V6.5 A3,3 0 0 1 13,6.5 V9";
    private const string UnlockedPath = "M5,9 H15 V17.5 H5 Z M7,9 V6.5 A3,3 0 0 1 13,6.5";

    private static readonly Windows.UI.Color Yellow = Windows.UI.Color.FromArgb(255, 255, 196, 0);
    private static readonly Windows.UI.Color LightBlue = Windows.UI.Color.FromArgb(255, 127, 178, 229);
    private static readonly Windows.UI.Color Blue = Windows.UI.Color.FromArgb(255, 58, 150, 255);
    private static readonly Windows.UI.Color Red = Windows.UI.Color.FromArgb(255, 229, 57, 53);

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
        Root.Tapped += (_, _) => _flyout.ShowAt(Root); // klik bilo gdje u izborniku (osim na prekidačima) i strelica otvaraju popis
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
            BulbPath, layer.Visible ? Yellow : LightBlue, layer.Visible,
            layer.Visible ? "Uključen — klik isključuje (Off)" : "Isključen — klik uključuje (On)",
            () => Change(layer with { Visible = !layer.Visible }), enabled: true);
        var freeze = layer.Frozen
            ? IconButton(SnowflakePath, Blue, true, "Zamrznut (Freeze) — klik odmrzava (Thaw)", () => Change(layer with { Frozen = false }), enabled: true)
            : IconButton(
                SunPath, Yellow, true,
                isCurrent ? "Odmrznut (Thaw). Trenutni sloj se ne može zamrznuti." : "Odmrznut (Thaw) — klik zamrzava (Freeze)",
                () => Change(layer with { Frozen = true }), enabled: !isCurrent);
        var rgb = CadAci.ToRgb(layer.ColorIndex);
        var padlock = IconButton(
            layer.Locked ? LockedPath : UnlockedPath, layer.Locked ? Red : null, layer.Locked,
            layer.Locked ? "Zaključan — klik otključava (Unlock)" : "Otključan — klik zaključava (Lock)",
            () => Change(layer with { Locked = !layer.Locked }), enabled: true);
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

            // Zatvoreni izbornik: klik na naziv se propušta do Root-a, koji otvara popis (kao cijeli ComboBox).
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
            Place(grid, chevron, 5); // klik prolazi do Root-a koji otvara popis
        }

        return grid;
    }

    private static void Place(Grid grid, UIElement element, int column)
    {
        Grid.SetColumn((FrameworkElement)element, column);
        grid.Children.Add(element);
    }

    private static SolidColorBrush Rgb(byte r, byte g, byte b) => new(Windows.UI.Color.FromArgb(255, r, g, b));

    /// <summary>Vektorska ikona stalne veličine (bez rasta pri uključenju): mijenja se samo boja crte.</summary>
    private static Viewbox VectorIcon(string pathData, Windows.UI.Color? color, bool active)
    {
        var path = new Microsoft.UI.Xaml.Shapes.Path
        {
            Data = (Microsoft.UI.Xaml.Media.Geometry)XamlBindingHelper.ConvertValue(typeof(Microsoft.UI.Xaml.Media.Geometry), pathData),
            Stroke = color is { } c ? new SolidColorBrush(c) : OptionsDialog.ThemeBrush("TextFillColorPrimaryBrush"),
            StrokeThickness = 1.7,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
        };
        var canvas = new Canvas { Width = 20, Height = 20 };
        canvas.Children.Add(path);
        return new Viewbox { Width = 16, Height = 16, Child = canvas, Opacity = active ? 1.0 : 0.55 };
    }

    private static Button IconButton(string pathData, Windows.UI.Color? color, bool active, string tip, Action click, bool enabled)
    {
        var button = new Button
        {
            Padding = new Thickness(5, 3, 5, 3),
            MinWidth = 0,
            MinHeight = 0,
            BorderThickness = new Thickness(0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            IsTabStop = false,
            VerticalAlignment = VerticalAlignment.Center,
            Content = VectorIcon(pathData, color, active),
            IsEnabled = enabled,
        };
        ToolTipService.SetToolTip(button, tip);
        button.Click += (_, _) => click();
        button.Tapped += (_, e) => e.Handled = true; // prekidač ne otvara popis: klik na ikonu samo mijenja stanje sloja
        return button;
    }

    private void Change(CadLayer updated)
    {
        _report(_vm.SetLayer(updated));
        Refresh();
    }
}
