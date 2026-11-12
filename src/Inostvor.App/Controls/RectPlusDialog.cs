using System.Globalization;
using Inostvor.Cad;
using Inostvor.ViewModels.Cad;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace Inostvor.App.Controls;

/// <summary>
/// RECT+ (izgled po MechSoft „Rectangle”): crtež pravokutnika s devet hvatišta (odabrano je crveno) i osima, obrada kutova
/// (bez, zaobljenje, ukošenje A / kut / B), širina i visina. Dodatno: osi (sloj AXIS) s produžetkom u jedinicama ili postocima kraće
/// dimenzije te kut rotacije. „U redu” pokreće naredbu RECTP (točka umetanja, pa kut).
/// </summary>
internal static class RectPlusDialog
{
    private const double PicW = 250;
    private const double PicH = 150;
    private const double Margin = 18;
    private const double Grip = 14;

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
        var overshootUnit = new ComboBox { Width = 84, MinHeight = 0, Items = { "jedinice", "% kraće" }, SelectedIndex = s.OvershootIsPercent ? 1 : 0 };
        var rotation = Field(s.RotationDegrees);
        var problem = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Colors.OrangeRed),
            Visibility = Visibility.Collapsed,
        };

        var none = new RadioButton { Content = "Bez obrade", GroupName = "RectPlusCorner", IsChecked = s.CornerMode == CadRectCornerMode.None, MinHeight = 0 };
        var filletOption = new RadioButton { Content = "Zaobljenje", GroupName = "RectPlusCorner", IsChecked = s.CornerMode == CadRectCornerMode.Fillet, MinHeight = 0 };
        var chamferOption = new RadioButton { Content = "Ukošenje", GroupName = "RectPlusCorner", IsChecked = s.CornerMode == CadRectCornerMode.Chamfer, MinHeight = 0 };
        var horizontal = new CheckBox { Content = "Vodoravna os", IsChecked = s.HorizontalAxis, MinHeight = 0 };
        var vertical = new CheckBox { Content = "Okomita os", IsChecked = s.VerticalAxis, MinHeight = 0 };

        // Crtež: pravokutnik, osi (vidljive kad su uključene) i devet hvatišta; odabrano hvatište je crveno.
        Brush stroke = new SolidColorBrush(Colors.Gainsboro);
        if (Application.Current.Resources.TryGetValue("TextFillColorPrimaryBrush", out var themed) && themed is Brush themedBrush)
        {
            stroke = themedBrush;
        }

        var picture = new Canvas { Width = PicW, Height = PicH };
        var frame = new Rectangle
        {
            Width = PicW - (2 * Margin),
            Height = PicH - (2 * Margin),
            Stroke = stroke,
            StrokeThickness = 3,
        };
        Canvas.SetLeft(frame, Margin);
        Canvas.SetTop(frame, Margin);
        picture.Children.Add(frame);

        // Svaka linija ima vlastitu kolekciju crtica i kist: WinUI ne dopušta dijeljenje istog objekta među elementima.
        var axisH = new Line { X1 = 4, X2 = PicW - 4, Y1 = PicH / 2, Y2 = PicH / 2, Stroke = new SolidColorBrush(Colors.Red), StrokeThickness = 1.2, StrokeDashArray = new DoubleCollection { 8, 3, 2, 3 } };
        var axisV = new Line { X1 = PicW / 2, X2 = PicW / 2, Y1 = 4, Y2 = PicH - 4, Stroke = new SolidColorBrush(Colors.Red), StrokeThickness = 1.2, StrokeDashArray = new DoubleCollection { 8, 3, 2, 3 } };
        picture.Children.Add(axisH);
        picture.Children.Add(axisV);

        var grips = new List<Border>();
        var gripFill = new SolidColorBrush(Colors.White);
        var gripSelected = new SolidColorBrush(Colors.Red);

        void PaintGrips()
        {
            for (var k = 0; k < grips.Count; k++)
            {
                grips[k].Background = k == anchorIndex ? gripSelected : gripFill;
            }
        }

        for (var i = 0; i < Anchors.Length; i++)
        {
            var index = i;
            var col = i % 3;
            var row = i / 3;
            var grip = new Border
            {
                Width = Grip,
                Height = Grip,
                BorderBrush = new SolidColorBrush(Colors.Black),
                BorderThickness = new Thickness(1.5),
            };
            Canvas.SetLeft(grip, Margin + (col * (PicW - (2 * Margin)) / 2) - (Grip / 2));
            Canvas.SetTop(grip, Margin + (row * (PicH - (2 * Margin)) / 2) - (Grip / 2));
            ToolTipService.SetToolTip(grip, "Hvatište: ova točka pravokutnika ide na točku umetanja");
            grip.Tapped += (_, e) =>
            {
                anchorIndex = index;
                PaintGrips();
                e.Handled = true;
            };
            grips.Add(grip);
            picture.Children.Add(grip);
        }

        PaintGrips();

        void UpdateEnabled()
        {
            fillet.IsEnabled = filletOption.IsChecked == true;
            var chamfer = chamferOption.IsChecked == true;
            chamferA.IsEnabled = chamfer;
            chamferAngle.IsEnabled = chamfer;
            chamferB.IsEnabled = chamfer;
            var anyAxis = horizontal.IsChecked == true || vertical.IsChecked == true;
            overshoot.IsEnabled = anyAxis;
            overshootUnit.IsEnabled = anyAxis;
            axisH.Visibility = horizontal.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            axisV.Visibility = vertical.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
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

        // Raspored kao u MechSoftu: lijevo crtež pa širina/visina ispod, desno obrada kutova.
        var left = new StackPanel { Spacing = 8 };
        left.Children.Add(picture);
        var size = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        size.Children.Add(Labeled("Širina", width));
        size.Children.Add(Labeled("Visina", height));
        left.Children.Add(size);

        var right = new StackPanel { Spacing = 6, MinWidth = 210 };
        right.Children.Add(none);
        right.Children.Add(filletOption);
        right.Children.Add(Row("Polumjer", fillet));
        right.Children.Add(chamferOption);
        right.Children.Add(Row("Udaljenost A", chamferA));
        right.Children.Add(Row("Kut", chamferAngle));
        right.Children.Add(Row("Udaljenost B", chamferB));

        var columns = new Grid { ColumnSpacing = 24 };
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        columns.Children.Add(left);
        Grid.SetColumn(right, 1);
        columns.Children.Add(right);

        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(columns);
        panel.Children.Add(new Rectangle { Height = 1, Fill = stroke, Opacity = 0.25, Margin = new Thickness(0, 4, 0, 0) });
        panel.Children.Add(Header("Osi (sloj AXIS)"));
        var axes = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
        axes.Children.Add(horizontal);
        axes.Children.Add(vertical);
        panel.Children.Add(axes);
        var overshootEditor = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        overshootEditor.Children.Add(overshoot);
        overshootEditor.Children.Add(overshootUnit);
        panel.Children.Add(Row("Produžetak osi", overshootEditor, 110));
        panel.Children.Add(Row("Kut rotacije (°)", rotation, 110));
        panel.Children.Add(problem);
        panel.Children.Add(new TextBlock
        {
            Text = "Nakon „U redu” kliknite točku umetanja (označeno hvatište ide na nju), zatim kut mišem ili Enter (kut iz prozora).",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Opacity = 0.7,
            MaxWidth = 480,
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

            result = new CadRectPlusSettings(
                w, h, mode, r, a, b, horizontal.IsChecked == true, vertical.IsChecked == true, over, angle, Anchors[anchorIndex], overshootUnit.SelectedIndex == 1);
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

    private static StackPanel Labeled(string label, FrameworkElement editor)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        panel.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 });
        panel.Children.Add(editor);
        return panel;
    }

    private static Grid Row(string label, FrameworkElement editor, double labelWidth = 100)
    {
        var grid = new Grid { ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelWidth) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 });
        Grid.SetColumn(editor, 1);
        grid.Children.Add(editor);
        return grid;
    }
}
