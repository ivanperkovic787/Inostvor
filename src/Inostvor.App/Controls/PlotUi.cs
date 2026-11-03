using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Inostvor.App.Controls;

/// <summary>Zajednički izgled plot dijaloga: istaknuta (3D) tipka, akcentni naslovi sekcija, tamniji tekst u izbornicima.</summary>
internal static class PlotUi
{
    public static Brush? Primary => Application.Current.Resources["TextFillColorPrimaryBrush"] as Brush;

    public static Brush? Accent => Application.Current.Resources["CadAccentBrush"] as Brush;

    public static Button Raised(Button button)
    {
        button.Padding = new Thickness(10, 4, 10, 5);
        button.MinHeight = 0;
        button.MinWidth = 0;
        button.BorderThickness = new Thickness(1, 1, 1, 2);
        button.BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(160, 105, 105, 105));
        button.CornerRadius = new CornerRadius(4);
        button.FontSize = 12;
        return button;
    }

    public static ComboBox Combo(ComboBox combo, double minWidth)
    {
        combo.MinWidth = minWidth;
        combo.FontSize = 12;
        combo.MinHeight = 0;
        combo.Padding = new Thickness(6, 3, 6, 3);
        if (Primary is { } brush)
        {
            combo.Foreground = brush; // tekst izbornika tamniji od statičnih oznaka (one su blijeđe)
        }

        return combo;
    }

    public static TextBlock Section(string text)
    {
        var block = new TextBlock { Text = text.ToUpperInvariant(), FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 4), CharacterSpacing = 60 };
        if (Accent is { } accent)
        {
            block.Foreground = accent;
        }

        return block;
    }
}
