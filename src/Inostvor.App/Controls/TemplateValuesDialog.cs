using System.Globalization;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Import;
using Inostvor.ViewModels;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace Inostvor.App.Controls;

/// <summary>Ishod dijaloga mjera: potvrda, povratak u katalog ili odustajanje.</summary>
internal enum TemplateValuesOutcome
{
    Cancel = 0,
    Back = 1,
    Ok = 2,
}

/// <summary>
/// Drugi korak kataloga predložaka: LIJEVO shema s kotama (oznake b, h, d1… kao u Lanteku), SREDINA tablica mjera,
/// DESNO živi prikaz s gabaritom. Neispravan unos je crven i „U redu" je onemogućen. Vrsta kuta se bira sličicama.
/// Mjere se mogu spremiti kao „Moj predložak" (naziv + podgrupa) bez zatvaranja dijaloga.
/// </summary>
internal static class TemplateValuesDialog
{
    private const int SchematicWidth = 380;
    private const int SchematicHeight = 330;
    private const int PreviewSize = 300;

    private static readonly SolidColorBrush ErrorBrush = new(Colors.OrangeRed);
    private static readonly SolidColorBrush AccentBrush = new(Windows.UI.Color.FromArgb(255, 0xFF, 0xB0, 0x40));

    public static async Task<(TemplateValuesOutcome Outcome, IReadOnlyDictionary<string, double>? Values, string? Name)> ShowAsync(
        XamlRoot root,
        ShapeCatalogViewModel catalog,
        IShapeTemplate template,
        IReadOnlyDictionary<string, double>? initial,
        string initialName,
        UserTemplateStore? store,
        string okText)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(template);

        var values = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var def in template.Parameters)
        {
            values[def.Key] = initial is not null && initial.TryGetValue(def.Key, out var v) && double.IsFinite(v) ? v : def.Default;
        }

        var invalid = new HashSet<string>(StringComparer.Ordinal);
        var rows = new List<(ShapeParameterDefinition Def, FrameworkElement Row)>();

        var schematic = new Image { Width = SchematicWidth, Height = SchematicHeight, Stretch = Stretch.None };
        var preview = new Image { Width = PreviewSize, Height = PreviewSize, Stretch = Stretch.None };
        var sizeText = new TextBlock { FontSize = 13, Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
        var error = new TextBlock { Foreground = ErrorBrush, TextWrapping = TextWrapping.Wrap, MaxWidth = PreviewSize, Margin = new Thickness(0, 8, 0, 0) };
        var nameBox = new TextBox { Header = "Naziv pozicije", Text = initialName, Width = 320, HorizontalAlignment = HorizontalAlignment.Left };

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = template.DisplayName,
            PrimaryButtonText = okText,
            SecondaryButtonText = "← Katalog",
            CloseButtonText = "Odustani",
            DefaultButton = ContentDialogButton.Primary,
        };
        dialog.Resources["ContentDialogMaxWidth"] = 1260.0;

        Button? saveButton = null;
        void Update()
        {
            var hiddenKeys = RefreshVisibility(rows, template, values);
            var set = new ShapeParameterSet(values);
            IReadOnlyList<string> problems = invalid.Any(k => !hiddenKeys.Contains(k)) ? ["Ispravi crveno označena polja."] : template.Validate(set);
            if (problems.Count > 0)
            {
                error.Text = string.Join(Environment.NewLine, problems);
                dialog.IsPrimaryButtonEnabled = false;
                if (saveButton is not null)
                {
                    saveButton.IsEnabled = false;
                }

                preview.Opacity = 0.3;
                return;
            }

            error.Text = "";
            dialog.IsPrimaryButtonEnabled = true;
            if (saveButton is not null)
            {
                saveButton.IsEnabled = true;
            }

            preview.Opacity = 1.0;
            var entities = template.Generate(set);
            IReadOnlyList<ShapeDimension> dims = template is IShapeDimensioned sd ? sd.Dimensions(set) : [];
            schematic.Source = TemplateSchematicRenderer.Render(entities, dims, SchematicWidth, SchematicHeight);
            preview.Source = ThumbnailRenderer.Render(catalog.Scene(entities), PreviewSize);
            sizeText.Text = SizeText(entities);
        }

        var table = new StackPanel { Spacing = 6, Width = 400 };
        string? lastGroup = null;
        foreach (var def in template.Parameters)
        {
            if (def.Group is { Length: > 0 } group && group != lastGroup)
            {
                var header = new TextBlock
                {
                    Text = group,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0, 8, 0, 0),
                    Tag = "header:" + group,
                };
                table.Children.Add(header);
                rows.Add((new ShapeParameterDefinition { Key = "", Group = group }, header));
                lastGroup = group;
            }

            var row = BuildRow(def, values, invalid, Update);
            table.Children.Add(row);
            rows.Add((def, row));
        }

        var right = new StackPanel { Width = PreviewSize + 10 };
        right.Children.Add(new TextBlock { Text = "Pregled", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        right.Children.Add(new Border { Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x1E, 0x1E, 0x1E)), CornerRadius = new CornerRadius(4), Child = preview });
        right.Children.Add(sizeText);
        right.Children.Add(error);

        if (store is not null)
        {
            right.Children.Add(BuildSaveSection(store, template, values, nameBox, out var save));
            saveButton = save;
        }

        var left = new StackPanel { Width = SchematicWidth + 10 };
        left.Children.Add(new TextBlock { Text = "Shema", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        left.Children.Add(new Border { CornerRadius = new CornerRadius(4), Child = schematic });
        left.Children.Add(new TextBlock
        {
            Text = "Oznake mjera: b širina, h visina, d promjer, r radijus, ds skošenje, x/y razmak od ruba, k kružnica rupa, n broj, a kut, t debljina.",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11,
            Opacity = 0.7,
            Margin = new Thickness(0, 6, 0, 0),
        });
        left.Children.Add(nameBox);

        var grid = new Grid { ColumnSpacing = 18 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(left);
        var tableScroll = new ScrollViewer { Content = table, MaxHeight = 560, Padding = new Thickness(0, 0, 14, 0) };
        Grid.SetColumn(tableScroll, 1);
        grid.Children.Add(tableScroll);
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);
        dialog.Content = grid;

        Update();

        var outcome = TemplateValuesOutcome.Cancel;
        dialog.PrimaryButtonClick += (_, args) =>
        {
            if (!dialog.IsPrimaryButtonEnabled || template.Validate(new ShapeParameterSet(values)).Count > 0)
            {
                args.Cancel = true;
                return;
            }

            outcome = TemplateValuesOutcome.Ok;
        };

        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Secondary)
        {
            return (TemplateValuesOutcome.Back, null, null);
        }

        return outcome == TemplateValuesOutcome.Ok
            ? (TemplateValuesOutcome.Ok, new Dictionary<string, double>(values, StringComparer.Ordinal), nameBox.Text)
            : (TemplateValuesOutcome.Cancel, null, null);
    }

    private static Grid BuildRow(ShapeParameterDefinition def, Dictionary<string, double> values, HashSet<string> invalid, Action changed)
    {
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var key = new TextBlock { Text = def.Key, FontWeight = FontWeights.Bold, Foreground = AccentBrush, VerticalAlignment = VerticalAlignment.Center };
        var label = def.Unit is { Length: > 0 } unit ? def.DisplayName + " (" + unit + ")" : def.DisplayName;
        if (!string.IsNullOrWhiteSpace(def.Description))
        {
            label += " — " + def.Description;
        }

        var name = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };

        // Oblik izreza (skošen / lučni) nema svoj redak s oznakom: samo dvije sličice ispod polja izreza.
        if (def.Type == ParameterType.Enum && def.Choices is { Count: > 0 } clip && IsClipChoice(clip))
        {
            var picker = IconPicker(def, clip, values, changed, ClipIcon);
            picker.HorizontalAlignment = HorizontalAlignment.Right;
            picker.Margin = new Thickness(0, -2, 0, 0);
            Grid.SetColumn(picker, 2);
            row.Children.Add(picker);
            return row;
        }

        row.Children.Add(key);
        Grid.SetColumn(name, 1);
        row.Children.Add(name);

        FrameworkElement control;
        switch (def.Type)
        {
            case ParameterType.Bool:
                {
                    var box = new CheckBox { IsChecked = values[def.Key] >= 0.5, MinWidth = 0 };
                    box.Click += (_, _) =>
                    {
                        values[def.Key] = box.IsChecked == true ? 1.0 : 0.0;
                        changed();
                    };
                    control = box;
                    break;
                }

            case ParameterType.Enum when def.Choices is { Count: > 0 } choices && IsCornerChoice(choices):
                control = IconPicker(def, choices, values, changed, CornerIcon);
                break;

            case ParameterType.Enum when def.Choices is { Count: > 0 } choices:
                {
                    var combo = new ComboBox { Width = 190 };
                    foreach (var c in choices)
                    {
                        combo.Items.Add(c);
                    }

                    combo.SelectedIndex = Math.Clamp((int)Math.Round(values[def.Key]), 0, choices.Count - 1);
                    combo.SelectionChanged += (_, _) =>
                    {
                        values[def.Key] = Math.Max(0, combo.SelectedIndex);
                        changed();
                    };
                    control = combo;
                    break;
                }

            default:
                {
                    var number = new NumberBox
                    {
                        Value = values[def.Key],
                        Width = 110,
                        SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden,
                        AcceptsExpression = false,
                    };
                    number.ValueChanged += (_, args) =>
                    {
                        var v = args.NewValue;
                        var ok = double.IsFinite(v)
                            && (def.Min is not { } min || v >= min - 1e-9)
                            && (def.Max is not { } max || v <= max + 1e-9)
                            && (def.Type != ParameterType.Count || Math.Abs(v - Math.Round(v)) < 1e-9);
                        if (ok)
                        {
                            values[def.Key] = v;
                            invalid.Remove(def.Key);
                            number.ClearValue(Control.BorderBrushProperty);
                            number.ClearValue(Control.BorderThicknessProperty);
                            ToolTipService.SetToolTip(number, null);
                        }
                        else
                        {
                            invalid.Add(def.Key);
                            number.BorderBrush = ErrorBrush;
                            number.BorderThickness = new Thickness(2);
                            ToolTipService.SetToolTip(number, RangeText(def));
                        }

                        changed();
                    };
                    control = number;
                    break;
                }
        }

        control.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(control, 2);
        row.Children.Add(control);
        return row;
    }

    private static string RangeText(ShapeParameterDefinition def)
    {
        var min = def.Min is { } a ? a.ToString("0.##", CultureInfo.CurrentCulture) : "—";
        var max = def.Max is { } b ? b.ToString("0.##", CultureInfo.CurrentCulture) : "—";
        var integer = def.Type == ParameterType.Count ? ", cijeli broj" : "";
        return "Dopušteno: " + min + " … " + max + integer;
    }

    private static bool IsCornerChoice(IReadOnlyList<string> choices)
        => choices.Count == 5 && choices[0] == "Oštar" && choices[4].StartsWith("Pravokutni", StringComparison.Ordinal);

    private static bool IsClipChoice(IReadOnlyList<string> choices)
        => choices.Count == 2 && choices[0] == "Skošen" && choices[1] == "Lučni";

    /// <summary>Izrez za zavar u kutu: skošen 45° ili lučni (kut dolje lijevo, kao na shemi rebra).</summary>
    private static Canvas ClipIcon(int type)
    {
        var pts = new PointCollection();
        void P(double x, double y) => pts.Add(new Windows.Foundation.Point(x, y));
        P(4, 2);
        P(4, 13);
        if (type == 1)
        {
            for (var a = -90; a <= 0; a += 15)
            {
                P(4 + (9 * Math.Cos(a * Math.PI / 180)), 22 + (9 * Math.Sin(a * Math.PI / 180)));
            }
        }
        else
        {
            P(13, 22);
        }

        P(26, 22);
        var canvas = new Canvas { Width = 30, Height = 26 };
        canvas.Children.Add(new Polyline { Points = pts, Stroke = AccentBrush, StrokeThickness = 2 });
        return canvas;
    }

    /// <summary>
    /// Izbor sličicama (vrsta kuta: oštar, zaobljen, skošen, udubljen, pravokutni izrez; oblik izreza za zavar: skošen, lučni).
    /// </summary>
    private static StackPanel IconPicker(ShapeParameterDefinition def, IReadOnlyList<string> choices, Dictionary<string, double> values, Action changed, Func<int, Canvas> icon)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
        var buttons = new List<ToggleButton>();
        var current = Math.Clamp((int)Math.Round(values[def.Key]), 0, choices.Count - 1);
        for (var i = 0; i < choices.Count; i++)
        {
            var index = i;
            var button = new ToggleButton
            {
                Width = 38,
                Height = 34,
                Padding = new Thickness(2),
                IsChecked = i == current,
                Content = icon(i),
            };
            ToolTipService.SetToolTip(button, choices[i]);
            button.Click += (_, _) =>
            {
                foreach (var b in buttons)
                {
                    b.IsChecked = ReferenceEquals(b, button);
                }

                values[def.Key] = index;
                changed();
            };
            buttons.Add(button);
            panel.Children.Add(button);
        }

        return panel;
    }

    private static Canvas CornerIcon(int type)
    {
        var pts = new PointCollection();
        void P(double x, double y) => pts.Add(new Windows.Foundation.Point(x, y));
        P(4, 2);
        switch (type)
        {
            case 1:
                P(4, 12);
                for (var a = 180; a >= 90; a -= 15)
                {
                    P(14 + (10 * Math.Cos(a * Math.PI / 180)), 12 + (10 * Math.Sin(a * Math.PI / 180)));
                }

                break;
            case 2:
                P(4, 12);
                P(14, 22);
                break;
            case 3:
                P(4, 12);
                for (var a = -90; a <= 0; a += 15)
                {
                    P(4 + (10 * Math.Cos(a * Math.PI / 180)), 22 + (10 * Math.Sin(a * Math.PI / 180)));
                }

                break;
            case 4:
                P(4, 12);
                P(14, 12);
                P(14, 22);
                break;
            default:
                P(4, 22);
                break;
        }

        P(26, 22);
        var canvas = new Canvas { Width = 30, Height = 26 };
        canvas.Children.Add(new Polyline { Points = pts, Stroke = AccentBrush, StrokeThickness = 2 });
        return canvas;
    }

    /// <summary>
    /// Skriva polja koja oblik uz trenutne vrijednosti ne koristi (<see cref="IShapeParameterVisibility"/>), i naslove grupa bez
    /// ijednog vidljivog polja. Vraća ključeve skrivenih polja (njihove greške se ne broje).
    /// </summary>
    private static HashSet<string> RefreshVisibility(List<(ShapeParameterDefinition Def, FrameworkElement Row)> rows, IShapeTemplate template, Dictionary<string, double> values)
    {
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        var set = new ShapeParameterSet(values);
        var visibleGroups = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (def, row) in rows)
        {
            if (def.Key.Length == 0)
            {
                continue;
            }

            var visible = template is not IShapeParameterVisibility v || v.IsParameterVisible(def.Key, set);
            row.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (visible)
            {
                visibleGroups.Add(def.Group ?? "");
            }
            else
            {
                hidden.Add(def.Key);
            }
        }

        foreach (var (def, row) in rows)
        {
            if (def.Key.Length == 0)
            {
                row.Visibility = visibleGroups.Contains(def.Group ?? "") ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        return hidden;
    }

    private static string SizeText(IReadOnlyList<ImportedEntity> entities)
    {
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var s in entities.SelectMany(e => e.Segments))
        {
            var b = s.Bounds;
            minX = Math.Min(minX, b.MinX);
            minY = Math.Min(minY, b.MinY);
            maxX = Math.Max(maxX, b.MaxX);
            maxY = Math.Max(maxY, b.MaxY);
        }

        return minX > maxX
            ? ""
            : "Gabarit: " + (maxX - minX).ToString("0.##", CultureInfo.CurrentCulture) + " × " + (maxY - minY).ToString("0.##", CultureInfo.CurrentCulture) + " mm";
    }

    private static Border BuildSaveSection(UserTemplateStore store, IShapeTemplate template, Dictionary<string, double> values, TextBox nameBox, out Button save)
    {
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(new TextBlock { Text = "Spremi kao moj predložak", FontWeight = FontWeights.SemiBold });
        var name = new TextBox { PlaceholderText = "Naziv predloška", Text = nameBox.Text };
        var group = new ComboBox { IsEditable = true, PlaceholderText = UserTemplateStore.DefaultGroup, HorizontalAlignment = HorizontalAlignment.Stretch, Header = "Podgrupa" };
        foreach (var g in store.Groups)
        {
            group.Items.Add(g);
        }

        var status = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Opacity = 0.8 };
        var button = new Button { Content = "Spremi u Moje predloške" };
        button.Click += (_, _) =>
        {
            var text = string.IsNullOrWhiteSpace(name.Text) ? nameBox.Text : name.Text;
            if (string.IsNullOrWhiteSpace(text))
            {
                status.Text = "Upiši naziv predloška.";
                return;
            }

            var groupName = string.IsNullOrWhiteSpace(group.Text) ? group.SelectedItem as string : group.Text;
            store.AddShape(text, groupName, template.Id, values);
            status.Text = "Spremljeno u „Moji predlošci / " + (string.IsNullOrWhiteSpace(groupName) ? UserTemplateStore.DefaultGroup : groupName.Trim()) + "\".";
        };
        panel.Children.Add(name);
        panel.Children.Add(group);
        panel.Children.Add(button);
        panel.Children.Add(status);
        save = button;
        return new Border
        {
            Margin = new Thickness(0, 14, 0, 0),
            Padding = new Thickness(10),
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(80, 128, 128, 128)),
            Child = panel,
        };
    }
}
