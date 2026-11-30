using System.Diagnostics;
using Inostvor.App.Controls;
using Inostvor.Core.Abstractions;
using Inostvor.ViewModels;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Inostvor.App.Services;

/// <summary>
/// Katalog predložaka (novi): lijevo grupe (Pravokutne ploče, Profili, … , Moji predlošci, Ostalo), desno pločice s
/// piktogramima. Desni klik: ugrađeni oblik se SKRIVA (ne briše), korisnički se briše uz potvrdu. Odabir oblika vodi
/// u dijalog mjera (<see cref="TemplateValuesDialog"/>: shema s kotama, tablica, živi prikaz); crtež iz „Mojih
/// predložaka" vraća se odmah kao fiksna geometrija.
/// </summary>
public sealed class ShapeCatalogPicker : IShapeCatalogPicker
{
    private const int ThumbnailSize = 96;

    private static readonly string[] DrawingExtensions = [".dxf", ".dwg"];

    private readonly Func<ShapeCatalogViewModel> _catalog;
    private readonly Func<XamlRoot?> _xamlRoot;
    private readonly UserTemplateStore? _store;
    private readonly Func<IFilePickerService?> _files;
    private readonly Func<IDxfImporter?> _importer;
    private readonly Dictionary<string, ImageSource> _thumbs = new(StringComparer.Ordinal);
    private string _lastGroup = ShapeCatalogViewModel.ShopGroups[0];

    public ShapeCatalogPicker(Func<ShapeCatalogViewModel> catalog, Func<XamlRoot?> xamlRoot)
        : this(catalog, xamlRoot, null, () => null, () => null)
    {
    }

    public ShapeCatalogPicker(
        Func<ShapeCatalogViewModel> catalog,
        Func<XamlRoot?> xamlRoot,
        UserTemplateStore? store,
        Func<IFilePickerService?> files,
        Func<IDxfImporter?> importer)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(xamlRoot);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(importer);
        _catalog = catalog;
        _xamlRoot = xamlRoot;
        _store = store;
        _files = files;
        _importer = importer;
    }

    /// <summary>Samo izbor oblika iz kataloga (bez mjera); crtež iz „Mojih predložaka" ovdje nije izbor.</summary>
    public async Task<string?> PickShapeAsync()
    {
        var root = _xamlRoot();
        if (root is null)
        {
            return null;
        }

        var choice = await CatalogStepAsync(root, _catalog());
        return choice?.User is { Kind: UserTemplateKind.Shape } user ? user.TemplateId : choice?.TemplateId;
    }

    public async Task<ShapePick?> PickAsync()
    {
        var root = _xamlRoot();
        if (root is null)
        {
            return null;
        }

        var vm = _catalog();
        while (true)
        {
            var choice = await CatalogStepAsync(root, vm);
            if (choice is null)
            {
                return null;
            }

            if (choice.User is { Kind: UserTemplateKind.Drawing } drawing)
            {
                var path = _store?.DrawingPath(drawing);
                if (path is null || !File.Exists(path))
                {
                    return null;
                }

                _store?.AddRecent(drawing.Name, null, null, drawing.DrawingFile);
                return new ShapePick { DrawingPath = path, Name = drawing.Name };
            }

            var templateId = choice.User?.TemplateId ?? choice.TemplateId;
            var template = templateId is null ? null : vm.Catalog.Find(templateId);
            if (template is null)
            {
                return null;
            }

            var initial = choice.User?.Values ?? _store?.LastValues(template.Id);
            var name = choice.User?.Name ?? _store?.AliasOf(template.Id) ?? template.DisplayName;
            var (outcome, values, finalName) = await TemplateValuesDialog.ShowAsync(root, vm, template, initial, name, _store, "U redu");
            if (outcome == TemplateValuesOutcome.Back)
            {
                continue;
            }

            if (outcome != TemplateValuesOutcome.Ok || values is null)
            {
                return null;
            }

            _store?.RememberValues(template.Id, values);
            _store?.AddRecent(string.IsNullOrWhiteSpace(finalName) ? name : finalName, template.Id, values, null);
            return new ShapePick { TemplateId = template.Id, Values = values, Name = finalName };
        }
    }

    private const string RecentGroup = "Nedavno";

    private sealed record CatalogChoice(string? TemplateId, UserTemplate? User);

    private async Task<CatalogChoice?> CatalogStepAsync(XamlRoot root, ShapeCatalogViewModel vm)
    {
        var groups = new List<string>();
        if (_store is not null)
        {
            groups.Add(RecentGroup);
        }

        groups.AddRange(ShapeCatalogViewModel.ShopGroups);
        if (_store is not null)
        {
            groups.Add(ShapeCatalogViewModel.UserGroup);
        }

        groups.Add(ShapeCatalogViewModel.LegacyGroup);
        if (!groups.Contains(_lastGroup))
        {
            _lastGroup = groups[0];
        }

        var groupList = new ListView { SelectionMode = ListViewSelectionMode.Single, Width = 230 };
        foreach (var g in groups)
        {
            groupList.Items.Add(g);
        }

        var search = new TextBox { PlaceholderText = "Traži po nazivu…", Width = 260 };
        var showHidden = new CheckBox { Content = "Prikaži skrivene", Margin = new Thickness(12, 0, 0, 0) };
        var userBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Visibility = Visibility.Collapsed };
        var addDrawing = new Button { Content = "Dodaj crtež (DXF/DWG) kao predložak…" };
        var openFolder = new Button { Content = "Otvori mapu predložaka" };
        userBar.Children.Add(addDrawing);
        userBar.Children.Add(openFolder);

        var grid = new GridView
        {
            SelectionMode = ListViewSelectionMode.None,
            IsItemClickEnabled = true,
            Width = 680,
            Height = 420,
            Padding = new Thickness(4),
        };
        var empty = new TextBlock { Opacity = 0.7, Margin = new Thickness(8), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        var hint = new TextBlock
        {
            Text = "Desni klik na pločicu: ugrađeni oblik se skriva (može se vratiti), „Moji predlošci“ se mogu obrisati.",
            FontSize = 11,
            Opacity = 0.7,
            TextWrapping = TextWrapping.Wrap,
        };

        // Dodavanje crteža: kratak obrazac ispod rešetke (u ContentDialogu ne može drugi dijalog).
        var addPanel = new StackPanel { Spacing = 6, Visibility = Visibility.Collapsed, Padding = new Thickness(8) };
        var addFile = new TextBlock { FontSize = 12, Opacity = 0.8, TextWrapping = TextWrapping.Wrap };
        var addName = new TextBox { Header = "Naziv predloška", Width = 300, HorizontalAlignment = HorizontalAlignment.Left };
        var addGroup = new ComboBox { Header = "Podgrupa", IsEditable = true, Width = 300, PlaceholderText = UserTemplateStore.DefaultGroup };
        var addButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var addSave = new Button { Content = "Spremi u Moje predloške" };
        var addCancel = new Button { Content = "Odustani" };
        var addStatus = new TextBlock { FontSize = 12, Foreground = new SolidColorBrush(Microsoft.UI.Colors.OrangeRed), TextWrapping = TextWrapping.Wrap };
        addButtons.Children.Add(addSave);
        addButtons.Children.Add(addCancel);
        addPanel.Children.Add(new TextBlock { Text = "Novi predložak iz crteža", FontWeight = FontWeights.SemiBold });
        addPanel.Children.Add(addFile);
        addPanel.Children.Add(addName);
        addPanel.Children.Add(addGroup);
        addPanel.Children.Add(addButtons);
        addPanel.Children.Add(addStatus);
        string? pendingDrawing = null;

        var topBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        topBar.Children.Add(search);
        topBar.Children.Add(showHidden);

        var rightPanel = new StackPanel { Spacing = 6 };
        // Obrazac i poruke IZNAD rešetke: rešetka je zadnja i ima svoj scroll, pa ništa ne ostaje odrezano ispod ruba dijaloga.
        rightPanel.Children.Add(topBar);
        rightPanel.Children.Add(userBar);
        rightPanel.Children.Add(addPanel);
        rightPanel.Children.Add(empty);
        rightPanel.Children.Add(hint);
        rightPanel.Children.Add(grid);

        var layout = new Grid { ColumnSpacing = 12 };
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.Children.Add(groupList);
        Grid.SetColumn(rightPanel, 1);
        layout.Children.Add(rightPanel);

        var dialog = new ContentDialog
        {
            Title = "Predlošci",
            XamlRoot = root,
            CloseButtonText = "Odustani",
            Content = layout,
        };
        dialog.Resources["ContentDialogMaxWidth"] = 1000.0;

        CatalogChoice? picked = null;

        void Refresh()
        {
            grid.Items.Clear();
            var group = groupList.SelectedItem as string ?? _lastGroup;
            var query = search.Text?.Trim() ?? "";
            var isUser = string.Equals(group, ShapeCatalogViewModel.UserGroup, StringComparison.Ordinal) && query.Length == 0;
            var isRecent = string.Equals(group, RecentGroup, StringComparison.Ordinal) && query.Length == 0;
            userBar.Visibility = isUser ? Visibility.Visible : Visibility.Collapsed;
            if (!isUser)
            {
                addPanel.Visibility = Visibility.Collapsed;
                grid.Height = 420;
            }

            var count = 0;
            if (isRecent && _store is not null)
            {
                foreach (var r in _store.Recent.Where(r => RecentUsable(vm, r)))
                {
                    grid.Items.Add(RecentTile(vm, r, Refresh));
                    count++;
                }
            }

            if (isUser || (query.Length > 0 && _store is not null))
            {
                foreach (var t in _store!.Templates
                             .Where(t => query.Length == 0 || t.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase))
                             .OrderBy(t => UserTemplateStore.GroupOf(t), StringComparer.CurrentCultureIgnoreCase)
                             .ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase))
                {
                    grid.Items.Add(UserTile(vm, t, Refresh));
                    count++;
                }
            }

            if (!isUser && !isRecent)
            {
                foreach (var e in vm.Entries
                             .Where(e => !e.IsSuperseded)
                             .Where(e => query.Length > 0
                                 ? e.DisplayName.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                                     || (_store?.AliasOf(e.Id) is { } alias && alias.Contains(query, StringComparison.CurrentCultureIgnoreCase))
                                 : string.Equals(e.Group, group, StringComparison.Ordinal))
                             .Where(e => showHidden.IsChecked == true || _store is null || !_store.IsHidden(e.Id))
                             .OrderBy(e => e.GroupOrder)
                             .ThenBy(e => e.DisplayName, StringComparer.CurrentCultureIgnoreCase))
                {
                    grid.Items.Add(BuiltInTile(e, query.Length > 0, Refresh));
                    count++;
                }
            }

            empty.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
            empty.Text = isRecent
                ? "Ovdje će biti zadnjih 20 oblika koje potvrdiš — s mjerama koje si upisao."
                : isUser
                ? "Još nema vlastitih predložaka. Spremi mjere iz dijaloga oblika („Spremi u Moje predloške\") ili dodaj crtež gumbom iznad."
                : query.Length > 0 ? "Nema oblika s tim nazivom." : "Svi oblici ove grupe su skriveni (uključi „Prikaži skrivene\").";
        }

        groupList.SelectionChanged += (_, _) =>
        {
            if (groupList.SelectedItem is string g)
            {
                _lastGroup = g;
                search.Text = "";
                Refresh();
            }
        };
        search.TextChanged += (_, _) => Refresh();
        showHidden.Click += (_, _) => Refresh();
        grid.ItemClick += (_, e) =>
        {
            if (e.ClickedItem is FrameworkElement { Tag: CatalogChoice c })
            {
                picked = c;
                dialog.Hide();
            }
        };

        openFolder.Click += (_, _) =>
        {
            if (_store is null)
            {
                return;
            }

            try
            {
                Directory.CreateDirectory(_store.Directory);
                Process.Start(new ProcessStartInfo { FileName = _store.Directory, UseShellExecute = true });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                addStatus.Text = "Mapa se ne može otvoriti: " + ex.Message;
            }
        };

        addDrawing.Click += async (_, _) =>
        {
            if (_store is null || _files() is not { } files)
            {
                return;
            }

            var path = await files.PickOpenFileAsync(DrawingExtensions);
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            pendingDrawing = path;
            addFile.Text = path;
            addName.Text = Path.GetFileNameWithoutExtension(path);
            addGroup.Items.Clear();
            foreach (var g in _store.Groups)
            {
                addGroup.Items.Add(g);
            }

            addStatus.Text = "";
            addPanel.Visibility = Visibility.Visible;
            grid.Height = 250;
            addName.Focus(FocusState.Programmatic);
            addName.SelectAll();
        };

        addCancel.Click += (_, _) =>
        {
            pendingDrawing = null;
            addPanel.Visibility = Visibility.Collapsed;
            grid.Height = 420;
        };

        addSave.Click += (_, _) =>
        {
            if (_store is null || pendingDrawing is null)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(addName.Text))
            {
                addStatus.Text = "Upiši naziv predloška.";
                return;
            }

            if (_importer() is { } importer && !importer.Import(pendingDrawing).Success)
            {
                addStatus.Text = "Crtež se ne može učitati — provjeri datoteku.";
                return;
            }

            try
            {
                var groupName = string.IsNullOrWhiteSpace(addGroup.Text) ? addGroup.SelectedItem as string : addGroup.Text;
                _store.AddDrawing(addName.Text, groupName, pendingDrawing);
                pendingDrawing = null;
                addPanel.Visibility = Visibility.Collapsed;
                grid.Height = 420;
                Refresh();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                addStatus.Text = "Spremanje nije uspjelo: " + ex.Message;
            }
        };

        groupList.SelectedItem = _lastGroup;
        Refresh();

        await dialog.ShowAsync();
        return picked;
    }

    private StackPanel BuiltInTile(ShapeCatalogEntry entry, bool showGroup, Action refresh)
    {
        var hidden = _store?.IsHidden(entry.Id) == true;
        var alias = _store?.AliasOf(entry.Id);
        var tile = Tile(Thumb("b:" + entry.Id, () => ThumbnailRenderer.Render(entry.Preview, ThumbnailSize)), alias ?? entry.DisplayName, showGroup ? entry.Group : hidden ? "(skriveno)" : "");
        tile.Tag = new CatalogChoice(entry.Id, null);
        tile.Opacity = hidden ? 0.45 : 1.0;
        if (_store is not null)
        {
            var store = _store;
            var menu = new MenuFlyout();
            var item = new MenuFlyoutItem { Text = hidden ? "Vrati u katalog" : "Sakrij iz kataloga" };
            item.Click += (_, _) =>
            {
                if (hidden)
                {
                    store.Unhide(entry.Id);
                }
                else
                {
                    store.Hide(entry.Id);
                }

                refresh();
            };
            menu.Items.Add(item);
            var rename = new MenuFlyoutItem { Text = "Preimenuj…" };
            rename.Click += (_, _) => AskText(tile, "Novi naziv", alias ?? entry.DisplayName, null, text =>
            {
                store.SetAlias(entry.Id, string.Equals(text, entry.DisplayName, StringComparison.Ordinal) ? null : text);
                refresh();
            });
            menu.Items.Add(rename);
            if (alias is not null)
            {
                var reset = new MenuFlyoutItem { Text = "Vrati izvorni naziv (" + entry.DisplayName + ")" };
                reset.Click += (_, _) =>
                {
                    store.SetAlias(entry.Id, null);
                    refresh();
                };
                menu.Items.Add(reset);
            }

            tile.ContextFlyout = menu;
        }

        return tile;
    }

    private StackPanel UserTile(ShapeCatalogViewModel vm, UserTemplate template, Action refresh)
    {
        var sub = UserTemplateStore.GroupOf(template) + (template.Kind == UserTemplateKind.Drawing ? " · crtež" : "");
        var tile = Tile(Thumb("u:" + template.Id, () => UserThumbnail(vm, template)), template.Name, sub);
        tile.Tag = new CatalogChoice(null, template);
        if (_store is not { } store)
        {
            return tile;
        }

        var menu = new MenuFlyout();
        var rename = new MenuFlyoutItem { Text = "Preimenuj…" };
        rename.Click += (_, _) => AskText(tile, "Novi naziv", template.Name, null, text =>
        {
            store.Rename(template.Id, text);
            refresh();
        });
        menu.Items.Add(rename);
        var move = new MenuFlyoutItem { Text = "Premjesti u podgrupu…" };
        move.Click += (_, _) => AskText(tile, "Podgrupa", UserTemplateStore.GroupOf(template), store.Groups, text =>
        {
            store.MoveToGroup(template.Id, text);
            refresh();
        });
        menu.Items.Add(move);
        menu.Items.Add(new MenuFlyoutSeparator());
        var delete = new MenuFlyoutItem { Text = "Obriši…" };
        delete.Click += (_, _) =>
        {
            var confirm = new Flyout();
            var panel = new StackPanel { Spacing = 8, MaxWidth = 260 };
            panel.Children.Add(new TextBlock { Text = "Obrisati predložak „" + template.Name + "“? To se ne može poništiti.", TextWrapping = TextWrapping.Wrap });
            var yes = new Button { Content = "Obriši" };
            yes.Click += (_, _) =>
            {
                confirm.Hide();
                store.Remove(template.Id);
                _thumbs.Remove("u:" + template.Id);
                refresh();
            };
            panel.Children.Add(yes);
            confirm.Content = panel;
            confirm.ShowAt(tile);
        };
        menu.Items.Add(delete);
        tile.ContextFlyout = menu;
        return tile;
    }

    /// <summary>Unos iz „Nedavno" je upotrebljiv ako oblik još postoji (ili crtež još postoji u biblioteci).</summary>
    private bool RecentUsable(ShapeCatalogViewModel vm, UserTemplate r)
        => r.Kind == UserTemplateKind.Drawing
            ? _store?.DrawingPath(r) is { } path && File.Exists(path)
            : r.TemplateId is { } id && vm.Catalog.Find(id) is not null;

    private StackPanel RecentTile(ShapeCatalogViewModel vm, UserTemplate r, Action refresh)
    {
        var template = r.TemplateId is { } id ? vm.Catalog.Find(id) : null;
        var summary = r.Kind == UserTemplateKind.Drawing ? "crtež" : template is null ? "" : Summary(template, r.Values);
        var tile = Tile(Thumb("r:" + r.Id + ":" + summary, () => UserThumbnail(vm, r)), r.Name, summary);
        tile.Tag = new CatalogChoice(null, r);
        if (_store is not { } store)
        {
            return tile;
        }

        var menu = new MenuFlyout();
        var rename = new MenuFlyoutItem { Text = "Preimenuj…" };
        rename.Click += (_, _) => AskText(tile, "Novi naziv", r.Name, null, text =>
        {
            store.Rename(r.Id, text);
            refresh();
        });
        menu.Items.Add(rename);
        if (r.Kind == UserTemplateKind.Shape && r.TemplateId is { } templateId && r.Values is { } values)
        {
            var save = new MenuFlyoutItem { Text = "Spremi u Moje predloške" };
            save.Click += (_, _) =>
            {
                store.AddShape(r.Name, null, templateId, values);
                refresh();
            };
            menu.Items.Add(save);
        }

        var remove = new MenuFlyoutItem { Text = "Ukloni iz Nedavno" };
        remove.Click += (_, _) =>
        {
            store.RemoveRecent(r.Id);
            refresh();
        };
        menu.Items.Add(remove);
        tile.ContextFlyout = menu;
        return tile;
    }

    /// <summary>Kratki opis glavnih mjera („300 × 150"): prve dvije dužine oblika.</summary>
    private static string Summary(IShapeTemplate template, IReadOnlyDictionary<string, double>? values)
    {
        var parts = template.Parameters
            .Where(p => p.Type == ParameterType.Length)
            .Take(2)
            .Select(p => (values is not null && values.TryGetValue(p.Key, out var v) ? v : p.Default).ToString("0.##", System.Globalization.CultureInfo.CurrentCulture))
            .ToList();
        return string.Join(" × ", parts);
    }

    /// <summary>Mali obrazac uz pločicu (u ContentDialogu ne može drugi dijalog): tekst ili izbor s upisom, pa „U redu".</summary>
    private static void AskText(FrameworkElement anchor, string title, string initial, IReadOnlyList<string>? suggestions, Action<string> ok)
    {
        var flyout = new Flyout();
        var panel = new StackPanel { Spacing = 8, Width = 260 };
        panel.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold });
        Func<string> read;
        if (suggestions is { Count: > 0 })
        {
            var combo = new ComboBox { IsEditable = true, HorizontalAlignment = HorizontalAlignment.Stretch, Text = initial };
            foreach (var sgg in suggestions)
            {
                combo.Items.Add(sgg);
            }

            panel.Children.Add(combo);
            read = () => string.IsNullOrWhiteSpace(combo.Text) ? combo.SelectedItem as string ?? "" : combo.Text;
        }
        else
        {
            var box = new TextBox { Text = initial };
            box.Loaded += (_, _) =>
            {
                box.Focus(FocusState.Programmatic);
                box.SelectAll();
            };
            panel.Children.Add(box);
            read = () => box.Text;
        }

        var button = new Button { Content = "U redu" };
        button.Click += (_, _) =>
        {
            var text = read().Trim();
            flyout.Hide();
            if (text.Length > 0)
            {
                ok(text);
            }
        };
        panel.Children.Add(button);
        flyout.Content = panel;
        flyout.ShowAt(anchor);
    }

    private WriteableBitmap UserThumbnail(ShapeCatalogViewModel vm, UserTemplate template)
    {
        if (template.Kind == UserTemplateKind.Shape && template.TemplateId is { } id && vm.Catalog.Find(id) is { } shape)
        {
            var values = new ShapeParameterSet(template.Values ?? new Dictionary<string, double>(StringComparer.Ordinal));
            return ThumbnailRenderer.Render(vm.Preview(shape, values), ThumbnailSize);
        }

        var path = _store?.DrawingPath(template);
        if (path is not null && File.Exists(path) && _importer() is { } importer)
        {
            var result = importer.Import(path);
            if (result.Success)
            {
                return ThumbnailRenderer.Render(vm.Scene(result.Entities), ThumbnailSize);
            }
        }

        return ThumbnailRenderer.Render(vm.Scene([]), ThumbnailSize);
    }

    private ImageSource Thumb(string key, Func<ImageSource> render)
    {
        if (!_thumbs.TryGetValue(key, out var image))
        {
            image = render();
            _thumbs[key] = image;
        }

        return image;
    }

    private static StackPanel Tile(ImageSource thumbnail, string name, string sub)
    {
        var panel = new StackPanel { Width = 120, Margin = new Thickness(6) };
        panel.Children.Add(new Border
        {
            Width = 104,
            Height = 104,
            CornerRadius = new CornerRadius(4),
            HorizontalAlignment = HorizontalAlignment.Center,
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x1E, 0x1E, 0x1E)),
            Child = new Image { Source = thumbnail, Stretch = Stretch.Uniform, Margin = new Thickness(8) },
        });
        panel.Children.Add(new TextBlock { Text = name, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 4, 0, 0) });
        if (sub.Length > 0)
        {
            panel.Children.Add(new TextBlock { Text = sub, TextAlignment = TextAlignment.Center, FontSize = 10, Opacity = 0.7, TextWrapping = TextWrapping.Wrap });
        }

        return panel;
    }
}
