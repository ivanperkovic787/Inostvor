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
    Preview,
    ArrayPick,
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
            },
            onProblem: async problem =>
            {
                // Blok istog naziva već postoji: umjesto crvene poruke pita se želi li ga korisnik zamijeniti (kao REDEFINE u AutoCAD-u).
                if (!vm.BlockNameExists(state.Name))
                {
                    return problem;
                }

                var confirm = new ContentDialog
                {
                    XamlRoot = root,
                    Title = "Blok već postoji",
                    Content = "Blok „" + state.Name.Trim() + "” već postoji. Želite li ga zamijeniti novom definicijom? Sva dosadašnja umetanja tog bloka bit će ažurirana.",
                    PrimaryButtonText = "Zamijeni",
                    CloseButtonText = "Odustani",
                    DefaultButton = ContentDialogButton.Close,
                };
                if (await confirm.ShowAsync() != ContentDialogResult.Primary)
                {
                    return string.Empty; // ostaje u dijalogu, bez poruke
                }

                state.ReplaceExisting = true;
                return vm.CreateBlock(state);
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
        var addToJob = new CheckBox { Content = "Dodaj u otvoreni JOB (nakon zapisa pita Stroj, Materijal, Debljinu, Količinu)", IsChecked = state.AddToJob };

        void Collect()
        {
            state.AddToJob = addToJob.IsChecked == true;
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
        right.Children.Add(addToJob);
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

    // ------------------------------------------------------------------------------------------------ WB+ (partovi)

    /// <summary>WB+: svaka zatvorena kontura (s rupama) odabranih objekata ide u zasebnu datoteku <c>naziv_nnnn.dxf</c> u odabranoj mapi.</summary>
    public static async Task<CadDialogAction> ShowPartExportAsync(XamlRoot root, CadViewerViewModel vm, nint hwnd)
    {
        var state = vm.PartExportDialog;
        var folder = new TextBox { Text = state.Folder, MinWidth = 260 };
        var name = new TextBox { Text = state.BaseName, MinWidth = 260 };
        var start = NumberBox(state.StartNumber);
        var corner = new CheckBox { Content = "Svaki part počinje u (0,0) (donji lijevi kut)", IsChecked = state.OriginAtCorner };
        var count = new TextBlock { Text = ObjectsText(state.ObjectIds.Count) };
        var addToJob = new CheckBox { Content = "Dodaj partove u otvoreni JOB (jedna klasifikacija za sve). Mapa nije potrebna: ostavi je praznu pa sve pozicije idu izravno u JOB.", IsChecked = state.AddToJob };

        void Collect()
        {
            state.AddToJob = addToJob.IsChecked == true;
            state.Folder = folder.Text.Trim();
            state.BaseName = name.Text.Trim();
            state.StartNumber = (int)Math.Round(Parse(start, state.StartNumber));
            state.OriginAtCorner = corner.IsChecked == true;
        }

        var browse = new Button { Content = "Pregledaj..." };
        browse.Click += async (_, _) =>
        {
            var picked = await PickFolderAsync(hwnd);
            if (picked is not null)
            {
                folder.Text = picked;
            }
        };

        var pickObjects = new Button { Content = "Odaberi objekte <" };
        var quick = new Button { Content = "Brzi odabir..." };
        var column = Column();
        column.Children.Add(Section("Odredište"));
        column.Children.Add(Row("Mapa", folder));
        column.Children.Add(Row(string.Empty, browse));
        column.Children.Add(Row("Osnovni naziv", name));
        column.Children.Add(Row("Početni broj", start));
        column.Children.Add(new TextBlock { Text = "Datoteke: naziv_0001.dxf, naziv_0002.dxf, ... Postojeće se ne prepisuju.", Opacity = 0.7, TextWrapping = TextWrapping.Wrap });
        column.Children.Add(Section("Ishodište"));
        column.Children.Add(corner);
        column.Children.Add(addToJob);
        column.Children.Add(Section("Objekti"));
        column.Children.Add(Row(string.Empty, Horizontal(pickObjects, quick)));
        column.Children.Add(Row(string.Empty, count));

        return await ShowAsync(
            root,
            "WB+ — zapiši partove u datoteke",
            column,
            "OK",
            Collect,
            () => vm.WritePartFiles(state),
            (action, hide) =>
            {
                pickObjects.Click += (_, _) => { Collect(); hide(CadDialogAction.PickObjects); };
                quick.Click += (_, _) => { Collect(); hide(CadDialogAction.QuickSelect); };
            });
    }

    // ------------------------------------------------------------------------------------------------ QSELECT

    public static async Task<CadDialogAction> ShowQuickSelectAsync(XamlRoot root, CadViewerViewModel vm)
    {
        const string multiple = "(sve vrste)";
        var hasSelection = vm.SelectedIdList().Count > 0;

        // Apply to: cijeli crtež ili trenutni odabir (kao AutoCAD).
        var scope = new RadioButtons { SelectedIndex = 0 };
        scope.Items.Add("Cijeli crtež");
        scope.Items.Add("Trenutni odabir" + (hasSelection ? string.Empty : " (nema odabira)"));
        var type = new ComboBox { MinWidth = 240 };
        var property = new ComboBox { MinWidth = 240 };
        var op = new ComboBox { MinWidth = 240 };
        var value = new ComboBox { IsEditable = true, MinWidth = 240 };

        // Boja (ACI): popis 1–256 s uzorkom boje uz svaki broj (256 = ByLayer, bez uzorka).
        var colorValue = new ComboBox { MinWidth = 240, MaxDropDownHeight = 360, Visibility = Visibility.Collapsed };
        for (var aci = 1; aci <= 256; aci++)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var rgb = aci <= 255 ? CadAci.ToRgb(aci) : 0u;
            row.Children.Add(new Border
            {
                Width = 16,
                Height = 16,
                CornerRadius = new CornerRadius(3),
                BorderThickness = new Thickness(1),
                BorderBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Gray),
                Background = aci <= 255
                    ? new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb))
                    : null,
            });
            row.Children.Add(new TextBlock { Text = aci == 256 ? "256 (ByLayer)" : aci.ToString(CultureInfo.InvariantCulture), VerticalAlignment = VerticalAlignment.Center });
            colorValue.Items.Add(new ComboBoxItem { Tag = aci.ToString(CultureInfo.InvariantCulture), Content = row });
        }

        var valueHost = new Grid();
        valueHost.Children.Add(value);
        valueHost.Children.Add(colorValue);
        var include = new RadioButtons { SelectedIndex = 0 };
        include.Items.Add("Uključi u novi odabir");
        include.Items.Add("Isključi iz novog odabira");
        var append = new CheckBox { Content = "Dodaj trenutnom odabiru" };

        static string PropertyName(CadQuickSelectProperty p) => p switch
        {
            CadQuickSelectProperty.None => "(bez svojstva — sve)",
            CadQuickSelectProperty.Layer => "Sloj",
            CadQuickSelectProperty.Color => "Boja (ACI)",
            CadQuickSelectProperty.Linetype => "Vrsta linije",
            CadQuickSelectProperty.Lineweight => "Debljina linije (1/100 mm)",
            CadQuickSelectProperty.Area => "Površina",
            CadQuickSelectProperty.Radius => "Polumjer",
            _ => p.ToString(),
        };

        void FillTypes()
        {
            type.Items.Clear();
            type.Items.Add(multiple);
            var names = scope.SelectedIndex == 1 ? vm.QuickSelectTypesInSelection() : vm.QuickSelectTypes();
            foreach (var t in names)
            {
                type.Items.Add(t);
            }

            type.SelectedIndex = 0;
        }

        string? SelectedType() => type.SelectedItem is string s && s != multiple ? s : null;
        CadQuickSelectProperty SelectedProperty()
            => property.SelectedItem is ComboBoxItem { Tag: CadQuickSelectProperty p } ? p : CadQuickSelectProperty.None;

        void FillProperties()
        {
            property.Items.Clear();
            property.Items.Add(new ComboBoxItem { Content = PropertyName(CadQuickSelectProperty.None), Tag = CadQuickSelectProperty.None });
            foreach (var p in CadViewerViewModel.QuickSelectProperties(SelectedType()))
            {
                property.Items.Add(new ComboBoxItem { Content = PropertyName(p), Tag = p });
            }

            property.SelectedIndex = 0;
        }

        void FillOperatorsAndValues()
        {
            var p = SelectedProperty();
            op.Items.Clear();
            value.Items.Clear();
            op.IsEnabled = value.IsEnabled = colorValue.IsEnabled = p != CadQuickSelectProperty.None;
            var isColor = p == CadQuickSelectProperty.Color;
            colorValue.Visibility = isColor ? Visibility.Visible : Visibility.Collapsed;
            value.Visibility = isColor ? Visibility.Collapsed : Visibility.Visible;
            colorValue.SelectedIndex = isColor ? 0 : -1; // zadano ACI 1 → popis se otvara od broja 1, ne od sredine
            if (p == CadQuickSelectProperty.None)
            {
                return;
            }

            var isText = p is CadQuickSelectProperty.Layer or CadQuickSelectProperty.Linetype;
            op.Items.Add(new ComboBoxItem { Content = "= Jednako", Tag = CadQuickSelectOperator.Equal });
            op.Items.Add(new ComboBoxItem { Content = "<> Nije jednako", Tag = CadQuickSelectOperator.NotEqual });
            if (isText)
            {
                op.Items.Add(new ComboBoxItem { Content = "Uzorak (* ?)", Tag = CadQuickSelectOperator.Wildcard });
            }
            else
            {
                op.Items.Add(new ComboBoxItem { Content = "> Veće od", Tag = CadQuickSelectOperator.GreaterThan });
                op.Items.Add(new ComboBoxItem { Content = "< Manje od", Tag = CadQuickSelectOperator.LessThan });
            }

            op.SelectedIndex = 0;
            var layers = vm.Document?.Layers ?? [];
            IEnumerable<string> suggestions = p switch
            {
                CadQuickSelectProperty.Layer => layers.Select(l => l.Name),
                CadQuickSelectProperty.Linetype => layers.Select(l => l.Linetype).Distinct(StringComparer.OrdinalIgnoreCase),
                CadQuickSelectProperty.Lineweight => ["0", "13", "25", "50", "100"],
                _ => [],
            };
            foreach (var item in suggestions)
            {
                value.Items.Add(item);
            }

            value.Text = string.Empty;
        }

        scope.SelectionChanged += (_, _) =>
        {
            FillTypes();
            FillProperties();
            FillOperatorsAndValues();
        };
        type.SelectionChanged += (_, _) =>
        {
            if (type.SelectedItem is not null)
            {
                FillProperties();
                FillOperatorsAndValues();
            }
        };
        property.SelectionChanged += (_, _) =>
        {
            if (property.SelectedItem is not null)
            {
                FillOperatorsAndValues();
            }
        };

        FillTypes();
        FillProperties();
        FillOperatorsAndValues();

        var panel = Column();
        panel.Children.Add(Row("Primijeni na", scope));
        panel.Children.Add(Row("Vrsta objekta", type));
        panel.Children.Add(Row("Svojstvo", property));
        panel.Children.Add(Row("Operator", op));
        panel.Children.Add(Row("Vrijednost", valueHost));
        panel.Children.Add(Row("Način primjene", include));
        panel.Children.Add(Row(string.Empty, append));

        CadQuickSelectQuery Query() => new()
        {
            ApplyToCurrentSelection = scope.SelectedIndex == 1,
            TypeName = SelectedType(),
            Property = SelectedProperty(),
            Operator = op.SelectedItem is ComboBoxItem { Tag: CadQuickSelectOperator o } ? o : CadQuickSelectOperator.Equal,
            Value = SelectedProperty() == CadQuickSelectProperty.Color
                ? (colorValue.SelectedItem as ComboBoxItem)?.Tag as string ?? string.Empty
                : value.SelectedItem as string ?? value.Text ?? string.Empty,
            Exclude = include.SelectedIndex == 1,
            AppendToSelection = append.IsChecked == true,
        };

        return await ShowAsync(
            root,
            "Brzi odabir",
            panel,
            "OK",
            () => { },
            () =>
            {
                var query = Query();
                if (query.Property != CadQuickSelectProperty.None && string.IsNullOrWhiteSpace(query.Value))
                {
                    return "Upišite vrijednost svojstva.";
                }

                if (query.ApplyToCurrentSelection && !hasSelection)
                {
                    return "Nema trenutnog odabira. Odaberite „Cijeli crtež\".";
                }

                var picked = vm.QuickSelect(query);
                return picked == 0 ? "Nijedan objekt ne odgovara kriteriju." : null;
            },
            null);
    }

    // ------------------------------------------------------------------------------------------------ ARRAY

    public static async Task<CadDialogAction> ShowArrayAsync(XamlRoot root, CadViewerViewModel vm)
    {
        var state = vm.ArrayDialog;
        var kindIndex = (int)state.Kind; // 0 = pravokutni, 1 = polarni; bira se karticama
        Action onKindChanged = () => { };
        void SetKind(int index)
        {
            if (kindIndex == index)
            {
                return;
            }

            kindIndex = index;
            onKindChanged();
        }

        var rows = NumberBox(state.Rows);
        var columns = NumberBox(state.Columns);
        var rowOffset = NumberBox(state.RowOffset);
        var columnOffset = NumberBox(state.ColumnOffset);
        var angle = NumberBox(state.AngleDegrees);
        var rotateField = new CheckBox { Content = "Zakreni i stavke (cijelo polje kruto)", IsChecked = state.RotateField };

        var centerX = NumberBox(state.CenterX);
        var centerY = NumberBox(state.CenterY);
        var method = new ComboBox { MinWidth = 280 };
        method.Items.Add("Broj stavki i kut popunjavanja");
        method.Items.Add("Broj stavki i kut među stavkama");
        method.Items.Add("Kut popunjavanja i kut među stavkama");
        method.SelectedIndex = (int)state.Method;
        var items = NumberBox(state.Items);
        var fill = NumberBox(state.FillAngle);
        var between = NumberBox(state.AngleBetween);
        var rotate = new CheckBox { Content = "Zakreći stavke tijekom niza", IsChecked = state.RotateItems };
        var useDefaultBase = new CheckBox { Content = "Zadana točka (središte objekata)", IsChecked = state.UseDefaultBase };
        var baseX = NumberBox(state.BaseX);
        var baseY = NumberBox(state.BaseY);

        var count = new TextBlock { Opacity = 0.8 };
        var info = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var picture = new Microsoft.UI.Xaml.Controls.Canvas { Width = 220, Height = 170, Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        var frame = new Border
        {
            Child = picture,
            BorderThickness = new Thickness(1),
            BorderBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Gray),
            HorizontalAlignment = HorizontalAlignment.Left,
        };

        var pickObjects = new Button { Content = "Odaberi objekte <" };
        var quick = new Button { Content = "Brzi odabir..." };
        var preview = new Button { Content = "Pregled <", MinWidth = 100 };
        Action<bool> setOk = _ => { };

        // Gumbi za odabir na crtežu (isti oblik uz svako polje).
        Button PickButton(string tip)
        {
            var button = new Button
            {
                Content = new FontIcon { Glyph = "", FontSize = 14 },
                Width = 36,
                Height = 32,
                Padding = new Thickness(0),
            };
            ToolTipService.SetToolTip(button, tip);
            return button;
        }

        var pickCell = PickButton("Odaberi oba razmaka: dva suprotna kuta jedinične ćelije");
        var pickRow = PickButton("Odaberi razmak redaka: dvije točke (okomita udaljenost)");
        var pickColumn = PickButton("Odaberi razmak stupaca: dvije točke (vodoravna udaljenost)");
        var pickAngle = PickButton("Odaberi kut niza: dvije točke");
        var pickCenter = PickButton("Odaberi središte niza na crtežu");
        var pickFill = PickButton("Odaberi kut popunjavanja: dvije točke gledane iz središta");
        var pickBetween = PickButton("Odaberi kut među stavkama: dvije točke gledane iz središta");
        var pickBase = PickButton("Odaberi baznu točku na crtežu");

        int ParseInt(TextBox box, int fallback)
            => int.TryParse(box.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback;

        void Fill(CadArrayDialogState target)
        {
            target.Kind = (CadArrayDialogKind)Math.Max(kindIndex, 0);
            target.Rows = ParseInt(rows, state.Rows);
            target.Columns = ParseInt(columns, state.Columns);
            target.RowOffset = Parse(rowOffset, state.RowOffset);
            target.ColumnOffset = Parse(columnOffset, state.ColumnOffset);
            target.AngleDegrees = Parse(angle, state.AngleDegrees);
            target.RotateField = rotateField.IsChecked == true;
            target.CenterX = Parse(centerX, state.CenterX);
            target.CenterY = Parse(centerY, state.CenterY);
            target.Method = (CadArrayPolarMethod)Math.Max(method.SelectedIndex, 0);
            target.Items = ParseInt(items, state.Items);
            target.FillAngle = Parse(fill, state.FillAngle);
            target.AngleBetween = Parse(between, state.AngleBetween);
            target.RotateItems = rotate.IsChecked == true;
            target.UseDefaultBase = useDefaultBase.IsChecked == true;
            target.BaseX = Parse(baseX, state.BaseX);
            target.BaseY = Parse(baseY, state.BaseY);
        }

        void Collect()
        {
            Fill(state);
            state.OffsetsSet = true;
        }

        // Polje koje se izračunava iz drugih dvaju (prema načinu) je samo za čitanje; ne smije pokretati ponovno crtanje.
        var updating = false;
        static string Num(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);

        // ------------------------------------------------------------------ kartica: pravokutni niz
        var rectPanel = new StackPanel { Spacing = 8, Width = 320 };
        rectPanel.Children.Add(Horizontal(Labelled("Reci", rows, 70), Labelled("Stupci", columns, 70)));
        rectPanel.Children.Add(Section("Razmak i smjer"));
        rectPanel.Children.Add(Row("Razmak redaka", Horizontal(rowOffset, pickRow)));
        rectPanel.Children.Add(Row("Razmak stupaca", Horizontal(columnOffset, pickColumn)));
        rectPanel.Children.Add(Row(string.Empty, Horizontal(pickCell, new TextBlock { Text = "Oba razmaka (ćelija)", VerticalAlignment = VerticalAlignment.Center })));
        rectPanel.Children.Add(Row("Kut niza (°)", Horizontal(angle, pickAngle)));
        rectPanel.Children.Add(Row(string.Empty, rotateField));
        rectPanel.Children.Add(new TextBlock
        {
            Text = "Negativan razmak redaka niže niz prema dolje, a negativan razmak stupaca ulijevo.",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.65,
            FontSize = 12,
        });

        // ------------------------------------------------------------------ kartica: polarni niz
        var moreContent = new StackPanel { Spacing = 8 };
        moreContent.Children.Add(useDefaultBase);
        moreContent.Children.Add(Horizontal(XY(baseX, baseY, 80), pickBase));
        var more = new Expander
        {
            Header = "Više (bazna točka)",
            Content = moreContent,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        var polarPanel = new StackPanel { Spacing = 8, Width = 320 };
        polarPanel.Children.Add(Section("Središte"));
        polarPanel.Children.Add(Horizontal(XY(centerX, centerY, 80), pickCenter));
        polarPanel.Children.Add(Section("Način i vrijednosti"));
        polarPanel.Children.Add(method);
        polarPanel.Children.Add(Row("Broj stavki", items));
        polarPanel.Children.Add(Row("Kut popunjavanja", Horizontal(fill, pickFill)));
        polarPanel.Children.Add(Row("Kut među stavkama", Horizontal(between, pickBetween)));
        polarPanel.Children.Add(new TextBlock
        {
            Text = "Za kut popunjavanja pozitivna vrijednost znači suprotno od kazaljke na satu, a negativna u smjeru kazaljke.",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.65,
            FontSize = 12,
        });
        polarPanel.Children.Add(rotate);
        polarPanel.Children.Add(more);

        void Redraw()
        {
            if (updating)
            {
                return;
            }

            var polar = kindIndex == 1;
            rectPanel.Visibility = polar ? Visibility.Collapsed : Visibility.Visible;
            polarPanel.Visibility = polar ? Visibility.Visible : Visibility.Collapsed;
            var probe = new CadArrayDialogState { ObjectIds = state.ObjectIds };
            Fill(probe);

            // Izvedeno polje se prikazuje (i onemogućuje) prema načinu zadavanja.
            var resolved = probe.ResolvePolar(out var resolvedItems, out var resolvedFill, out _);
            updating = true;
            try
            {
                items.IsEnabled = probe.Method != CadArrayPolarMethod.FillAndBetween;
                fill.IsEnabled = probe.Method != CadArrayPolarMethod.ItemsAndBetween;
                between.IsEnabled = probe.Method != CadArrayPolarMethod.ItemsAndFill;
                pickFill.IsEnabled = fill.IsEnabled;
                pickBetween.IsEnabled = between.IsEnabled;
                if (resolved)
                {
                    switch (probe.Method)
                    {
                        case CadArrayPolarMethod.ItemsAndFill:
                            between.Text = Num(CadArrayDialogState.BetweenOf(resolvedItems, resolvedFill));
                            break;
                        case CadArrayPolarMethod.ItemsAndBetween:
                            fill.Text = Num(resolvedFill);
                            break;
                        default:
                            items.Text = resolvedItems.ToString(CultureInfo.InvariantCulture);
                            break;
                    }

                    probe.Items = resolvedItems;
                    probe.FillAngle = resolvedFill;
                }

                baseX.IsEnabled = useDefaultBase.IsChecked != true;
                baseY.IsEnabled = baseX.IsEnabled;
            }
            finally
            {
                updating = false;
            }

            DrawArrayPicture(picture, probe);
            count.Text = ObjectsText(state.ObjectIds.Count);
            var total = vm.ArrayItemCount(probe);
            var ready = total is not null;
            info.Text = state.ObjectIds.Count == 0
                ? "Odaberite objekte koje treba umnožiti."
                : total is { } n
                    ? string.Create(CultureInfo.InvariantCulture, $"Niz će imati {n} stavki (novih: {n - 1} po objektu).")
                    : "Parametri niza nisu ispravni.";
            preview.IsEnabled = ready;
            setOk(ready);

            // Živi pregled: niz se na crtežu preračunava pri svakoj promjeni (dijalog je nemodalan).
            if (ready)
            {
                vm.UpdateArrayLivePreview(probe);
            }
            else
            {
                vm.ClearArrayLivePreview();
            }
        }

        foreach (var box in new[] { rows, columns, rowOffset, columnOffset, angle, centerX, centerY, items, fill, between, baseX, baseY })
        {
            box.TextChanged += (_, _) => Redraw();
        }

        method.SelectionChanged += (_, _) => Redraw();
        rotate.Click += (_, _) => Redraw();
        rotateField.Click += (_, _) => Redraw();
        useDefaultBase.Click += (_, _) => Redraw();

        // ------------------------------------------------------------------ kartice (aktivna ispred, druga viri iza nje)
        static Microsoft.UI.Xaml.Media.Brush ThemeBrush(string key, Windows.UI.Color fallback)
            => Application.Current.Resources.TryGetValue(key, out var found) && found is Microsoft.UI.Xaml.Media.Brush b
                ? b
                : new Microsoft.UI.Xaml.Media.SolidColorBrush(fallback);

        Border MakeTab(string text, int index, double offset)
        {
            var tab = new Border
            {
                Width = 150,
                Height = 32,
                Margin = new Thickness(offset, 0, 0, 0),
                Padding = new Thickness(8, 0, 8, 0),
                CornerRadius = new CornerRadius(6, 6, 0, 0),
                BorderThickness = new Thickness(1, 1, 1, 0),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom,
                Child = new TextBlock { Text = text, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            tab.Tapped += (_, _) => SetKind(index);
            return tab;
        }

        var tabRect = MakeTab("Pravokutni niz", 0, 0);
        var tabPolar = MakeTab("Polarni niz", 1, 138);
        var tabs = new Grid { Height = 34, Width = 288, HorizontalAlignment = HorizontalAlignment.Left };
        tabs.Children.Add(tabRect);
        tabs.Children.Add(tabPolar);

        void UpdateTabs()
        {
            var polar = kindIndex == 1;
            void Style(Border tab, bool active)
            {
                tab.Height = active ? 34 : 28;
                tab.Background = active
                    ? ThemeBrush("SolidBackgroundFillColorBaseBrush", Microsoft.UI.Colors.White)
                    : ThemeBrush("SolidBackgroundFillColorTertiaryBrush", Microsoft.UI.Colors.LightGray);
                tab.BorderBrush = ThemeBrush("CardStrokeColorDefaultBrush", Microsoft.UI.Colors.Gray);
                tab.Opacity = active ? 1.0 : 0.85;
                Microsoft.UI.Xaml.Controls.Canvas.SetZIndex(tab, active ? 1 : 0);
            }

            Style(tabRect, !polar);
            Style(tabPolar, polar);
        }

        onKindChanged = () =>
        {
            UpdateTabs();
            Redraw();
        };

        // Okvir kartica ima stalnu veličinu: prozor se ne mijenja pri prebacivanju pravokutni ↔ polarni.
        var body = new StackPanel();
        body.Children.Add(rectPanel);
        body.Children.Add(polarPanel);
        var bodyScroll = new ScrollViewer
        {
            Content = body,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };

        // Rastvaranjem bazne točke sadržaj raste ispod ruba okvira: odmah se pomakne do kraja da se vidi.
        more.Expanding += (_, _) => bodyScroll.DispatcherQueue.TryEnqueue(() =>
        {
            bodyScroll.UpdateLayout();
            bodyScroll.ChangeView(null, bodyScroll.ScrollableHeight, null, disableAnimation: true);
        });
        var frameBox = new Border
        {
            // Okvir ima stalnu veličinu, a rastvoreni Expander (bazna točka) se ne smije odrezati: sadržaj se pomiče.
            Child = bodyScroll,
            Width = 340,
            Height = 520,
            Padding = new Thickness(10),
            BorderThickness = new Thickness(1),
            BorderBrush = ThemeBrush("CardStrokeColorDefaultBrush", Microsoft.UI.Colors.Gray),
            Margin = new Thickness(0, -1, 0, 0),
        };
        var left = new StackPanel { Width = 340 };
        left.Children.Add(tabs);
        left.Children.Add(frameBox);

        // Objekti su gore desno, isti za obje vrste niza.
        var right = Column();
        right.Width = 240;
        right.Children.Add(Section("Objekti"));
        right.Children.Add(Horizontal(pickObjects, quick));
        right.Children.Add(count);
        right.Children.Add(frame);
        right.Children.Add(info);
        right.Children.Add(preview);
        var panel = Columns(left, right);
        Redraw();
        UpdateTabs();

        void Bind(Button button, CadArrayPick pick, Action<CadDialogAction> hide)
            => button.Click += (_, _) =>
            {
                Collect();
                state.PendingPick = pick;
                hide(CadDialogAction.ArrayPick);
            };

        try
        {
            return await ShowAsync(
            root,
            "Niz (ARRAY)",
            panel,
            "OK",
            Collect,
            () => vm.ApplyArray(state),
            (action, hide) =>
            {
                pickObjects.Click += (_, _) => { Collect(); hide(CadDialogAction.PickObjects); };
                quick.Click += (_, _) => { Collect(); hide(CadDialogAction.QuickSelect); };
                preview.Click += (_, _) => { Collect(); hide(CadDialogAction.Preview); };
                Bind(pickCell, CadArrayPick.Cell, hide);
                Bind(pickRow, CadArrayPick.Row, hide);
                Bind(pickColumn, CadArrayPick.Column, hide);
                Bind(pickAngle, CadArrayPick.Angle, hide);
                Bind(pickCenter, CadArrayPick.Center, hide);
                Bind(pickFill, CadArrayPick.FillAngle, hide);
                Bind(pickBetween, CadArrayPick.BetweenAngle, hide);
                Bind(pickBase, CadArrayPick.Base, hide);
            },
            toggle =>
            {
                setOk = toggle;
                Redraw();
            });
        }
        finally
        {
            vm.ClearArrayLivePreview(); // zatvaranje, odabir na crtežu i Pregled uvijek brišu živi pregled
        }
    }

    private static StackPanel Labelled(string label, UIElement element, double labelWidth)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(new TextBlock { Text = label, Width = labelWidth, VerticalAlignment = VerticalAlignment.Center });
        if (element is FrameworkElement fe)
        {
            fe.Width = 90;
        }

        row.Children.Add(element);
        return row;
    }

    /// <summary>Shematska ilustracija niza (kao u AutoCAD-u): izvorni objekt je pun, ostali stavke su prazne; raspored prati parametre.</summary>
    private static void DrawArrayPicture(Microsoft.UI.Xaml.Controls.Canvas canvas, CadArrayDialogState s)
    {
        canvas.Children.Clear();
        var ink = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.SteelBlue);
        const double w = 220, h = 170, size = 14;

        void Item(double cx, double cy, bool original, double rotation, double itemSize = size)
        {
            var rect = new Microsoft.UI.Xaml.Shapes.Rectangle
            {
                Width = itemSize,
                Height = itemSize * 0.7,
                Stroke = ink,
                StrokeThickness = 1.5,
                Fill = original ? ink : null,
                RenderTransform = new Microsoft.UI.Xaml.Media.RotateTransform { Angle = rotation, CenterX = itemSize / 2, CenterY = itemSize * 0.35 },
            };
            Microsoft.UI.Xaml.Controls.Canvas.SetLeft(rect, cx - (itemSize / 2));
            Microsoft.UI.Xaml.Controls.Canvas.SetTop(rect, cy - (itemSize * 0.35));
            canvas.Children.Add(rect);
        }

        if (s.Kind == CadArrayDialogKind.Polar)
        {
            var n = Math.Clamp(s.Items, 1, 60);
            var full = Math.Abs(Math.Abs(s.FillAngle) - 360) < 1e-9;
            var step = n == 1 ? 0 : s.FillAngle / (full ? n : n - 1);
            const double radius = 58;
            var cx = w / 2;
            var cy = h / 2;
            var cross = new Microsoft.UI.Xaml.Shapes.Path
            {
                Stroke = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Gray),
                StrokeThickness = 1,
                Data = new Microsoft.UI.Xaml.Media.GeometryGroup
                {
                    Children =
                    {
                        new Microsoft.UI.Xaml.Media.LineGeometry { StartPoint = new Windows.Foundation.Point(cx - 6, cy), EndPoint = new Windows.Foundation.Point(cx + 6, cy) },
                        new Microsoft.UI.Xaml.Media.LineGeometry { StartPoint = new Windows.Foundation.Point(cx, cy - 6), EndPoint = new Windows.Foundation.Point(cx, cy + 6) },
                    },
                },
            };
            canvas.Children.Add(cross);
            for (var i = 0; i < n; i++)
            {
                var deg = 90 - (step * i); // izvorna stavka je gore; pozitivan kut = suprotno od kazaljke
                var rad = deg * Math.PI / 180.0;
                var rotation = s.RotateItems ? -(step * i) : 0;
                Item(cx + (radius * Math.Cos(rad)), cy - (radius * Math.Sin(rad)), i == 0, rotation);
            }

            return;
        }

        // Pravokutni niz: stvarni razmaci i kut, cijeli raspored uniformno uklopljen u okvir (stavke se ne zakreću, kao u ARRAY-u).
        var rows = Math.Clamp(s.Rows, 1, 12);
        var cols = Math.Clamp(s.Columns, 1, 12);
        var colStep = Math.Abs(s.ColumnOffset) < 1e-9 ? 1.0 : s.ColumnOffset;
        var rowStep = Math.Abs(s.RowOffset) < 1e-9 ? 1.0 : s.RowOffset;
        var rad2 = s.AngleDegrees * Math.PI / 180.0;
        var cos = Math.Cos(rad2);
        var sin = Math.Sin(rad2);
        var points = new List<(double X, double Y)>(rows * cols);
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < cols; c++)
            {
                var ox = c * colStep;
                var oy = r * rowStep;
                points.Add(((ox * cos) - (oy * sin), (ox * sin) + (oy * cos)));
            }
        }

        const double margin = 22;
        var minX = points.Min(p => p.X);
        var maxX = points.Max(p => p.X);
        var minY = points.Min(p => p.Y);
        var maxY = points.Max(p => p.Y);
        var spanX = Math.Max(maxX - minX, 1e-9);
        var spanY = Math.Max(maxY - minY, 1e-9);
        var scale = Math.Min((w - (2 * margin)) / spanX, (h - (2 * margin)) / spanY);
        var neighbour = Math.Min(rows > 1 ? Math.Abs(rowStep) : double.MaxValue, cols > 1 ? Math.Abs(colStep) : double.MaxValue);
        var cell = Math.Clamp(neighbour * scale * 0.7, 6, 18);
        if (rows == 1 || cols == 1)
        {
            scale = Math.Min(scale, 60 / Math.Max(neighbour, 1e-9)); // jedan red/stupac: razmak ne smije postati ogroman
        }

        var offsetX = (w - (spanX * scale)) / 2;
        var offsetY = (h - (spanY * scale)) / 2;
        for (var i = 0; i < points.Count; i++)
        {
            var px = offsetX + ((points[i].X - minX) * scale);
            var py = h - (offsetY + ((points[i].Y - minY) * scale)); // pozitivan Y crteža = prema gore
            Item(px, py, i == 0, s.RotateField ? -s.AngleDegrees : 0, cell);
        }
    }

    // ------------------------------------------------------------------------------------------------ pomoćno

    // Zadnji položaj prozora (vrijedi za sve dijaloge dok je aplikacija otvorena): prozor se ne vraća na zadano mjesto pri svakom otvaranju.
    private static Windows.Foundation.Point? _lastDialogPosition;

    /// <summary>Pokazivač je iznad plutajućeg dijaloga: glavni prozor vraća sistemsku strelicu (skrivena je nad crtežom).</summary>
    internal static event Action? DialogPointerOver;

    /// <summary>Zatvara otvoreni plutajući dijalog kao „Odustani” (Esc izvan dijaloga, npr. iz naredbenog retka). Vraća je li nešto zatvoreno.</summary>
    internal static bool CloseActive()
    {
        if (_activePopup is { IsOpen: true } popup)
        {
            popup.IsOpen = false;
            return true;
        }

        return false;
    }

    // Samo jedan dijalog istodobno: novi zatvara prethodni (nemodalni prozori se inače mogu gomilati).
    private static Microsoft.UI.Xaml.Controls.Primitives.Popup? _activePopup;

    /// <summary>
    /// Dijalog je POMIČAN i NEMODALAN: plutajuća ploča (Popup) s naslovnom trakom za povlačenje, pa se dok je otvoren crtež
    /// može zumirati i pomicati, a prozor ne zaklanja pola zaslona na fiksnom mjestu.
    /// </summary>
    private static async Task<CadDialogAction> ShowAsync(
        XamlRoot root,
        string title,
        UIElement content,
        string okText,
        Action collect,
        Func<string?> apply,
        Action<CadDialogAction, Action<CadDialogAction>>? wire,
        Action<Action<bool>>? bindOk = null,
        Func<string, Task<string?>>? onProblem = null)
    {
        var action = CadDialogAction.Cancel;
        var finished = new TaskCompletionSource();
        var popup = new Microsoft.UI.Xaml.Controls.Primitives.Popup { XamlRoot = root, IsLightDismissEnabled = false };
        if (_activePopup is { IsOpen: true } previous)
        {
            previous.IsOpen = false;
        }

        _activePopup = popup;
        var error = new TextBlock { Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.OrangeRed), TextWrapping = TextWrapping.Wrap };

        void Close(CadDialogAction result)
        {
            action = result;
            popup.IsOpen = false;
        }

        var ok = new Button { Content = okText, MinWidth = 110 };
        if (Application.Current.Resources.TryGetValue("AccentButtonStyle", out var accent) && accent is Style accentStyle)
        {
            ok.Style = accentStyle;
        }

        var cancel = new Button { Content = "Odustani", MinWidth = 110 };

        async void TryOk()
        {
            if (!ok.IsEnabled)
            {
                return;
            }

            collect();
            var problem = apply();
            if (problem is not null && onProblem is not null)
            {
                problem = await onProblem(problem);
            }

            if (problem is not null)
            {
                error.Text = problem;
                return;
            }

            Close(CadDialogAction.Ok);
        }

        ok.Click += (_, _) => TryOk();
        cancel.Click += (_, _) => Close(CadDialogAction.Cancel);
        bindOk?.Invoke(enabled => ok.IsEnabled = enabled);
        wire?.Invoke(CadDialogAction.Cancel, Close);

        var backdrop = Application.Current.Resources.TryGetValue("SolidBackgroundFillColorBaseBrush", out var bg) && bg is Microsoft.UI.Xaml.Media.Brush bgBrush
            ? bgBrush
            : new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White);
        var barBrush = Application.Current.Resources.TryGetValue("SolidBackgroundFillColorSecondaryBrush", out var bar) && bar is Microsoft.UI.Xaml.Media.Brush barB
            ? barB
            : new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.LightGray);

        var titleBar = new Border
        {
            Background = barBrush,
            Padding = new Thickness(16, 10, 16, 10),
            CornerRadius = new CornerRadius(8, 8, 0, 0),
            Child = new TextBlock { Text = title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontSize = 16 },
        };

        // Povlačenje naslovne trake pomiče prozor (unutar zaslona).
        Windows.Foundation.Point dragStart = default;
        var dragOffset = (X: 0.0, Y: 0.0);
        var dragging = false;
        titleBar.PointerPressed += (_, e) =>
        {
            dragging = true;
            dragStart = e.GetCurrentPoint(null).Position;
            dragOffset = (popup.HorizontalOffset, popup.VerticalOffset);
            _ = titleBar.CapturePointer(e.Pointer);
        };
        titleBar.PointerMoved += (_, e) =>
        {
            if (!dragging)
            {
                return;
            }

            var now = e.GetCurrentPoint(null).Position;
            var size = root.Size;
            popup.HorizontalOffset = Math.Clamp(dragOffset.X + (now.X - dragStart.X), 0, Math.Max(0, size.Width - 120));
            popup.VerticalOffset = Math.Clamp(dragOffset.Y + (now.Y - dragStart.Y), 0, Math.Max(0, size.Height - 48));
        };
        void EndDrag(Microsoft.UI.Xaml.Input.Pointer pointer)
        {
            dragging = false;
            titleBar.ReleasePointerCapture(pointer);
        }

        titleBar.PointerReleased += (_, e) => EndDrag(e.Pointer);
        titleBar.PointerCanceled += (_, e) => EndDrag(e.Pointer);

        var scroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = Math.Max(240, root.Size.Height - 200),
            Padding = new Thickness(0, 0, 8, 0),
            Content = new StackPanel { Spacing = 8, Children = { content, error } },
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var layout = new StackPanel();
        layout.Children.Add(titleBar);
        layout.Children.Add(new Border { Padding = new Thickness(16, 12, 8, 4), Child = scroller });
        layout.Children.Add(new Border { Padding = new Thickness(16, 8, 16, 14), Child = buttons });
        var chrome = new Border
        {
            Background = backdrop,
            BorderBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Gray),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Child = layout,
        };

        // Esc zatvara dijalog (uređivo polje inače potroši prvi Esc za sebe); Enter potvrđuje osim u višeretčanom polju.
        chrome.PreviewKeyDown += (_, args) =>
        {
            if (args.Key == Windows.System.VirtualKey.Escape)
            {
                args.Handled = true;
                Close(CadDialogAction.Cancel);
            }
            else if (args.Key == Windows.System.VirtualKey.Enter && args.OriginalSource is not Button and not TextBox { AcceptsReturn: true })
            {
                args.Handled = true;
                TryOk();
            }
        };

        // Nad dijalogom mora biti sistemska strelica: nad crtežom je skrivena (križ), a Exited ne stiže kad se iznad canvasa otvori Popup.
        chrome.PointerEntered += (_, _) => DialogPointerOver?.Invoke();
        chrome.PointerMoved += (_, _) => DialogPointerOver?.Invoke();

        popup.Child = chrome;
        chrome.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        var screen = root.Size;
        var start = _lastDialogPosition ?? new Windows.Foundation.Point(Math.Max(10, screen.Width - chrome.DesiredSize.Width - 30), 40);
        // Cijeli prozor mora stati na zaslon (ne samo 120 px): inače se zapamćeni položaj s desnog ruba svaki put vraća napola izvan zaslona.
        void KeepOnScreen()
        {
            var size = root.Size;
            var w = chrome.ActualWidth > 0 ? chrome.ActualWidth : chrome.DesiredSize.Width;
            var h = chrome.ActualHeight > 0 ? chrome.ActualHeight : chrome.DesiredSize.Height;
            popup.HorizontalOffset = Math.Clamp(popup.HorizontalOffset, 0, Math.Max(0, size.Width - w));
            popup.VerticalOffset = Math.Clamp(popup.VerticalOffset, 0, Math.Max(0, size.Height - h));
        }

        popup.HorizontalOffset = start.X;
        popup.VerticalOffset = start.Y;
        KeepOnScreen();
        chrome.SizeChanged += (_, _) => KeepOnScreen();
        popup.Closed += (_, _) =>
        {
            _lastDialogPosition = new Windows.Foundation.Point(popup.HorizontalOffset, popup.VerticalOffset);
            if (ReferenceEquals(_activePopup, popup))
            {
                _activePopup = null;
            }

            finished.TrySetResult();
        };
        popup.IsOpen = true;
        await finished.Task;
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

    private static StackPanel XY(TextBox x, TextBox y, double width = 120)
    {
        x.Width = width;
        y.Width = width;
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
        row.Children.Add(new TextBlock { Text = label, Width = 120, VerticalAlignment = VerticalAlignment.Center });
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

    private static async Task<string?> PickFolderAsync(nint hwnd)
    {
        try
        {
            var picker = new Windows.Storage.Pickers.FolderPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary };
            WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
            picker.FileTypeFilter.Add("*");
            return (await picker.PickSingleFolderAsync())?.Path;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return null;
        }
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
                var picked = await picker.PickSaveFileAsync();
                if (picked is null)
                {
                    return null;
                }

                // Picker stvara PRAZNU datoteku (0 B); ako se spremanje poslije odbije, ostala bi kao „pokvaren" crtež. Prazna se briše.
                if ((await picked.GetBasicPropertiesAsync()).Size == 0)
                {
                    await picked.DeleteAsync(Windows.Storage.StorageDeleteOption.PermanentDelete);
                }

                return picked.Path;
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
