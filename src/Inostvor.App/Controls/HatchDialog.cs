using System.ComponentModel;
using System.Globalization;
using Inostvor.Cad;
using Inostvor.ViewModels.Cad;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace Inostvor.App.Controls;

/// <summary>
/// HATCH: prozor sa sličicama vrsta šrafure (paralelne linije, križna, dvostruke, gusto-rijetko, tri smjera, cigla, saće, točkice), kutom,
/// razmakom i otocima. „Odaberi točku” traži klik unutar zatvorenog područja, „Odaberi objekte” klik na same konture; nakon odabira Enter
/// stvara šrafuru na sloju HATCH. Ako je odabrana postojeća šrafura, prozor mijenja nju. Postavke se pamte do zatvaranja programa.
/// Sve vrste su vlastita geometrija (<see cref="CadHatchPatterns"/>), bez tuđih datoteka uzoraka.
/// </summary>
internal static class HatchDialog
{
    private const double SwatchWidth = 72;

    private const double SwatchHeight = 44;

    private static Action? _closeCurrent;

    /// <summary>Zadnji položaj panela u sesiji (null = zadani).</summary>
    private static (double X, double Y)? _lastOffset;

    private static readonly string[] IslandNames = ["Normalno", "Vanjsko", "Zanemari"];

    private static readonly string[] IslandHints =
    [
        "Normalno: rupe ostaju prazne, a otok u rupi se šrafira.",
        "Vanjsko: samo prva razina rupa je prazna, otoci unutar njih se ne šrafiraju.",
        "Zanemari: šrafira se cijelo područje, rupe se zanemaruju.",
    ];

    public static Task ShowAsync(XamlRoot xamlRoot, CadViewerViewModel cad)
    {
        ArgumentNullException.ThrowIfNull(xamlRoot);
        ArgumentNullException.ThrowIfNull(cad);

        // Izmjena postojeće šrafure (naredba HATCHEDIT je već aktivna) ili nova šrafura; u oba slučaja panel je nemodalan s živim pregledom.
        var edit = cad.ActiveToolName == "HATCHEDIT";
        var current = cad.HatchSettings;
        var selectedPattern = Math.Clamp(current.Pattern, 0, CadHatchPatterns.Names.Count - 1);

        var selectedIslands = (int)current.Islands;
        var angle = new TextBox { Text = current.AngleDegrees.ToString("0.####", CultureInfo.InvariantCulture), MinHeight = 0, Padding = new Thickness(8, 4, 8, 4) };
        var spacing = new TextBox { Text = current.Spacing.ToString("0.####", CultureInfo.InvariantCulture), MinHeight = 0, Padding = new Thickness(8, 4, 8, 4) };
        var problem = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Microsoft.UI.Colors.OrangeRed), Visibility = Visibility.Collapsed };

        Action live = () => { }; // poziva se pri svakoj promjeni u nemodalnom panelu: pregled se odmah preračuna

        Brush stroke = new SolidColorBrush(Microsoft.UI.Colors.Gainsboro);
        if (Application.Current.Resources.TryGetValue("TextFillColorPrimaryBrush", out var themed) && themed is Brush themedBrush)
        {
            stroke = themedBrush;
        }

        // Mreža sličica: 4 u retku; odabrana je istaknuta (ToggleButton), klik mijenja odabir.
        var buttons = new List<ToggleButton>();
        var grid = new Grid { ColumnSpacing = 6, RowSpacing = 6 };
        const int perRow = 4;
        grid.ColumnSpacing = 4;
        grid.RowSpacing = 4;
        for (var c = 0; c < perRow; c++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        for (var i = 0; i < CadHatchPatterns.Names.Count; i++)
        {
            if (i % perRow == 0)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }

            var index = i;
            var content = new StackPanel { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center };
            content.Children.Add(new Border
            {
                BorderBrush = stroke,
                BorderThickness = new Thickness(1),
                Opacity = 0.9,
                Child = Swatch(i, stroke),
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            content.Children.Add(new TextBlock { Text = CadHatchPatterns.Names[i], FontSize = 12, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap });
            var button = new ToggleButton
            {
                Content = content,
                IsChecked = i == selectedPattern,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Padding = new Thickness(4),
                MinHeight = 0,
            };
            ToolTipService.SetToolTip(button, CadHatchPatterns.Names[i] + " — " + CadHatchPatterns.Hints[i]);
            button.Click += (_, _) =>
            {
                selectedPattern = index;
                for (var k = 0; k < buttons.Count; k++)
                {
                    buttons[k].IsChecked = k == index;
                }

                live();
            };
            buttons.Add(button);
            Grid.SetRow(button, i / perRow);
            Grid.SetColumn(button, i % perRow);
            grid.Children.Add(button);
        }

        // Otoci: tri sličice (normalno / vanjsko / zanemari) umjesto padajućeg popisa.
        // Kompaktni izbor (radio u retku) umjesto velikih gumba; objašnjenje u opisu ispod.
        var islandHint = new TextBlock { Text = IslandHints[selectedIslands], FontSize = 11, Opacity = 0.65, TextWrapping = TextWrapping.Wrap };
        var islandRow = new RadioButtons { MaxColumns = 3, SelectedIndex = selectedIslands };
        for (var i = 0; i < IslandNames.Length; i++)
        {
            var item = new RadioButton { Content = IslandNames[i], MinHeight = 0, Padding = new Thickness(6, 0, 12, 0) };
            ToolTipService.SetToolTip(item, IslandHints[i]);
            islandRow.Items.Add(item);
        }

        islandRow.SelectionChanged += (_, _) =>
        {
            if (islandRow.SelectedIndex < 0)
            {
                return;
            }

            selectedIslands = islandRow.SelectedIndex;
            islandHint.Text = IslandHints[selectedIslands];
            live();
        };

        // Vrste u području koje se pomiče prema dolje: novih vrsta može biti još.
        var patternScroll = new ScrollViewer
        {
            Content = grid,
            MaxHeight = 190,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0, 0, 12, 0),
        };

        angle.Width = 72;
        spacing.Width = 72;
        var numbers = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        numbers.Children.Add(new TextBlock { Text = "Kut (°)", VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 });
        numbers.Children.Add(angle);
        numbers.Children.Add(new TextBlock { Text = "Razmak", VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75, Margin = new Thickness(12, 0, 0, 0) });
        numbers.Children.Add(spacing);

        var ignoreAxis = current.IgnoreAxisLayer;
        var ignoreAxisBox = new CheckBox { Content = "Ignoriraj objekte na sloju AXIS (osi nisu granice)", IsChecked = ignoreAxis, MinHeight = 0 };
        ignoreAxisBox.Checked += (_, _) => { ignoreAxis = true; live(); };
        ignoreAxisBox.Unchecked += (_, _) => { ignoreAxis = false; live(); };

        var panel = new StackPanel { Spacing = 8, MinWidth = 440 };
        panel.Children.Add(patternScroll);
        panel.Children.Add(numbers);
        panel.Children.Add(new TextBlock { Text = "Otoci", FontSize = 12, Opacity = 0.75, Margin = new Thickness(0, 2, 0, -4) });
        panel.Children.Add(islandRow);
        panel.Children.Add(islandHint);
        panel.Children.Add(ignoreAxisBox);
        panel.Children.Add(problem);
        panel.Children.Add(new TextBlock
        {
            Text = "Sloj HATCH, jedan objekt (EXPLODE razbija u linije). Nakon odabira područja pritisnite Enter.",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11,
            Opacity = 0.55,
        });

        // Neispravan unos ne zatvara prozor: poruka ostaje u prozoru.
        bool TryRead(out double angleValue, out double spacingValue)
        {
            var okAngle = double.TryParse(angle.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out angleValue) && double.IsFinite(angleValue);
            var okSpacing = double.TryParse(spacing.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out spacingValue) && spacingValue > 0 && double.IsFinite(spacingValue);
            problem.Text = !okAngle ? "Kut mora biti broj." : !okSpacing ? "Razmak mora biti broj veći od nule." : string.Empty;
            problem.Visibility = problem.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            return okAngle && okSpacing;
        }

        angle.TextChanged += (sender, e) =>
        {
            if (TryRead(out var _a0, out var _s0))
            {
                live();
            }
        };
        spacing.TextChanged += (sender, e) =>
        {
            if (TryRead(out var _a0, out var _s0))
            {
                live();
            }
        };

        ShowPanel(xamlRoot, cad, panel, problem, edit, () => selectedPattern, () => selectedIslands, () => ignoreAxis, () => (TryRead(out var pa, out var ps), pa, ps), f => live = f);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Nemodalni panel za novu šrafuru: naredba je već pokrenuta, a svaka promjena (vrsta, kut, razmak, otoci) odmah preračuna pregled na crtežu.
    /// Područje se bira klikom na crtež; „Završi” = Enter. Panel se sam zatvara kad naredba završi ili se prekine.
    /// </summary>
    private static void ShowPanel(
        XamlRoot xamlRoot,
        CadViewerViewModel cad,
        StackPanel content,
        TextBlock problem,
        bool edit,
        Func<int> pattern,
        Func<int> islands,
        Func<bool> ignoreAxis,
        Func<(bool Ok, double Angle, double Spacing)> read,
        Action<Action> setLive)
    {
        var pickPoint = true;
        var switching = false;
        var toolName = edit ? "HATCHEDIT" : "HATCH";

        CadHatchSettings Current()
        {
            var r = read();
            return new CadHatchSettings(pattern(), r.Angle, r.Ok ? r.Spacing : 1.0, (CadHatchIslands)Math.Clamp(islands(), 0, 2), pickPoint, ignoreAxis());
        }

        // Ponovni poziv HATCH ne smije ostaviti stari panel otvoren (bez naredbe ostaje „duh” na ekranu): stari se zatvara, naredba prekida.
        _closeCurrent?.Invoke();
        _closeCurrent = null;
        if (edit)
        {
            if (cad.ActiveToolName != "HATCHEDIT")
            {
                return; // izmjena se pokreće samo uz aktivnu naredbu HATCHEDIT
            }
        }
        else
        {
            if (cad.ActiveToolName == "HATCH")
            {
                _ = cad.CancelGesture();
            }

            if (!cad.StartHatch(Current()) || cad.ActiveToolName != "HATCH")
            {
                return;
            }
        }

        content.MinWidth = 0;
        content.Width = 440;
        var popup = new Popup { XamlRoot = xamlRoot, IsLightDismissEnabled = false, HorizontalOffset = _lastOffset?.X ?? 24, VerticalOffset = _lastOffset?.Y ?? 48 };
        setLive(() =>
        {
            if (read().Ok)
            {
                _ = cad.UpdateHatchSettings(Current());
            }
        });

        var pointButton = new ToggleButton { Content = "Odaberi točku", IsChecked = true };
        var objectButton = new ToggleButton { Content = "Odaberi objekte", IsChecked = false };

        void SetMode(bool point)
        {
            pointButton.IsChecked = point;
            objectButton.IsChecked = !point;
            if (pickPoint == point)
            {
                return;
            }

            pickPoint = point;
            switching = true;
            try
            {
                _ = cad.SetHatchPickMode(point);
            }
            finally
            {
                switching = false;
            }
        }

        pointButton.Click += (sender, e) => SetMode(true);
        objectButton.Click += (sender, e) => SetMode(false);
        var finish = new Button { Content = edit ? "Primijeni (Enter)" : "Završi (Enter)" };
        finish.Click += (sender, e) => _ = cad.FinishTool();
        var cancel = new Button { Content = "Odustani (Esc)" };
        cancel.Click += (sender, e) => _ = cad.CancelGesture();

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
        if (!edit)
        {
            buttons.Children.Add(pointButton);
            buttons.Children.Add(objectButton);
        }

        buttons.Children.Add(finish);
        buttons.Children.Add(cancel);

        // Naslov je ručka za povlačenje: prozor se može pomicati po ekranu.
        var title = new Border
        {
            Padding = new Thickness(0, 0, 0, 6),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0x01, 0, 0, 0)), // prozirno, ali hvata miš
            Child = new TextBlock
            {
                Text = edit ? "Izmjena šrafure" : "Šrafura",
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            },
        };
        var dragging = false;
        Windows.Foundation.Point dragStart = default;
        double startLeft = 0;
        double startTop = 0;
        title.PointerPressed += (sender, e) =>
        {
            dragging = title.CapturePointer(e.Pointer);
            dragStart = e.GetCurrentPoint(null).Position;
            startLeft = popup.HorizontalOffset;
            startTop = popup.VerticalOffset;
        };
        title.PointerMoved += (sender, e) =>
        {
            if (!dragging)
            {
                return;
            }

            var now = e.GetCurrentPoint(null).Position;
            popup.HorizontalOffset = Math.Max(0, startLeft + (now.X - dragStart.X));
            popup.VerticalOffset = Math.Max(0, startTop + (now.Y - dragStart.Y));
            _lastOffset = (popup.HorizontalOffset, popup.VerticalOffset);
        };
        title.PointerReleased += (sender, e) =>
        {
            dragging = false;
            title.ReleasePointerCapture(e.Pointer);
        };

        var body = new StackPanel { Spacing = 6 };
        body.Children.Add(title);
        body.Children.Add(content);
        body.Children.Add(buttons);

        Brush background = new SolidColorBrush(Windows.UI.Color.FromArgb(0xF2, 0x20, 0x20, 0x20));
        if (Application.Current.Resources.TryGetValue("SolidBackgroundFillColorBaseBrush", out var bg) && bg is Brush bgBrush)
        {
            background = bgBrush;
        }

        Brush border = new SolidColorBrush(Microsoft.UI.Colors.Gray);
        if (Application.Current.Resources.TryGetValue("CardStrokeColorDefaultBrush", out var br) && br is Brush borderBrush)
        {
            border = borderBrush;
        }

        popup.Child = new Border
        {
            Background = background,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12),
            Child = new ScrollViewer
            {
                Content = body,
                MaxHeight = Math.Max(300, xamlRoot.Size.Height - 100),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            },
        };

        void Close()
        {
            cad.PropertyChanged -= OnChanged;
            popup.IsOpen = false;
            popup.Child = null;
            _ = popup.DispatcherQueue?.TryEnqueue(cad.RequestRepaint);
        }

        void OnChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (switching || e.PropertyName != nameof(CadViewerViewModel.ActiveToolName) || cad.ActiveToolName == toolName)
            {
                return;
            }

            Close();
        }

        cad.PropertyChanged += OnChanged;
        _closeCurrent = Close;
        popup.IsOpen = true;
        problem.Visibility = Visibility.Collapsed;
    }

    /// <summary>Sličica vrste: ista geometrija kao stvarna šrafura, na pravokutniku sličice (linije vrsta 0–4 pod 45°, ostale pod 0°).</summary>
    private static Canvas Swatch(int pattern, Brush stroke)
    {
        var canvas = new Canvas { Width = SwatchWidth, Height = SwatchHeight };
        CadPoint[] ring = [new(0, 0), new(SwatchWidth, 0), new(SwatchWidth, SwatchHeight), new(0, SwatchHeight)];
        var lines = CadHatchPatterns.Generate([ring], pattern, pattern <= 4 ? 45.0 : 0.0, 8.0);
        foreach (var line in lines)
        {
            if (line.Count < 2)
            {
                continue;
            }

            canvas.Children.Add(new Line
            {
                X1 = line[0].X,
                Y1 = SwatchHeight - line[0].Y,
                X2 = line[1].X,
                Y2 = SwatchHeight - line[1].Y,
                Stroke = stroke,
                StrokeThickness = pattern == 7 ? 1.6 : 1.0,
            });
        }

        return canvas;
    }

    /// <summary>Sličica otoka: vanjski pravokutnik, rupa i otok u rupi; šrafirano je ono što bi nastalo za taj način.</summary>
    private static Canvas IslandSwatch(int mode, Brush stroke)
    {
        const double w = 64;
        const double h = 48;
        var canvas = new Canvas { Width = w, Height = h };
        CadPoint[] outer = [new(0, 0), new(w, 0), new(w, h), new(0, h)];
        CadPoint[] hole = [new(12, 9), new(52, 9), new(52, 39), new(12, 39)];
        CadPoint[] island = [new(24, 18), new(40, 18), new(40, 30), new(24, 30)];
        IReadOnlyList<IReadOnlyList<CadPoint>> rings = mode switch
        {
            0 => [outer, hole, island],
            1 => [outer, hole],
            _ => [outer],
        };

        foreach (var line in CadHatchPatterns.Generate(rings, 0, 45.0, 5.0))
        {
            canvas.Children.Add(new Line { X1 = line[0].X, Y1 = h - line[0].Y, X2 = line[1].X, Y2 = h - line[1].Y, Stroke = stroke, StrokeThickness = 1.0 });
        }

        foreach (var (x, y, rw, rh) in new[] { (12.0, 9.0, 40.0, 30.0), (24.0, 18.0, 16.0, 12.0) })
        {
            var rect = new Rectangle { Width = rw, Height = rh, Stroke = stroke, StrokeThickness = 1.5 };
            Canvas.SetLeft(rect, x);
            Canvas.SetTop(rect, y);
            canvas.Children.Add(rect);
        }

        return canvas;
    }

    private static Grid Row(string label, FrameworkElement editor)
    {
        var grid = new Grid { ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 });
        Grid.SetColumn(editor, 1);
        grid.Children.Add(editor);
        return grid;
    }
}
