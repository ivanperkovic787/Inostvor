using System.Globalization;
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering.Plot;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;

namespace Inostvor.App.Controls;

/// <summary>
/// PLOT: jedan dijalog ispisa za cijeli Inostvor (AutoCAD-ov „Plot"). Modul daje <see cref="PlotSource"/>; opcije koje modul ne nudi
/// (npr. Limits bez spremljenog pogleda, debljine linija) su onemogućene. Izlaz je PDF ili pisač; pregled se crta istim rendererom.
/// </summary>
internal sealed class PlotDialog
{
    private static readonly string[] AreaNames = ["Display — trenutni prikaz", "Extents — cijeli crtež", "Limits — zadnji spremljeni pogled", "Window — prozor (koordinate)"];
    private static readonly string[] StyleNames = ["Boje objekata", "Crno-bijelo", "Sivi tonovi"];

    private readonly PlotSource _source;
    private readonly PlotSettings _settings;
    private readonly nint _hwnd;
    private bool _loading = true;

    private readonly ComboBox _destination = new();
    private readonly ComboBox _printer = new();
    private readonly TextBox _copies = Box();
    private readonly ComboBox _paper = new();
    private readonly ComboBox _orientation = new();
    private readonly CheckBox _upsideDown = new() { Content = "Okrenuto naopako (upside down)" };
    private readonly ComboBox _units = new();
    private readonly ComboBox _area = new();
    private readonly TextBox _wx1 = Box();
    private readonly TextBox _wy1 = Box();
    private readonly TextBox _wx2 = Box();
    private readonly TextBox _wy2 = Box();
    private readonly Button _wCurrent = new() { Content = "Trenutni prikaz", Padding = new Thickness(8, 2, 8, 2) };
    private readonly CheckBox _fit = new() { Content = "Uklopi u papir (Fit to paper)" };
    private readonly TextBox _scalePaper = Box();
    private readonly TextBox _scaleDrawing = Box();
    private readonly TextBlock _scaleUnit = new() { VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 };
    private readonly CheckBox _center = new() { Content = "Centriraj ispis (Center the plot)" };
    private readonly TextBox _offX = Box();
    private readonly TextBox _offY = Box();
    private readonly CheckBox _usePlotStyles = new() { Content = "Ispis sa stilovima ispisa (plot styles)" };
    private readonly ComboBox _styleMode = new();
    private readonly CheckBox _lineweights = new() { Content = "Ispis debljina linija (lineweights)" };
    private readonly TextBox _defaultWeight = Box();
    private readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly Image _preview = new() { Stretch = Stretch.Uniform };
    private ContentDialog? _dialog;
    private int _refreshToken;

    private PlotDialog(PlotSource source, PlotSettings settings, nint hwnd)
    {
        _source = source;
        _settings = settings;
        _hwnd = hwnd;
    }

    public static async Task ShowAsync(XamlRoot xamlRoot, PlotSource source, PlotSettings settings, nint hwnd)
    {
        ArgumentNullException.ThrowIfNull(xamlRoot);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(settings);
        await new PlotDialog(source, settings, hwnd).RunAsync(xamlRoot);
    }

    private static TextBox Box() => new() { MinHeight = 0, Padding = new Thickness(6, 3, 6, 3), FontSize = 12, MinWidth = 70 };

    private static TextBlock Heading(string text) => new() { Text = text, FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 2) };

    private static Grid Row(string label, params FrameworkElement[] controls)
    {
        var grid = new Grid { ColumnSpacing = 6 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        grid.Children.Add(new TextBlock { Text = label, FontSize = 11, Opacity = 0.75, VerticalAlignment = VerticalAlignment.Center });
        var inner = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var control in controls)
        {
            inner.Children.Add(control);
        }

        Grid.SetColumn(inner, 1);
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(inner);
        return grid;
    }

    private static string Num(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    private static double ParseNum(TextBox box, double fallback)
        => double.TryParse(box.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : fallback;

    private async Task RunAsync(XamlRoot xamlRoot)
    {
        BuildControls();
        LoadFromSettings();
        _loading = false;

        var left = new StackPanel { Spacing = 4, Width = 400 };
        left.Children.Add(Heading("Odredište"));
        left.Children.Add(Row("Izlaz", _destination));
        left.Children.Add(Row("Pisač", _printer));
        left.Children.Add(Row("Broj kopija", _copies));
        left.Children.Add(Heading("Papir"));
        left.Children.Add(Row("Veličina", _paper));
        left.Children.Add(Row("Orijentacija", _orientation));
        left.Children.Add(_upsideDown);
        left.Children.Add(Row("Jedinice", _units));
        left.Children.Add(Heading("Područje ispisa"));
        left.Children.Add(Row("Što ispisati", _area));
        left.Children.Add(Row("Window X1, Y1", _wx1, _wy1));
        left.Children.Add(Row("Window X2, Y2", _wx2, _wy2));
        left.Children.Add(Row(string.Empty, _wCurrent));
        left.Children.Add(Heading("Mjerilo i položaj"));
        left.Children.Add(_fit);
        left.Children.Add(Row("Mjerilo", _scalePaper, _scaleUnit, new TextBlock { Text = "=", VerticalAlignment = VerticalAlignment.Center }, _scaleDrawing, new TextBlock { Text = "jedinica crteža", VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75, FontSize = 11 }));
        left.Children.Add(_center);
        left.Children.Add(Row("Pomak X, Y", _offX, _offY));
        left.Children.Add(Heading("Stil ispisa"));
        left.Children.Add(_usePlotStyles);
        left.Children.Add(Row("Boje", _styleMode));
        left.Children.Add(_lineweights);
        left.Children.Add(Row("Zadana debljina mm", _defaultWeight));

        var right = new StackPanel { Spacing = 6 };
        right.Children.Add(new Border
        {
            Width = 560,
            Height = 420,
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 90, 90, 90)),
            Padding = new Thickness(8),
            Child = _preview,
        });
        right.Children.Add(_info);

        var root = new Grid { ColumnSpacing = 16 };
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var scroll = new ScrollViewer { MaxHeight = 560, Content = left, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        root.Children.Add(scroll);
        Grid.SetColumn(right, 1);
        root.Children.Add(right);

        _dialog = new ContentDialog
        {
            Title = "Ispis (PLOT)",
            Content = root,
            PrimaryButtonText = "Ispiši",
            CloseButtonText = "Zatvori",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = xamlRoot,
        };
        _dialog.Resources["ContentDialogMinWidth"] = 1040.0;
        _dialog.Resources["ContentDialogMaxWidth"] = 1040.0;
        _dialog.PrimaryButtonClick += async (_, args) =>
        {
            args.Cancel = true; // dijalog se zatvara tek nakon uspješnog ispisa
            var deferral = args.GetDeferral();
            try
            {
                if (await ExecuteAsync())
                {
                    _dialog?.Hide();
                }
            }
#pragma warning disable CA1031 // greška ispisa se prikazuje u dijalogu, ne ruši aplikaciju
            catch (Exception ex)
#pragma warning restore CA1031
            {
                _info.Text = "Ispis nije uspio: " + ex.Message;
            }
            finally
            {
                deferral.Complete();
            }
        };

        await Refresh();
        _ = await _dialog.ShowAsync();
    }

    private void BuildControls()
    {
        _destination.ItemsSource = new[] { "PDF datoteka", "Pisač" };
        _printer.ItemsSource = PlotPrinter.Printers();
        _paper.ItemsSource = PlotPapers.All.Select(p => p.Name).ToList();
        _orientation.ItemsSource = new[] { "Landscape — položeno", "Portrait — uspravno" };
        _units.ItemsSource = new[] { "mm", "inch" };
        _styleMode.ItemsSource = StyleNames;
        foreach (var name in AreaNames)
        {
            _area.Items.Add(new ComboBoxItem { Content = name });
        }

        ((ComboBoxItem)_area.Items[0]).IsEnabled = _source.Display is not null;
        ((ComboBoxItem)_area.Items[1]).IsEnabled = _source.Extents is not null;
        ((ComboBoxItem)_area.Items[2]).IsEnabled = _source.Limits is not null;

        foreach (var combo in new[] { _destination, _printer, _paper, _orientation, _units, _area, _styleMode })
        {
            combo.MinWidth = 220;
            combo.FontSize = 12;
            combo.MinHeight = 0;
            combo.Padding = new Thickness(6, 3, 6, 3);
            combo.SelectionChanged += async (_, _) => await OnChanged();
        }

        foreach (var check in new[] { _upsideDown, _fit, _center, _usePlotStyles, _lineweights })
        {
            check.FontSize = 12;
            check.MinHeight = 0;
            check.Checked += async (_, _) => await OnChanged();
            check.Unchecked += async (_, _) => await OnChanged();
        }

        foreach (var box in new[] { _copies, _wx1, _wy1, _wx2, _wy2, _scalePaper, _scaleDrawing, _offX, _offY, _defaultWeight })
        {
            box.LostFocus += async (_, _) => await OnChanged();
            box.KeyDown += async (_, e) =>
            {
                if (e.Key == Windows.System.VirtualKey.Enter)
                {
                    await OnChanged();
                }
            };
        }

        _wCurrent.Click += async (_, _) =>
        {
            if ((_source.Display ?? _source.Extents) is { } a)
            {
                _wx1.Text = Num(a.MinX);
                _wy1.Text = Num(a.MinY);
                _wx2.Text = Num(a.MaxX);
                _wy2.Text = Num(a.MaxY);
                await OnChanged();
            }
        };
    }

    private void LoadFromSettings()
    {
        var s = _settings;
        _destination.SelectedIndex = s.Destination == PlotDestination.Printer ? 1 : 0;
        var printers = PlotPrinter.Printers();
        var printer = s.PrinterName is { } p && printers.Contains(p) ? p : PlotPrinter.DefaultPrinter() ?? (printers.Count > 0 ? printers[0] : null);
        _printer.SelectedItem = printer;
        _copies.Text = s.Copies.ToString(CultureInfo.InvariantCulture);
        _paper.SelectedItem = PlotPapers.Find(s.PaperName).Name;
        _orientation.SelectedIndex = s.Landscape ? 0 : 1;
        _upsideDown.IsChecked = s.UpsideDown;
        _units.SelectedIndex = s.Inches ? 1 : 0;

        var area = s.Area;
        var available = area switch
        {
            PlotArea.Display => _source.Display is not null,
            PlotArea.Extents => _source.Extents is not null,
            PlotArea.Limits => _source.Limits is not null,
            _ => true,
        };
        if (!available)
        {
            area = _source.Extents is not null ? PlotArea.Extents : PlotArea.Window;
        }

        _area.SelectedIndex = (int)area;
        var untouched = s.WindowMinX == 0 && s.WindowMinY == 0 && s.WindowMaxX == 100 && s.WindowMaxY == 100;
        var seed = untouched ? _source.Display ?? _source.Extents : null;
        _wx1.Text = Num(seed?.MinX ?? s.WindowMinX);
        _wy1.Text = Num(seed?.MinY ?? s.WindowMinY);
        _wx2.Text = Num(seed?.MaxX ?? s.WindowMaxX);
        _wy2.Text = Num(seed?.MaxY ?? s.WindowMaxY);
        _fit.IsChecked = s.FitToPaper;
        _scalePaper.Text = Num(s.ScalePaper);
        _scaleDrawing.Text = Num(s.ScaleDrawing);
        _center.IsChecked = s.CenterPlot;
        _offX.Text = Num(s.OffsetX);
        _offY.Text = Num(s.OffsetY);
        _usePlotStyles.IsChecked = s.UsePlotStyles;
        _styleMode.SelectedIndex = (int)s.StyleMode;
        _lineweights.IsChecked = s.UseLineweights && _source.SupportsLineweights;
        _defaultWeight.Text = Num(s.DefaultLineweightMm);
    }

    private void ReadToSettings()
    {
        var s = _settings;
        s.Destination = _destination.SelectedIndex == 1 ? PlotDestination.Printer : PlotDestination.Pdf;
        s.PrinterName = _printer.SelectedItem as string ?? s.PrinterName;
        s.Copies = (int)Math.Clamp(ParseNum(_copies, 1), 1, 99);
        s.PaperName = _paper.SelectedItem as string ?? s.PaperName;
        s.Landscape = _orientation.SelectedIndex != 1;
        s.UpsideDown = _upsideDown.IsChecked == true;
        s.Inches = _units.SelectedIndex == 1;
        s.Area = _area.SelectedIndex >= 0 ? (PlotArea)_area.SelectedIndex : s.Area;
        s.WindowMinX = ParseNum(_wx1, s.WindowMinX);
        s.WindowMinY = ParseNum(_wy1, s.WindowMinY);
        s.WindowMaxX = ParseNum(_wx2, s.WindowMaxX);
        s.WindowMaxY = ParseNum(_wy2, s.WindowMaxY);
        s.FitToPaper = _fit.IsChecked == true;
        s.ScalePaper = ParseNum(_scalePaper, s.ScalePaper);
        s.ScaleDrawing = ParseNum(_scaleDrawing, s.ScaleDrawing);
        s.CenterPlot = _center.IsChecked == true;
        s.OffsetX = ParseNum(_offX, s.OffsetX);
        s.OffsetY = ParseNum(_offY, s.OffsetY);
        s.UsePlotStyles = _usePlotStyles.IsChecked == true;
        s.StyleMode = _styleMode.SelectedIndex >= 0 ? (PlotStyleMode)_styleMode.SelectedIndex : s.StyleMode;
        s.UseLineweights = _lineweights.IsChecked == true && _source.SupportsLineweights;
        s.DefaultLineweightMm = Math.Clamp(ParseNum(_defaultWeight, s.DefaultLineweightMm), 0.0, 5.0);
    }

    private async Task OnChanged()
    {
        if (_loading)
        {
            return;
        }

        await Refresh();
    }

    private void UpdateEnabled()
    {
        var printer = _settings.Destination == PlotDestination.Printer;
        _printer.IsEnabled = printer;
        _copies.IsEnabled = printer;
        var window = _settings.Area == PlotArea.Window;
        foreach (var box in new[] { _wx1, _wy1, _wx2, _wy2 })
        {
            box.IsEnabled = window;
        }

        _wCurrent.IsEnabled = window;
        _scalePaper.IsEnabled = !_settings.FitToPaper;
        _scaleDrawing.IsEnabled = !_settings.FitToPaper;
        _offX.IsEnabled = !_settings.CenterPlot;
        _offY.IsEnabled = !_settings.CenterPlot;
        _styleMode.IsEnabled = _settings.UsePlotStyles;
        _lineweights.IsEnabled = _source.SupportsLineweights;
        _defaultWeight.IsEnabled = true;
        _scaleUnit.Text = _settings.Inches ? "inch" : "mm";
        if (_dialog is not null)
        {
            _dialog.PrimaryButtonText = printer ? "Ispiši" : "Spremi PDF";
        }
    }

    private async Task Refresh()
    {
        ReadToSettings();
        UpdateEnabled();
        var token = ++_refreshToken;
        var area = PlotLayoutCalculator.ResolveArea(_settings, _source);
        if (area is not { } a)
        {
            _preview.Source = null;
            _info.Text = "Područje ispisa nije dostupno ili je prazno.";
            return;
        }

        var layout = PlotLayoutCalculator.Compute(_settings, a);
        if (!layout.Valid)
        {
            _preview.Source = null;
            _info.Text = "Mjerilo nije valjano.";
            return;
        }

        var png = PlotRenderer.RenderPng(_source.Scene, layout, _settings, _source.NonPlotLayers, 90);
        if (token != _refreshToken)
        {
            return;
        }

        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(png);
            _ = await writer.StoreAsync();
            _ = await writer.FlushAsync();
            _ = writer.DetachStream();
        }

        stream.Seek(0);
        var image = new BitmapImage();
        await image.SetSourceAsync(stream);
        _preview.Source = image;

        var ratio = layout.Scale >= 1 ? string.Create(CultureInfo.InvariantCulture, $"{layout.Scale:0.###} : 1") : string.Create(CultureInfo.InvariantCulture, $"1 : {1 / layout.Scale:0.###}");
        _info.Text = string.Create(
            CultureInfo.InvariantCulture,
            $"Papir {layout.PaperWidthMm:0.#} × {layout.PaperHeightMm:0.#} mm; ispis {layout.PlottedWidthMm:0.#} × {layout.PlottedHeightMm:0.#} mm; mjerilo {ratio}.")
            + (layout.Overflows ? " UPOZORENJE: ispis ne stane na papir (bit će odrezan)." : string.Empty);
    }

    private async Task<bool> ExecuteAsync()
    {
        ReadToSettings();
        var area = PlotLayoutCalculator.ResolveArea(_settings, _source);
        if (area is not { } a)
        {
            _info.Text = "Područje ispisa nije dostupno ili je prazno.";
            return false;
        }

        var layout = PlotLayoutCalculator.Compute(_settings, a);
        if (!layout.Valid)
        {
            _info.Text = "Mjerilo nije valjano.";
            return false;
        }

        var scene = _source.Scene;
        var skip = _source.NonPlotLayers;
        var settings = _settings;
        if (settings.Destination == PlotDestination.Pdf)
        {
            var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = _source.Title };
            picker.FileTypeChoices.Add("PDF", new List<string> { ".pdf" });
            WinRT.Interop.InitializeWithWindow.Initialize(picker, _hwnd);
            var file = await picker.PickSaveFileAsync();
            if (file is null)
            {
                return false;
            }

            var path = file.Path;
            var title = _source.Title;
            await Task.Run(() =>
            {
                using var stream = File.Create(path);
                PlotRenderer.WritePdf(stream, scene, layout, settings, skip, title);
            });
            return true;
        }

        if (settings.PrinterName is not { Length: > 0 } printer)
        {
            _info.Text = "Nije odabran pisač.";
            return false;
        }

        var copies = settings.Copies;
        var name = _source.Title;
        await Task.Run(() =>
        {
            var png = PlotRenderer.RenderPng(scene, layout, settings, skip, 300, paperFrame: false);
            PlotPrinter.Print(printer, png, layout.PaperWidthMm, layout.PaperHeightMm, copies, name);
        });
        return true;
    }
}
