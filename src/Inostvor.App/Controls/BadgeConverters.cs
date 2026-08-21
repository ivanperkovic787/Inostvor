using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Inostvor.ViewModels;

namespace Inostvor.App.Controls;

/// <summary>Zajednički helper: "#RRGGBB" → SolidColorBrush (ADR-022, VM drži boju kao hex).</summary>
internal static class BadgeColor
{
    public static SolidColorBrush Brush(string hex)
    {
        if (hex.Length == 7 && hex[0] == '#'
            && byte.TryParse(hex.AsSpan(1, 2), System.Globalization.NumberStyles.HexNumber, null, out var r)
            && byte.TryParse(hex.AsSpan(3, 2), System.Globalization.NumberStyles.HexNumber, null, out var g)
            && byte.TryParse(hex.AsSpan(5, 2), System.Globalization.NumberStyles.HexNumber, null, out var b))
        {
            return new SolidColorBrush(Color.FromArgb(0xFF, r, g, b));
        }

        return new SolidColorBrush(Colors.Gray);
    }
}

/// <summary>PartBadge? → glif (ADR-022); prazno ako nema badgea (sekcije/limovi).</summary>
public sealed partial class BadgeGlyphConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
        => value is PartBadge b ? b.Glyph : string.Empty;

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();
}

/// <summary>PartBadge? → obojena kist za glif; prozirno ako nema badgea.</summary>
public sealed partial class BadgeBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
        => value is PartBadge b ? BadgeColor.Brush(b.ColorHex) : new SolidColorBrush(Colors.Transparent);

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();
}

/// <summary>PartBadge? → Visibility (Visible kad postoji). ConverterParameter="invert" obrće.</summary>
public sealed partial class BadgeVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        var has = value is PartBadge;
        var invert = parameter is string s && string.Equals(s, "invert", StringComparison.OrdinalIgnoreCase);
        return has ^ invert ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();
}

/// <summary>PartBadge? → tooltip tekst; null ako nema badgea.</summary>
public sealed partial class BadgeTooltipConverter : IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, string language)
        => value is PartBadge b ? b.Tooltip : null;

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();
}
