using Inostvor.Cad;
using Inostvor.ViewModels.Cad;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Inostvor.App.Controls;

/// <summary>
/// UNITS: jedinice crteža (INSUNITS, samo deklaracija) te vrsta i točnost prikaza duljina i kutova. Primjer ispisa se osvježava pri svakoj
/// promjeni. Prikaz mjera ne mijenja geometriju; promjena jedinica crteža je Undo-nezavisna deklaracija (kao dosad, bez skaliranja).
/// </summary>
internal static class UnitsDialog
{
    private static readonly CadDrawingUnits[] DrawingUnitChoices =
    [
        CadDrawingUnits.Unitless,
        CadDrawingUnits.Millimeters,
        CadDrawingUnits.Centimeters,
        CadDrawingUnits.Meters,
        CadDrawingUnits.Inches,
        CadDrawingUnits.Feet,
    ];

    private static readonly string[] DrawingUnitNames = ["Bez jedinica", "Milimetri", "Centimetri", "Metri", "Inči", "Stope"];

    private static readonly string[] LengthNames = ["Decimalno", "Znanstveno", "Inženjersko (stope i inči)", "Arhitektonsko (stope i inči)", "Razlomci (inči)"];

    private static readonly string[] AngleNames = ["Stupnjevi (decimalno)", "Stupnjevi / minute / sekunde", "Gradi", "Radijani", "Geodetske jedinice"];

    private static readonly string[] Precisions = ["0", "0.0", "0.00", "0.000", "0.0000", "0.00000", "0.000000", "0.0000000", "0.00000000"];

    public static async Task ShowAsync(XamlRoot xamlRoot, CadViewerViewModel cad)
    {
        ArgumentNullException.ThrowIfNull(xamlRoot);
        ArgumentNullException.ThrowIfNull(cad);

        var current = cad.UnitSettings;
        var drawingUnits = Combo(DrawingUnitNames, Array.IndexOf(DrawingUnitChoices, cad.DrawingUnits ?? CadDrawingUnits.Undeclared));
        var lengthType = Combo(LengthNames, (int)current.LengthFormat);
        var lengthPrecision = Combo(Precisions, current.LengthPrecision);
        var angleType = Combo(AngleNames, (int)current.AngleFormat);
        var anglePrecision = Combo(Precisions, current.AnglePrecision);
        var sample = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.85, Margin = new Thickness(0, 6, 0, 0) };

        CadUnitSettings Read() => new()
        {
            LengthFormat = (CadLengthFormat)Math.Max(0, lengthType.SelectedIndex),
            LengthPrecision = Math.Max(0, lengthPrecision.SelectedIndex),
            AngleFormat = (CadAngleFormat)Math.Max(0, angleType.SelectedIndex),
            AnglePrecision = Math.Max(0, anglePrecision.SelectedIndex),
        };

        void UpdateSample()
        {
            var s = Read();
            sample.Text = "Primjer ispisa: " + s.FormatLength(1234.5678) + "   |   " + s.FormatLength(0.375) + "   |   " + s.FormatAngle(37.4833);
        }

        foreach (var box in new[] { lengthType, lengthPrecision, angleType, anglePrecision })
        {
            box.SelectionChanged += (_, _) => UpdateSample();
        }

        UpdateSample();

        var panel = new StackPanel { Spacing = 6, MinWidth = 420 };
        panel.Children.Add(Header("Jedinice crteža (deklaracija, bez skaliranja)"));
        panel.Children.Add(drawingUnits);
        panel.Children.Add(Header("Duljine"));
        panel.Children.Add(Row("Vrsta", lengthType));
        panel.Children.Add(Row("Točnost", lengthPrecision));
        panel.Children.Add(Header("Kutovi"));
        panel.Children.Add(Row("Vrsta", angleType));
        panel.Children.Add(Row("Točnost", anglePrecision));
        panel.Children.Add(sample);
        panel.Children.Add(new TextBlock
        {
            Text = "Utječe samo na ispis brojeva (koordinate, DIST). Inženjersko, arhitektonsko i razlomci pretpostavljaju da je jedinica crteža inč. Postavke vrijede do zatvaranja programa.",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Opacity = 0.7,
        });

        var dialog = new ContentDialog
        {
            Title = "Jedinice crteža (UNITS)",
            Content = panel,
            PrimaryButtonText = "U redu",
            CloseButtonText = "Odustani",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = xamlRoot,
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        if (drawingUnits.SelectedIndex >= 0)
        {
            _ = cad.SetDrawingUnits(DrawingUnitChoices[drawingUnits.SelectedIndex]);
        }

        _ = cad.SetUnitSettings(Read());
    }

    private static ComboBox Combo(string[] items, int selected)
    {
        var box = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 0, Padding = new Thickness(8, 4, 8, 4) };
        foreach (var item in items)
        {
            box.Items.Add(item);
        }

        box.SelectedIndex = selected;
        return box;
    }

    private static TextBlock Header(string text) => new() { Text = text, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0) };

    private static Grid Row(string label, ComboBox box)
    {
        var grid = new Grid { ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 });
        Grid.SetColumn(box, 1);
        grid.Children.Add(box);
        return grid;
    }
}
