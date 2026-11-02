using System.Globalization;
using Inostvor.Cad;
using Inostvor.ViewModels.Cad;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace Inostvor.App.Controls;

/// <summary>
/// DIMSTYLE: upravitelj stilova kotiranja. Lijevo popis stilova i radnje (trenutni, novi, preimenuj, obriši, primijeni na odabrane kote),
/// desno postavke odabranog stila po skupinama (linije, strelice, tekst, jedinice) i živi pregled. Izgled je isti kao dijalog Opcije
/// (narančasta oznaka sekcije, okviri s tankim rubom). Sve izmjene idu kroz <see cref="CadViewerViewModel"/> (model dokumenta).
/// </summary>
internal static class DimStyleDialog
{
    private const double Width = 1020;

    public static async Task ShowAsync(XamlRoot xamlRoot, CadViewerViewModel cad)
    {
        ArgumentNullException.ThrowIfNull(xamlRoot);
        ArgumentNullException.ThrowIfNull(cad);

        var editor = new DimStyleEditor(cad);
        var dialog = new ContentDialog
        {
            Title = "Stilovi kotiranja (DIMSTYLE)",
            Content = editor.Root,
            PrimaryButtonText = "Primijeni postavke stila",
            CloseButtonText = "Zatvori",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = xamlRoot,
        };
        dialog.Resources["ContentDialogMinWidth"] = Width;
        dialog.Resources["ContentDialogMaxWidth"] = Width;
        dialog.PrimaryButtonClick += (_, args) =>
        {
            args.Cancel = true; // dijalog ostaje otvoren: više stilova se može urediti redom
            editor.ApplyEdits();
        };

        _ = await dialog.ShowAsync();
    }
}

internal sealed class DimStyleEditor
{
    private static readonly Windows.UI.Color Accent = Windows.UI.Color.FromArgb(255, 0xFF, 0x9F, 0x1C);

    private sealed class NumField(string label, Func<CadDimStyle, double> get, Func<CadDimStyle, double, CadDimStyle> set, bool integer = false)
    {
        public string Label { get; } = label;

        public Func<CadDimStyle, double> Get { get; } = get;

        public Func<CadDimStyle, double, CadDimStyle> Set { get; } = set;

        public bool Integer { get; } = integer;

        public TextBox Box { get; } = new()
        {
            MinHeight = 0,
            Padding = new Thickness(6, 4, 6, 4),
            Width = 96,
            HorizontalContentAlignment = HorizontalAlignment.Right,
        };
    }

    private sealed class BoolField(string label, Func<CadDimStyle, bool> get, Func<CadDimStyle, bool, CadDimStyle> set)
    {
        public Func<CadDimStyle, bool> Get { get; } = get;

        public Func<CadDimStyle, bool, CadDimStyle> Set { get; } = set;

        public CheckBox Box { get; } = new() { Content = label, MinHeight = 0 };
    }

    private static readonly string[] ArrowNames = ["Zatvorena ispunjena", "Zatvorena prazna", "Otvorena", "Kosa crtica", "Bez strelice"];

    private static readonly string[] FontNames = ["Standard (uspravni)", "Kurziv (nagnuti)", "Široki", "Uski"];

    private readonly CadViewerViewModel _cad;
    private readonly ListView _list = new() { SelectionMode = ListViewSelectionMode.Single, Padding = new Thickness(0, 4, 0, 4), MinHeight = 200, MaxHeight = 260 };
    private readonly TextBox _name = new() { MinHeight = 0, Padding = new Thickness(6, 4, 6, 4), PlaceholderText = "Naziv stila", MaxLength = 64 };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xF4, 0x47, 0x47)) };
    private readonly Canvas _preview = new() { Width = 316, Height = 210 };
    private readonly List<NumField> _numbers = [];
    private readonly List<BoolField> _flags = [];
    private readonly ComboBox _arrow = new() { ItemsSource = ArrowNames, MinHeight = 0, Padding = new Thickness(8, 4, 8, 4), Width = 190 };
    private const string BuiltInFont = "(ugrađeni jednolinijski)";

    private readonly ComboBox _family = new()
    {
        ItemsSource = new[] { BuiltInFont }.Concat(Inostvor.Cad.CadGlyphs.Source?.Families ?? []).ToList(),
        MinHeight = 0,
        Padding = new Thickness(8, 4, 8, 4),
        Width = 190,
    };

    private readonly ComboBox _font =new() { ItemsSource = FontNames, MinHeight = 0, Padding = new Thickness(8, 4, 8, 4), Width = 190 };
    private readonly TextBox _prefix = new() { MinHeight = 0, Padding = new Thickness(6, 4, 6, 4), Width = 190 };
    private readonly TextBox _suffix = new() { MinHeight = 0, Padding = new Thickness(6, 4, 6, 4), Width = 190 };
    private readonly TextBox _separator = new() { MinHeight = 0, Padding = new Thickness(6, 4, 6, 4), Width = 60, MaxLength = 1 };
    private IReadOnlyList<CadDimStyle> _styles = [];
    private bool _loading;

    public DimStyleEditor(CadViewerViewModel cad)
    {
        _cad = cad;

        // Linije
        var lines = new StackPanel { Spacing = 6 };
        lines.Children.Add(Row("Pomak pomoćne linije od ishodišta", Num("Pomak pomoćne linije", s => s.ExtensionOffset, (s, v) => s with { ExtensionOffset = v })));
        lines.Children.Add(Row("Produžetak pomoćne linije", Num("Produžetak pomoćne linije", s => s.ExtensionExtend, (s, v) => s with { ExtensionExtend = v })));
        lines.Children.Add(Row("Produžetak kotne linije", Num("Produžetak kotne linije", s => s.DimLineExtend, (s, v) => s with { DimLineExtend = v })));
        lines.Children.Add(Row("Razmak baznih kota", Num("Razmak baznih kota", s => s.BaselineSpacing, (s, v) => s with { BaselineSpacing = v })));
        lines.Children.Add(Row("Širina prekida (DIMBREAK)", Num("Širina prekida", s => s.BreakSize, (s, v) => s with { BreakSize = v })));
        lines.Children.Add(Flag("Isključi prvu pomoćnu liniju", s => s.SuppressExtension1, (s, v) => s with { SuppressExtension1 = v }));
        lines.Children.Add(Flag("Isključi drugu pomoćnu liniju", s => s.SuppressExtension2, (s, v) => s with { SuppressExtension2 = v }));
        lines.Children.Add(Flag("Isključi prvi dio kotne linije", s => s.SuppressDimLine1, (s, v) => s with { SuppressDimLine1 = v }));
        lines.Children.Add(Flag("Isključi drugi dio kotne linije", s => s.SuppressDimLine2, (s, v) => s with { SuppressDimLine2 = v }));

        // Strelice
        var arrows = new StackPanel { Spacing = 6 };
        arrows.Children.Add(Row("Oblik strelice", _arrow));
        arrows.Children.Add(Row("Veličina strelice", Num("Veličina strelice", s => s.ArrowSize, (s, v) => s with { ArrowSize = v })));
        arrows.Children.Add(Row("Oznaka središta (negativno = središnje linije)", Num("Oznaka središta", s => s.CenterMarkSize, (s, v) => s with { CenterMarkSize = v })));

        // Tekst
        var text = new StackPanel { Spacing = 6 };
        text.Children.Add(Row("Font teksta", _font));
        text.Children.Add(Row("Obitelj fonta", _family));
        text.Children.Add(Row("Visina teksta", Num("Visina teksta", s => s.TextHeight, (s, v) => s with { TextHeight = v })));
        text.Children.Add(Row("Razmak teksta od kotne linije", Num("Razmak teksta", s => s.TextGap, (s, v) => s with { TextGap = v })));
        text.Children.Add(Flag("Tekst iznad kotne linije", s => s.TextAbove, (s, v) => s with { TextAbove = v }));
        text.Children.Add(Flag("Tekst poravnat s kotnom linijom (inače vodoravan)", s => s.TextAligned, (s, v) => s with { TextAligned = v }));

        // Jedinice
        var units = new StackPanel { Spacing = 6 };
        units.Children.Add(Row("Decimale (duljine)", Num("Decimale", s => s.Decimals, (s, v) => s with { Decimals = (int)v }, integer: true)));
        units.Children.Add(Row("Decimale (kutovi)", Num("Decimale kutova", s => s.AngularDecimals, (s, v) => s with { AngularDecimals = (int)v }, integer: true)));
        units.Children.Add(Row("Faktor mjerila duljina", Num("Faktor mjerila", s => s.LinearScale, (s, v) => s with { LinearScale = v })));
        units.Children.Add(Row("Opće mjerilo veličina", Num("Opće mjerilo", s => s.OverallScale, (s, v) => s with { OverallScale = v })));
        units.Children.Add(Row("Prefiks", _prefix));
        units.Children.Add(Row("Sufiks", _suffix));
        units.Children.Add(Row("Decimalni znak", _separator));
        units.Children.Add(Flag("Izostavi završne nule", s => s.SuppressTrailingZeros, (s, v) => s with { SuppressTrailingZeros = v }));

        var right = new StackPanel { Spacing = 12 };
        right.Children.Add(Section("Linije", lines));
        right.Children.Add(Section("Strelice", arrows));
        right.Children.Add(Section("Tekst", text));
        right.Children.Add(Section("Jedinice", units));

        var previewButton = new Button { Content = "Osvježi pregled" };
        previewButton.Click += (_, _) => RefreshPreview();
        var previewPanel = new StackPanel { Spacing = 8 };
        previewPanel.Children.Add(new Border
        {
            Child = _preview,
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(1),
            BorderBrush = OptionsDialog.ThemeBrush("DividerStrokeColorDefaultBrush"),
            Padding = new Thickness(4),
        });
        previewPanel.Children.Add(previewButton);

        // Lijevo: popis i radnje
        var current = new Button { Content = "Postavi kao trenutni", HorizontalAlignment = HorizontalAlignment.Stretch };
        current.Click += (_, _) => Run(c => c.MakeDimStyleCurrent(Selected?.Name ?? string.Empty));
        var create = new Button { Content = "Novi (kopija odabranog)", HorizontalAlignment = HorizontalAlignment.Stretch };
        create.Click += (_, _) => Run(c => c.NewDimStyle(_name.Text, Selected?.Name), select: () => _name.Text.Trim());
        var rename = new Button { Content = "Preimenuj odabrani", HorizontalAlignment = HorizontalAlignment.Stretch };
        rename.Click += (_, _) => Run(c => c.RenameDimStyle(Selected?.Name ?? string.Empty, _name.Text), select: () => _name.Text.Trim());
        var delete = new Button { Content = "Obriši odabrani", HorizontalAlignment = HorizontalAlignment.Stretch };
        delete.Click += (_, _) => Run(c => c.DeleteDimStyle(Selected?.Name ?? string.Empty));
        var applyToSelection = new Button { Content = "Primijeni na odabrane kote", HorizontalAlignment = HorizontalAlignment.Stretch };
        applyToSelection.Click += (_, _) => Run(c => c.ApplyDimStyleToSelection(Selected?.Name ?? string.Empty));
        ToolTipService.SetToolTip(applyToSelection, "Mijenja stil kotama koje su trenutno odabrane na crtežu (jedan korak Undo).");

        var actions = new StackPanel { Spacing = 6 };
        actions.Children.Add(_name);
        actions.Children.Add(current);
        actions.Children.Add(create);
        actions.Children.Add(rename);
        actions.Children.Add(delete);
        actions.Children.Add(applyToSelection);

        var left = new StackPanel { Spacing = 12, Width = 250 };
        left.Children.Add(new Border
        {
            Child = _list,
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(1),
            BorderBrush = OptionsDialog.ThemeBrush("DividerStrokeColorDefaultBrush"),
            Background = OptionsDialog.ThemeBrush("LayerFillColorDefaultBrush"),
        });
        left.Children.Add(actions);
        left.Children.Add(Section("Pregled", previewPanel));

        var scroll = new ScrollViewer { Content = right, MaxHeight = 560, Padding = new Thickness(0, 0, 12, 0) };
        var grid = new Grid { ColumnSpacing = 14, Width = 940 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(400) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var leftScroll = new ScrollViewer { Content = left, MaxHeight = 560, Padding = new Thickness(0, 0, 8, 0) };
        left.Width = 380;
        Grid.SetColumn(scroll, 1);
        Grid.SetRow(_status, 1);
        Grid.SetColumnSpan(_status, 2);
        grid.Children.Add(leftScroll);
        grid.Children.Add(scroll);
        grid.Children.Add(_status);
        Root = grid;

        _list.SelectionChanged += (_, _) =>
        {
            if (!_loading && Selected is { } style)
            {
                Load(style);
            }
        };
        Reload(_cad.ActiveDimStyleName);
    }

    public UIElement Root { get; }

    private CadDimStyle? Selected => _list.SelectedIndex >= 0 && _list.SelectedIndex < _styles.Count ? _styles[_list.SelectedIndex] : null;

    /// <summary>Primijeni postavke s obrasca na odabrani stil (sve kote tog stila se osvježavaju).</summary>
    public void ApplyEdits()
    {
        if (Selected is not { } style)
        {
            _status.Text = "Odaberite stil.";
            return;
        }

        var (edited, error) = Collect(style);
        if (edited is null)
        {
            _status.Text = error ?? "Postavke nisu ispravne.";
            return;
        }

        var reason = _cad.SetDimStyle(edited);
        _status.Text = reason ?? string.Empty;
        Reload(style.Name);
    }

    private void Run(Func<CadViewerViewModel, string?> action, Func<string>? select = null)
    {
        var keep = Selected?.Name;
        var reason = action(_cad);
        _status.Text = reason ?? string.Empty;
        Reload(reason is null && select is not null ? select() : keep);
    }

    private void Reload(string? selectName)
    {
        _loading = true;
        _styles = _cad.DimStyleModels;
        _list.Items.Clear();
        var index = -1;
        for (var i = 0; i < _styles.Count; i++)
        {
            var isCurrent = string.Equals(_styles[i].Name, _cad.ActiveDimStyleName, StringComparison.OrdinalIgnoreCase);
            _list.Items.Add(new TextBlock
            {
                Text = isCurrent ? _styles[i].Name + "   ✓ trenutni" : _styles[i].Name,
                Margin = new Thickness(6, 6, 6, 6),
                FontSize = 13,
                FontWeight = isCurrent ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
            });
            if (string.Equals(_styles[i].Name, selectName, StringComparison.OrdinalIgnoreCase))
            {
                index = i;
            }
        }

        _loading = false;
        _list.SelectedIndex = index >= 0 ? index : (_styles.Count > 0 ? 0 : -1);
        if (Selected is { } style)
        {
            Load(style);
        }
    }

    private void Load(CadDimStyle style)
    {
        _name.Text = style.Name;
        foreach (var f in _numbers)
        {
            f.Box.Text = f.Get(style).ToString("0.######", CultureInfo.InvariantCulture);
        }

        foreach (var f in _flags)
        {
            f.Box.IsChecked = f.Get(style);
        }

        _arrow.SelectedIndex = (int)style.Arrow;
        _font.SelectedIndex = (int)style.Font;
        _family.SelectedItem = string.IsNullOrEmpty(style.FontFamily) ? BuiltInFont : style.FontFamily;
        if (_family.SelectedItem is null)
        {
            _family.SelectedIndex = 0;
        }
        _prefix.Text = style.Prefix ?? string.Empty;
        _suffix.Text = style.Suffix ?? string.Empty;
        _separator.Text = style.DecimalSeparator.ToString();
        Draw(style);
    }

    private (CadDimStyle? Style, string? Error) Collect(CadDimStyle basis)
    {
        var s = basis;
        foreach (var f in _numbers)
        {
            var text = f.Box.Text.Trim().Replace(',', '.');
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value))
            {
                return (null, f.Label + ": neispravan broj.");
            }

            if (f.Integer && Math.Abs(value - Math.Round(value)) > 1e-9)
            {
                return (null, f.Label + ": mora biti cijeli broj.");
            }

            s = f.Set(s, value);
        }

        foreach (var f in _flags)
        {
            s = f.Set(s, f.Box.IsChecked == true);
        }

        s = s with
        {
            Arrow = _arrow.SelectedIndex >= 0 ? (CadDimArrow)_arrow.SelectedIndex : s.Arrow,
            Font = _font.SelectedIndex >= 0 ? (CadDimFont)_font.SelectedIndex : s.Font,
            FontFamily = _family.SelectedItem is string fam && fam != BuiltInFont ? fam : string.Empty,
            Prefix = _prefix.Text,
            Suffix = _suffix.Text,
            DecimalSeparator = _separator.Text.Length > 0 ? _separator.Text[0] : '.',
        };
        return s.Validate() is { } problem ? (null, problem) : (s, null);
    }

    private void RefreshPreview()
    {
        if (Selected is not { } style)
        {
            return;
        }

        var (edited, error) = Collect(style);
        _status.Text = error ?? string.Empty;
        Draw(edited ?? style);
    }

    /// <summary>Pregled: primjer linearne i polumjerne kote nacrtane stvarnim kodom crtanja kota, pa pregled uvijek odgovara crtežu.</summary>
    private void Draw(CadDimStyle style)
    {
        _preview.Children.Clear();
        // Jednostavan crtež s kotom svake vrste (kao u AutoCAD-ovom pregledu stila): referentna geometrija + kote.
        static CadPoint OnCircle(double cx, double cy, double r, double a) => new(cx + (r * Math.Cos(a)), cy + (r * Math.Sin(a)));
        var dims = new[]
        {
            new CadDimension(0, "0", CadDimKind.Linear, style, new CadPoint(0, 0), new CadPoint(40, 0), new CadPoint(0, 8), default),
            new CadDimension(0, "0", CadDimKind.Aligned, style, new CadPoint(55, 0), new CadPoint(85, 15), new CadPoint(51.4, 7.2), default),
            new CadDimension(0, "0", CadDimKind.Radius, style, new CadPoint(110, 10), OnCircle(110, 10, 9, 0.7), default, default),
            new CadDimension(0, "0", CadDimKind.Diameter, style, new CadPoint(140, 10), OnCircle(140, 10, 9, 0.7), default, default),
            new CadDimension(0, "0", CadDimKind.Angular, style, new CadPoint(0, -30), new CadPoint(25, -30), new CadPoint(18, -12), new CadPoint(14, -25)),
            new CadDimension(0, "0", CadDimKind.Ordinate, style, new CadPoint(60, -30), new CadPoint(60, -42), new CadPoint(0, 0), default) { OrdinateX = true },
            new CadDimension(0, "0", CadDimKind.Arc, style, new CadPoint(120, -30), OnCircle(120, -30, 12, 0.2), OnCircle(120, -30, 12, 1.6), OnCircle(120, -30, 16, 0.9)),
        };
        var graphics = dims.Select(CadDimGeometry.Build).ToList();
        var bounds = graphics[0].Bounds;
        foreach (var other in graphics.Skip(1))
        {
            bounds = bounds.Union(other.Bounds);
        }

        // Referentna geometrija (blijeda): pravokutnik, dužina, dvije kružnice, kraci kuta i luk.
        List<CadPoint[]> reference =
        [
            [new CadPoint(0, -12), new CadPoint(40, -12), new CadPoint(40, 0), new CadPoint(0, 0), new CadPoint(0, -12)],
            [new CadPoint(55, 0), new CadPoint(85, 15)],
            [new CadPoint(0, -30), new CadPoint(25, -30)],
            [new CadPoint(0, -30), new CadPoint(18, -12)],
            [.. Enumerable.Range(0, 33).Select(i => OnCircle(110, 10, 9, Math.PI * 2 * i / 32))],
            [.. Enumerable.Range(0, 33).Select(i => OnCircle(140, 10, 9, Math.PI * 2 * i / 32))],
            [.. Enumerable.Range(0, 17).Select(i => OnCircle(120, -30, 12, 0.2 + (1.4 * i / 16)))],
        ];
        var w = Math.Max(bounds.MaxX - bounds.MinX, 1e-6);
        var h = Math.Max(bounds.MaxY - bounds.MinY, 1e-6);
        var scale = Math.Min((_preview.Width - 16) / w, (_preview.Height - 16) / h);
        Point Map(CadPoint p) => new(8 + ((p.X - bounds.MinX) * scale), _preview.Height - 8 - ((p.Y - bounds.MinY) * scale));
        var brush = OptionsDialog.ThemeBrush("TextFillColorPrimaryBrush");
        foreach (var points in reference)
        {
            var line = new Polyline { Stroke = brush, StrokeThickness = 1, Opacity = 0.4 };
            foreach (var p in points)
            {
                line.Points.Add(Map(p));
            }

            _preview.Children.Add(line);
        }

        foreach (var g in graphics)
        {
            foreach (var poly in g.Lines.Concat(g.TextStrokes))
            {
                var line = new Polyline { Stroke = brush, StrokeThickness = 1.1, StrokeLineJoin = PenLineJoin.Round };
                foreach (var p in poly)
                {
                    line.Points.Add(Map(p));
                }

                _preview.Children.Add(line);
            }

            foreach (var arc in g.Arcs)
            {
                var line = new Polyline { Stroke = brush, StrokeThickness = 1.1 };
                var steps = Math.Max(8, (int)Math.Ceiling(arc.SweepRadians * 16));
                for (var i = 0; i <= steps; i++)
                {
                    var a = arc.StartRadians + (arc.SweepRadians * i / steps);
                    line.Points.Add(Map(new CadPoint(arc.Center.X + (arc.Radius * Math.Cos(a)), arc.Center.Y + (arc.Radius * Math.Sin(a)))));
                }

                _preview.Children.Add(line);
            }
        }
    }

    private TextBox Num(string label, Func<CadDimStyle, double> get, Func<CadDimStyle, double, CadDimStyle> set, bool integer = false)
    {
        var field = new NumField(label, get, set, integer);
        _numbers.Add(field);
        return field.Box;
    }

    private CheckBox Flag(string label, Func<CadDimStyle, bool> get, Func<CadDimStyle, bool, CadDimStyle> set)
    {
        var field = new BoolField(label, get, set);
        _flags.Add(field);
        return field.Box;
    }

    private static Grid Row(string label, UIElement control)
    {
        var grid = new Grid { ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Opacity = 0.85 });
        Grid.SetColumn((FrameworkElement)control, 1);
        grid.Children.Add(control);
        return grid;
    }

    private static Border Section(string title, UIElement body)
    {
        var panel = new StackPanel { Spacing = 8 };
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        header.Children.Add(new Border { Width = 3, Height = 16, Background = new SolidColorBrush(Accent), CornerRadius = new CornerRadius(1) });
        header.Children.Add(new TextBlock { Text = title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontSize = 14 });
        panel.Children.Add(header);
        panel.Children.Add(body);
        return new Border
        {
            Child = panel,
            Padding = new Thickness(12),
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(1),
            BorderBrush = OptionsDialog.ThemeBrush("DividerStrokeColorDefaultBrush"),
        };
    }
}
