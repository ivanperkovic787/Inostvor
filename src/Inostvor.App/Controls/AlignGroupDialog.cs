using Inostvor.Cad;
using Inostvor.ViewModels.Cad;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;

namespace Inostvor.App.Controls;

/// <summary>ALIGNGROUP: prozor u stilu LightBurna — mreža 3×2 (lijevo, desno, gore, dolje, vodoravno, okomito) i veliki gumb „Poravnaj središte".</summary>
internal static class AlignGroupDialog
{
    private static readonly (CadAlignMode Mode, string Label)[] Modes =
    [
        (CadAlignMode.Left, "Lijevo"),
        (CadAlignMode.Right, "Desno"),
        (CadAlignMode.Top, "Gore"),
        (CadAlignMode.Bottom, "Dolje"),
        (CadAlignMode.CenterX, "Središte vodoravno"),
        (CadAlignMode.CenterY, "Središte okomito"),
        (CadAlignMode.Center, "Središte"),
    ];

    public static string LabelOf(CadAlignMode mode) => Modes.First(m => m.Mode == mode).Label;

    /// <summary>Ikona poravnanja 20×20: točkasta crta sidra, dva pravokutnika; središte: pravokutnik u pravokutniku s tankim osima.</summary>
    public static UIElement IconOf(CadAlignMode mode)
    {
        var canvas = mode switch
        {
            CadAlignMode.Left => Line("M3,2 V18") + Box(3, 4, 9, 4) + Box(3, 12, 13, 4),
            CadAlignMode.Right => Line("M17,2 V18") + Box(8, 4, 9, 4) + Box(4, 12, 13, 4),
            CadAlignMode.Top => Line("M2,3 H18") + Box(4, 3, 4, 9) + Box(12, 3, 4, 13),
            CadAlignMode.Bottom => Line("M2,17 H18") + Box(4, 8, 4, 9) + Box(12, 4, 4, 13),
            CadAlignMode.CenterX => Line("M10,2 V18") + Box(6, 4, 8, 4) + Box(3, 12, 14, 4),
            CadAlignMode.CenterY => Line("M2,10 H18") + Box(4, 6, 4, 8) + Box(12, 3, 4, 14),
            _ => Box(2, 4, 16, 12) + Box(6, 7, 8, 6) + "<Path Data=\"M1,10 H19 M10,2 V18\" Stroke=\"#C040C0\" StrokeThickness=\"0.7\" />",
        };
        var xaml = "<Viewbox xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" Width=\"22\" Height=\"22\"><Canvas Width=\"20\" Height=\"20\">"
            + canvas + "</Canvas></Viewbox>";
        return (UIElement)XamlReader.Load(xaml);
    }

    public static IReadOnlyList<(CadAlignMode Mode, string Label)> AllModes => Modes;

    public static async Task ShowAsync(XamlRoot root, CadViewerViewModel cad)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = "Poravnanje grupe (ALIGNGROUP)",
            CloseButtonText = "Odustani",
            DefaultButton = ContentDialogButton.None,
        };

        var chosen = (CadAlignMode?)null;
        Button MakeButton(CadAlignMode mode, string label, double width, double height)
        {
            var content = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
            content.Children.Add(IconOf(mode));
            content.Children.Add(new TextBlock { Text = label, FontSize = 12, TextAlignment = Microsoft.UI.Xaml.TextAlignment.Center, TextWrapping = TextWrapping.Wrap });
            var button = new Button
            {
                Content = content,
                Width = width,
                MinHeight = height, // ne fiksna visina: natpis u dva retka ("Središte vodoravno") inače je odrezan
                HorizontalContentAlignment = HorizontalAlignment.Center,
            };
            button.Click += (_, _) =>
            {
                chosen = mode;
                dialog.Hide();
            };
            return button;
        }

        var grid = new Grid { RowSpacing = 8, ColumnSpacing = 8 };
        for (var c = 0; c < 3; c++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }

        for (var r = 0; r < 3; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        for (var i = 0; i < 6; i++)
        {
            var button = MakeButton(Modes[i].Mode, Modes[i].Label, 110, 84);
            Grid.SetRow(button, i / 3);
            Grid.SetColumn(button, i % 3);
            grid.Children.Add(button);
        }

        var center = MakeButton(CadAlignMode.Center, "Poravnaj središte", 346, 64);
        Grid.SetRow(center, 2);
        Grid.SetColumnSpan(center, 3);
        grid.Children.Add(center);

        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(new TextBlock
        {
            Text = "Odaberite poravnanje, zatim na crtežu označite objekte (Enter) i kliknite sidro prema kojem se poravnava.",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.75,
            MaxWidth = 346,
        });
        body.Children.Add(grid);
        dialog.Content = body;

        await dialog.ShowAsync();
        if (chosen is { } mode)
        {
            cad.StartAlignGroup(mode);
        }
    }

    private static string Line(string data)
        => $"<Path Data=\"{data}\" Stroke=\"#C040C0\" StrokeThickness=\"0.9\" StrokeDashArray=\"3 2\" />";

    private static string Box(double x, double y, double w, double h)
        => FormattableString.Invariant($"<Rectangle Canvas.Left=\"{x}\" Canvas.Top=\"{y}\" Width=\"{w}\" Height=\"{h}\" Stroke=\"#FFB0B0B0\" StrokeThickness=\"1.2\" />");
}
