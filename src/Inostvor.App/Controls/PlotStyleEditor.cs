using System.Globalization;
using Inostvor.Cad;
using Inostvor.Rendering.Plot;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Inostvor.App.Controls;

/// <summary>
/// Uređivač tablice stilova ispisa po uzoru na CTB uređivače u CAD alatima: lijevo popis svih boja (ACI) s višestrukim odabirom
/// (Ctrl/Shift, „Odaberi sve"), desno svojstva ispisa koja se odjednom primjenjuju na sve odabrane boje (boja na pisaču, sivo, screening,
/// tip linije, debljina). Prvi redak su „sve ostale boje". Ugrađena tablica se ne mijenja: sprema se kao korisnička kopija.
/// </summary>
internal static class PlotStyleEditor
{
    private static readonly string[] Linetypes = ["(kao objekt)", "Continuous", "Dashed", "Center", "DashDot", "Dot"];

    private static readonly double[] Lineweights = [0.05, 0.09, 0.13, 0.15, 0.18, 0.20, 0.25, 0.30, 0.35, 0.40, 0.50, 0.53, 0.60, 0.70, 0.80, 0.90, 1.00, 1.06, 1.20, 1.40, 1.58, 2.00, 2.11];

    private sealed class Item(uint? key, Border outSwatch, TextBlock info, ListViewItem view)
    {
        public uint? Key { get; } = key;

        public Border OutSwatch { get; } = outSwatch;

        public TextBlock Info { get; } = info;

        public ListViewItem View { get; } = view;
    }

    public static async Task<PlotStyleTable?> ShowAsync(XamlRoot xamlRoot, PlotStyleTable source, PlotStyleLibrary library)
    {
        ArgumentNullException.ThrowIfNull(xamlRoot);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(library);

        var working = new Dictionary<uint, PlotStyleEntry>(source.ByColor);
        var defaultEntry = source.Default;
        var syncing = true;
        var items = new List<Item>();

        PlotStyleEntry EntryOf(uint? key) => key is null ? defaultEntry : working.GetValueOrDefault(key.Value, defaultEntry);

        void Store(uint? key, PlotStyleEntry entry)
        {
            if (key is null)
            {
                defaultEntry = entry;
            }
            else
            {
                working[key.Value] = entry;
            }
        }

        var name = new TextBox { Text = source.IsBuiltIn ? source.Name + " (moja)" : source.Name, FontSize = 12, MinHeight = 0, Padding = new Thickness(6, 3, 6, 3), Width = 380 };
        var description = new TextBox { Text = source.Description, FontSize = 12, MinHeight = 0, Padding = new Thickness(6, 3, 6, 3), Width = 380 };
        var error = new TextBlock { Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 255, 120, 90)), FontSize = 12, TextWrapping = TextWrapping.Wrap };

        var list = new ListView { SelectionMode = ListViewSelectionMode.Extended, Height = 380, Width = 340 };

        void Refresh(Item item)
        {
            var entry = EntryOf(item.Key);
            var shown = entry.Color ?? item.Key ?? 0x808080u;
            item.OutSwatch.Background = new SolidColorBrush(entry.Color is null && item.Key is null ? Windows.UI.Color.FromArgb(0, 0, 0, 0) : ColorOf(shown));
            var parts = new List<string>();
            parts.Add(entry.LineweightMm is { } w ? w.ToString("0.00", CultureInfo.InvariantCulture) + " mm" : "debljina objekta");
            if (entry.Screening < 100)
            {
                parts.Add(entry.Screening.ToString(CultureInfo.InvariantCulture) + " %");
            }

            if (entry.Grayscale)
            {
                parts.Add("sivo");
            }

            if (entry.Linetype is { } lt)
            {
                parts.Add(lt);
            }

            item.Info.Text = string.Join(" · ", parts);
        }

        void AddItem(uint? key, string label)
        {
            var swatch = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Microsoft.UI.Colors.Gray) };
            if (key is { } rgb)
            {
                swatch.Background = new SolidColorBrush(ColorOf(rgb));
            }

            var outSwatch = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Microsoft.UI.Colors.Gray) };
            var info = new TextBlock { FontSize = 11, Opacity = 0.75, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(swatch);
            var text = new TextBlock { Text = label, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            Grid.SetColumn(outSwatch, 2);
            row.Children.Add(outSwatch);
            Grid.SetColumn(info, 3);
            row.Children.Add(info);
            var view = new ListViewItem { Content = row, MinHeight = 0, Padding = new Thickness(6, 3, 6, 3) };
            var item = new Item(key, outSwatch, info, view);
            view.Tag = item;
            items.Add(item);
            list.Items.Add(view);
            Refresh(item);
        }

        AddItem(null, "* ostale");
        var seen = new HashSet<uint>();
        for (var aci = 1; aci <= 255; aci++)
        {
            var rgb = CadAci.ToRgb(aci);
            if (seen.Add(rgb))
            {
                AddItem(rgb, "ACI " + aci.ToString(CultureInfo.InvariantCulture));
            }
        }

        // Svojstva odabranih boja.
        var outColor = new AciColorButton(allowNone: true, "kao objekt", null);
        var gray = new CheckBox { Content = "Sivi tonovi (grayscale)", FontSize = 12, MinHeight = 0 };
        var screening = new Slider { Minimum = 0, Maximum = 100, StepFrequency = 5, Width = 190 };
        var screeningText = new TextBlock { FontSize = 12, Width = 44, VerticalAlignment = VerticalAlignment.Center };
        var linetype = new ComboBox { ItemsSource = Linetypes, SelectedIndex = 0, Width = 230, FontSize = 12, MinHeight = 0, Padding = new Thickness(6, 3, 6, 3) };
        var weight = new ComboBox { Width = 230, FontSize = 12, MinHeight = 0, Padding = new Thickness(6, 3, 6, 3) };
        weight.Items.Add("(kao objekt)");
        foreach (var w in Lineweights)
        {
            weight.Items.Add(w.ToString("0.00", CultureInfo.InvariantCulture) + " mm");
        }

        weight.SelectedIndex = 0;
        var selectionTitle = new TextBlock { FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };

        List<Item> Selected() => [.. list.SelectedItems.OfType<ListViewItem>().Select(v => (Item)v.Tag)];

        void Apply(Func<PlotStyleEntry, PlotStyleEntry> change)
        {
            if (syncing)
            {
                return;
            }

            foreach (var item in Selected())
            {
                Store(item.Key, change(EntryOf(item.Key)));
            }

            // Promjena zadanog retka mijenja prikaz svih boja koje ga nasljeđuju, pa se osvježavaju svi retci.
            foreach (var item in items)
            {
                Refresh(item);
            }
        }

        void UpdatePanel()
        {
            var selected = Selected();
            syncing = true;
            selectionTitle.Text = selected.Count == 0 ? "Odaberite boje na popisu" : "Svojstva za odabrano: " + selected.Count.ToString(CultureInfo.InvariantCulture);
            var panelEnabled = selected.Count > 0;
            foreach (var control in new Control[] { outColor, gray, screening, linetype, weight })
            {
                control.IsEnabled = panelEnabled;
            }

            if (panelEnabled)
            {
                var entry = EntryOf(selected[0].Key);
                outColor.Rgb = entry.Color;
                gray.IsChecked = entry.Grayscale;
                screening.Value = entry.Screening;
                screeningText.Text = entry.Screening.ToString(CultureInfo.InvariantCulture) + " %";
                linetype.SelectedIndex = entry.Linetype is null ? 0 : Math.Max(0, Array.FindIndex(Linetypes, l => string.Equals(l, entry.Linetype, StringComparison.OrdinalIgnoreCase)));
                weight.SelectedIndex = entry.LineweightMm is { } lw ? Math.Max(0, Array.FindIndex(Lineweights, x => Math.Abs(x - lw) < 0.004) + 1) : 0;
            }

            syncing = false;
        }

        list.SelectionChanged += (_, _) => UpdatePanel();
        outColor.Changed += (_, _) => Apply(e => e with { Color = outColor.Rgb });
        gray.Checked += (_, _) => Apply(e => e with { Grayscale = true });
        gray.Unchecked += (_, _) => Apply(e => e with { Grayscale = false });
        screening.ValueChanged += (_, _) =>
        {
            screeningText.Text = ((int)screening.Value).ToString(CultureInfo.InvariantCulture) + " %";
            Apply(e => e with { Screening = (int)screening.Value });
        };
        linetype.SelectionChanged += (_, _) => Apply(e => e with { Linetype = linetype.SelectedIndex > 0 ? Linetypes[linetype.SelectedIndex] : null });
        weight.SelectionChanged += (_, _) => Apply(e => e with { LineweightMm = weight.SelectedIndex > 0 ? Lineweights[weight.SelectedIndex - 1] : null });

        var selectAll = PlotUi.Raised(new Button { Content = "Odaberi sve" });
        selectAll.Click += (_, _) => list.SelectAll();
        var selectNone = PlotUi.Raised(new Button { Content = "Poništi odabir" });
        selectNone.Click += (_, _) => list.SelectedItems.Clear();
        var allBlack = PlotUi.Raised(new Button { Content = "Odabrane → crno" });
        allBlack.Click += (_, _) => Apply(e => e with { Color = 0x000000 });
        var resetSel = PlotUi.Raised(new Button { Content = "Odabrane → kao objekt" });
        resetSel.Click += (_, _) => Apply(_ => new PlotStyleEntry());

        var leftButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        leftButtons.Children.Add(selectAll);
        leftButtons.Children.Add(selectNone);
        var left = new StackPanel { Spacing = 6 };
        left.Children.Add(Heading("Boje (stilovi ispisa)"));
        left.Children.Add(leftButtons);
        left.Children.Add(new Border { BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(70, 128, 128, 128)), CornerRadius = new CornerRadius(4), Child = list });

        var right = new StackPanel { Spacing = 8, Width = 300 };
        right.Children.Add(Heading("Svojstva"));
        right.Children.Add(selectionTitle);
        right.Children.Add(Label("Boja na pisaču"));
        right.Children.Add(outColor);
        right.Children.Add(gray);
        right.Children.Add(Label("Screening (jakost boje)"));
        var screeningRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        screeningRow.Children.Add(screening);
        screeningRow.Children.Add(screeningText);
        right.Children.Add(screeningRow);
        right.Children.Add(Label("Tip linije"));
        right.Children.Add(linetype);
        right.Children.Add(Label("Debljina linije"));
        right.Children.Add(weight);
        var quick = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 8, 0, 0) };
        quick.Children.Add(allBlack);
        quick.Children.Add(resetSel);
        right.Children.Add(quick);

        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
        var nameBox = new StackPanel { Spacing = 2 };
        nameBox.Children.Add(Label("Naziv"));
        nameBox.Children.Add(name);
        var descBox = new StackPanel { Spacing = 2 };
        descBox.Children.Add(Label("Opis"));
        descBox.Children.Add(description);
        head.Children.Add(nameBox);
        head.Children.Add(descBox);

        var body = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 20 };
        body.Children.Add(left);
        body.Children.Add(right);

        var content = new StackPanel { Spacing = 10, Width = 720 };
        content.Children.Add(head);
        content.Children.Add(body);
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
        dialog.Resources["ContentDialogMinWidth"] = 800.0;
        dialog.Resources["ContentDialogMaxWidth"] = 800.0;

        PlotStyleTable? saved = null;
        dialog.PrimaryButtonClick += (_, args) =>
        {
            var problem = TryBuild(name.Text, description.Text, defaultEntry, working, out var table);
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

        syncing = false;
        list.SelectedIndex = 0;
        UpdatePanel();

        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Secondary && !source.IsBuiltIn)
        {
            _ = library.Delete(source.Name);
            return PlotStyleTables.Color;
        }

        return result == ContentDialogResult.Primary ? saved : null;
    }

    private static TextBlock Heading(string text) => new() { Text = text, FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };

    private static TextBlock Label(string text) => new() { Text = text, FontSize = 11, Opacity = 0.75 };

    private static Windows.UI.Color ColorOf(uint rgb) => Windows.UI.Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    private static string? TryBuild(string name, string description, PlotStyleEntry defaultEntry, Dictionary<uint, PlotStyleEntry> working, out PlotStyleTable? table)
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

        var byColor = working.Where(p => p.Value != defaultEntry).ToDictionary(p => p.Key, p => p.Value);
        table = new PlotStyleTable(name, description, defaultEntry, byColor);
        return null;
    }
}
