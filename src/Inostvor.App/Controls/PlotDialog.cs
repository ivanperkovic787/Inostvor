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
internal enum PlotDialogResult
{
    Closed,
    PickWindow,
    FullPreview,
    EditStyle,
}

internal sealed class PlotDialog
{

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
    private readonly ComboBox _areaCombo = new();
    private readonly Button _windowButton = BuildWindowButton();
    private bool _syncing;
    private PlotArea _areaChoice = PlotArea.Extents;
    private readonly CheckBox _fit = new() { Content = "Uklopi u papir (Fit to paper)" };
    private readonly TextBox _scalePaper = Box();
    private readonly TextBox _scaleDrawing = Box();
    private readonly TextBlock _scaleUnit = new() { VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 };
    private readonly CheckBox _center = new() { Content = "Centriraj ispis (Center the plot)" };
    private readonly TextBox _offX = Box();
    private readonly TextBox _offY = Box();
    private readonly CheckBox _usePlotStyles = new() { Content = "Ispis sa stilovima ispisa (plot styles)" };
    private readonly PlotStyleLibrary _library = new(PlotStyleLibrary.DefaultDirectory);
    private readonly ComboBox _styleTable = new();
    private readonly Button _styleEdit = PlotUi.Raised(new Button { Content = new FontIcon { Glyph = "\uE90F", FontSize = 14 }, Padding = new Thickness(8, 4, 8, 5) });
    private readonly CheckBox _lineweights = new() { Content = "Ispis debljina linija (lineweights)" };
    private readonly TextBox _defaultWeight = Box();
    private readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly Image _preview = new() { Stretch = Stretch.Uniform };
    private readonly Button _fullPreview = PlotUi.Raised(new Button { Content = "Puni pregled…", HorizontalAlignment = HorizontalAlignment.Right });
    private PlotDialogResult _result = PlotDialogResult.Closed;
    private ContentDialog? _dialog;
    private readonly Button _okButton = PlotUi.Raised(new Button { Content = "OK – ispiši", MinWidth = 120, Style = (Style)Application.Current.Resources["AccentButtonStyle"] });
    private readonly Button _cancelButton = PlotUi.Raised(new Button { Content = "Cancel – zatvori", MinWidth = 120 });
    private int _refreshToken;

    private PlotDialog(PlotSource source, PlotSettings settings, nint hwnd)
    {
        _source = source;
        _settings = settings;
        _hwnd = hwnd;
    }

    /// <summary>Prikazuje dijalog ispisa (i puni pregled po želji). <c>true</c> = korisnik traži označavanje prozora na crtežu: pozivatelj pokreće odabir.</summary>
    public static async Task<bool> ShowAsync(XamlRoot xamlRoot, PlotSource source, PlotSettings settings, nint hwnd)
    {
        ArgumentNullException.ThrowIfNull(xamlRoot);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(settings);
        while (true)
        {
            var dialog = new PlotDialog(source, settings, hwnd);
            var result = await dialog.RunAsync(xamlRoot);
            if (result == PlotDialogResult.PickWindow)
            {
                return true;
            }

            if (result == PlotDialogResult.FullPreview && await dialog.ShowFullPreviewAsync(xamlRoot))
            {
                continue; // natrag na postavke
            }

            if (result == PlotDialogResult.EditStyle)
            {
                var edited = await PlotStyleEditor.ShowAsync(xamlRoot, settings.StyleTable, dialog._library);
                if (edited is not null)
                {
                    settings.StyleTable = edited;
                }

                continue; // natrag na postavke s odabranom/uređenom tablicom
            }

            return false;
        }
    }

    private static TextBox Box() => new() { MinHeight = 0, Padding = new Thickness(6, 3, 6, 3), FontSize = 12, MinWidth = 70 };

    private static TextBlock Heading(string text) => PlotUi.Section(text);

    private static Grid Row(string label, params FrameworkElement[] controls) => Row(104, label, controls);

    private static Grid Row(double labelWidth, string label, params FrameworkElement[] controls)
    {
        var grid = new Grid { ColumnSpacing = 6 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelWidth) });
        grid.Children.Add(new TextBlock { Text = label, FontSize = 11, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center });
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

    private async Task<PlotDialogResult> RunAsync(XamlRoot xamlRoot)
    {
        BuildControls();
        LoadFromSettings();
        _loading = false;

        var left = new StackPanel { Spacing = 4, Width = 330 };
        left.Children.Add(Heading("Odredište"));
        left.Children.Add(Row("Izlaz", _destination));
        left.Children.Add(Row("Pisač", _printer));
        left.Children.Add(Row("Broj kopija", _copies));
        left.Children.Add(Heading("Papir"));
        left.Children.Add(Row("Veličina", _paper));
        left.Children.Add(Row("Orijentacija", _orientation));
        left.Children.Add(Row("Jedinice", _units));
        left.Children.Add(_upsideDown);
        left.Children.Add(Heading("Područje ispisa"));
        left.Children.Add(Row("Što ispisati", _areaCombo, _windowButton));
        ToolTipService.SetToolTip(_areaCombo, "Display = trenutni prikaz · Extents = cijeli crtež · Limits = zadnji spremljeni pogled · Window = označeno područje");

        var scaleBox = new StackPanel { Spacing = 4, Width = 270 };
        scaleBox.Children.Add(Heading("Mjerilo i položaj"));
        scaleBox.Children.Add(_fit);
        scaleBox.Children.Add(Row(60, "Mjerilo", _scalePaper, _scaleUnit, new TextBlock { Text = "=", VerticalAlignment = VerticalAlignment.Center }, _scaleDrawing));
        scaleBox.Children.Add(_center);
        scaleBox.Children.Add(Row(60, "Pomak X, Y", _offX, _offY));

        var styleBox = new StackPanel { Spacing = 4, Width = 270 };
        styleBox.Children.Add(Heading("Stil ispisa"));
        styleBox.Children.Add(_usePlotStyles);
        styleBox.Children.Add(Row(0, string.Empty, _styleTable, _styleEdit));
        styleBox.Children.Add(_lineweights);
        styleBox.Children.Add(Row(120, "Zadana debljina mm", _defaultWeight));

        var optionRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 20 };
        optionRow.Children.Add(scaleBox);
        optionRow.Children.Add(styleBox);

        var previewFooter = new Grid { ColumnSpacing = 8 };
        previewFooter.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        previewFooter.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        previewFooter.Children.Add(_info);
        Grid.SetColumn(_fullPreview, 1);
        previewFooter.Children.Add(_fullPreview);

        var right = new StackPanel { Spacing = 6 };
        right.Children.Add(new Border
        {
            Width = 560,
            Height = 330,
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 90, 90, 90)),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8),
            Child = _preview,
        });
        right.Children.Add(previewFooter);
        right.Children.Add(optionRow);

        var root = new Grid { ColumnSpacing = 24 };
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.Children.Add(left);
        Grid.SetColumn(right, 1);
        root.Children.Add(right);

        _dialog = new ContentDialog
        {
            Title = "Ispis (PLOT)",
            Content = BuildWithFooter(root),
            XamlRoot = xamlRoot,
        };
        _dialog.Resources["ContentDialogMinWidth"] = 1000.0;
        _dialog.Resources["ContentDialogMaxWidth"] = 1000.0;
        _okButton.Click += async (_, _) =>
        {
            _okButton.IsEnabled = false; // dijalog se zatvara tek nakon uspješnog ispisa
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
                _okButton.IsEnabled = true;
            }
        };
        _cancelButton.Click += (_, _) => _dialog?.Hide();

        await Refresh();
        _ = await _dialog.ShowAsync();
        return _result;
    }

    private StackPanel BuildWithFooter(UIElement body)
    {
        var footer = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        footer.Children.Add(_okButton);
        footer.Children.Add(_cancelButton);
        var host = new StackPanel();
        host.Children.Add(body);
        host.Children.Add(footer);
        return host;
    }

    private void BuildControls()
    {
        _destination.ItemsSource = new[] { "PDF datoteka", "Pisač" };
        _printer.ItemsSource = PlotPrinter.Printers();
        _paper.ItemsSource = PlotPapers.All.Select(p => p.Name).ToList();
        _orientation.ItemsSource = new[] { "Landscape — položeno", "Portrait — uspravno" };
        _units.ItemsSource = new[] { "mm", "inch" };
        _styleTable.ItemsSource = _library.All().Select(t => t.Name).ToList();
        BuildAreaList();

        foreach (var combo in new[] { _destination, _printer, _paper, _orientation, _units, _styleTable })
        {
            _ = PlotUi.Combo(combo, combo == _styleTable ? 196 : 200);
            combo.SelectionChanged += async (_, _) => await OnChanged();
        }

        foreach (var check in new[] { _upsideDown, _fit, _center, _usePlotStyles, _lineweights })
        {
            check.FontSize = 12;
            check.MinHeight = 0;
            check.Checked += async (_, _) => await OnChanged();
            check.Unchecked += async (_, _) => await OnChanged();
        }

        foreach (var box in new[] { _copies, _scalePaper, _scaleDrawing, _offX, _offY, _defaultWeight })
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

        _styleEdit.Click += (_, _) =>
        {
            ReadToSettings();
            _result = PlotDialogResult.EditStyle;
            _dialog?.Hide();
        };
        _fullPreview.Click += (_, _) =>
        {
            ReadToSettings();
            _result = PlotDialogResult.FullPreview;
            _dialog?.Hide();
        };
    }

    private static Button BuildWindowButton()
    {
        var button = PlotUi.Raised(new Button
        {
            Content = new TextBlock { Text = "WINDOW", FontSize = 10 },
            Padding = new Thickness(10, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Stretch,
            Visibility = Visibility.Collapsed,
        });
        button.Padding = new Thickness(10, 0, 10, 0);
        ToolTipService.SetToolTip(button, "Označi područje ispisa na crtežu");
        return button;
    }

    private void BuildAreaList()
    {
        string[] names = ["Display", "Extents", "Limits", "Window"];
        string[] tips = ["Trenutni prikaz na zaslonu", "Cijeli crtež", "Zadnji spremljeni pogled", "Označeno područje na crtežu"];
        for (var i = 0; i < names.Length; i++)
        {
            var item = new ComboBoxItem { Content = names[i] };
            ToolTipService.SetToolTip(item, tips[i]);
            _areaCombo.Items.Add(item);
        }

        _ = PlotUi.Combo(_areaCombo, 120);
        _areaCombo.Width = 120;
        _areaCombo.SelectionChanged += async (_, _) =>
        {
            if (_syncing || _areaCombo.SelectedIndex < 0)
            {
                return;
            }

            var chosen = (PlotArea)_areaCombo.SelectedIndex;
            if (chosen == PlotArea.Window && !_settings.HasWindow)
            {
                BeginWindowPick(); // prozor još nije označen: odmah se traži označavanje na crtežu
                return;
            }

            _areaChoice = chosen;
            await OnChanged();
        };
        _windowButton.Click += (_, _) => BeginWindowPick();
    }

    private void BeginWindowPick()
    {
        ReadToSettings();
        _result = PlotDialogResult.PickWindow; // dijalog se skriva, korisnik označava prozor na crtežu
        _dialog?.Hide();
    }

    private void UpdateAreaItems()
    {
        _syncing = true;
        ((ComboBoxItem)_areaCombo.Items[0]).IsEnabled = _source.Display is not null;
        ((ComboBoxItem)_areaCombo.Items[1]).IsEnabled = _source.Extents is not null;
        ((ComboBoxItem)_areaCombo.Items[2]).IsEnabled = _source.Limits is not null;
        _areaCombo.SelectedIndex = (int)_areaChoice;
        _windowButton.Visibility = _areaChoice == PlotArea.Window ? Visibility.Visible : Visibility.Collapsed;
        _syncing = false;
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
            _ => s.HasWindow,
        };
        if (!available)
        {
            area = _source.Extents is not null ? PlotArea.Extents : PlotArea.Window;
        }

        _areaChoice = area;
        _fit.IsChecked = s.FitToPaper;
        _scalePaper.Text = Num(s.ScalePaper);
        _scaleDrawing.Text = Num(s.ScaleDrawing);
        _center.IsChecked = s.CenterPlot;
        _offX.Text = Num(s.OffsetX);
        _offY.Text = Num(s.OffsetY);
        _usePlotStyles.IsChecked = s.UsePlotStyles;
        _styleTable.SelectedItem = s.StyleTable.Name;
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
        s.Area = _areaChoice;
        s.FitToPaper = _fit.IsChecked == true;
        s.ScalePaper = ParseNum(_scalePaper, s.ScalePaper);
        s.ScaleDrawing = ParseNum(_scaleDrawing, s.ScaleDrawing);
        s.CenterPlot = _center.IsChecked == true;
        s.OffsetX = ParseNum(_offX, s.OffsetX);
        s.OffsetY = ParseNum(_offY, s.OffsetY);
        s.UsePlotStyles = _usePlotStyles.IsChecked == true;
        s.StyleTable = _styleTable.SelectedItem is string tableName ? _library.Find(tableName) ?? s.StyleTable : s.StyleTable;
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
        UpdateAreaItems();
        _scalePaper.IsEnabled = !_settings.FitToPaper;
        _scaleDrawing.IsEnabled = !_settings.FitToPaper;
        _offX.IsEnabled = !_settings.CenterPlot;
        _offY.IsEnabled = !_settings.CenterPlot;
        _styleTable.IsEnabled = _settings.UsePlotStyles;
        _styleEdit.IsEnabled = _settings.UsePlotStyles;
        _lineweights.IsEnabled = _source.SupportsLineweights;
        _defaultWeight.IsEnabled = true;
        _scaleUnit.Text = _settings.Inches ? "inch" : "mm";
        if (_dialog is not null)
        {
            _okButton.Content = printer ? "OK – ispiši" : "OK – spremi PDF";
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

    /// <summary>Okvir s pregledom: zum kotačićem miša (oko pokazivača) i tipkama, pomak povlačenjem; dvoklik/„cijela stranica" vraća pogled.</summary>
    private static (Border Host, Action<double> ZoomBy, Action Reset) BuildZoomHost(BitmapImage source, double width, double height)
    {
        var picture = new Image { Source = source, Stretch = Stretch.Uniform, Width = width, Height = height };
        var scale = new ScaleTransform { ScaleX = 1, ScaleY = 1 };
        var move = new TranslateTransform();
        picture.RenderTransform = new TransformGroup { Children = { scale, move } };
        var host = new Border
        {
            Width = width,
            Height = height,
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 90, 90, 90)),
            CornerRadius = new CornerRadius(4),
            Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, width, height) },
            Child = picture,
        };

        var zoom = 1.0;
        var panning = false;
        var last = new Windows.Foundation.Point();

        void Apply(double offsetX, double offsetY)
        {
            offsetX = zoom <= 1.0 ? 0 : Math.Clamp(offsetX, width * (1 - zoom), 0);
            offsetY = zoom <= 1.0 ? 0 : Math.Clamp(offsetY, height * (1 - zoom), 0);
            scale.ScaleX = zoom;
            scale.ScaleY = zoom;
            move.X = offsetX;
            move.Y = offsetY;
        }

        void ZoomAt(double factor, double px, double py)
        {
            var next = Math.Clamp(zoom * factor, 1.0, 20.0);
            var ratio = next / zoom;
            var offsetX = px - ((px - move.X) * ratio);
            var offsetY = py - ((py - move.Y) * ratio);
            zoom = next;
            Apply(offsetX, offsetY);
        }

        void Reset()
        {
            zoom = 1.0;
            Apply(0, 0);
        }

        host.PointerWheelChanged += (_, e) =>
        {
            var point = e.GetCurrentPoint(host);
            ZoomAt(point.Properties.MouseWheelDelta > 0 ? 1.25 : 0.8, point.Position.X, point.Position.Y);
            e.Handled = true;
        };
        host.PointerPressed += (_, e) =>
        {
            panning = true;
            last = e.GetCurrentPoint(host).Position;
            _ = host.CapturePointer(e.Pointer);
        };
        host.PointerMoved += (_, e) =>
        {
            if (!panning)
            {
                return;
            }

            var now = e.GetCurrentPoint(host).Position;
            Apply(move.X + (now.X - last.X), move.Y + (now.Y - last.Y));
            last = now;
        };
        host.PointerReleased += (_, e) =>
        {
            panning = false;
            host.ReleasePointerCapture(e.Pointer);
        };
        host.PointerCanceled += (_, _) => panning = false;
        host.DoubleTapped += (_, _) => Reset();
        return (host, factor => ZoomAt(factor, width / 2, height / 2), Reset);
    }

    /// <summary>Veliki pregled stranice uz sažetak što se i kako ispisuje. <c>true</c> = povratak na postavke.</summary>
    private async Task<bool> ShowFullPreviewAsync(XamlRoot xamlRoot)
    {
        var area = PlotLayoutCalculator.ResolveArea(_settings, _source);
        if (area is not { } a)
        {
            return true;
        }

        var layout = PlotLayoutCalculator.Compute(_settings, a);
        if (!layout.Valid)
        {
            return true;
        }

        var png = PlotRenderer.RenderPng(_source.Scene, layout, _settings, _source.NonPlotLayers, 220);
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

        var inv = CultureInfo.InvariantCulture;
        var scale = layout.Scale >= 1 ? string.Create(inv, $"{layout.Scale:0.###} : 1") : string.Create(inv, $"1 : {1 / layout.Scale:0.###}");
        var areaName = _settings.Area switch
        {
            PlotArea.Display => "Display (trenutni prikaz)",
            PlotArea.Extents => "Extents (cijeli crtež)",
            PlotArea.Limits => "Limits (zadnji spremljeni pogled)",
            _ => string.Create(inv, $"Window ({a.MinX:0.##}, {a.MinY:0.##}) – ({a.MaxX:0.##}, {a.MaxY:0.##})"),
        };
        var style = !_settings.UsePlotStyles ? "boje objekata (bez stilova ispisa)" : "tablica „" + _settings.StyleTable.Name + "”";
        var weights = _settings.UseLineweights ? "po objektima/slojevima" : string.Create(inv, $"jedinstvena {_settings.DefaultLineweightMm:0.##} mm");
        var output = _settings.Destination == PlotDestination.Pdf ? "PDF datoteka" : "Pisač: " + _settings.PrinterName + string.Create(inv, $", kopija {_settings.Copies}");
        var summary = string.Join(
            Environment.NewLine,
            "Izlaz: " + output + " · " + string.Create(inv, $"Papir: {_settings.PaperName}, {(_settings.Landscape ? "položeno" : "uspravno")}, {layout.PaperWidthMm:0.#} × {layout.PaperHeightMm:0.#} mm{(_settings.UpsideDown ? ", okrenuto naopako" : string.Empty)}"),
            "Područje: " + areaName,
            string.Create(inv, $"Mjerilo: {scale}; ispis {layout.PlottedWidthMm:0.#} × {layout.PlottedHeightMm:0.#} mm; pomak {layout.OffsetXMm:0.#}, {layout.OffsetYMm:0.#} mm"),
            "Boje: " + style + " · debljine linija: " + weights + (layout.Overflows ? " · UPOZORENJE: ispis ne stane na papir (bit će odrezan)." : string.Empty));

        var size = xamlRoot.Size;
        var width = Math.Max(600, size.Width - 160);
        var height = Math.Max(360, size.Height - 360);
        var (host, zoomBy, resetZoom) = BuildZoomHost(image, width, height);
        var status = new TextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 220, 90, 60)) };
        var content = new StackPanel { Spacing = 6 };
        content.Children.Add(host);
        content.Children.Add(new TextBlock { Text = summary, FontSize = 11, TextWrapping = TextWrapping.Wrap });
        content.Children.Add(status);

        ContentDialog? dialog = null;
        var backToSettings = true; // X / Esc zatvara samo pregled i vraća na postavke

        Button ToolButton(string glyph, string tip, string label)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
            panel.Children.Add(new FontIcon { Glyph = glyph, FontSize = 13 });
            if (label.Length > 0)
            {
                panel.Children.Add(new TextBlock { Text = label, FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
            }

            var button = PlotUi.Raised(new Button { Content = panel, Padding = new Thickness(8, 3, 8, 4) });
            ToolTipService.SetToolTip(button, tip);
            return button;
        }

        var plot = ToolButton("\uE749", "Ispiši odmah (bez povratka na postavke)", "Ispiši");
        ((StackPanel)plot.Content).Children[0] = BuildPrinterIcon();
        plot.Click += async (_, _) =>
        {
            plot.IsEnabled = false;
            try
            {
                if (await ExecuteAsync())
                {
                    backToSettings = false;
                    dialog?.Hide();
                }
            }
#pragma warning disable CA1031 // greška ispisa se prikazuje u pregledu
            catch (Exception ex)
#pragma warning restore CA1031
            {
                status.Text = "Ispis nije uspio: " + ex.Message;
            }
            finally
            {
                plot.IsEnabled = true;
            }
        };
        var zoomIn = ToolButton("\uE8A3", "Povećaj", string.Empty);
        zoomIn.Click += (_, _) => zoomBy(1.5);
        var zoomOut = ToolButton("\uE71F", "Smanji", string.Empty);
        zoomOut.Click += (_, _) => zoomBy(1 / 1.5);
        var fit = ToolButton("\uE73F", "Cijela stranica (Zoom Extents)", string.Empty);
        fit.Content = BuildFitIcon();
        fit.Click += (_, _) => resetZoom();

        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        tools.Children.Add(plot);
        tools.Children.Add(zoomIn);
        tools.Children.Add(zoomOut);
        tools.Children.Add(fit);
        tools.Children.Add(new TextBlock { Text = "kotačić: zum · povlačenje: pomak · dvoklik: cijela stranica", FontSize = 11, Opacity = 0.65, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) });

        var back = ToolButton("\uE711", "Zatvori pregled (natrag na postavke ispisa)", string.Empty);
        back.Click += (_, _) => dialog?.Hide();
        var corner = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right };
        corner.Children.Add(back);

        var titleRow = new Grid { Width = width + 12 };
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleRow.Children.Add(new TextBlock { Text = "Pregled ispisa — " + _source.Title, FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(corner, 1);
        titleRow.Children.Add(corner);
        var title = new StackPanel { Spacing = 8 };
        title.Children.Add(titleRow);
        title.Children.Add(tools);

        dialog = new ContentDialog
        {
            Title = title,
            Content = content,
            XamlRoot = xamlRoot,
        };
        dialog.Resources["ContentDialogMinWidth"] = width + 60;
        dialog.Resources["ContentDialogMaxWidth"] = width + 60;
        dialog.Resources["ContentDialogMaxHeight"] = height + 260;
        _ = await dialog.ShowAsync();
        return backToSettings;
    }

    /// <summary>Ikona pisača: obris + mali narančasti naopaki L na papiru.</summary>
    private static Viewbox BuildPrinterIcon()
    {
        var fg = (Brush)Application.Current.Resources["TextFillColorPrimaryBrush"];
        var canvas = new Canvas { Width = 20, Height = 20 };
        canvas.Children.Add(new Microsoft.UI.Xaml.Shapes.Path { Data = (Microsoft.UI.Xaml.Media.Geometry)Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(typeof(Microsoft.UI.Xaml.Media.Geometry), "M5,7 V3 H15 V7 M5,14 H3 V7 H17 V14 H15 M5,11 H15 V17 H5 Z"), Stroke = fg, StrokeThickness = 1.5, StrokeLineJoin = PenLineJoin.Round });
        canvas.Children.Add(new Microsoft.UI.Xaml.Shapes.Path { Data = (Microsoft.UI.Xaml.Media.Geometry)Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(typeof(Microsoft.UI.Xaml.Media.Geometry), "M7.5,13 H12.5 V16"), Stroke = PlotUi.Accent, StrokeThickness = 1.3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round });
        return new Viewbox { Width = 18, Height = 18, Child = canvas };
    }

    /// <summary>Ikona Zoom Extents kao u CAD alatnoj traci: povećalo s križem sa strelicama.</summary>
    private static Viewbox BuildFitIcon()
    {
        var fg = (Brush)Application.Current.Resources["TextFillColorPrimaryBrush"];
        var accent = PlotUi.Accent;
        var canvas = new Canvas { Width = 20, Height = 20 };
        var lens = new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 16, Height = 16, Stroke = fg, StrokeThickness = 1.7 };
        Canvas.SetLeft(lens, 0.5);
        Canvas.SetTop(lens, 0.5);
        canvas.Children.Add(lens);
        canvas.Children.Add(new Microsoft.UI.Xaml.Shapes.Path { Data = (Microsoft.UI.Xaml.Media.Geometry)Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(typeof(Microsoft.UI.Xaml.Media.Geometry), "M14,14 L18.5,18.5"), Stroke = fg, StrokeThickness = 2.2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
        canvas.Children.Add(new Microsoft.UI.Xaml.Shapes.Path
        {
            Data = (Microsoft.UI.Xaml.Media.Geometry)Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(typeof(Microsoft.UI.Xaml.Media.Geometry), "M8.5,3.6 V13.4 M3.6,8.5 H13.4 M8.5,3.6 L7,5.1 M8.5,3.6 L10,5.1 M8.5,13.4 L7,11.9 M8.5,13.4 L10,11.9 M3.6,8.5 L5.1,7 M3.6,8.5 L5.1,10 M13.4,8.5 L11.9,7 M13.4,8.5 L11.9,10"),
            Stroke = accent,
            StrokeThickness = 0.78,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            RenderTransform = new RotateTransform { Angle = 45, CenterX = 8.5, CenterY = 8.5 },
        });
        return new Viewbox { Width = 18, Height = 18, Child = canvas };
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
