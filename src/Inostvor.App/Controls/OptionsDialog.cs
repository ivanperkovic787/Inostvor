using Inostvor.App.Services;
using Inostvor.Cad;
using Inostvor.ViewModels.Cad;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Inostvor.App.Controls;

/// <summary>Mod aplikacije iz kojeg je dijalog otvoren (sadržaj stranica može ovisiti o njemu).</summary>
internal enum OptionsMode
{
    Cad,
    Job,
    SinglePart,
}

/// <summary>Jedna kartica dijaloga Opcije. Nova kartica = nova implementacija + jedan red u <see cref="OptionsDialog.BuildPages"/>.</summary>
internal interface IOptionsPage
{
    string Title { get; }

    UIElement Content { get; }

    /// <summary>Tekst greške (dijalog se ne zatvara) ili <c>null</c> kad je sve ispravno.</summary>
    string? Validate();

    /// <summary>Trajno sprema i primjenjuje postavke kartice. Baca iznimku ako spremanje ne uspije.</summary>
    void Apply();
}

/// <summary>
/// Dijalog Alati → Opcije: lijevo popis kartica, desno sadržaj odabrane kartice. Jedan dijalog za sve modove (CAD, JOB, Single Part);
/// otvara se iz izbornika Alati i desnim klikom na alatnu traku svakog moda.
/// </summary>
internal static class OptionsDialog
{
    private const double Width = 900;

    public static async Task ShowAsync(XamlRoot xamlRoot, CadViewerViewModel cad, OptionsMode mode)
    {
        ArgumentNullException.ThrowIfNull(xamlRoot);
        ArgumentNullException.ThrowIfNull(cad);

        var pages = BuildPages(cad, mode);
        var host = new Border { MinHeight = 440 };
        var status = new TextBlock
        {
            Margin = new Thickness(0, 8, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xF4, 0x47, 0x47)),
        };

        var nav = new ListView { SelectionMode = ListViewSelectionMode.Single, Width = 190, Padding = new Thickness(0, 4, 0, 4) };
        foreach (var page in pages)
        {
            nav.Items.Add(new TextBlock { Text = page.Title, Margin = new Thickness(6, 8, 6, 8), FontSize = 13 });
        }

        nav.SelectionChanged += (_, _) =>
        {
            if (nav.SelectedIndex >= 0)
            {
                host.Child = pages[nav.SelectedIndex].Content;
            }
        };
        nav.SelectedIndex = 0;

        var navFrame = new Border
        {
            Child = nav,
            Margin = new Thickness(0, 0, 12, 0),
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(1),
            BorderBrush = OptionsDialog.ThemeBrush("DividerStrokeColorDefaultBrush"),
            Background = OptionsDialog.ThemeBrush("LayerFillColorDefaultBrush"),
        };
        var grid = new Grid { Width = Width - 80 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumn(host, 1);
        Grid.SetRow(status, 1);
        Grid.SetColumnSpan(status, 2);
        grid.Children.Add(navFrame);
        grid.Children.Add(host);
        grid.Children.Add(status);

        var dialog = new ContentDialog
        {
            Title = "Opcije",
            Content = grid,
            PrimaryButtonText = "U redu",
            CloseButtonText = "Odustani",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = xamlRoot,
        };
        dialog.Resources["ContentDialogMinWidth"] = Width;
        dialog.Resources["ContentDialogMaxWidth"] = Width;
        dialog.PrimaryButtonClick += (_, args) =>
        {
            foreach (var page in pages)
            {
                if (page.Validate() is { } error)
                {
                    status.Text = page.Title + ": " + error;
                    args.Cancel = true;
                    return;
                }
            }

            try
            {
                foreach (var page in pages)
                {
                    page.Apply();
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                status.Text = "Spremanje nije uspjelo: " + ex.Message;
                args.Cancel = true;
            }
        };

        _ = await dialog.ShowAsync();
    }

    /// <summary>Kist iz teme aplikacije (isti ključevi kao u XAML-u); ako ključa nema, prozirna — dijalog se ne smije srušiti zbog boje.</summary>
    internal static Brush ThemeBrush(string key)
        => Application.Current.Resources.TryGetValue(key, out var value) && value is Brush brush
            ? brush
            : new SolidColorBrush(Microsoft.UI.Colors.Transparent);

    private static IOptionsPage[] BuildPages(CadViewerViewModel cad, OptionsMode mode) => [new UserSettingsPage(cad, mode), new UiColorsPage()];
}

/// <summary>Kartica „Prikaz → Boje sučelja": akcentna boja ikona (zadano narančasta).</summary>
internal sealed class UiColorsPage : IOptionsPage
{
    private readonly ComboBox _preset = new() { MinWidth = 220 };
    private readonly TextBox _hex = new() { Width = 130, PlaceholderText = "#AARRGGBB", MaxLength = 9 };
    private readonly Border _swatch = new() { Width = 28, Height = 28, CornerRadius = new CornerRadius(4) };

    public UiColorsPage()
    {
        Title = "Prikaz: boje sučelja";
        foreach (var (name, _) in Services.CadUiColors.Presets)
        {
            _preset.Items.Add(name);
        }

        _hex.Text = Services.CadUiColors.CurrentAccentHex;
        _preset.SelectedIndex = IndexOf(_hex.Text);
        _preset.SelectionChanged += (_, _) =>
        {
            if (_preset.SelectedIndex >= 0)
            {
                _hex.Text = Services.CadUiColors.Presets[_preset.SelectedIndex].Hex;
            }
        };
        _hex.TextChanged += (_, _) =>
        {
            if (Services.CadUiColors.TryParse(_hex.Text, out var color))
            {
                _swatch.Background = new SolidColorBrush(color);
            }
        };
        _swatch.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xFF, 0x9F, 0x1C));
        if (Services.CadUiColors.TryParse(_hex.Text, out var current))
        {
            _swatch.Background = new SolidColorBrush(current);
        }

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        row.Children.Add(_preset);
        row.Children.Add(_hex);
        row.Children.Add(_swatch);

        var root = new StackPanel { Spacing = 10 };
        root.Children.Add(new TextBlock { Text = "Akcentna boja ikona", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontSize = 14 });
        root.Children.Add(new TextBlock
        {
            Text = "Boja detalja na ikonama alatnih traka (zadano narančasta). Izbor ili #RRGGBB / #AARRGGBB; primjenjuje se odmah po „U redu“.",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.75,
        });
        root.Children.Add(row);
        Content = root;
    }

    public string Title { get; }

    public UIElement Content { get; }

    public string? Validate() => Services.CadUiColors.TryParse(_hex.Text, out _) ? null : "Boja mora biti u obliku #RRGGBB ili #AARRGGBB.";

    public void Apply() => Services.CadUiColors.SaveAndApply(_hex.Text.Trim());

    private static int IndexOf(string hex)
    {
        for (var i = 0; i < Services.CadUiColors.Presets.Count; i++)
        {
            if (string.Equals(Services.CadUiColors.Presets[i].Hex, hex, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }
}

/// <summary>Kartica „Korisničke postavke": aliasi naredbi, mjesto datoteka postavki i zadane vrste snapa.</summary>
internal sealed class UserSettingsPage : IOptionsPage
{
    private static readonly Windows.UI.Color Accent = Windows.UI.Color.FromArgb(255, 0xFF, 0x9F, 0x1C);

    private readonly CadViewerViewModel _cad;
    private readonly StackPanel _aliasRows = new() { Spacing = 4 };
    private readonly List<(TextBox Alias, ComboBox Command, UIElement Row)> _rows = [];
    private readonly TextBlock _aliasError = new() { TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xF4, 0x47, 0x47)) };
    private readonly List<(CheckBox Box, CadSnapKinds Kind)> _snapBoxes = [];

    public UserSettingsPage(CadViewerViewModel cad, OptionsMode mode)
    {
        _cad = cad;
        Title = "Korisničke postavke";

        var root = new StackPanel { Spacing = 14 };
        if (mode != OptionsMode.Cad)
        {
            root.Children.Add(new TextBlock
            {
                Text = "Ove postavke vrijede za CAD modul i primjenjuju se kad ga sljedeći put otvoriš.",
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.75,
            });
        }

        root.Children.Add(Section("Aliasi naredbi", BuildAliases()));
        root.Children.Add(Section("Datoteke postavki", BuildFiles()));
        root.Children.Add(Section("Zadane vrste object snapa (za svaki novi crtež)", BuildSnaps()));
        Content = new ScrollViewer { Content = root, MaxHeight = 520, Padding = new Thickness(0, 0, 12, 0) };
    }

    public string Title { get; }

    public UIElement Content { get; }

    public string? Validate()
    {
        var aliases = new List<string>();
        foreach (var (alias, command, _) in _rows)
        {
            if (IsBlank(alias, command))
            {
                continue;
            }

            var error = CadAliasTable.ValidateEntry(alias.Text, command.SelectedItem as string, aliases);
            if (error is not null)
            {
                return error;
            }

            aliases.Add(alias.Text.Trim());
        }

        return null;
    }

    public void Apply()
    {
        var entries = _rows
            .Where(r => !IsBlank(r.Alias, r.Command))
            .Select(r => new KeyValuePair<string, string>(r.Alias.Text.Trim(), (string)r.Command.SelectedItem))
            .ToList();
        var table = CadAliasTable.FromEntries(entries);
        table.Save(CadUserSettings.AliasPath);

        var kinds = CadSnapKinds.None;
        foreach (var (box, kind) in _snapBoxes)
        {
            if (box.IsChecked == true)
            {
                kinds |= kind;
            }
        }

        new CadUserOptions(kinds).Save(CadUserSettings.OptionsPath);
        _cad.UseAliases(table);
        _cad.UseDefaultSnapKinds(kinds);
    }

    private static bool IsBlank(TextBox alias, ComboBox command) => string.IsNullOrWhiteSpace(alias.Text) && command.SelectedItem is null;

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

    private StackPanel BuildAliases()
    {
        var panel = new StackPanel { Spacing = 8 };
        var head = NewRowGrid();
        head.Children.Add(Cell(new TextBlock { Text = "Alias", Opacity = 0.7 }, 0));
        head.Children.Add(Cell(new TextBlock { Text = "Naredba", Opacity = 0.7 }, 1));
        panel.Children.Add(head);

        foreach (var entry in _cad.Aliases.Entries)
        {
            AddRow(entry.Key, entry.Value);
        }

        panel.Children.Add(_aliasRows);

        var add = new Button { Content = "Dodaj alias" };
        add.Click += (_, _) =>
        {
            AddRow(string.Empty, null);
            Revalidate();
        };
        var reset = new Button { Content = "Vrati zadano" };
        reset.Click += (_, _) =>
        {
            _rows.Clear();
            _aliasRows.Children.Clear();
            foreach (var entry in CadAliasTable.Defaults.Entries)
            {
                AddRow(entry.Key, entry.Value);
            }

            Revalidate();
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(add);
        buttons.Children.Add(reset);
        panel.Children.Add(buttons);
        panel.Children.Add(_aliasError);
        return panel;
    }

    private static Grid NewRowGrid()
    {
        var grid = new Grid { ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        return grid;
    }

    private static UIElement Cell(UIElement element, int column)
    {
        Grid.SetColumn((FrameworkElement)element, column);
        return element;
    }

    private void AddRow(string alias, string? command)
    {
        var aliasBox = new TextBox { Text = alias, MinHeight = 0, Padding = new Thickness(6, 4, 6, 4), MaxLength = 24 };
        var commandBox = new ComboBox { ItemsSource = CadAliasTable.Commands, SelectedItem = command, MinHeight = 0, Padding = new Thickness(8, 4, 8, 4), HorizontalAlignment = HorizontalAlignment.Stretch };
        var remove = new Button { Content = new FontIcon { Glyph = "\uE74D", FontSize = 13 }, Padding = new Thickness(8, 4, 8, 4), MinHeight = 0 };
        ToolTipService.SetToolTip(remove, "Obriši alias");

        var grid = NewRowGrid();
        grid.Children.Add(Cell(aliasBox, 0));
        grid.Children.Add(Cell(commandBox, 1));
        grid.Children.Add(Cell(remove, 2));
        var row = (aliasBox, commandBox, (UIElement)grid);
        _rows.Add(row);
        _aliasRows.Children.Add(grid);

        aliasBox.TextChanged += (_, _) => Revalidate();
        commandBox.SelectionChanged += (_, _) => Revalidate();
        remove.Click += (_, _) =>
        {
            _rows.Remove(row);
            _aliasRows.Children.Remove(grid);
            Revalidate();
        };
    }

    private void Revalidate() => _aliasError.Text = Validate() ?? string.Empty;

    private static StackPanel BuildFiles()
    {
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(new TextBlock { Text = "Aliasi: " + CadUserSettings.AliasPath, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        panel.Children.Add(new TextBlock { Text = "Vrste snapa: " + CadUserSettings.OptionsPath, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        panel.Children.Add(new TextBlock
        {
            Text = "Datoteke su obični JSON i mogu se uređivati i izvan aplikacije; ako ne postoje, aplikacija ih stvara sa zadanim vrijednostima.",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.7,
        });
        var open = new Button { Content = "Otvori mapu" };
        open.Click += async (_, _) =>
        {
            try
            {
                Directory.CreateDirectory(CadUserSettings.Directory);
                _ = await Windows.System.Launcher.LaunchFolderPathAsync(CadUserSettings.Directory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                panel.Children.Add(new TextBlock { Text = "Mapu nije moguće otvoriti: " + ex.Message, TextWrapping = TextWrapping.Wrap });
            }
        };
        panel.Children.Add(open);
        return panel;
    }

    private Grid BuildSnaps()
    {
        (string Name, CadSnapKinds? Kind)[] rows =
        [
            ("Završna točka (END)", CadSnapKinds.Endpoint),
            ("Sredina (MID)", CadSnapKinds.Midpoint),
            ("Središte (CEN)", CadSnapKinds.Center),
            ("Geometrijsko središte (GEO)", CadSnapKinds.GeometricCenter),
            ("Čvor (NOD) — nije podržano", null),
            ("Kvadrant (QUA)", CadSnapKinds.Quadrant),
            ("Sjecište (INT)", CadSnapKinds.Intersection),
            ("Produžetak (EXT)", CadSnapKinds.Extension),
            ("Umetanje (INS) — nije podržano", null),
            ("Okomito (PER)", CadSnapKinds.Perpendicular),
            ("Tangenta (TAN)", CadSnapKinds.Tangent),
            ("Najbliže (NEA)", CadSnapKinds.Nearest),
            ("Prividno sjecište (APP)", CadSnapKinds.ApparentIntersection),
            ("Paralelno (PAR)", CadSnapKinds.Parallel),
        ];
        var grid = new Grid { ColumnSpacing = 16 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var perColumn = (rows.Length + 1) / 2;
        for (var i = 0; i < perColumn; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        for (var i = 0; i < rows.Length; i++)
        {
            var (name, kind) = rows[i];
            var box = new CheckBox
            {
                Content = Inostvor.App.SnapIcons.Label(name, name),
                IsEnabled = kind is not null,
                IsChecked = kind is { } k && (_cad.DefaultSnapKinds & k) == k,
                MinHeight = 0,
            };
            if (kind is { } kk)
            {
                _snapBoxes.Add((box, kk));
            }

            Grid.SetColumn(box, i / perColumn);
            Grid.SetRow(box, i % perColumn);
            grid.Children.Add(box);
        }

        return grid;
    }
}
