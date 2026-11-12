using System.Globalization;
using Inostvor.Cad;
using Inostvor.ViewModels.Cad;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Inostvor.App.Controls;

/// <summary>
/// RECT+: pravokutnik zadanih dimenzija s obradom kutova (bez, zaobljenje, ukošenje A/kut/B), osima kroz središte i kutom rotacije.
/// Hvatište (3×3) je točka pravokutnika koja se postavlja na točku umetanja. „U redu” pokreće naredbu RECTP (točka umetanja, pa kut).
/// </summary>
internal static class RectPlusDialog
{
    private static readonly CadRectAnchor[] Anchors =
    [
        CadRectAnchor.TopLeft, CadRectAnchor.Top, CadRectAnchor.TopRight,
        CadRectAnchor.Left, CadRectAnchor.Center, CadRectAnchor.Right,
        CadRectAnchor.BottomLeft, CadRectAnchor.Bottom, CadRectAnchor.BottomRight,
    ];

    public static async Task ShowAsync(XamlRoot xamlRoot, CadViewerViewModel cad)
    {
        ArgumentNullException.ThrowIfNull(xamlRoot);
        ArgumentNullException.ThrowIfNull(cad);

        var s = cad.RectPlusSettings;
        var anchorIndex = Math.Max(0, Array.IndexOf(Anchors, s.Anchor));

        var width = Field(s.Width);
        var height = Field(s.Height);
        var fillet = Field(s.Fillet > 0 ? s.Fillet : 1);
        var chamferA = Field(s.ChamferA > 0 ? s.ChamferA : 1);
        var chamferB = Field(s.ChamferB > 0 ? s.ChamferB : 1);
        var chamferAngle = Field(CadRectPlus.ChamferAngleDegrees(s.ChamferA > 0 ? s.ChamferA : 1, s.ChamferB > 0 ? s.ChamferB : 1));
        var overshoot = Field(s.Overshoot);
        var rotation = Field(s.RotationDegrees);
        var problem = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.OrangeRed),
            Visibility = Visibility.Collapsed,
        };

        var none = new RadioButton { Content = "Bez obrade", GroupName = "RectPlusCorner", IsChecked = s.CornerMode == CadRectCornerMode.None, MinHeight = 0 };
        var filletOption = new RadioButton { Content = "Zaobljenje", GroupName = "RectPlusCorner", IsChecked = s.CornerMode == CadRectCornerMode.Fillet, MinHeight = 0 };
        var chamferOption = new RadioButton { Content = "Ukošenje", GroupName = "RectPlusCorner", IsChecked = s.CornerMode == CadRectCornerMode.Chamfer, MinHeight = 0 };
        var horizontal = new CheckBox { Content = "Vodoravna os", IsChecked = s.HorizontalAxis, MinHeight = 0 };
        var vertical = new CheckBox { Content = "Okomita os", IsChecked = s.VerticalAxis, MinHeight = 0 };

        void UpdateEnabled()
        {
            fillet.IsEnabled = filletOption.IsChecked == true;
            var chamfer = chamferOption.IsChecked == true;
            chamferA.IsEnabled = chamfer;
            chamferAngle.IsEnabled = chamfer;
            chamferB.IsEnabled = chamfer;
            overshoot.IsEnabled = horizontal.IsChecked == true || vertical.IsChecked == true;
        }

        foreach (var option in new[] { none, filletOption, chamferOption })
        {
            option.Checked += (_, _) => UpdateEnabled();
        }

        foreach (var box in new[] { horizontal, vertical })
        {
            box.Checked += (_, _) => UpdateEnabled();
            box.Unchecked += (_, _) => UpdateEnabled();
        }

        UpdateEnabled();

        // A, kut i B su povezani: kut = atan(B / A). Izmjena A ili kuta preračuna B; izmjena B preračuna kut.
        var linking = false;
        chamferA.TextChanged += (_, _) => RecalculateB();
        chamferAngle.TextChanged += (_, _) => RecalculateB();
        chamferB.TextChanged += (_, _) =>
        {
            if (linking || !TryNumber(chamferA, out var a) || !TryNumber(chamferB, out var b))
            {
                return;
            }

            linking = true;
            chamferAngle.Text = Format(CadRectPlus.ChamferAngleDegrees(a, b));
            linking = false;
        };

        void RecalculateB()
        {
            if (linking || !TryNumber(chamferA, out var a) || !TryNumber(chamferAngle, out var angle))
            {
                return;
            }

            if (CadRectPlus.ChamferBFromAngle(a, angle) is { } b)
            {
                linking = true;
                chamferB.Text = Format(b);
                linking = false;
            }
        }

        // Hvatište: mreža 3×3, odabrano je istaknuto (središte zadano).
        var anchorButtons = new List<ToggleButton>();
        var anchorGrid = new Grid { RowSpacing = 4, ColumnSpacing = 4, HorizontalAlignment = HorizontalAlignment.Left };
        for (var i = 0; i < 3; i++)
        {
            anchorGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            anchorGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }

        for (var i = 0; i < Anchors.Length; i++)
        {
            var index = i;
            var button = new ToggleButton { Width = 28, Height = 28, MinHeight = 0, MinWidth = 0, Padding = new Thickness(0), IsChecked = i == anchorIndex };
            ToolTipService.SetToolTip(button, "Hvatište: ova točka pravokutnika ide na točku umetanja");
            button.Click += (_, _) =>
            {
                anchorIndex = index;
                for (var k = 0; k < anchorButtons.Count; k++)
                {
                    anchorButtons[k].IsChecked = k == index;
                }
            };
            anchorButtons.Add(button);
            Grid.SetRow(button, i / 3);
            Grid.SetColumn(button, i % 3);
            anchorGrid.Children.Add(button);
        }

        var left = new StackPanel { Spacing = 8, MinWidth = 190 };
        left.Children.Add(Header("Hvatište"));
        left.Children.Add(anchorGrid);
        left.Children.Add(Row("Širina", width));
        left.Children.Add(Row("Visina", height));
        left.Children.Add(Row("Kut (°)", rotation));

        var right = new StackPanel { Spacing = 6, MinWidth = 210 };
        right.Children.Add(Header("Obrada kutova"));
        right.Children.Add(none);
        right.Children.Add(filletOption);
        right.Children.Add(Row("Polumjer", fillet));
        right.Children.Add(chamferOption);
        right.Children.Add(Row("Udaljenost A", chamferA));
        right.Children.Add(Row("Kut ukošenja", chamferAngle));
        right.Children.Add(Row("Udaljenost B", chamferB));

        var columns = new Grid { ColumnSpacing = 24 };
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        columns.Children.Add(left);
        Grid.SetColumn(right, 1);
        columns.Children.Add(right);

        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(columns);
        panel.Children.Add(Header("Osi (sloj AXIS)"));
        var axes = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
        axes.Children.Add(horizontal);
        axes.Children.Add(vertical);
        panel.Children.Add(axes);
        panel.Children.Add(Row("Produžetak osi", overshoot));
        panel.Children.Add(problem);
        panel.Children.Add(new TextBlock
        {
            Text = "Nakon „U redu” kliknite točku umetanja, zatim kut mišem (Enter = kut iz prozora). Osi idu kroz središte pravokutnika.",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Opacity = 0.7,
        });

        bool TryRead(out CadRectPlusSettings result)
        {
            result = s;
            var mode = filletOption.IsChecked == true ? CadRectCornerMode.Fillet : chamferOption.IsChecked == true ? CadRectCornerMode.Chamfer : CadRectCornerMode.None;
            if (!TryNumber(width, out var w) || !(w > 0) || !TryNumber(height, out var h) || !(h > 0))
            {
                return Fail("Širina i visina moraju biti brojevi veći od nule.");
            }

            if (!TryNumber(rotation, out var angle))
            {
                return Fail("Kut mora biti broj.");
            }

            if (!TryNumber(overshoot, out var over) || over < 0)
            {
                return Fail("Produžetak osi mora biti broj, najmanje nula.");
            }

            double r = 0;
            double a = 0;
            double b = 0;
            if (mode == CadRectCornerMode.Fillet && (!TryNumber(fillet, out r) || !(r > 0)))
            {
                return Fail("Polumjer zaobljenja mora biti broj veći od nule.");
            }

            if (mode == CadRectCornerMode.Chamfer && (!TryNumber(chamferA, out a) || !(a > 0) || !TryNumber(chamferB, out b) || !(b > 0)))
            {
                return Fail("Udaljenosti ukošenja moraju biti brojevi veći od nule.");
            }

            result = new CadRectPlusSettings(w, h, mode, r, a, b, horizontal.IsChecked == true, vertical.IsChecked == true, over, angle, Anchors[anchorIndex]);
            if (CadRectPlus.Build("0", CadDimension.AxisLayerName, new CadPoint(0, 0), result) is null)
            {
                return Fail("Zaobljenje ili ukošenje je preveliko za stranice pravokutnika.");
            }

            problem.Visibility = Visibility.Collapsed;
            return true;
        }

        bool Fail(string message)
        {
            problem.Text = message;
            problem.Visibility = Visibility.Visible;
            return false;
        }

        var dialog = new ContentDialog
        {
            Title = "Pravokutnik+ (RECTP)",
            Content = panel,
            PrimaryButtonText = "U redu",
            CloseButtonText = "Odustani",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = xamlRoot,
        };
        dialog.PrimaryButtonClick += (sender, args) =>
        {
            if (!TryRead(out var validated))
            {
                args.Cancel = true; // neispravan unos: prozor ostaje otvoren, poruka je u njemu
            }
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary && TryRead(out var settings))
        {
            _ = cad.StartRectPlus(settings);
        }
    }

    private static TextBox Field(double value)
        => new() { Text = Format(value), Width = 90, MinHeight = 0, Padding = new Thickness(8, 4, 8, 4), HorizontalAlignment = HorizontalAlignment.Left };

    private static string Format(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    private static bool TryNumber(TextBox box, out double value)
        => double.TryParse(box.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    private static TextBlock Header(string text) => new() { Text = text, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };

    private static Grid Row(string label, FrameworkElement editor)
    {
        var grid = new Grid { ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 });
        Grid.SetColumn(editor, 1);
        grid.Children.Add(editor);
        return grid;
    }
}
