using Inostvor.App.Services;
using Inostvor.Cad;
using Inostvor.ViewModels.Cad;
using Microsoft.Extensions.DependencyInjection;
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

    public static async Task ShowAsync(XamlRoot xamlRoot, CadViewerViewModel cad, OptionsMode mode, Action? openLayers = null)
    {
        ArgumentNullException.ThrowIfNull(xamlRoot);
        ArgumentNullException.ThrowIfNull(cad);

        var launch = new LaunchState();
        var pages = BuildPages(cad, mode, launch, openLayers);
        var selected = 0;
        while (true)
        {
            launch.Pending = null;
            var (dialog, host) = BuildDialog(xamlRoot, pages, selected, launch);
            var result = await dialog.ShowAsync();
            if (result != ContentDialogResult.Primary)
            {
                Services.CadUiColors.RevertPreview(); // Odustani: vrati teme/boje JOB-a koje su se gledale uživo
            }

            host.Child = null; // sadržaj kartica se ponovno koristi u sljedećem dijalogu (nema dva roditelja)
            if (launch.Pending is not { } pending)
            {
                break;
            }

            selected = Array.IndexOf(pages, pending);
            await pending.Launch();
            if (!pending.Reopen)
            {
                break;
            }
        }
    }

    private static (ContentDialog Dialog, Border Host) BuildDialog(XamlRoot xamlRoot, IOptionsPage[] pages, int selected, LaunchState launch)
    {
        var host = new Border { MinHeight = 440 };
        var status = new TextBlock
        {
            Margin = new Thickness(0, 8, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xF4, 0x47, 0x47)),
        };

        var nav = new ListView { SelectionMode = ListViewSelectionMode.Single, Width = 230, Padding = new Thickness(0, 4, 0, 4) };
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
        nav.SelectedIndex = Math.Clamp(selected, 0, pages.Length - 1);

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
        launch.Dialog = dialog;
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
        return (dialog, host);
    }

    /// <summary>Kist iz teme aplikacije (isti ključevi kao u XAML-u); ako ključa nema, prozirna — dijalog se ne smije srušiti zbog boje.</summary>
    internal static Brush ThemeBrush(string key)
        => Application.Current.Resources.TryGetValue(key, out var value) && value is Brush brush
            ? brush
            : new SolidColorBrush(Microsoft.UI.Colors.Transparent);

    /// <summary>Zajedničko stanje dijaloga i kartica koje otvaraju drugi prozor (ContentDialog može biti otvoren samo jedan).</summary>
    internal sealed class LaunchState
    {
        public ContentDialog? Dialog { get; set; }

        public LaunchPage? Pending { get; set; }
    }

    private static IOptionsPage[] BuildPages(CadViewerViewModel cad, OptionsMode mode, LaunchState launch, Action? openLayers) =>
        mode == OptionsMode.Job
            ? [new JobDefaultsPage(), new UiColorsPage(mode)] // JOB: zadana nova pozicija i boje sučelja JOB-a; ostale kartice su CAD opcije
            : BuildCadPages(cad, mode, launch, openLayers);

    private static IOptionsPage[] BuildCadPages(CadViewerViewModel cad, OptionsMode mode, LaunchState launch, Action? openLayers) =>
    [
        new AliasesPage(cad, mode),
        new SnapsPage(cad, mode),
        new LaunchPage(launch, "Slojevi (Layers)", "Upravitelj slojeva: novi, izmjena i brisanje slojeva, boja, tip i debljina linije, ispis.", "Otvori upravitelj slojeva", OptionsUi.LayersIcon(), () =>
        {
            openLayers?.Invoke();
            return Task.CompletedTask;
        }, reopen: false),
        new LaunchPage(launch, "Stilovi kota (Dimension Style)", "Stilovi kotiranja: novi, izmjena, brisanje, trenutni stil i promjena stila postojećih kota. Font teksta kota postavlja se ovdje, u odjeljku Tekst; za naredbe TEXT i MTEXT služi kartica „Stil teksta“.", "Otvori stilove kota", OptionsUi.DimStyleIcon(), () => DimStyleDialog.ShowAsync(launch.Dialog!.XamlRoot, cad), reopen: true),
        new TextStylePage(cad),
        new PointStylePage(cad),
        new UnitsPage(cad),
        new UiColorsPage(mode),
    ];
}

/// <summary>Kartica „Stil teksta (Text Style)": font, visina, širina i nagib za TEXT i MTEXT. Sprema se s crtežom i postaje zadani za nove crteže (kote imaju svoj stil).</summary>
internal sealed class TextStylePage : IOptionsPage
{
    private readonly CadViewerViewModel _cad;
    private readonly ComboBox _font = new() { MinWidth = 260 };
    private readonly TextBox _height = new() { Width = 120 };
    private readonly TextBox _width = new() { Width = 120 };
    private readonly TextBox _oblique = new() { Width = 120 };
    private readonly List<string> _families;

    public TextStylePage(CadViewerViewModel cad)
    {
        _cad = cad;
        Title = "Stil teksta (Text Style)";
        _families = [.. cad.TextFontFamilies()];
        for (var i = 0; i < _families.Count; i++)
        {
            var index = i;
            var family = _families[i];
            var item = new ComboBoxItem { Content = family.Length == 0 ? "Ugrađeni jednolinijski" : family };

            // Živi preview pri listanju otvorenog popisa strelicama: čim stavka dobije fokus (plava crta), uzorak prikazuje taj font.
            // Enter/klik potvrđuje (SelectionChanged), Esc zatvara popis i vraća uzorak na stvarno odabrani font.
            item.GotFocus += (_, _) =>
            {
                if (_font.IsDropDownOpen)
                {
                    ShowFamilyPreview(index);
                }
            };
            _font.Items.Add(item);
        }

        _font.DropDownClosed += (_, _) => UpdatePreview();

        var s = cad.TextStyle;
        _font.SelectedIndex = Math.Max(0, _families.FindIndex(f => string.Equals(f, s.Family, StringComparison.OrdinalIgnoreCase)));
        _height.Text = Fmt(s.Height);
        _width.Text = Fmt(s.WidthFactor);
        _oblique.Text = Fmt(s.ObliqueDegrees);

        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(OptionsUi.Note("Stil naredbi TEXT i MTEXT. Sprema se s crtežom, a postaje i zadani stil za svaki novi crtež. Kote imaju zaseban stil (Stilovi kota). Vrijedi za nove tekstove po „U redu“."));
        body.Children.Add(new TextBlock { Text = "Font" });
        body.Children.Add(_font);
        body.Children.Add(new TextBlock { Text = "Zadana visina slova (jedinice crteža)" });
        body.Children.Add(_height);
        body.Children.Add(new TextBlock { Text = "Faktor širine (1 = normalno)" });
        body.Children.Add(_width);
        body.Children.Add(new TextBlock { Text = "Nagib (stupnjevi, 0 = uspravno)" });
        body.Children.Add(_oblique);

        // Živi pregled: izgled uzorka slijedi font, visinu, širinu i nagib čim se išta promijeni u dijalogu.
        body.Children.Add(new TextBlock { Text = "Pregled", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 0) });
        _previewText.RenderTransformOrigin = new Windows.Foundation.Point(0, 1);
        _previewText.RenderTransform = _previewTransform;
        body.Children.Add(new Border
        {
            MinHeight = 90,
            Padding = new Thickness(12, 8, 12, 8),
            CornerRadius = new CornerRadius(4),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x10, 0x10, 0x10)),
            Child = _previewText,
        });
        _font.SelectionChanged += (_, _) => UpdatePreview();
        _height.TextChanged += (_, _) => UpdatePreview();
        _width.TextChanged += (_, _) => UpdatePreview();
        _oblique.TextChanged += (_, _) => UpdatePreview();
        UpdatePreview();
        Content = OptionsUi.Section(Title, body);
    }

    private readonly TextBlock _previewText = new() { Text = "Primjer teksta ŠĐČĆŽ 0123", Foreground = new SolidColorBrush(Microsoft.UI.Colors.White), VerticalAlignment = VerticalAlignment.Center };
    private readonly Microsoft.UI.Xaml.Media.CompositeTransform _previewTransform = new();

    private void ShowFamilyPreview(int index)
    {
        var family = index >= 0 && index < _families.Count ? _families[index] : string.Empty;
        _previewText.FontFamily = new Microsoft.UI.Xaml.Media.FontFamily(family.Length == 0 ? "Consolas" : family);
    }

    private void UpdatePreview()
    {
        var family = _font.SelectedIndex >= 0 && _font.SelectedIndex < _families.Count ? _families[_font.SelectedIndex] : string.Empty;
        _previewText.FontFamily = new Microsoft.UI.Xaml.Media.FontFamily(family.Length == 0 ? "Consolas" : family);
        if (TryNumber(_height.Text, out var h))
        {
            // Visina slova u pregledu: razmjerno unesenoj, ali u čitljivom rasponu 14–56 px.
            _previewText.FontSize = Math.Clamp(h * 4, 14, 56);
        }

        _previewTransform.ScaleX = TryNumber(_width.Text, out var w) && w > 0 ? Math.Clamp(w, 0.1, 5) : 1;
        _previewTransform.SkewX = TryNumber(_oblique.Text, out var o) ? -Math.Clamp(o, -85, 85) : 0;
    }

    public string Title { get; }

    public UIElement Content { get; }

    public string? Validate() => TryBuild(out _) ? null : "Visina i faktor širine moraju biti brojevi veći od nule, a nagib broj između -85 i 85.";

    public void Apply()
    {
        if (!TryBuild(out var style))
        {
            return;
        }

        _cad.ApplyTextStyle(style);
        new CadUserOptions(_cad.DefaultSnapKinds) { PointStyle = _cad.PointStyle, TextStyle = style }.Save(CadUserSettings.OptionsPath);
    }

    private bool TryBuild(out CadTextStyle style)
    {
        style = CadTextStyle.Default;
        if (!TryNumber(_height.Text, out var h) || !TryNumber(_width.Text, out var w) || !TryNumber(_oblique.Text, out var o))
        {
            return false;
        }

        style = new CadTextStyle(_families[Math.Max(0, _font.SelectedIndex)], h, w, o);
        return style.IsValid;
    }

    private static string Fmt(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    private static bool TryNumber(string text, out double value)
        => double.TryParse(text.Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
}

/// <summary>Kartica „Prikaz (boje sučelja)": akcentna boja ikona (zadano narančasta).
internal sealed class UiColorsPage : IOptionsPage
{
    private readonly ComboBox _preset = new() { MinWidth = 220 };
    private readonly TextBox _hex = new() { Width = 130, PlaceholderText = "#AARRGGBB", MaxLength = 9 };
    private readonly Border _swatch = new() { Width = 28, Height = 28, CornerRadius = new CornerRadius(4) };
    private readonly TextBox _bgHex = new() { Width = 130, PlaceholderText = "#AARRGGBB", MaxLength = 9 };
    private readonly Border _bgSwatch = new() { Width = 28, Height = 28, CornerRadius = new CornerRadius(4) };

    private readonly bool _jobOnly;

    public UiColorsPage(OptionsMode mode)
    {
        _jobOnly = mode == OptionsMode.Job;
        Title = "Prikaz (boje sučelja)";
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

        _bgHex.Text = Services.CadUiColors.CurrentBackgroundHex;
        _bgHex.TextChanged += (_, _) =>
        {
            if (Services.CadUiColors.TryParse(_bgHex.Text, out var bg))
            {
                _bgSwatch.Background = new SolidColorBrush(bg);
            }

            PreviewCadColors(); // živi preview CAD-a; „Odustani" vraća staro
        };
        if (Services.CadUiColors.TryParse(_bgHex.Text, out var bgCurrent))
        {
            _bgSwatch.Background = new SolidColorBrush(bgCurrent);
        }

        var bgRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        bgRow.Children.Add(_bgHex);
        bgRow.Children.Add(_bgSwatch);
        bgRow.Children.Add(PickerButton(_bgHex));
        foreach (var (name, hex) in new[] { ("Crna", "#FF000000"), ("Tamno siva", "#FF1E1E1E"), ("Bijela", "#FFFFFFFF") })
        {
            var quick = new Button { Content = name, Padding = new Thickness(8, 2, 8, 2) };
            quick.Click += (_, _) => _bgHex.Text = hex;
            bgRow.Children.Add(quick);
        }

        if (!_jobOnly)
        {
            // Tema CAD sučelja: jedan izbor popuni pozadinu i sve elemente prikaza (vrijedi po „U redu").
            root.Children.Add(new TextBlock { Text = "Tema CAD sučelja", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontSize = 14, Margin = new Thickness(0, 12, 0, 0) });
            root.Children.Add(new TextBlock
            {
                Text = "Jedan izbor postavlja pozadinu CAD zaslona i boje elemenata prikaza (križić, GRID, okviri odabira, pregled, gripovi). Poslije možeš ručno promijeniti svaku boju.",
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.75,
            });
            var cadTheme = new ComboBox { MinWidth = 240, PlaceholderText = "Odaberi temu…" };
            foreach (var theme in Services.CadUiColors.CadThemes)
            {
                // Strelice/miš po otvorenom popisu: tema se odmah vidi u CAD-u (bez upisa u polja); zatvaranje bez izbora vraća polja.
                var item = new ComboBoxItem { Content = theme.Name };
                var capturedTheme = theme;
                item.GotFocus += (_, _) => Services.CadUiColors.PreviewCad(capturedTheme.Background, capturedTheme.Elements);
                item.PointerEntered += (_, _) => Services.CadUiColors.PreviewCad(capturedTheme.Background, capturedTheme.Elements);
                cadTheme.Items.Add(item);
            }

            cadTheme.DropDownClosed += (_, _) => PreviewCadColors();

            cadTheme.SelectionChanged += (_, _) =>
            {
                if (cadTheme.SelectedIndex < 0)
                {
                    return;
                }

                var chosen = Services.CadUiColors.CadThemes[cadTheme.SelectedIndex];
                _bgHex.Text = chosen.Background;
                foreach (var (key, box) in _elementBoxes)
                {
                    if (chosen.Elements.TryGetValue(key, out var hex))
                    {
                        box.Text = hex;
                    }
                }
            };
            root.Children.Add(cadTheme);

            root.Children.Add(new TextBlock { Text = "Pozadina CAD zaslona", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontSize = 14, Margin = new Thickness(0, 12, 0, 0) });
            root.Children.Add(new TextBlock
            {
                Text = "Boja pozadine prostora za crtanje u CAD modeu (zadano crna). #RRGGBB ili #AARRGGBB; primjenjuje se odmah po „U redu“.",
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.75,
            });
            root.Children.Add(bgRow);

            root.Children.Add(new TextBlock { Text = "Elementi prikaza", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontSize = 14, Margin = new Thickness(0, 12, 0, 0) });
            root.Children.Add(new TextBlock
            {
                Text = "Križić, GRID, okviri odabira, pregled naredbe i gripovi u CAD modeu. #RRGGBB ili #AARRGGBB; „Zadano“ vraća izvornu boju. Primjenjuje se odmah po „U redu“.",
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.75,
            });
        }

        foreach (var (key, name, defaultHex) in Services.CadUiColors.Elements.Where(_ => !_jobOnly))
        {
            var box = new TextBox { Width = 118, PlaceholderText = "#AARRGGBB", MaxLength = 9, Text = Services.CadUiColors.ElementHex(key) };
            var swatch = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), BorderBrush = OptionsDialog.ThemeBrush("DividerStrokeColorDefaultBrush") };
            void Refresh()
            {
                if (Services.CadUiColors.TryParse(box.Text, out var c))
                {
                    swatch.Background = new SolidColorBrush(c);
                }
            }

            box.TextChanged += (_, _) =>
            {
                Refresh();
                PreviewCadColors();
            };
            Refresh();
            var reset = new Button { Content = "Zadano", Padding = new Thickness(8, 2, 8, 2) };
            var captured = defaultHex;
            reset.Click += (_, _) => box.Text = captured;
            var label = new TextBlock { Text = name, Width = 150, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            var elementRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 }; // uže: stupac „Zadano" mora stati
            elementRow.Children.Add(label);
            elementRow.Children.Add(box);
            elementRow.Children.Add(swatch);
            elementRow.Children.Add(PickerButton(box));
            elementRow.Children.Add(reset);
            root.Children.Add(elementRow);
            _elementBoxes.Add((key, box));
        }

        var jobColorsHeader = new TextBlock { Text = "Boje JOB prikaza", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontSize = 14, Margin = new Thickness(0, 12, 0, 0) };
        root.Children.Add(jobColorsHeader);
        root.Children.Add(new TextBlock
        {
            Text = "Platno JOB-a, Nestinga i Single Parta (zadano crno), lim na njemu te gornja traka i bočni paneli JOB-a (zadano grafit). #RRGGBB ili #AARRGGBB; „Zadano“ vraća izvornu boju. Primjenjuje se odmah po „U redu“.",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.75,
        });
        foreach (var (key, name, defaultHex) in Services.CadUiColors.JobElements)
        {
            var box = new TextBox { Width = 118, PlaceholderText = "#AARRGGBB", MaxLength = 9, Text = Services.CadUiColors.JobHex(key) };
            var swatch = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), BorderBrush = OptionsDialog.ThemeBrush("DividerStrokeColorDefaultBrush") };
            void RefreshJob()
            {
                if (Services.CadUiColors.TryParse(box.Text, out var c))
                {
                    swatch.Background = new SolidColorBrush(c);
                }
            }

            box.TextChanged += (_, _) =>
            {
                RefreshJob();
                PreviewJobColors(); // živi preview: vidi se odmah; „Odustani" vraća staro
            };
            RefreshJob();
            var resetJob = new Button { Content = "Zadano", Padding = new Thickness(8, 2, 8, 2) };
            var capturedJob = defaultHex;
            resetJob.Click += (_, _) => box.Text = capturedJob;
            var jobRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            jobRow.Children.Add(new TextBlock { Text = name, Width = 150, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
            jobRow.Children.Add(box);
            jobRow.Children.Add(swatch);
            jobRow.Children.Add(PickerButton(box));
            jobRow.Children.Add(resetJob);
            root.Children.Add(jobRow);
            _jobBoxes.Add((key, box));
        }

        // Gotove teme: jedan izbor popuni akcent i sve boje JOB-a (poslije se svaka može ručno promijeniti; vrijedi tek po „U redu“).
        var themeBox = new ComboBox { MinWidth = 240, PlaceholderText = "Odaberi temu…" };
        foreach (var theme in Services.CadUiColors.Themes)
        {
            themeBox.Items.Add(theme.Name);
        }

        themeBox.SelectionChanged += (_, _) =>
        {
            if (themeBox.SelectedIndex < 0)
            {
                return;
            }

            var chosen = Services.CadUiColors.Themes[themeBox.SelectedIndex];
            _hex.Text = chosen.Accent;
            foreach (var (key, box) in _jobBoxes)
            {
                if (chosen.Job.TryGetValue(key, out var hex))
                {
                    box.Text = hex;
                }
            }
        };

        var themeRow = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 0, 6) };
        themeRow.Children.Add(new TextBlock { Text = "Tema JOB sučelja", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontSize = 14 });
        themeRow.Children.Add(new TextBlock
        {
            Text = "Jedan izbor postavlja akcent ikona i sve boje JOB-a (trake, paneli, galerija, konzola, platno, lim). Poslije možeš ručno promijeniti svaku boju; primjenjuje se po „U redu“.",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.75,
        });
        themeRow.Children.Add(themeBox);
        themeRow.Margin = new Thickness(0, 12, 0, 6);
        root.Children.Insert(root.Children.IndexOf(jobColorsHeader), themeRow); // Tema JOB sučelja stoji uz „Boje JOB prikaza“ (CAD tema je buduća stavka)

        Content = new ScrollViewer { Content = root, MaxHeight = 520, Padding = new Thickness(0, 0, 12, 0) };
    }

    private readonly List<(string Key, TextBox Box)> _elementBoxes = [];
    private readonly List<(string Key, TextBox Box)> _jobBoxes = [];

    /// <summary>Privremeno primijeni upisanu pozadinu CAD-a i boje elemenata (samo CAD Opcije); neispravne vrijednosti se preskaču.</summary>
    private void PreviewCadColors()
    {
        if (_jobOnly || _elementBoxes.Count < Services.CadUiColors.Elements.Count)
        {
            return; // JOB opcije ne diraju CAD, a dijalog se još gradi
        }

        var elements = _elementBoxes
            .Where(e => Services.CadUiColors.TryParse(e.Box.Text, out _))
            .ToDictionary(e => e.Key, e => e.Box.Text.Trim(), StringComparer.Ordinal);
        Services.CadUiColors.PreviewCad(_bgHex.Text.Trim(), elements);
    }

    /// <summary>Privremeno primijeni trenutno upisane boje JOB-a (i akcent) bez spremanja; neispravne vrijednosti se preskaču.</summary>
    private void PreviewJobColors()
    {
        if (_jobBoxes.Count == 0)
        {
            return; // dijalog se još gradi
        }

        var job = _jobBoxes
            .Where(e => Services.CadUiColors.TryParse(e.Box.Text, out _))
            .ToDictionary(e => e.Key, e => e.Box.Text.Trim(), StringComparer.Ordinal);
        Services.CadUiColors.PreviewJob(job, Services.CadUiColors.TryParse(_hex.Text, out _) ? _hex.Text.Trim() : null);
    }

    /// <summary>Gumb „Odaberi…" s paletom boja (ColorPicker); izbor upisuje #AARRGGBB u zadano polje.</summary>
    private static Button PickerButton(TextBox box)
    {
        var picker = new ColorPicker { IsAlphaEnabled = false, IsHexInputVisible = true, IsMoreButtonVisible = false };
        var button = new Button { Content = "Odaberi…", Padding = new Thickness(8, 2, 8, 2) };
        var updating = false;
        button.Flyout = new Flyout { Content = picker };
        button.Click += (_, _) =>
        {
            updating = true;
            if (Services.CadUiColors.TryParse(box.Text, out var current))
            {
                picker.Color = Windows.UI.Color.FromArgb(255, current.R, current.G, current.B);
            }

            updating = false;
        };
        picker.ColorChanged += (_, e) =>
        {
            if (!updating)
            {
                var c = e.NewColor;
                box.Text = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"#FF{c.R:X2}{c.G:X2}{c.B:X2}");
            }
        };
        return button;
    }

    public string Title { get; }

    public UIElement Content { get; }

    public string? Validate() => Services.CadUiColors.TryParse(_hex.Text, out _) && Services.CadUiColors.TryParse(_bgHex.Text, out _)
        && _elementBoxes.All(e => Services.CadUiColors.TryParse(e.Box.Text, out _))
        && _jobBoxes.All(e => Services.CadUiColors.TryParse(e.Box.Text, out _))
        ? null
        : "Boja mora biti u obliku #RRGGBB ili #AARRGGBB.";

    public void Apply()
    {
        // U JOB opcijama CAD pozadina i elementi prikaza nisu vidljivi pa ostaju kakvi jesu.
        var elements = _jobOnly
            ? Services.CadUiColors.Elements.ToDictionary(e => e.Key, e => Services.CadUiColors.ElementHex(e.Key), StringComparer.Ordinal)
            : _elementBoxes.ToDictionary(e => e.Key, e => e.Box.Text.Trim(), StringComparer.Ordinal);
        Services.CadUiColors.SaveAndApply(
            _hex.Text.Trim(),
            _jobOnly ? Services.CadUiColors.CurrentBackgroundHex : _bgHex.Text.Trim(),
            elements);
        Services.CadUiColors.SaveJobAndApply(_jobBoxes.ToDictionary(e => e.Key, e => e.Box.Text.Trim(), StringComparer.Ordinal));
    }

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

/// <summary>Zajednički pomoćni elementi kartica opcija.</summary>
internal static class OptionsUi
{
    private static readonly Windows.UI.Color Accent = Windows.UI.Color.FromArgb(255, 0xFF, 0x9F, 0x1C);

    public static Border Section(string title, UIElement body)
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

    public static TextBlock Note(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = 0.75 };

    public static UIElement ModeNote(OptionsMode mode)
        => mode == OptionsMode.Cad ? new Border() : Note("Ove postavke vrijede za CAD modul i primjenjuju se kad ga sljedeći put otvoriš.");

    /// <summary>Ista ikona kao gumb stilova kota u alatnoj traci.</summary>
    public static UIElement DimStyleIcon()
    {
        var fg = OptionsDialog.ThemeBrush("TextFillColorPrimaryBrush");
        var accent = Application.Current.Resources.TryGetValue("CadAccentBrush", out var a) && a is Brush b ? b : new SolidColorBrush(Accent);
        var outline = new SolidColorBrush(Windows.UI.Color.FromArgb(0xCC, 0x20, 0x20, 0x20));
        var canvas = new Canvas { Width = 20, Height = 20 };
        canvas.Children.Add(new Microsoft.UI.Xaml.Shapes.Path
        {
            Data = (Microsoft.UI.Xaml.Media.Geometry)Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(typeof(Microsoft.UI.Xaml.Media.Geometry), "M2,5 H18 M2,10 H18 M2,15 H18"),
            Stroke = fg,
            StrokeThickness = 1.4,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Opacity = 0.55,
        });
        foreach (var (x, y) in new[] { (3.9, 2.9), (10.9, 7.9), (5.9, 12.9) })
        {
            var dot = new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 4.2, Height = 4.2, Fill = accent, Stroke = outline, StrokeThickness = 0.7 };
            Canvas.SetLeft(dot, x);
            Canvas.SetTop(dot, y);
            canvas.Children.Add(dot);
        }

        return new Viewbox { Width = 26, Height = 26, Child = canvas };
    }

    /// <summary>Ista ikona kao gumb upravitelja slojeva.</summary>
    public static UIElement LayersIcon() => new FontIcon { Glyph = "\uE81E", FontSize = 22 };
}

/// <summary>Kartica koja otvara zaseban prozor (stilovi kota, slojevi): desno samo opis i ikona gumba kao u alatnoj traci.</summary>
internal sealed class LaunchPage : IOptionsPage
{
    public LaunchPage(OptionsDialog.LaunchState state, string title, string description, string tooltip, UIElement icon, Func<Task> launch, bool reopen)
    {
        Title = title;
        Launch = launch;
        Reopen = reopen;
        var button = new Button { Content = icon, Padding = new Thickness(10, 6, 10, 6), HorizontalAlignment = HorizontalAlignment.Left };
        ToolTipService.SetToolTip(button, tooltip);
        button.Click += (_, _) =>
        {
            state.Pending = this;
            state.Dialog?.Hide();
        };
        var root = new StackPanel { Spacing = 14 };
        root.Children.Add(OptionsUi.Section(title, BuildBody(description, button)));
        Content = root;
    }

    public string Title { get; }

    public UIElement Content { get; }

    /// <summary>Radnja koja se izvodi nakon što se dijalog Opcije sakrije.</summary>
    public Func<Task> Launch { get; }

    /// <summary>Nakon radnje ponovno prikaži Opcije (modalni dijalozi); inače se Opcije zatvaraju.</summary>
    public bool Reopen { get; }

    public string? Validate() => null;

    public void Apply()
    {
    }

    private static StackPanel BuildBody(string description, Button button)
    {
        var body = new StackPanel { Spacing = 12 };
        body.Children.Add(OptionsUi.Note(description));
        body.Children.Add(button);
        return body;
    }
}

/// <summary>Kartica „Stil točke (Point Style)": oblik i veličina oznake objekata POINT (kao PDMODE/PDSIZE).</summary>
internal sealed class PointStylePage : IOptionsPage
{
    private readonly CadViewerViewModel _cad;
    private readonly ComboBox _shape = new() { MinWidth = 220 };
    private readonly CheckBox _circle = new() { Content = "Dodaj kružnicu oko točke" };
    private readonly CheckBox _square = new() { Content = "Dodaj kvadrat oko točke" };
    private readonly TextBox _size = new() { Width = 120 };

    private static readonly (string Name, CadPointShape Shape)[] Shapes =
    [
        ("Plus (+)", CadPointShape.Plus),
        ("Križ (X)", CadPointShape.Cross),
        ("Točka (·)", CadPointShape.Dot),
        ("Okomita crtica (|)", CadPointShape.Tick),
        ("Bez oznake", CadPointShape.None),
    ];

    public PointStylePage(CadViewerViewModel cad)
    {
        _cad = cad;
        Title = "Stil točke (Point Style)";
        foreach (var (name, _) in Shapes)
        {
            _shape.Items.Add(name);
        }

        var style = cad.PointStyle;
        _shape.SelectedIndex = Math.Max(0, Array.FindIndex(Shapes, s => s.Shape == style.Shape));
        _circle.IsChecked = style.Circle;
        _square.IsChecked = style.Square;
        _size.Text = style.Size.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(OptionsUi.Note("Stil vrijedi za sve točke naredbe POINT (zadano na sloju POINTS). Primjenjuje se odmah po „U redu“."));
        body.Children.Add(new TextBlock { Text = "Oblik oznake" });
        body.Children.Add(_shape);
        body.Children.Add(_circle);
        body.Children.Add(_square);
        body.Children.Add(new TextBlock { Text = "Veličina (jedinice crteža)" });
        body.Children.Add(_size);
        Content = OptionsUi.Section(Title, body);
    }

    public string Title { get; }

    public UIElement Content { get; }

    public string? Validate() => TryBuild(out _) ? null : "Veličina točke mora biti broj veći od nule.";

    public void Apply()
    {
        if (!TryBuild(out var style))
        {
            return;
        }

        _cad.UsePointStyle(style);
        new CadUserOptions(_cad.DefaultSnapKinds) { PointStyle = style, TextStyle = _cad.DefaultTextStyle }.Save(CadUserSettings.OptionsPath);
    }

    private bool TryBuild(out CadPointStyle style)
    {
        style = CadPointStyle.Default;
        if (!double.TryParse(_size.Text.Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var size)
            || !double.IsFinite(size) || size <= 0)
        {
            return false;
        }

        var shape = Shapes[Math.Max(0, _shape.SelectedIndex)].Shape;
        style = new CadPointStyle(shape, _circle.IsChecked == true, _square.IsChecked == true, size);
        return true;
    }
}

/// <summary>Kartica „Jedinice (Units)": jedinice crteža iz datoteke (samo informacija, CAD ne skalira geometriju).</summary>
internal sealed class UnitsPage : IOptionsPage
{
    private static readonly (CadDrawingUnits Units, string Name)[] Choices =
    [
        (CadDrawingUnits.Unitless, "Bez jedinica (jed.)"),
        (CadDrawingUnits.Millimeters, "Milimetri (mm)"),
        (CadDrawingUnits.Centimeters, "Centimetri (cm)"),
        (CadDrawingUnits.Meters, "Metri (m)"),
        (CadDrawingUnits.Inches, "Inči (in)"),
        (CadDrawingUnits.Feet, "Stope (ft)"),
    ];

    private readonly CadViewerViewModel _cad;
    private readonly ComboBox? _combo;

    public UnitsPage(CadViewerViewModel cad)
    {
        _cad = cad;
        Title = "Jedinice (Units)";
        var body = new StackPanel { Spacing = 8 };
        if (cad.DrawingUnits is { } current)
        {
            _combo = new ComboBox { MinWidth = 260 };
            foreach (var c in Choices)
            {
                _combo.Items.Add(c.Name);
            }

            _combo.SelectedIndex = Array.FindIndex(Choices, c => c.Units == current);
            if (_combo.SelectedIndex < 0)
            {
                _combo.Items.Add(cad.UnitsText);
                _combo.SelectedIndex = _combo.Items.Count - 1;
            }

            body.Children.Add(new TextBlock { Text = "Jedinice crteža", FontSize = 14 });
            body.Children.Add(_combo);
        }
        else
        {
            body.Children.Add(new TextBlock { Text = "Nema otvorenog crteža.", FontSize = 14 });
        }

        body.Children.Add(OptionsUi.Note("Mijenja se samo deklaracija jedinica crteža ($INSUNITS) koja se zapisuje pri spremanju. CAD ne skalira geometriju; brojevi ostaju isti."));
        Content = OptionsUi.Section(Title, body);
    }

    public string Title { get; }

    public UIElement Content { get; }

    public string? Validate() => null;

    public void Apply()
    {
        if (_combo is { SelectedIndex: >= 0 } && _combo.SelectedIndex < Choices.Length)
        {
            _cad.SetDrawingUnits(Choices[_combo.SelectedIndex].Units);
        }
    }
}

/// <summary>Kartica „Skraćenice (Aliases)": aliasi naredbi i mjesto datoteke postavki.</summary>
internal sealed class AliasesPage : IOptionsPage
{
    private readonly CadViewerViewModel _cad;
    private readonly StackPanel _aliasRows = new() { Spacing = 4 };
    private readonly List<(TextBox Alias, ComboBox Command, UIElement Row)> _rows = [];
    private readonly TextBlock _aliasError = new() { TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xF4, 0x47, 0x47)) };

    public AliasesPage(CadViewerViewModel cad, OptionsMode mode)
    {
        _cad = cad;
        Title = "Skraćenice (Aliases)";

        var root = new StackPanel { Spacing = 14 };
        if (mode != OptionsMode.Cad)
        {
            root.Children.Add(OptionsUi.ModeNote(mode));
        }

        root.Children.Add(OptionsUi.Section("Skraćenice naredbi", BuildAliases()));
        root.Children.Add(OptionsUi.Section("Datoteka postavki", BuildFiles()));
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
        _cad.UseAliases(table);
    }

    private static bool IsBlank(TextBox alias, ComboBox command) => string.IsNullOrWhiteSpace(alias.Text) && command.SelectedItem is null;

    private StackPanel BuildAliases()
    {
        var panel = new StackPanel { Spacing = 8 };
        var head = NewRowGrid();
        head.Children.Add(Cell(new TextBlock { Text = "Skraćenica", Opacity = 0.7 }, 0));
        head.Children.Add(Cell(new TextBlock { Text = "Naredba", Opacity = 0.7 }, 1));
        panel.Children.Add(head);

        foreach (var entry in _cad.Aliases.Entries)
        {
            AddRow(entry.Key, entry.Value);
        }

        panel.Children.Add(_aliasRows);

        var add = new Button { Content = "Dodaj skraćenicu" };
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
        ToolTipService.SetToolTip(remove, "Obriši skraćenicu");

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
        panel.Children.Add(new TextBlock { Text = CadUserSettings.AliasPath, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        panel.Children.Add(OptionsUi.Note("Datoteka je obični JSON i može se uređivati i izvan aplikacije; ako ne postoji, aplikacija je stvara sa zadanim vrijednostima."));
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
}

/// <summary>Kartica „Hvatanje točaka (Object Snap)": vrste snapa koje su zadano uključene u svakom novom crtežu.</summary>
internal sealed class SnapsPage : IOptionsPage
{
    private readonly CadViewerViewModel _cad;
    private readonly List<(CheckBox Box, CadSnapKinds Kind)> _snapBoxes = [];

    public SnapsPage(CadViewerViewModel cad, OptionsMode mode)
    {
        _cad = cad;
        Title = "Hvatanje točaka (Object Snap)";
        var root = new StackPanel { Spacing = 14 };
        if (mode != OptionsMode.Cad)
        {
            root.Children.Add(OptionsUi.ModeNote(mode));
        }

        root.Children.Add(OptionsUi.Section("Zadano uključene vrste (za svaki novi crtež)", BuildSnaps()));
        var file = new StackPanel { Spacing = 6 };
        file.Children.Add(new TextBlock { Text = CadUserSettings.OptionsPath, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        root.Children.Add(OptionsUi.Section("Datoteka postavki", file));
        Content = new ScrollViewer { Content = root, MaxHeight = 520, Padding = new Thickness(0, 0, 12, 0) };
    }

    public string Title { get; }

    public UIElement Content { get; }

    public string? Validate() => null;

    public void Apply()
    {
        var kinds = CadSnapKinds.None;
        foreach (var (box, kind) in _snapBoxes)
        {
            if (box.IsChecked == true)
            {
                kinds |= kind;
            }
        }

        new CadUserOptions(kinds) { PointStyle = _cad.PointStyle, TextStyle = _cad.DefaultTextStyle }.Save(CadUserSettings.OptionsPath);
        _cad.UseDefaultSnapKinds(kinds);
    }

    private Grid BuildSnaps()
    {
        (string Name, CadSnapKinds? Kind)[] rows =
        [
            ("Završna točka (END)", CadSnapKinds.Endpoint),
            ("Sredina (MID)", CadSnapKinds.Midpoint),
            ("Središte (CEN)", CadSnapKinds.Center),
            ("Geometrijsko središte (GEO)", CadSnapKinds.GeometricCenter),
            ("Čvor (NOD)", CadSnapKinds.Node),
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

/// <summary>
/// Kartica „Nova pozicija" (JOB): zadani stroj i materijal koje dijalog klasifikacije nudi za svaku novu poziciju
/// (predložak, uvoz DXF/DWG, „Dodaj u JOB" iz CAD-a). „(zadnji korišten)" = nudi se ono što je zadnji put potvrđeno.
/// </summary>
internal sealed class JobDefaultsPage : IOptionsPage
{
    private const string LastUsed = "(zadnji korišten)";

    private readonly ComboBox _machine = new() { MinWidth = 320 };
    private readonly ComboBox _material = new() { MinWidth = 320, IsEditable = true };
    private readonly List<Guid?> _machineIds = [null];

    public JobDefaultsPage()
    {
        Title = "Nova pozicija i izvještaj";
        var machines = App.Services.GetRequiredService<Inostvor.Core.Abstractions.IMachineProfileRepository>().GetAll();
        var materials = App.Services.GetRequiredService<Inostvor.Core.Abstractions.ITechnologyRepository>().GetAll()
            .Select(t => t.Material)
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(m => m, StringComparer.OrdinalIgnoreCase)
            .ToList();

        _machine.Items.Add(LastUsed);
        foreach (var m in machines)
        {
            _machine.Items.Add(m.Name);
            _machineIds.Add(m.Id);
        }

        var current = JobDefaults.DefaultMachineId;
        var index = current is null ? 0 : _machineIds.IndexOf(current);
        _machine.SelectedIndex = Math.Max(0, index);

        _material.Items.Add(LastUsed);
        foreach (var m in materials)
        {
            _material.Items.Add(m);
        }

        // Spremljeni materijal: ako je na popisu, ODABERE se (Text uređivog ComboBoxa postavljen prije prikaza se ne vidi);
        // inače se doda na popis (npr. materijal bez tehnologije) pa odabere.
        var saved = JobDefaults.DefaultMaterial;
        if (saved.Length == 0)
        {
            _material.SelectedIndex = 0;
        }
        else
        {
            var at = materials.FindIndex(m => string.Equals(m, saved, StringComparison.OrdinalIgnoreCase));
            if (at < 0)
            {
                _material.Items.Add(saved);
                _material.SelectedIndex = _material.Items.Count - 1;
            }
            else
            {
                _material.SelectedIndex = at + 1;
            }
        }

        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(new TextBlock
        {
            Text = "Što dijalog klasifikacije nudi za svaku novu poziciju (predložak, uvoz crteža, „Dodaj u JOB“ iz CAD-a). Debljina i količina nude se kao zadnje upisane; sve se u dijalogu može promijeniti.",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.8,
        });
        body.Children.Add(new TextBlock { Text = "Zadani stroj" });
        body.Children.Add(_machine);
        body.Children.Add(new TextBlock { Text = "Zadani materijal" });
        body.Children.Add(_material);
        body.Children.Add(new TextBlock { Text = "Zadani novi lim („+ Dodaj lim“)", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 0) });
        _sheetW = new NumberBox { Header = "Širina (mm)", Minimum = 1, Maximum = 100000, Value = JobDefaults.DefaultSheetWidthMm, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact, SmallChange = 100, Width = 160 };
        _sheetH = new NumberBox { Header = "Visina (mm)", Minimum = 1, Maximum = 100000, Value = JobDefaults.DefaultSheetHeightMm, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact, SmallChange = 100, Width = 160 };
        _sheetQ = new NumberBox { Header = "Broj limova (0 = neograničeno)", Minimum = 0, Maximum = 100000, Value = JobDefaults.DefaultSheetQuantity, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact, SmallChange = 1, Width = 200 };
        var sheetRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        sheetRow.Children.Add(_sheetW);
        sheetRow.Children.Add(_sheetH);
        sheetRow.Children.Add(_sheetQ);
        body.Children.Add(sheetRow);
        body.Children.Add(LogoSection());
        Content = body;
    }

    private readonly NumberBox _sheetW;
    private readonly NumberBox _sheetH;
    private readonly NumberBox _sheetQ;

    /// <summary>
    /// Logotip izvještaja (okvir „LOGO" u rekapitulaciji i izvještaju lima): Odaberi… (PNG/JPG) i Ukloni. Primjenjuje se odmah
    /// (kopija slike u korisničku mapu), ne tek na „U redu".
    /// </summary>
    private static StackPanel LogoSection()
    {
        var panel = new StackPanel { Spacing = 6, Margin = new Thickness(0, 14, 0, 0) };
        panel.Children.Add(new TextBlock { Text = "Logotip izvještaja", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        panel.Children.Add(new TextBlock
        {
            Text = "Slika (PNG ili JPG) u okviru „LOGO“ gore lijevo u rekapitulaciji JOB-a i izvještaju lima. Najbolje izgleda položena slika (npr. 3 : 1).",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.8,
        });

        var preview = new Image { Height = 60, MaxWidth = 220, Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left };
        var status = new TextBlock { Opacity = 0.8, TextWrapping = TextWrapping.Wrap };
        var remove = new Button { Content = "Ukloni" };

        void Refresh()
        {
            var path = ReportLogo.CurrentPath;
            preview.Source = path is null ? null : new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(path)) { CreateOptions = Microsoft.UI.Xaml.Media.Imaging.BitmapCreateOptions.IgnoreImageCache };
            preview.Visibility = path is null ? Visibility.Collapsed : Visibility.Visible;
            status.Text = path is null ? "Nije postavljen — u izvještaju je prazan okvir „LOGO“." : "Postavljen.";
            remove.IsEnabled = path is not null;
        }

        var choose = new Button { Content = "Odaberi sliku…" };
        choose.Click += async (_, _) =>
        {
            try
            {
                var picker = new Windows.Storage.Pickers.FileOpenPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.PicturesLibrary };
                WinRT.Interop.InitializeWithWindow.Initialize(picker, App.MainWindowHandle);
                picker.FileTypeFilter.Add(".png");
                picker.FileTypeFilter.Add(".jpg");
                picker.FileTypeFilter.Add(".jpeg");
                if (await picker.PickSingleFileAsync() is { } file)
                {
                    ReportLogo.Set(file.Path);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
            {
                status.Text = "Logotip nije postavljen: " + ex.Message;
                return;
            }

            Refresh();
        };
        remove.Click += (_, _) =>
        {
            try
            {
                ReportLogo.Remove();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                status.Text = "Logotip nije uklonjen: " + ex.Message;
                return;
            }

            Refresh();
        };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(choose);
        buttons.Children.Add(remove);
        panel.Children.Add(buttons);
        panel.Children.Add(preview);
        panel.Children.Add(status);
        Refresh();
        return panel;
    }

    public string Title { get; }

    public UIElement Content { get; }

    public string? Validate() => null;

    public void Apply()
    {
        var machineId = _machine.SelectedIndex > 0 && _machine.SelectedIndex < _machineIds.Count ? _machineIds[_machine.SelectedIndex] : null;
        // Odabrana stavka popisa ima prednost; upisani tekst vrijedi samo kad ništa nije odabrano (ili se razlikuje od odabira).
        var selected = _material.SelectedItem as string;
        var typed = (_material.Text ?? "").Trim();
        var text = typed.Length > 0 && !string.Equals(typed, selected, StringComparison.Ordinal) ? typed : (selected ?? "").Trim();
        if (string.Equals(text, LastUsed, StringComparison.Ordinal))
        {
            text = "";
        }

        JobDefaults.SetDefaults(machineId, text);
        JobDefaults.SetSheetDefaults(
            double.IsNaN(_sheetW.Value) ? 2000 : _sheetW.Value,
            double.IsNaN(_sheetH.Value) ? 1000 : _sheetH.Value,
            double.IsNaN(_sheetQ.Value) ? 0 : (int)Math.Round(_sheetQ.Value));
    }
}
