using Inostvor.Cad;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace Inostvor.App.Controls;

/// <summary>Izbornik oblika strelice kote: uz naziv se crta mali primjer kotne linije sa strelicom (kao u AutoCAD-u).</summary>
internal static class DimArrowPreview
{
    internal static readonly string[] Names =
    [
        "Zatvorena puna", "Zatvorena prazna", "Otvorena", "Kosa crtica (Oblique)", "Bez strelice",
        "Točka (Dot)", "Točka prazna", "Kvadrat prazan", "Kvadrat pun",
    ];

    /// <summary>Stavka izbornika: crtež strelice i naziv. <paramref name="arrow"/> je vrijednost <see cref="CadDimArrow"/>.</summary>
    internal static UIElement Build(int arrow, string name)
    {
        var brush = (Brush)Application.Current.Resources["TextFillColorPrimaryBrush"];
        var canvas = new Canvas { Width = 48, Height = 16 };

        Line L(double x1, double y1, double x2, double y2) => new() { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = brush, StrokeThickness = 1.3 };

        void Poly(bool fill, params (double X, double Y)[] pts)
        {
            var polygon = new Polygon { Stroke = brush, StrokeThickness = 1.3, Fill = fill ? brush : null };
            foreach (var (x, y) in pts)
            {
                polygon.Points.Add(new Windows.Foundation.Point(x, y));
            }

            canvas.Children.Add(polygon);
        }

        const double tip = 40;
        var kind = (CadDimArrow)arrow;
        var lineEnd = kind switch
        {
            CadDimArrow.ClosedFilled or CadDimArrow.ClosedBlank => tip - 10,
            CadDimArrow.Dot or CadDimArrow.DotBlank or CadDimArrow.Box or CadDimArrow.BoxFilled => tip - 4,
            _ => tip,
        };
        canvas.Children.Add(L(0, 8, lineEnd, 8));

        switch (kind)
        {
            case CadDimArrow.ClosedFilled:
            case CadDimArrow.ClosedBlank:
                Poly(kind == CadDimArrow.ClosedFilled, (tip, 8), (tip - 10, 5), (tip - 10, 11));
                break;
            case CadDimArrow.Open:
                canvas.Children.Add(L(tip - 9, 4, tip, 8));
                canvas.Children.Add(L(tip - 9, 12, tip, 8));
                break;
            case CadDimArrow.Oblique:
                canvas.Children.Add(L(tip - 4, 12, tip + 4, 4));
                break;
            case CadDimArrow.Dot:
            case CadDimArrow.DotBlank:
            {
                var dot = new Ellipse { Width = 8, Height = 8, Stroke = brush, StrokeThickness = 1.3, Fill = kind == CadDimArrow.Dot ? brush : null };
                Canvas.SetLeft(dot, tip - 4);
                Canvas.SetTop(dot, 4);
                canvas.Children.Add(dot);
                break;
            }

            case CadDimArrow.Box:
            case CadDimArrow.BoxFilled:
            {
                var box = new Rectangle { Width = 8, Height = 8, Stroke = brush, StrokeThickness = 1.3, Fill = kind == CadDimArrow.BoxFilled ? brush : null };
                Canvas.SetLeft(box, tip - 4);
                Canvas.SetTop(box, 4);
                canvas.Children.Add(box);
                break;
            }

            default:
                break;
        }

        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { canvas, new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center } },
        };
    }

    /// <summary>Izbornik oblika strelice za DIMSTYLE dijalog; indeks stavke odgovara vrijednosti <see cref="CadDimArrow"/>.</summary>
    internal static ComboBox CreateCombo()
    {
        var combo = new ComboBox { MinHeight = 0, Padding = new Thickness(8, 4, 8, 4), Width = 190 };
        for (var i = 0; i < Names.Length; i++)
        {
            combo.Items.Add(new ComboBoxItem { Tag = Names[i], Content = Build(i, Names[i]) });
        }

        return combo;
    }
}
