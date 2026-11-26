using Inostvor.Cad;
using Inostvor.ViewModels.Cad;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Inostvor.App.Controls;

/// <summary>
/// Prozor upravitelja slojeva (tablica: trenutni, naziv, On, Freeze, Lock, boja, tip linije, debljina, stil ispisa, Plot). Izgrađen u
/// kodu, bez XAML-a. Sve izmjene idu kroz <see cref="CadViewerViewModel"/> (jedan put prema modelu), a tablica se nakon svake
/// izmjene gradi iznova iz stvarnog stanja dokumenta, pa nikad ne prikazuje nešto što model nema.
/// </summary>
internal sealed class LayerManagerWindow : Window
{
    private const int GwlpHwndParent = -8;

    /// <summary>Širina redaka tablice u DIP-ovima (stupci + razmaci + rubovi) i dodatak za okvir prozora i klizač.</summary>
    private const int ContentWidthDip = 960;

    private static LayerManagerWindow? _instance;

#pragma warning disable SYSLIB1054 // LibraryImport traži unsafe blokove u projektu; ovdje su samo dva jednostavna poziva
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    private static extern nint SetWindowLongPtr(nint hWnd, int nIndex, nint dwNewLong);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    private static extern uint GetDpiForWindow(nint hWnd);
#pragma warning restore SYSLIB1054

    /// <summary>Čini <paramref name="child"/> vlasnikom-podređenim prozoru <paramref name="owner"/> (ostaje iznad njega, bez stavke na traci zadataka).</summary>
    internal static void SetOwner(Window child, Window owner)
        => _ = SetWindowLongPtr(WinRT.Interop.WindowNative.GetWindowHandle(child), GwlpHwndParent, WinRT.Interop.WindowNative.GetWindowHandle(owner));

    /// <summary>Faktor DPI-ja prozora (1,0 = 96 DPI).</summary>
    internal static double DpiScale(Window window)
        => Math.Max(1.0, GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(window)) / 96.0);

    private static string[] Linetypes => [.. Inostvor.Cad.CadEntityStyle.AvailableLinetypes];

    private static readonly int[] Lineweights = [-3, 0, 5, 9, 13, 15, 18, 20, 25, 30, 35, 40, 50, 53, 60, 70, 80, 90, 100, 106, 120, 140, 158, 200, 211];

    private static readonly int[] SwatchIndexes = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 30, 50, 70, 90, 110, 130, 150, 170, 190, 210, 230, 250, 251, 252, 253, 254, 255];

    private readonly CadViewerViewModel _vm;
    private readonly StackPanel _rows = new();
    private readonly TextBlock _status = new() { Margin = new Thickness(8, 4, 8, 4), TextWrapping = TextWrapping.Wrap };
    private string? _selected;
    private bool _building;

    private LayerManagerWindow(CadViewerViewModel vm)
    {
        _vm = vm;
        Title = "Upravitelj slojeva";

        var newButton = new Button { Content = "Novi sloj" };
        newButton.Click += (_, _) => Report(_vm.NewLayer());
        var deleteButton = new Button { Content = "Obriši" };
        deleteButton.Click += (_, _) => Report(_selected is null ? "Odaberite sloj." : _vm.DeleteLayer(_selected));
        var currentButton = new Button { Content = "Postavi trenutnim" };
        currentButton.Click += (_, _) => Report(_selected is null ? "Odaberite sloj." : _vm.MakeLayerCurrent(_selected));
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(8) };
        bar.Children.Add(newButton);
        bar.Children.Add(deleteButton);
        bar.Children.Add(currentButton);

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(bar, 0);
        var header = BuildRow(null);
        Grid.SetRow(header, 1);
        var scroll = new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(scroll, 2);
        Grid.SetRow(_status, 3);
        root.Children.Add(bar);
        root.Children.Add(header);
        root.Children.Add(scroll);
        root.Children.Add(_status);
        Content = root;

        Closed += (_, _) => _instance = null;
        _vm.PropertyChanged += OnViewModelChanged;
        Closed += (_, _) => _vm.PropertyChanged -= OnViewModelChanged;
        Rebuild();
    }

    /// <summary>
    /// Otvara (ili dovodi u prvi plan) jedini prozor upravitelja slojeva. Prozor je u vlasništvu glavnog prozora: ostaje iznad
    /// crteža, nema vlastitu stavku na traci zadataka i skriva se/zatvara zajedno s aplikacijom. Širok je taman da se vide svi stupci.
    /// </summary>
    public static void ShowFor(CadViewerViewModel vm, Window owner, Action? onClosed = null)
    {
        ArgumentNullException.ThrowIfNull(vm);
        ArgumentNullException.ThrowIfNull(owner);
        if (_instance is null)
        {
            var window = new LayerManagerWindow(vm);
            _instance = window;
            if (onClosed is not null)
            {
                window.Closed += (_, _) => onClosed();
            }

            var ownerHandle = WinRT.Interop.WindowNative.GetWindowHandle(owner);
            var handle = WinRT.Interop.WindowNative.GetWindowHandle(window);
            _ = SetWindowLongPtr(handle, GwlpHwndParent, ownerHandle);

            var scale = Math.Max(1.0, GetDpiForWindow(handle) / 96.0);
            window.AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(ContentWidthDip * scale), (int)(420 * scale)));
            window.AppWindow.Move(new Windows.Graphics.PointInt32(
                owner.AppWindow.Position.X + (int)(60 * scale), owner.AppWindow.Position.Y + (int)(130 * scale)));
        }

        _instance.Activate();
    }

    private void OnViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(CadViewerViewModel.ActiveLayerName) or nameof(CadViewerViewModel.HasDocument))
        {
            Rebuild();
        }
    }

    private void Report(string? problem)
    {
        _status.Text = problem ?? string.Empty;
        Rebuild();
    }

    private void Rebuild()
    {
        if (_building)
        {
            return;
        }

        _building = true;
        try
        {
            _rows.Children.Clear();
            foreach (var layer in _vm.LayerModels)
            {
                _rows.Children.Add(BuildRow(layer));
            }
        }
        finally
        {
            _building = false;
        }
    }

    private static Grid NewRowGrid()
    {
        var grid = new Grid { ColumnSpacing = 6, Padding = new Thickness(8, 2, 8, 2) };
        foreach (var width in new[] { 28, 200, 44, 56, 44, 90, 130, 110, 100, 44 })
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
        }

        return grid;
    }

    private static void Put(Grid grid, UIElement element, int column)
    {
        Grid.SetColumn((FrameworkElement)element, column);
        grid.Children.Add(element);
    }

    private Grid BuildRow(CadLayer? layer)
    {
        var grid = NewRowGrid();
        if (layer is null)
        {
            string[] titles = ["", "Naziv", "On", "Freeze", "Lock", "Boja", "Tip linije", "Debljina", "Stil ispisa", "Plot"];
            for (var i = 0; i < titles.Length; i++)
            {
                Put(grid, new TextBlock { Text = titles[i], FontWeight = Microsoft.UI.Text.FontWeights.SemiBold }, i);
            }

            return grid;
        }

        var isCurrent = string.Equals(layer.Name, _vm.ActiveLayerName, StringComparison.OrdinalIgnoreCase);
        var isSelected = string.Equals(layer.Name, _selected, StringComparison.OrdinalIgnoreCase);
        if (isSelected)
        {
            grid.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(48, 128, 128, 128));
        }

        var mark = new Button { Content = isCurrent ? "✔" : string.Empty, Padding = new Thickness(0), MinWidth = 0, MinHeight = 0, Width = 24, Height = 24 };
        mark.Click += (_, _) =>
        {
            _selected = layer.Name;
            Rebuild();
        };
        Put(grid, mark, 0);

        var name = new TextBox { Text = layer.Name, MinHeight = 0, Padding = new Thickness(4, 2, 4, 2) };
        name.GotFocus += (_, _) => _selected = layer.Name;
        name.LostFocus += (_, _) =>
        {
            if (!_building && !string.Equals(name.Text, layer.Name, StringComparison.Ordinal))
            {
                Report(_vm.RenameLayer(layer.Name, name.Text));
            }
        };
        Put(grid, name, 1);

        Put(grid, Check(layer.Visible, v => Update(layer with { Visible = v })), 2);
        Put(grid, Check(layer.Frozen, v => Update(layer with { Frozen = v })), 3);
        Put(grid, Check(layer.Locked, v => Update(layer with { Locked = v })), 4);
        Put(grid, ColorButton(layer), 5);
        Put(grid, LinetypeBox(layer), 6);
        Put(grid, LineweightBox(layer), 7);
        Put(grid, new TextBlock { Text = layer.PlotStyle, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7 }, 8);
        Put(grid, Check(layer.Plot, v => Update(layer with { Plot = v })), 9);
        return grid;
    }

    private void Update(CadLayer updated)
    {
        if (!_building)
        {
            Report(_vm.SetLayer(updated));
        }
    }

    private static CheckBox Check(bool value, Action<bool> changed)
    {
        var box = new CheckBox { IsChecked = value, MinWidth = 0, Padding = new Thickness(0) };
        box.Click += (_, _) => changed(box.IsChecked == true);
        return box;
    }

    private static Windows.UI.Color Swatch(int index)
    {
        var rgb = CadAci.ToRgb(index);
        return Windows.UI.Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }

    private Button ColorButton(CadLayer layer)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        content.Children.Add(new Border
        {
            Width = 14,
            Height = 14,
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Microsoft.UI.Colors.Gray),
            Background = new SolidColorBrush(Swatch(layer.ColorIndex)),
        });
        content.Children.Add(new TextBlock { Text = layer.ColorIndex.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        var button = new Button { Content = content, Padding = new Thickness(4, 2, 4, 2), MinHeight = 0 };

        var palette = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, MaximumRowsOrColumns = 9, ItemWidth = 26, ItemHeight = 26 };
        var flyout = new Flyout();
        foreach (var index in SwatchIndexes)
        {
            var pick = new Button { Width = 22, Height = 22, Padding = new Thickness(0), MinHeight = 0, MinWidth = 0, Background = new SolidColorBrush(Swatch(index)) };
            ToolTipService.SetToolTip(pick, index.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var chosen = index;
            pick.Click += (_, _) =>
            {
                flyout.Hide();
                Update(layer with { ColorIndex = chosen });
            };
            palette.Children.Add(pick);
        }

        var entry = new TextBox { PlaceholderText = "ACI 1–255", Width = 110 };
        var apply = new Button { Content = "OK" };
        apply.Click += (_, _) =>
        {
            if (int.TryParse(entry.Text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var value) && value is >= 1 and <= 255)
            {
                flyout.Hide();
                Update(layer with { ColorIndex = value });
            }
            else
            {
                _status.Text = "Boja mora biti ACI indeks 1–255.";
            }
        };
        var entryRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 8, 0, 0) };
        entryRow.Children.Add(entry);
        entryRow.Children.Add(apply);
        var holder = new StackPanel();
        holder.Children.Add(palette);
        holder.Children.Add(entryRow);
        flyout.Content = holder;
        button.Flyout = flyout;
        return button;
    }

    private ComboBox LinetypeBox(CadLayer layer)
    {
        var box = new ComboBox { MinHeight = 0, Padding = new Thickness(4, 2, 4, 2), Width = 126 };
        var items = new List<string>(Linetypes);
        if (!items.Contains(layer.Linetype, StringComparer.OrdinalIgnoreCase))
        {
            items.Add(layer.Linetype); // tip linije iz datoteke koji nije na popisu ostaje vidljiv
        }

        foreach (var item in items)
        {
            box.Items.Add(item);
        }

        box.SelectedItem = items.First(i => string.Equals(i, layer.Linetype, StringComparison.OrdinalIgnoreCase));
        box.SelectionChanged += (_, _) =>
        {
            if (!_building && box.SelectedItem is string chosen && !string.Equals(chosen, layer.Linetype, StringComparison.Ordinal))
            {
                Update(layer with { Linetype = chosen });
            }
        };
        return box;
    }

    private ComboBox LineweightBox(CadLayer layer)
    {
        var box = new ComboBox { MinHeight = 0, Padding = new Thickness(4, 2, 4, 2), Width = 106 };
        var values = new List<int>(Lineweights);
        if (!values.Contains(layer.LineweightHundredths))
        {
            values.Add(layer.LineweightHundredths);
        }

        foreach (var value in values)
        {
            box.Items.Add(LineweightText(value));
        }

        box.SelectedIndex = values.IndexOf(layer.LineweightHundredths);
        box.SelectionChanged += (_, _) =>
        {
            if (!_building && box.SelectedIndex >= 0 && values[box.SelectedIndex] != layer.LineweightHundredths)
            {
                Update(layer with { LineweightHundredths = values[box.SelectedIndex] });
            }
        };
        return box;
    }

    internal static string LineweightText(int hundredths) => hundredths switch
    {
        -3 => "Default",
        -2 => "ByBlock",
        -1 => "ByLayer",
        _ => (hundredths / 100.0).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " mm",
    };
}
