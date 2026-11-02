using System.Globalization;
using Inostvor.Rendering.Plot;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Inostvor.App.Controls;

/// <summary>
/// Uređivač tablice stilova ispisa: redak po boji objekta (RGB) s bojom ispisa, debljinom, tipom linije, screeningom i sivim; prvi redak
/// („sve ostale boje") je zadani stil. Ugrađena tablica se ne mijenja: sprema se kao korisnička kopija pod novim imenom.
/// </summary>
internal static class PlotStyleEditor
{
    private static readonly string[] Linetypes = ["(kao objekt)", "Continuous", "Dashed", "Center", "DashDot", "Dot"];

    private sealed class Row
    {
        public TextBox Color { get; } = Field(92, "RRGGBB");

        public Border Swatch { get; } = new() { Width = 22, Height = 22, CornerRadius = new CornerRadius(3), BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(120, 128, 128, 128)), BorderThickness = new Thickness(1) };

        public TextBox OutColor { get; } = Field(92, "kao objekt");

        public TextBox Weight { get; } = Field(70, "kao objekt");

        public TextBox Screening { get; } = Field(60, "100");

        public CheckBox Gray { get; } = new() { MinWidth = 0, Width = 32, VerticalAlignment = VerticalAlignment.Center };

        public ComboBox Linetype { get; } = new() { Width = 120, FontSize = 12, MinHeight = 0, Padding = new Thickness(6, 3, 6, 3), ItemsSource = Linetypes, SelectedIndex = 0 };

        public Button Remove { get; } = new() { Content = "×", Padding = new Thickness(8, 0, 8, 0), MinHeight = 0 };

        public FrameworkElement[] Cells => [Color, Swatch, OutColor, Weight, Screening, Gray, Linetype, Remove];
    }

    public static async Task<PlotStyleTable?> ShowAsync(XamlRoot xamlRoot, PlotStyleTable source, PlotStyleLibrary library)
    {
        ArgumentNullException.ThrowIfNull(xamlRoot);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(library);

        var name = new TextBox { Text = source.IsBuiltIn ? source.Name + " (moja)" : source.Name, FontSize = 12, MinHeight = 0, Padding = new Thickness(6, 3, 6, 3), Width = 360 };
        var description = new TextBox { Text = source.Description, FontSize = 12, MinHeight = 0, Padding = new Thickness(6, 3, 6, 3), Width = 360 };
        var error = new TextBlock { Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 255, 120, 90)), FontSize = 12, TextWrapping = TextWrapping.Wrap };

        var defaultRow = new Row();
        Fill(defaultRow, source.Default);
        defaultRow.Color.Text = "*";
        defaultRow.Color.IsEnabled = false;
        defaultRow.Remove.Visibility = Visibility.Collapsed;
        defaultRow.Swatch.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(40, 128, 128, 128));

        var rows = new List<Row>();
        var list = new StackPanel { Spacing = 4 };
        list.Children.Add(HeaderRow());
        list.Children.Add(Wrap(defaultRow));

        void AddRow(Row row)
        {
            rows.Add(row);
            list.Children.Add(Wrap(row));
            row.Color.TextChanged += (_, _) => UpdateSwatch(row);
            row.Remove.Click += (_, _) =>
            {
                _ = rows.Remove(row);
                list.Children.Remove((UIElement)row.Remove.Tag!);
            };
            UpdateSwatch(row);
        }

        StackPanel Wrap(Row row)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            foreach (var cell in row.Cells)
            {
                panel.Children.Add(cell);
            }

            row.Remove.Tag = panel;
            return panel;
        }

        foreach (var (rgb, entry) in source.ByColor.OrderBy(p => p.Key))
        {
            var row = new Row();
            row.Color.Text = PlotStyleLibrary.ToHex(rgb).TrimStart('#');
            Fill(row, entry);
            AddRow(row);
        }

        var add = new Button { Content = "Dodaj boju", Padding = new Thickness(10, 4, 10, 4) };
        add.Click += (_, _) => AddRow(new Row());

        var content = new StackPanel { Spacing = 8, Width = 760 };
        content.Children.Add(new TextBlock { Text = "Naziv", FontSize = 11, Opacity = 0.75 });
        content.Children.Add(name);
        content.Children.Add(new TextBlock { Text = "Opis", FontSize = 11, Opacity = 0.75 });
        content.Children.Add(description);
        content.Children.Add(new TextBlock { Text = "Stilovi po boji objekta (boja ispisa/debljina/tip prazni = zadrži svojstvo objekta; screening 100 = puna boja)", FontSize = 11, Opacity = 0.75, TextWrapping = TextWrapping.Wrap });
        content.Children.Add(new ScrollViewer { MaxHeight = 320, Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        content.Children.Add(add);
        content.Children.Add(error);

        var dialog = new ContentDialog
        {
            Title = source.IsBuiltIn ? "Nova tablica stilova ispisa (kopija: " + source.Name + ")" : "Tablica stilova ispisa",
            Content = content,
            PrimaryButtonText = "Spremi i odaberi",
            SecondaryButtonText = source.IsBuiltIn ? string.Empty : "Obriši tablicu",
            CloseButtonText = "Odustani",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = xamlRoot,
        };
        dialog.Resources["ContentDialogMinWidth"] = 820.0;
        dialog.Resources["ContentDialogMaxWidth"] = 820.0;

        PlotStyleTable? saved = null;
        dialog.PrimaryButtonClick += (_, args) =>
        {
            var problem = TryBuild(name.Text, description.Text, defaultRow, rows, out var table);
            if (problem is not null || table is null)
            {
                error.Text = problem;
                args.Cancel = true;
                return;
            }

            try
            {
                library.Save(table);
                saved = table;
            }
#pragma warning disable CA1031 // greška zapisa se prikazuje u dijalogu
            catch (Exception ex)
#pragma warning restore CA1031
            {
                error.Text = "Spremanje nije uspjelo: " + ex.Message;
                args.Cancel = true;
            }
        };

        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Secondary && !source.IsBuiltIn)
        {
            _ = library.Delete(source.Name);
            return PlotStyleTables.Color;
        }

        return result == ContentDialogResult.Primary ? saved : null;
    }

    private static TextBox Field(double width, string placeholder)
        => new() { Width = width, PlaceholderText = placeholder, FontSize = 12, MinHeight = 0, Padding = new Thickness(6, 3, 6, 3) };

    private static StackPanel HeaderRow()
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var (text, width) in new[] { ("Boja objekta", 92.0 + 28), ("Boja ispisa", 92.0), ("Debljina mm", 70.0), ("Screening %", 60.0), ("Sivo", 32.0), ("Tip linije", 120.0) })
        {
            panel.Children.Add(new TextBlock { Text = text, Width = width, FontSize = 11, Opacity = 0.75, TextTrimming = TextTrimming.CharacterEllipsis });
        }

        return panel;
    }

    private static void Fill(Row row, PlotStyleEntry entry)
    {
        row.OutColor.Text = entry.Color is { } c ? PlotStyleLibrary.ToHex(c).TrimStart('#') : string.Empty;
        row.Weight.Text = entry.LineweightMm is { } w ? w.ToString("0.###", CultureInfo.InvariantCulture) : string.Empty;
        row.Screening.Text = entry.Screening.ToString(CultureInfo.InvariantCulture);
        row.Gray.IsChecked = entry.Grayscale;
        var index = entry.Linetype is null ? 0 : Array.FindIndex(Linetypes, l => string.Equals(l, entry.Linetype, StringComparison.OrdinalIgnoreCase));
        row.Linetype.SelectedIndex = Math.Max(index, 0);
    }

    private static void UpdateSwatch(Row row)
    {
        row.Swatch.Background = PlotStyleLibrary.TryParseHex(row.Color.Text, out var rgb)
            ? new SolidColorBrush(Windows.UI.Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb))
            : new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0));
    }

    private static string? ParseEntry(Row row, string label, out PlotStyleEntry entry)
    {
        entry = new PlotStyleEntry();
        uint? color = null;
        if (!string.IsNullOrWhiteSpace(row.OutColor.Text))
        {
            if (!PlotStyleLibrary.TryParseHex(row.OutColor.Text, out var rgb))
            {
                return label + ": boja ispisa mora biti RRGGBB (npr. 000000).";
            }

            color = rgb;
        }

        double? weight = null;
        if (!string.IsNullOrWhiteSpace(row.Weight.Text))
        {
            if (!double.TryParse(row.Weight.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var w) || !(w > 0) || w > 5)
            {
                return label + ": debljina mora biti između 0 i 5 mm.";
            }

            weight = w;
        }

        var screening = 100;
        if (!string.IsNullOrWhiteSpace(row.Screening.Text)
            && (!int.TryParse(row.Screening.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out screening) || screening is < 0 or > 100))
        {
            return label + ": screening mora biti cijeli broj 0–100.";
        }

        var linetype = row.Linetype.SelectedIndex > 0 ? Linetypes[row.Linetype.SelectedIndex] : null;
        entry = new PlotStyleEntry(color, weight, screening, row.Gray.IsChecked == true, linetype);
        return null;
    }

    private static string? TryBuild(string name, string description, Row defaultRow, List<Row> rows, out PlotStyleTable? table)
    {
        table = null;
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Upišite naziv tablice.";
        }

        if (PlotStyleTables.BuiltIn.Any(t => string.Equals(t.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            return "Naziv pripada ugrađenoj tablici; odaberite drugi.";
        }

        if (ParseEntry(defaultRow, "Ostale boje", out var defaultEntry) is { } defaultProblem)
        {
            return defaultProblem;
        }

        var byColor = new Dictionary<uint, PlotStyleEntry>();
        for (var i = 0; i < rows.Count; i++)
        {
            var label = "Redak " + (i + 1).ToString(CultureInfo.InvariantCulture);
            if (!PlotStyleLibrary.TryParseHex(rows[i].Color.Text, out var rgb))
            {
                return label + ": boja objekta mora biti RRGGBB (npr. FF0000).";
            }

            if (ParseEntry(rows[i], label, out var entry) is { } problem)
            {
                return problem;
            }

            byColor[rgb] = entry;
        }

        table = new PlotStyleTable(name, description, defaultEntry, byColor);
        return null;
    }
}
