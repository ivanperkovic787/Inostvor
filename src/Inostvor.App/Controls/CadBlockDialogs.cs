using System.Globalization;
using Inostvor.Cad;
using Inostvor.ViewModels.Cad;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Inostvor.App.Controls;

/// <summary>Kako je dijalog zatvoren: OK (radnja izvršena), odustajanje ili traženje odabira na crtežu.</summary>
internal enum CadDialogAction
{
    Ok,
    Cancel,
    PickPoint,
    PickObjects,
    QuickSelect,
}

/// <summary>
/// Dijalozi BLOCK, INSERT, WBLOCK i Quick Select po uzoru na AutoCAD. Izbor točke i objekata radi se na crtežu: dijalog se zatvori s
/// traženom radnjom, a pozivatelj ga ponovno otvori sa zadržanim stanjem (kao kod PLOT-a).
/// </summary>
internal static class CadBlockDialogs
{
    private static readonly CadDrawingUnits[] UnitChoices =
    [
        CadDrawingUnits.Millimeters, CadDrawingUnits.Centimeters, CadDrawingUnits.Meters, CadDrawingUnits.Inches, CadDrawingUnits.Feet, CadDrawingUnits.Unitless,
    ];

    // ------------------------------------------------------------------------------------------------ BLOCK

    public static async Task<CadDialogAction> ShowBlockAsync(XamlRoot root, CadViewerViewModel vm)
    {
        var state = vm.BlockDialog;
        var name = new TextBox { Text = state.Name, MinWidth = 260 };
        var baseX = NumberBox(state.BaseX);
        var baseY = NumberBox(state.BaseY);
        var retention = RetentionChoices(state.Retention);
        var units = UnitsBox(state.Units);
        var description = new TextBox { Text = state.Description, AcceptsReturn = true, Height = 56, MinWidth = 260 };
        var count = new TextBlock { Text = ObjectsText(state.ObjectIds.Count) };

        void Collect()
        {
            state.Name = name.Text.Trim();
            state.BaseX = Parse(baseX, state.BaseX);
            state.BaseY = Parse(baseY, state.BaseY);
            state.Retention = retention.Value();
            state.Units = UnitOf(units);
            state.Description = description.Text;
        }

        var pickBase = new Button { Content = "Odaberi točku <" };
        var pickObjects = new Button { Content = "Odaberi objekte <" };
        var quick = new Button { Content = "Brzi odabir..." };
        var left = Column();
        left.Children.Add(Row("Naziv bloka", name));
        left.Children.Add(Section("Bazna točka"));
        left.Children.Add(Row(string.Empty, pickBase));
        left.Children.Add(Row(string.Empty, XY(baseX, baseY)));
        left.Children.Add(Section("Objekti"));
        left.Children.Add(Row(string.Empty, Horizontal(pickObjects, quick)));
        left.Children.Add(Row(string.Empty, count));
        var right = Column();
        right.Children.Add(Section("Ponašanje"));
        right.Children.Add(retention.Panel);
        right.Children.Add(Section("Postavke"));
        right.Children.Add(Row("Jedinice bloka", units));
        right.Children.Add(Row("Opis", description));
        var panel = Columns(left, right);

        return await ShowAsync(
            root,
            "Definiraj blok",
            panel,
            "OK",
            Collect,
            () => vm.CreateBlock(state),
            (action, hide) =>
            {
                pickBase.Click += (_, _) => { Collect(); hide(CadDialogAction.PickPoint); };
                pickObjects.Click += (_, _) => { Collect(); hide(CadDialogAction.PickObjects); };
                quick.Click += (_, _) => { Collect(); hide(CadDialogAction.QuickSelect); };
            });
    }

    // ------------------------------------------------------------------------------------------------ INSERT

    public static async Task<CadDialogAction> ShowInsertAsync(XamlRoot root, CadViewerViewModel vm, nint hwnd)
    {
        var state = vm.InsertDialog;
        var name = new ComboBox { IsEditable = true, MinWidth = 260, Text = state.Name };
        foreach (var block in vm.BlockNames())
        {
            name.Items.Add(block);
        }

        var path = new TextBlock { Text = state.FilePath, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 300 };
        var onScreen = new CheckBox { Content = "Odredi na ekranu", IsChecked = state.SpecifyOnScreen };
        var x = NumberBox(state.X);
        var y = NumberBox(state.Y);
        var scale = NumberBox(state.Scale);
        var mirrored = new CheckBox { Content = "Zrcaljeno", IsChecked = state.Mirrored };
        var rotation = NumberBox(state.RotationDegrees);
        var explode = new CheckBox { Content = "Razbij nakon umetanja", IsChecked = state.Explode };

        void Collect()
        {
            state.Name = (name.Text ?? string.Empty).Trim();
            state.SpecifyOnScreen = onScreen.IsChecked == true;
            state.X = Parse(x, state.X);
            state.Y = Parse(y, state.Y);
            state.Scale = Parse(scale, 1.0);
            state.Mirrored = mirrored.IsChecked == true;
            state.RotationDegrees = Parse(rotation, 0.0);
            state.Explode = explode.IsChecked == true;
        }

        void UpdateEnabled()
        {
            var manual = onScreen.IsChecked != true;
            x.IsEnabled = manual;
            y.IsEnabled = manual;
        }

        var browse = new Button { Content = "Pregledaj..." };
        browse.Click += async (_, _) =>
        {
            var file = await PickFileAsync(hwnd, save: false, null);
            if (file is null)
            {
                return;
            }

            state.FilePath = file;
            path.Text = file;
            name.Text = Path.GetFileNameWithoutExtension(file); // naziv bloka = naziv datoteke
        };
        onScreen.Click += (_, _) => UpdateEnabled();
        UpdateEnabled();

        var left = Column();
        left.Children.Add(Row("Naziv", Horizontal(name, browse)));
        left.Children.Add(Row("Putanja", path));
        left.Children.Add(Section("Točka umetanja"));
        left.Children.Add(Row(string.Empty, onScreen));
        left.Children.Add(Row(string.Empty, XY(x, y)));
        var right = Column();
        right.Children.Add(Section("Mjerilo"));
        right.Children.Add(Row("Mjerilo", scale));
        right.Children.Add(Row(string.Empty, mirrored));
        right.Children.Add(Section("Zakret"));
        right.Children.Add(Row("Kut (°)", rotation));
        right.Children.Add(Row(string.Empty, explode));
        var panel = Columns(left, right);

        return await ShowAsync(
            root,
            "Umetni blok",
            panel,
            "OK",
            Collect,
            () =>
            {
                if (state.SpecifyOnScreen)
                {
                    // Točka se bira na crtežu; blok se provjerava odmah da pogreška ne dočeka tek nakon klika.
                    _ = vm.ResolveInsertBlock(state, out var error);
                    return error;
                }

                return vm.InsertBlock(state, state.X, state.Y, state.RotationDegrees);
            },
            null);
    }

    // ------------------------------------------------------------------------------------------------ WBLOCK

    public static async Task<CadDialogAction> ShowWblockAsync(XamlRoot root, CadViewerViewModel vm, nint hwnd)
    {
        var state = vm.WblockDialog;
        var source = new RadioButtons { Header = "Izvor", SelectedIndex = (int)state.Source };
        source.Items.Add("Blok");
        source.Items.Add("Cijeli crtež");
        source.Items.Add("Objekti");
        var block = new ComboBox { MinWidth = 260 };
        foreach (var b in vm.BlockNames())
        {
            block.Items.Add(b);
        }

        block.SelectedItem = state.BlockName.Length > 0 ? state.BlockName : null;
        var baseX = NumberBox(state.BaseX);
        var baseY = NumberBox(state.BaseY);
        var retention = RetentionChoices(state.Retention);
        var file = new TextBox { Text = state.FilePath, MinWidth = 260 };
        var units = UnitsBox(state.Units);
        var count = new TextBlock { Text = ObjectsText(state.ObjectIds.Count) };

        void Collect()
        {
            state.Source = (CadWblockSource)Math.Max(source.SelectedIndex, 0);
            state.BlockName = block.SelectedItem as string ?? string.Empty;
            state.BaseX = Parse(baseX, state.BaseX);
            state.BaseY = Parse(baseY, state.BaseY);
            state.Retention = retention.Value();
            state.FilePath = file.Text.Trim();
            state.Units = UnitOf(units);
        }

        var browse = new Button { Content = "Pregledaj..." };
        browse.Click += async (_, _) =>
        {
            var picked = await PickFileAsync(hwnd, save: true, file.Text);
            if (picked is not null)
            {
                file.Text = picked;
            }
        };

        var pickBase = new Button { Content = "Odaberi točku <" };
        var pickObjects = new Button { Content = "Odaberi objekte <" };
        var quick = new Button { Content = "Brzi odabir..." };

        void UpdateEnabled()
        {
            var src = (CadWblockSource)Math.Max(source.SelectedIndex, 0);
            block.IsEnabled = src == CadWblockSource.Block;
            var objects = src == CadWblockSource.Objects;
            pickObjects.IsEnabled = objects;
            quick.IsEnabled = objects;
            pickBase.IsEnabled = src != CadWblockSource.Block;
            baseX.IsEnabled = src != CadWblockSource.Block;
            baseY.IsEnabled = src != CadWblockSource.Block;
            retention.Buttons.IsEnabled = objects;
        }

        source.SelectionChanged += (_, _) => UpdateEnabled();
        UpdateEnabled();

        source.MaxColumns = 3;
        var left = Column();
        left.Children.Add(source);
        left.Children.Add(Row("Blok", block));
        left.Children.Add(Section("Bazna točka"));
        left.Children.Add(Row(string.Empty, pickBase));
        left.Children.Add(Row(string.Empty, XY(baseX, baseY)));
        left.Children.Add(Section("Objekti"));
        left.Children.Add(Row(string.Empty, Horizontal(pickObjects, quick)));
        left.Children.Add(Row(string.Empty, count));
        var right = Column();
        right.Children.Add(Section("Ponašanje"));
        right.Children.Add(retention.Panel);
        right.Children.Add(Section("Odredište"));
        right.Children.Add(Row("Datoteka", file));
        right.Children.Add(Row(string.Empty, browse));
        right.Children.Add(Row("Jedinice", units));
        var panel = Columns(left, right);

        return await ShowAsync(
            root,
            "Zapiši blok u datoteku",
            panel,
            "OK",
            Collect,
            () => vm.WriteWblock(state),
            (action, hide) =>
            {
                pickBase.Click += (_, _) => { Collect(); hide(CadDialogAction.PickPoint); };
                pickObjects.Click += (_, _) => { Collect(); hide(CadDialogAction.PickObjects); };
                quick.Click += (_, _) => { Collect(); hide(CadDialogAction.QuickSelect); };
            });
    }

    // ------------------------------------------------------------------------------------------------ QSELECT

    public static async Task<CadDialogAction> ShowQuickSelectAsync(XamlRoot root, CadViewerViewModel vm)
    {
        const string any = "(sve)";
        var type = new ComboBox { MinWidth = 220 };
        type.Items.Add(any);
        foreach (var t in vm.QuickSelectTypes())
        {
            type.Items.Add(t);
        }

        type.SelectedIndex = 0;
        var layer = new ComboBox { MinWidth = 220 };
        layer.Items.Add(any);
        var linetype = new ComboBox { MinWidth = 220 };
        linetype.Items.Add(any);
        var layers = vm.Document?.Layers ?? [];
        foreach (var l in layers)
        {
            layer.Items.Add(l.Name);
        }

        foreach (var lt in layers.Select(l => l.Linetype).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            linetype.Items.Add(lt);
        }

        layer.SelectedIndex = 0;
        linetype.SelectedIndex = 0;
        var color = new TextBox { PlaceholderText = "ACI 1-255 (prazno = sve)", MinWidth = 220 };
        var op = new RadioButtons { SelectedIndex = 0 };
        op.Items.Add("Jednako");
        op.Items.Add("Nije jednako");
        var append = new CheckBox { Content = "Dodaj trenutnom odabiru" };
        var panel = Column();
        panel.Children.Add(Row("Vrsta objekta", type));
        panel.Children.Add(Row("Sloj", layer));
        panel.Children.Add(Row("Boja (sloja)", color));
        panel.Children.Add(Row("Vrsta linije", linetype));
        panel.Children.Add(Row("Operator", op));
        panel.Children.Add(Row(string.Empty, append));

        CadQuickSelectCriteria Criteria()
        {
            static string? Pick(ComboBox box, string any) => box.SelectedItem is string s && s != any ? s : null;
            int? aci = int.TryParse(color.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;
            return new CadQuickSelectCriteria(
                Pick(type, any),
                Pick(layer, any),
                aci,
                Pick(linetype, any),
                op.SelectedIndex == 1,
                append.IsChecked == true ? CadQuickSelectMode.Append : CadQuickSelectMode.Replace);
        }

        return await ShowAsync(
            root,
            "Brzi odabir",
            panel,
            "OK",
            () => { },
            () =>
            {
                var picked = vm.QuickSelect(Criteria());
                return picked == 0 ? "Nijedan objekt ne odgovara kriteriju." : null;
            },
            null);
    }

    // ------------------------------------------------------------------------------------------------ pomoćno

    private static async Task<CadDialogAction> ShowAsync(
        XamlRoot root,
        string title,
        UIElement content,
        string okText,
        Action collect,
        Func<string?> apply,
        Action<CadDialogAction, Action<CadDialogAction>>? wire)
    {
        var action = CadDialogAction.Cancel;
        var error = new TextBlock { Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.OrangeRed), TextWrapping = TextWrapping.Wrap };
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(content);
        body.Children.Add(error);
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = title,
            Content = body,
            PrimaryButtonText = okText,
            CloseButtonText = "Odustani",
            DefaultButton = ContentDialogButton.Primary,
        };
        dialog.Resources["ContentDialogMaxWidth"] = 1000.0;
        dialog.Resources["ContentDialogMaxHeight"] = 900.0;
        wire?.Invoke(CadDialogAction.Cancel, requested =>
        {
            action = requested;
            dialog.Hide();
        });
        // Esc uvijek zatvara dijalog (uređivo polje s nazivom bloka inače potroši prvi Esc za sebe).
        dialog.PreviewKeyDown += (_, args) =>
        {
            if (args.Key == Windows.System.VirtualKey.Escape)
            {
                action = CadDialogAction.Cancel;
                args.Handled = true;
                dialog.Hide();
            }
        };
        dialog.PrimaryButtonClick += (_, args) =>
        {
            collect();
            var problem = apply();
            if (problem is not null)
            {
                error.Text = problem;
                args.Cancel = true;
                return;
            }

            action = CadDialogAction.Ok;
        };
        _ = await dialog.ShowAsync();
        return action;
    }

    private static StackPanel Column() => new() { Spacing = 6, Width = 500 };

    private static Grid Columns(UIElement left, UIElement right)
    {
        var grid = new Grid { ColumnSpacing = 32 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn((FrameworkElement)right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }

    private static StackPanel XY(TextBox x, TextBox y)
    {
        x.Width = 120;
        y.Width = 120;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(new TextBlock { Text = "X", VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(x);
        row.Children.Add(new TextBlock { Text = "Y", VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(y);
        return row;
    }

    private static StackPanel Horizontal(params UIElement[] items)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var item in items)
        {
            panel.Children.Add(item);
        }

        return panel;
    }

    private static StackPanel Row(string label, UIElement element)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(new TextBlock { Text = label, Width = 100, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(element);
        return row;
    }

    private static TextBlock Section(string text)
        => new() { Text = text, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 0) };

    private static TextBox NumberBox(double value)
        => new() { Text = value.ToString("0.######", CultureInfo.InvariantCulture), Width = 140 };

    private static double Parse(TextBox box, double fallback)
        => double.TryParse(box.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : fallback;

    private static string ObjectsText(int count) => count == 0 ? "Nijedan objekt nije odabran" : string.Create(CultureInfo.InvariantCulture, $"Odabrano objekata: {count}");

    private static ComboBox UnitsBox(CadDrawingUnits current)
    {
        var box = new ComboBox { MinWidth = 140 };
        foreach (var u in UnitChoices)
        {
            box.Items.Add(u == CadDrawingUnits.Unitless ? "Bez jedinica" : CadDrawingUnitsInfo.Label(u));
        }

        var index = Array.IndexOf(UnitChoices, current);
        box.SelectedIndex = index >= 0 ? index : 0;
        return box;
    }

    private static CadDrawingUnits UnitOf(ComboBox box)
        => box.SelectedIndex >= 0 && box.SelectedIndex < UnitChoices.Length ? UnitChoices[box.SelectedIndex] : CadDrawingUnits.Millimeters;

    private sealed record RetentionUi(StackPanel Panel, RadioButtons Buttons)
    {
        public CadBlockRetention Value() => (CadBlockRetention)Math.Max(Buttons.SelectedIndex, 0);
    }

    private static RetentionUi RetentionChoices(CadBlockRetention current)
    {
        var buttons = new RadioButtons { SelectedIndex = (int)current };
        buttons.Items.Add("Zadrži objekte");
        buttons.Items.Add("Pretvori u blok");
        buttons.Items.Add("Izbriši iz crteža");
        var panel = new StackPanel();
        panel.Children.Add(buttons);
        return new RetentionUi(panel, buttons);
    }

    private static async Task<string?> PickFileAsync(nint hwnd, bool save, string? suggestedPath)
    {
        try
        {
            if (save)
            {
                var picker = new Windows.Storage.Pickers.FileSavePicker { SuggestedFileName = Path.GetFileNameWithoutExtension(suggestedPath ?? string.Empty) is { Length: > 0 } n ? n : "blok" };
                WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
                picker.FileTypeChoices.Add("AutoCAD DWG", [".dwg"]);
                picker.FileTypeChoices.Add("AutoCAD DXF", [".dxf"]);
                return (await picker.PickSaveFileAsync())?.Path;
            }

            var open = new Windows.Storage.Pickers.FileOpenPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary };
            WinRT.Interop.InitializeWithWindow.Initialize(open, hwnd);
            open.FileTypeFilter.Add(".dxf");
            open.FileTypeFilter.Add(".dwg");
            return (await open.PickSingleFileAsync())?.Path;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }
}
